use std::{
    fs::{File, OpenOptions},
    os::windows::{ffi::OsStrExt, fs::OpenOptionsExt},
    path::PathBuf,
    sync::{
        atomic::{AtomicUsize, Ordering},
        mpsc,
    },
    time::{Duration, Instant},
};

use serde_json::{Value, json};
use windows_sys::{
    Win32::Storage::FileSystem::{SECURITY_IMPERSONATION, SECURITY_SQOS_PRESENT},
    Win32::System::Pipes::WaitNamedPipeW,
};

use crate::{
    errors::AppError,
    ipc::{
        protocol::{
            HandshakeResult, PROTOCOL_VERSION, RequestEnvelope, ResponseEnvelope, read_frame,
            write_frame,
        },
        security::{BootstrapDescriptor, random_base64, random_id},
    },
};

const CONNECT_TIMEOUT_MILLISECONDS: u32 = 1_500;
const REQUEST_TIMEOUT: Duration = Duration::from_secs(4);
const ITEM_CATALOG_TIMEOUT: Duration = Duration::from_secs(20);
const REPORT_QUERY_TIMEOUT: Duration = Duration::from_secs(5);
const MAXIMUM_CLIENT_WORKERS: usize = 2;
static ACTIVE_CLIENT_WORKERS: AtomicUsize = AtomicUsize::new(0);

struct WorkerPermit;

impl WorkerPermit {
    fn acquire() -> Result<Self, AppError> {
        ACTIVE_CLIENT_WORKERS
            .fetch_update(Ordering::AcqRel, Ordering::Acquire, |active| {
                (active < MAXIMUM_CLIENT_WORKERS).then_some(active + 1)
            })
            .map_err(|_| AppError::busy())?;
        Ok(Self)
    }
}

impl Drop for WorkerPermit {
    fn drop(&mut self) {
        ACTIVE_CLIENT_WORKERS.fetch_sub(1, Ordering::AcqRel);
    }
}

pub struct AuthenticatedIpcClient {
    allow_phase3a_fake: bool,
    timeout: Duration,
    expected_launch: Option<(String, String)>,
}

impl AuthenticatedIpcClient {
    pub fn live() -> Self {
        Self {
            allow_phase3a_fake: false,
            timeout: REQUEST_TIMEOUT,
            expected_launch: if std::env::var_os("SAP_B1_COMPANION_HOST_INSTANCE").is_some()
                || std::env::var_os("SAP_B1_COMPANION_SESSION_GENERATION").is_some()
            {
                Some((
                    std::env::var("SAP_B1_COMPANION_HOST_INSTANCE").unwrap_or_default(),
                    std::env::var("SAP_B1_COMPANION_SESSION_GENERATION").unwrap_or_default(),
                ))
            } else {
                None
            },
        }
    }

    #[cfg(test)]
    pub fn phase3a_test() -> Self {
        Self {
            allow_phase3a_fake: true,
            timeout: REQUEST_TIMEOUT,
            expected_launch: None,
        }
    }

    pub fn request(&self, operation: &'static str, payload: Value) -> Result<Value, AppError> {
        let permit = WorkerPermit::acquire()?;
        let allow_fake = self.allow_phase3a_fake;
        let expected_launch = self.expected_launch.clone();
        let (sender, receiver) = mpsc::sync_channel(1);
        std::thread::Builder::new()
            .name("sap-ipc-request".into())
            .spawn(move || {
                let _permit = permit;
                let result = request_inner(operation, payload, allow_fake, expected_launch);
                let _ = sender.send(result);
            })
            .map_err(|_| AppError::backend_unavailable())?;
        let timeout = if operation == "execute_report_query" {
            REPORT_QUERY_TIMEOUT
        } else if operation == "list_items" {
            self.timeout.max(ITEM_CATALOG_TIMEOUT)
        } else {
            self.timeout
        };
        receiver
            .recv_timeout(timeout)
            .map_err(|_| AppError::request_timeout())?
    }
}

fn request_inner(
    operation: &'static str,
    payload: Value,
    allow_phase3a_fake: bool,
    expected_launch: Option<(String, String)>,
) -> Result<Value, AppError> {
    let bootstrap = BootstrapDescriptor::load_for_host(
        allow_phase3a_fake,
        expected_launch.as_ref().map(|(host, _)| host.as_str()),
    )?;
    if let Some((expected_host, expected_generation)) = expected_launch
        && !matches_launch_context(
            &bootstrap.host_instance,
            bootstrap.session_generation,
            &expected_host,
            &expected_generation,
        )
    {
        return Err(AppError::host_identity_rejected());
    }
    let mut pipe = connect(&bootstrap.pipe_name)?;
    let handshake_request_id = random_id()?;
    let client_nonce = random_base64(24)?;
    let client_proof = bootstrap.client_proof(&client_nonce);
    let handshake = RequestEnvelope {
        protocol_version: PROTOCOL_VERSION,
        request_id: &handshake_request_id,
        operation: "handshake",
        host_instance: &bootstrap.host_instance,
        session_id: None,
        session_generation: bootstrap.session_generation,
        payload: json!({ "clientNonce": client_nonce, "proof": client_proof }),
    };
    write_frame(&mut pipe, &handshake)?;
    let handshake_response = read_frame(&mut pipe)?;
    validate_envelope(
        &handshake_response,
        &handshake_request_id,
        &bootstrap.host_instance,
    )?;
    let session_id = handshake_response.session_id.clone();
    let session_generation = handshake_response.session_generation;
    if session_id.is_empty() || session_generation != bootstrap.session_generation {
        return Err(AppError::session_invalidated());
    }
    let handshake_value = successful_result(handshake_response)?;
    let handshake_result: HandshakeResult =
        serde_json::from_value(handshake_value).map_err(|_| AppError::protocol_error())?;
    if handshake_result.runtime_mode != bootstrap.runtime_mode
        || !handshake_result
            .supported_operations
            .iter()
            .any(|candidate| candidate == operation)
        || !bootstrap.verify_server_proof(
            &client_nonce,
            &handshake_result.server_nonce,
            &handshake_result.proof,
        )
    {
        return Err(AppError::host_identity_rejected());
    }

    let request_id = random_id()?;
    let request = RequestEnvelope {
        protocol_version: PROTOCOL_VERSION,
        request_id: &request_id,
        operation,
        host_instance: &bootstrap.host_instance,
        session_id: Some(&session_id),
        session_generation,
        payload,
    };
    write_frame(&mut pipe, &request)?;
    let response = read_frame(&mut pipe)?;
    validate_envelope(&response, &request_id, &bootstrap.host_instance)?;
    if response.session_id != session_id || response.session_generation != session_generation {
        return Err(AppError::session_invalidated());
    }
    successful_result(response)
}

fn matches_launch_context(
    host: &str,
    generation: i64,
    expected_host: &str,
    expected_generation: &str,
) -> bool {
    host == expected_host && generation.to_string() == expected_generation
}

fn connect(pipe_name: &str) -> Result<File, AppError> {
    let path = PathBuf::from(format!(r"\\.\pipe\{pipe_name}"));
    let wide: Vec<u16> = path
        .as_os_str()
        .encode_wide()
        .chain(std::iter::once(0))
        .collect();
    let deadline = Instant::now() + Duration::from_millis(u64::from(CONNECT_TIMEOUT_MILLISECONDS));
    loop {
        let remaining = deadline.saturating_duration_since(Instant::now());
        if remaining.is_zero() {
            return Err(AppError::host_unavailable());
        }
        let wait_ms = remaining.as_millis().clamp(1, 100) as u32;
        let available = unsafe { WaitNamedPipeW(wide.as_ptr(), wait_ms) };
        if available != 0
            && let Ok(pipe) = OpenOptions::new()
                .read(true)
                .write(true)
                .custom_flags(SECURITY_SQOS_PRESENT | SECURITY_IMPERSONATION)
                .open(&path)
        {
            return Ok(pipe);
        }
        std::thread::sleep(Duration::from_millis(10));
    }
}

fn validate_envelope(
    response: &ResponseEnvelope,
    request_id: &str,
    host_instance: &str,
) -> Result<(), AppError> {
    if response.protocol_version != PROTOCOL_VERSION {
        return Err(AppError::protocol_incompatible());
    }
    if response.request_id != request_id || response.host_instance != host_instance {
        return Err(AppError::protocol_error());
    }
    Ok(())
}

fn successful_result(response: ResponseEnvelope) -> Result<Value, AppError> {
    if response.ok {
        if response.error.is_some() {
            return Err(AppError::protocol_error());
        }
        response.result.ok_or_else(AppError::protocol_error)
    } else {
        if response.result.is_some() {
            return Err(AppError::protocol_error());
        }
        let error = response.error.ok_or_else(AppError::protocol_error)?;
        let _sanitized_message = error.message;
        Err(AppError::from_host_failure(
            &error.code,
            &error.diagnostic_code,
        ))
    }
}

#[cfg(test)]
mod tests {
    use super::{
        AuthenticatedIpcClient, connect, matches_launch_context, successful_result,
        validate_envelope,
    };
    use crate::ipc::protocol::{ProtocolError, ResponseEnvelope};
    use crate::ipc::{
        protocol::{RequestEnvelope, read_frame, write_frame},
        security::{BootstrapDescriptor, random_base64, random_id},
    };
    use serde_json::json;
    use std::{fs::File, io::Write, thread, time::Duration};

    #[test]
    fn host_launched_companion_rejects_other_instance_and_generation() {
        assert!(matches_launch_context("a", 2, "a", "2"));
        assert!(!matches_launch_context("b", 2, "a", "2"));
        assert!(!matches_launch_context("a", 3, "a", "2"));
        assert!(!matches_launch_context("a", 2, "a", "02"));
    }

    fn response() -> ResponseEnvelope {
        ResponseEnvelope {
            protocol_version: "1.0".into(),
            request_id: "request-1".into(),
            host_instance: "host-1".into(),
            session_id: "session-1".into(),
            session_generation: 1,
            ok: true,
            result: Some(json!({})),
            error: None,
        }
    }

    #[test]
    fn rejects_protocol_version_host_and_response_correlation_mismatches() {
        let mut value = response();
        value.protocol_version = "0.9".into();
        assert_eq!(
            validate_envelope(&value, "request-1", "host-1")
                .unwrap_err()
                .code,
            "PROTOCOL_INCOMPATIBLE"
        );
        value = response();
        value.host_instance = "other-host".into();
        assert_eq!(
            validate_envelope(&value, "request-1", "host-1")
                .unwrap_err()
                .code,
            "PROTOCOL_ERROR"
        );
        value = response();
        value.request_id = "stale-response".into();
        assert_eq!(
            validate_envelope(&value, "request-1", "host-1")
                .unwrap_err()
                .code,
            "PROTOCOL_ERROR"
        );
    }

    #[test]
    fn rejects_ambiguous_response_and_maps_security_errors() {
        let mut ambiguous = response();
        ambiguous.error = Some(ProtocolError {
            code: "BUSY".into(),
            message: "x".into(),
            diagnostic_code: "x".into(),
        });
        assert_eq!(
            successful_result(ambiguous).unwrap_err().code,
            "PROTOCOL_ERROR"
        );
        let denied = ResponseEnvelope {
            protocol_version: "1.0".into(),
            request_id: "r".into(),
            host_instance: "h".into(),
            session_id: "s".into(),
            session_generation: 1,
            ok: false,
            result: None,
            error: Some(ProtocolError {
                code: "ACCESS_DENIED".into(),
                message: "hidden".into(),
                diagnostic_code: "internal".into(),
            }),
        };
        assert_eq!(
            successful_result(denied).unwrap_err().code,
            "UNAUTHORIZED_ITEM"
        );
    }

    fn handshake(
        bootstrap: &BootstrapDescriptor,
        nonce: &str,
        proof: &str,
        host_instance: &str,
        protocol_version: &'static str,
        generation: i64,
    ) -> (File, ResponseEnvelope) {
        let mut pipe = connect(&bootstrap.pipe_name).expect("local fake pipe");
        let request_id = random_id().expect("request id");
        let request = RequestEnvelope {
            protocol_version,
            request_id: &request_id,
            operation: "handshake",
            host_instance,
            session_id: None,
            session_generation: generation,
            payload: json!({ "clientNonce": nonce, "proof": proof }),
        };
        write_frame(&mut pipe, &request).expect("handshake frame");
        let response = read_frame(&mut pipe).expect("handshake response");
        (pipe, response)
    }

    fn authenticated(bootstrap: &BootstrapDescriptor) -> (File, String, i64) {
        let nonce = random_base64(24).expect("nonce");
        let proof = bootstrap.client_proof(&nonce);
        let (pipe, response) = handshake(
            bootstrap,
            &nonce,
            &proof,
            &bootstrap.host_instance,
            "1.0",
            bootstrap.session_generation,
        );
        assert!(response.ok, "authenticated handshake");
        (pipe, response.session_id, response.session_generation)
    }

    fn reject_code(response: ResponseEnvelope, expected: &str) {
        assert!(!response.ok, "request unexpectedly succeeded");
        assert_eq!(response.error.expect("structured error").code, expected);
    }

    #[test]
    #[ignore = "requires SapHost.Ipc.TestHost started by scripts/test-crud-ipc.ps1"]
    fn cross_process_negative_protocol_and_authentication_cases() {
        let bootstrap = BootstrapDescriptor::load_latest(true).expect("fake host bootstrap");
        let nonce = random_base64(24).expect("nonce");
        let (_, response) = handshake(
            &bootstrap,
            &nonce,
            "invalid-proof",
            &bootstrap.host_instance,
            "1.0",
            bootstrap.session_generation,
        );
        reject_code(response, "ACCESS_DENIED");

        let proof = bootstrap.client_proof(&nonce);
        let (_, response) = handshake(
            &bootstrap,
            &nonce,
            &proof,
            "00000000000000000000000000000000",
            "1.0",
            bootstrap.session_generation,
        );
        reject_code(response, "ACCESS_DENIED");
        let (_, response) = handshake(
            &bootstrap,
            &nonce,
            &proof,
            &bootstrap.host_instance,
            "0.9",
            bootstrap.session_generation,
        );
        reject_code(response, "PROTOCOL_ERROR");
        let (_, response) = handshake(
            &bootstrap,
            &nonce,
            &proof,
            &bootstrap.host_instance,
            "1.0",
            bootstrap.session_generation + 1,
        );
        reject_code(response, "ACCESS_DENIED");

        let (mut pipe, session_id, generation) = authenticated(&bootstrap);
        let request = json!({
            "protocolVersion": "1.0", "requestId": "unknown-operation", "operation": "forbidden_operation",
            "hostInstance": bootstrap.host_instance, "sessionId": session_id,
            "sessionGeneration": generation, "payload": {}
        });
        write_frame(&mut pipe, &request).expect("unknown operation frame");
        reject_code(
            read_frame(&mut pipe).expect("unknown operation response"),
            "PROTOCOL_ERROR",
        );

        let (mut pipe, session_id, generation) = authenticated(&bootstrap);
        let request = json!({
            "protocolVersion": "1.0", "requestId": "stale-session", "operation": "get_company_info",
            "hostInstance": bootstrap.host_instance, "sessionId": session_id,
            "sessionGeneration": generation + 1, "payload": {}
        });
        write_frame(&mut pipe, &request).expect("stale session frame");
        reject_code(
            read_frame(&mut pipe).expect("stale session response"),
            "PROTOCOL_ERROR",
        );

        let (mut pipe, session_id, generation) = authenticated(&bootstrap);
        let request = json!({
            "protocolVersion": "1.0", "requestId": "unknown-field", "operation": "get_company_info",
            "hostInstance": bootstrap.host_instance, "sessionId": session_id,
            "sessionGeneration": generation, "payload": {}, "execute": true
        });
        write_frame(&mut pipe, &request).expect("unknown field frame");
        reject_code(
            read_frame(&mut pipe).expect("unknown field response"),
            "PROTOCOL_ERROR",
        );

        for payload in [b"not-json".as_slice(), b"\xff\xff".as_slice()] {
            let mut pipe = connect(&bootstrap.pipe_name).expect("malformed test pipe");
            pipe.write_all(&(payload.len() as u32).to_le_bytes())
                .expect("header");
            pipe.write_all(payload).expect("payload");
            reject_code(
                read_frame(&mut pipe).expect("malformed response"),
                "PROTOCOL_ERROR",
            );
        }
        let mut pipe = connect(&bootstrap.pipe_name).expect("oversized test pipe");
        pipe.write_all(&65_537_u32.to_le_bytes())
            .expect("oversized header");
        reject_code(
            read_frame(&mut pipe).expect("oversized response"),
            "PROTOCOL_ERROR",
        );

        let nonce = random_base64(24).expect("replay nonce");
        let proof = bootstrap.client_proof(&nonce);
        let (_, first) = handshake(
            &bootstrap,
            &nonce,
            &proof,
            &bootstrap.host_instance,
            "1.0",
            bootstrap.session_generation,
        );
        assert!(first.ok, "first proof should succeed");
        let (_, replay) = handshake(
            &bootstrap,
            &nonce,
            &proof,
            &bootstrap.host_instance,
            "1.0",
            bootstrap.session_generation,
        );
        reject_code(replay, "ACCESS_DENIED");

        // A split header and payload must be read as one complete frame.
        let nonce = random_base64(24).expect("partial-frame nonce");
        let proof = bootstrap.client_proof(&nonce);
        let mut pipe = connect(&bootstrap.pipe_name).expect("partial-frame pipe");
        let frame = serde_json::to_vec(&json!({
            "protocolVersion": "1.0", "requestId": "partial-frame", "operation": "handshake",
            "hostInstance": bootstrap.host_instance, "sessionGeneration": bootstrap.session_generation,
            "payload": { "clientNonce": nonce, "proof": proof }
        })).expect("partial-frame JSON");
        let header = (frame.len() as u32).to_le_bytes();
        pipe.write_all(&header[..2]).expect("partial header");
        thread::sleep(Duration::from_millis(2));
        pipe.write_all(&header[2..]).expect("remaining header");
        let midpoint = frame.len() / 2;
        pipe.write_all(&frame[..midpoint]).expect("partial payload");
        thread::sleep(Duration::from_millis(2));
        pipe.write_all(&frame[midpoint..])
            .expect("remaining payload");
        assert!(read_frame(&mut pipe).expect("partial frame response").ok);
    }

    #[test]
    #[ignore = "requires SapHost.Ipc.TestHost started by scripts/test-crud-ipc.ps1"]
    fn cross_process_queue_saturation_timeout_and_reconnect() {
        let bootstrap = BootstrapDescriptor::load_latest(true).expect("fake host bootstrap");
        let (mut first, first_session, first_generation) = authenticated(&bootstrap);
        let (mut second, second_session, second_generation) = authenticated(&bootstrap);
        let first_request = RequestEnvelope {
            protocol_version: "1.0",
            request_id: "first-slow",
            operation: "get_company_info",
            host_instance: &bootstrap.host_instance,
            session_id: Some(&first_session),
            session_generation: first_generation,
            payload: json!({}),
        };
        let second_request = RequestEnvelope {
            protocol_version: "1.0",
            request_id: "second-busy",
            operation: "get_company_info",
            host_instance: &bootstrap.host_instance,
            session_id: Some(&second_session),
            session_generation: second_generation,
            payload: json!({}),
        };
        write_frame(&mut first, &first_request).expect("first operation");
        thread::sleep(Duration::from_millis(30));
        write_frame(&mut second, &second_request).expect("second operation");
        reject_code(read_frame(&mut second).expect("busy response"), "BUSY");
        assert!(read_frame(&mut first).expect("first operation response").ok);

        let short_deadline_client = AuthenticatedIpcClient {
            allow_phase3a_fake: true,
            timeout: Duration::from_millis(1),
            expected_launch: None,
        };
        assert_eq!(
            short_deadline_client
                .request("get_company_info", json!({}))
                .expect_err("deadline should expire")
                .code,
            "REQUEST_TIMEOUT"
        );
        thread::sleep(Duration::from_millis(300));
        let reconnected = AuthenticatedIpcClient::phase3a_test()
            .request("get_company_info", json!({}))
            .expect("fresh authenticated connection");
        assert_eq!(reconnected["databaseName"], "PHASE3A_FAKE_DB");
    }
}
