use std::io::{self, Read, Write};

use serde::{Deserialize, Serialize};
use serde_json::Value;

use crate::errors::AppError;

pub const PROTOCOL_VERSION: &str = "1.0";
pub const MAXIMUM_FRAME_BYTES: usize = 65_536;

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct RequestEnvelope<'a> {
    pub protocol_version: &'static str,
    pub request_id: &'a str,
    pub operation: &'a str,
    pub host_instance: &'a str,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub session_id: Option<&'a str>,
    pub session_generation: i64,
    pub payload: Value,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct ResponseEnvelope {
    pub protocol_version: String,
    pub request_id: String,
    pub host_instance: String,
    pub session_id: String,
    pub session_generation: i64,
    pub ok: bool,
    #[serde(default)]
    pub result: Option<Value>,
    #[serde(default)]
    pub error: Option<ProtocolError>,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct ProtocolError {
    pub code: String,
    pub message: String,
    pub diagnostic_code: String,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct HandshakeResult {
    pub host_version: String,
    pub runtime_mode: String,
    pub server_nonce: String,
    pub proof: String,
    pub supported_operations: Vec<String>,
}

pub fn write_frame(stream: &mut impl Write, value: &impl Serialize) -> Result<(), AppError> {
    let payload = serde_json::to_vec(value).map_err(|_| AppError::protocol_error())?;
    if payload.is_empty() || payload.len() > MAXIMUM_FRAME_BYTES {
        return Err(AppError::protocol_error());
    }
    let length = u32::try_from(payload.len()).map_err(|_| AppError::protocol_error())?;
    stream
        .write_all(&length.to_le_bytes())
        .and_then(|_| stream.write_all(&payload))
        .and_then(|_| stream.flush())
        .map_err(|_| AppError::host_disconnected())
}

pub fn read_frame(stream: &mut impl Read) -> Result<ResponseEnvelope, AppError> {
    let mut header = [0_u8; 4];
    read_exact_partial(stream, &mut header)?;
    let length = u32::from_le_bytes(header) as usize;
    if length == 0 || length > MAXIMUM_FRAME_BYTES {
        return Err(AppError::protocol_error());
    }
    let mut payload = vec![0_u8; length];
    read_exact_partial(stream, &mut payload)?;
    let text = std::str::from_utf8(&payload).map_err(|_| AppError::protocol_error())?;
    serde_json::from_str(text).map_err(|_| AppError::protocol_error())
}

fn read_exact_partial(stream: &mut impl Read, buffer: &mut [u8]) -> Result<(), AppError> {
    let mut offset = 0;
    while offset < buffer.len() {
        match stream.read(&mut buffer[offset..]) {
            Ok(0) => return Err(AppError::host_disconnected()),
            Ok(count) => offset += count,
            Err(error) if error.kind() == io::ErrorKind::Interrupted => {}
            Err(_) => return Err(AppError::host_disconnected()),
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::{MAXIMUM_FRAME_BYTES, RequestEnvelope, read_frame, write_frame};
    use serde_json::json;
    use std::io::Cursor;

    #[test]
    fn frame_round_trip_and_partial_reads() {
        let request = RequestEnvelope {
            protocol_version: "1.0",
            request_id: "r1",
            operation: "get_host_info",
            host_instance: "h1",
            session_id: Some("s1"),
            session_generation: 1,
            payload: json!({}),
        };
        let mut bytes = Vec::new();
        write_frame(&mut bytes, &request).expect("frame write");

        let response_json = br#"{"protocolVersion":"1.0","requestId":"r1","hostInstance":"h1","sessionId":"s1","sessionGeneration":1,"ok":true,"result":{}}"#;
        let mut response_frame = Vec::new();
        response_frame.extend_from_slice(&(response_json.len() as u32).to_le_bytes());
        response_frame.extend_from_slice(response_json);
        let response = read_frame(&mut Cursor::new(response_frame)).expect("frame read");
        assert_eq!(response.request_id, "r1");
        assert!(response.ok);
        assert!(!bytes.is_empty());
    }

    #[test]
    fn oversized_frame_is_rejected_before_allocation() {
        let header = ((MAXIMUM_FRAME_BYTES + 1) as u32).to_le_bytes();
        let error = read_frame(&mut Cursor::new(header)).expect_err("oversized frame");
        assert_eq!(error.code, "PROTOCOL_ERROR");
    }

    #[test]
    fn invalid_utf8_is_rejected() {
        let mut bytes = (2_u32).to_le_bytes().to_vec();
        bytes.extend_from_slice(&[0xff, 0xff]);
        let error = read_frame(&mut Cursor::new(bytes)).expect_err("invalid utf8");
        assert_eq!(error.code, "PROTOCOL_ERROR");
    }

    #[test]
    fn truncated_response_reports_host_disconnect() {
        let mut bytes = (8_u32).to_le_bytes().to_vec();
        bytes.extend_from_slice(b"short");
        let error = read_frame(&mut Cursor::new(bytes)).expect_err("truncated response");
        assert_eq!(error.code, "HOST_DISCONNECTED");
    }

    #[test]
    fn malformed_and_unknown_response_fields_are_rejected() {
        for json in [
            br#"{"protocolVersion":"1.0""#.as_slice(),
            br#"{"protocolVersion":"1.0","requestId":"r","hostInstance":"h","sessionId":"s","sessionGeneration":1,"ok":true,"result":{},"unexpected":true}"#.as_slice(),
        ] {
            let mut frame = (json.len() as u32).to_le_bytes().to_vec();
            frame.extend_from_slice(json);
            assert_eq!(read_frame(&mut Cursor::new(frame)).unwrap_err().code, "PROTOCOL_ERROR");
        }
    }
}
