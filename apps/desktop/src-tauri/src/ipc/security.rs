use std::{
    env, fs,
    path::{Path, PathBuf},
    time::{SystemTime, UNIX_EPOCH},
};

use base64::{Engine as _, engine::general_purpose::STANDARD};
use serde::Deserialize;
use sha2::{Digest, Sha256};

use crate::{errors::AppError, ipc::protocol::PROTOCOL_VERSION};

const BOOTSTRAP_DIRECTORY: &str = "SapB1AngularTauri\\bootstrap";

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct BootstrapDocument {
    protocol_version: String,
    pipe_name: String,
    host_instance: String,
    runtime_mode: String,
    session_generation: i64,
    secret: String,
    expires_at_epoch_ms: u64,
}

pub struct BootstrapDescriptor {
    pub pipe_name: String,
    pub host_instance: String,
    pub runtime_mode: String,
    pub session_generation: i64,
    secret: SecretBytes,
}

struct SecretBytes(Vec<u8>);

impl Drop for SecretBytes {
    fn drop(&mut self) {
        self.0.fill(0);
    }
}

impl BootstrapDescriptor {
    pub fn load_latest(allow_phase3a_fake: bool) -> Result<Self, AppError> {
        Self::load_for_host(allow_phase3a_fake, None)
    }

    pub fn load_for_host(
        allow_phase3a_fake: bool,
        expected_host: Option<&str>,
    ) -> Result<Self, AppError> {
        let directory = bootstrap_directory()?;
        let latest = match expected_host {
            Some(host) => exact_host_json(&directory, host)?,
            None => single_regular_json(&directory)?,
        };
        let bytes = fs::read(&latest).map_err(|_| AppError::host_unavailable())?;
        if bytes.len() > 4096 {
            return Err(AppError::protocol_error());
        }
        let document: BootstrapDocument =
            serde_json::from_slice(&bytes).map_err(|_| AppError::protocol_error())?;
        validate_document(&document, allow_phase3a_fake)?;
        if expected_host.is_some_and(|host| document.host_instance != host) {
            return Err(AppError::host_identity_rejected());
        }
        let secret = STANDARD
            .decode(document.secret.as_bytes())
            .map_err(|_| AppError::protocol_error())?;
        if secret.len() < 32 || secret.len() > 64 {
            return Err(AppError::protocol_error());
        }
        Ok(Self {
            pipe_name: document.pipe_name,
            host_instance: document.host_instance,
            runtime_mode: document.runtime_mode,
            session_generation: document.session_generation,
            secret: SecretBytes(secret),
        })
    }

    pub fn client_proof(&self, client_nonce: &str) -> String {
        proof(
            &self.secret.0,
            &format!(
                "client|{}|{}|{}|{}",
                PROTOCOL_VERSION, self.host_instance, self.session_generation, client_nonce
            ),
        )
    }

    pub fn verify_server_proof(
        &self,
        client_nonce: &str,
        server_nonce: &str,
        supplied: &str,
    ) -> bool {
        let expected = proof(
            &self.secret.0,
            &format!(
                "server|{}|{}|{}|{}|{}",
                PROTOCOL_VERSION,
                self.host_instance,
                self.session_generation,
                client_nonce,
                server_nonce
            ),
        );
        constant_time_equal(expected.as_bytes(), supplied.as_bytes())
    }
}

fn exact_host_json(directory: &Path, host: &str) -> Result<PathBuf, AppError> {
    if host.len() != 32 || !host.chars().all(|character| character.is_ascii_hexdigit()) {
        return Err(AppError::host_identity_rejected());
    }
    let path = directory.join(format!("{host}.json"));
    let metadata = fs::symlink_metadata(&path).map_err(|_| AppError::host_identity_rejected())?;
    if !metadata.file_type().is_file() || metadata.file_type().is_symlink() {
        return Err(AppError::host_identity_rejected());
    }
    Ok(path)
}

pub fn random_base64(bytes: usize) -> Result<String, AppError> {
    let mut value = vec![0_u8; bytes];
    getrandom::fill(&mut value).map_err(|_| AppError::backend_unavailable())?;
    Ok(STANDARD.encode(value))
}

pub fn random_id() -> Result<String, AppError> {
    let mut value = [0_u8; 16];
    getrandom::fill(&mut value).map_err(|_| AppError::backend_unavailable())?;
    Ok(value.iter().map(|byte| format!("{byte:02x}")).collect())
}

fn bootstrap_directory() -> Result<PathBuf, AppError> {
    let local = env::var_os("LOCALAPPDATA").ok_or_else(AppError::host_unavailable)?;
    Ok(PathBuf::from(local).join(BOOTSTRAP_DIRECTORY))
}

fn single_regular_json(directory: &Path) -> Result<PathBuf, AppError> {
    let mut candidates = Vec::new();
    for entry in fs::read_dir(directory).map_err(|_| AppError::host_unavailable())? {
        let entry = entry.map_err(|_| AppError::host_unavailable())?;
        let path = entry.path();
        if path.extension().and_then(|value| value.to_str()) != Some("json") {
            continue;
        }
        let metadata = fs::symlink_metadata(&path).map_err(|_| AppError::host_unavailable())?;
        if !metadata.file_type().is_file() || metadata.file_type().is_symlink() {
            continue;
        }
        candidates.push(path);
    }
    match candidates.len() {
        0 => Err(AppError::host_unavailable()),
        1 => Ok(candidates.remove(0)),
        _ => Err(AppError::host_identity_rejected()),
    }
}

fn validate_document(
    document: &BootstrapDocument,
    allow_phase3a_fake: bool,
) -> Result<(), AppError> {
    if document.protocol_version != PROTOCOL_VERSION
        || document.host_instance.len() != 32
        || !document
            .host_instance
            .chars()
            .all(|character| character.is_ascii_hexdigit())
        || document.pipe_name != format!("SapB1AT.Phase3.{}", document.host_instance)
        || document.session_generation <= 0
    {
        return Err(AppError::host_identity_rejected());
    }
    let expected_mode = if allow_phase3a_fake {
        "PHASE3A_FAKE"
    } else {
        "LIVE"
    };
    if document.runtime_mode != expected_mode {
        return Err(AppError::host_identity_rejected());
    }
    let now = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_millis() as u64;
    if document.expires_at_epoch_ms <= now || document.expires_at_epoch_ms > now + 600_000 {
        return Err(AppError::host_identity_rejected());
    }
    Ok(())
}

fn proof(key: &[u8], message: &str) -> String {
    let mut key_block = [0_u8; 64];
    if key.len() > key_block.len() {
        key_block[..32].copy_from_slice(&Sha256::digest(key));
    } else {
        key_block[..key.len()].copy_from_slice(key);
    }
    let mut inner_pad = [0x36_u8; 64];
    let mut outer_pad = [0x5c_u8; 64];
    for index in 0..64 {
        inner_pad[index] ^= key_block[index];
        outer_pad[index] ^= key_block[index];
    }
    let mut inner = Sha256::new();
    inner.update(inner_pad);
    inner.update(message.as_bytes());
    let inner_hash = inner.finalize();
    let mut outer = Sha256::new();
    outer.update(outer_pad);
    outer.update(inner_hash);
    STANDARD.encode(outer.finalize())
}

fn constant_time_equal(left: &[u8], right: &[u8]) -> bool {
    if left.len() != right.len() {
        return false;
    }
    let mut difference = 0_u8;
    for (left_byte, right_byte) in left.iter().zip(right.iter()) {
        difference |= left_byte ^ right_byte;
    }
    difference == 0
}

#[cfg(test)]
mod tests {
    use super::{
        BootstrapDocument, constant_time_equal, exact_host_json, proof, single_regular_json,
        validate_document,
    };
    use std::fs;
    use std::time::{SystemTime, UNIX_EPOCH};

    #[test]
    fn hmac_proof_is_deterministic_and_compared_in_constant_time() {
        let key = [7_u8; 32];
        let first = proof(&key, "message");
        let second = proof(&key, "message");
        assert_eq!(first, second);
        assert!(constant_time_equal(first.as_bytes(), second.as_bytes()));
        assert!(!constant_time_equal(first.as_bytes(), b"different"));
    }

    fn document(mode: &str) -> BootstrapDocument {
        let host = "0123456789abcdef0123456789abcdef";
        BootstrapDocument {
            protocol_version: "1.0".into(),
            pipe_name: format!("SapB1AT.Phase3.{host}"),
            host_instance: host.into(),
            runtime_mode: mode.into(),
            session_generation: 1,
            secret: base64::Engine::encode(&base64::engine::general_purpose::STANDARD, [7_u8; 32]),
            expires_at_epoch_ms: SystemTime::now()
                .duration_since(UNIX_EPOCH)
                .unwrap()
                .as_millis() as u64
                + 60_000,
        }
    }

    #[test]
    fn bootstrap_rejects_unexpected_host_mode_and_protocol() {
        assert!(validate_document(&document("LIVE"), false).is_ok());
        assert_eq!(
            validate_document(&document("PHASE3A_FAKE"), false)
                .unwrap_err()
                .code,
            "HOST_IDENTITY_REJECTED"
        );
        let mut wrong = document("LIVE");
        wrong.protocol_version = "0.9".into();
        assert_eq!(
            validate_document(&wrong, false).unwrap_err().code,
            "HOST_IDENTITY_REJECTED"
        );
        wrong = document("LIVE");
        wrong.pipe_name = "SapB1AT.Phase3.other".into();
        assert_eq!(
            validate_document(&wrong, false).unwrap_err().code,
            "HOST_IDENTITY_REJECTED"
        );
    }

    #[test]
    fn expected_host_selects_exact_descriptor_among_stale_files() {
        let directory = std::env::temp_dir().join(format!(
            "sap-bootstrap-select-{}",
            crate::ipc::security::random_id().expect("random test directory")
        ));
        fs::create_dir(&directory).expect("test directory");
        let current_host = "0123456789abcdef0123456789abcdef";
        let stale_host = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        let current = directory.join(format!("{current_host}.json"));
        let stale = directory.join(format!("{stale_host}.json"));
        fs::write(&current, b"current").expect("current descriptor");
        fs::write(&stale, b"stale").expect("stale descriptor");
        assert_eq!(exact_host_json(&directory, current_host).unwrap(), current);
        assert_eq!(
            single_regular_json(&directory).unwrap_err().code,
            "HOST_IDENTITY_REJECTED"
        );
        assert_eq!(
            exact_host_json(&directory, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")
                .unwrap_err()
                .code,
            "HOST_IDENTITY_REJECTED"
        );
        assert_eq!(
            exact_host_json(&directory, "../0123456789abcdef0123456789abcdef")
                .unwrap_err()
                .code,
            "HOST_IDENTITY_REJECTED"
        );
        fs::remove_dir_all(directory).expect("remove isolated test directory");
    }
}
