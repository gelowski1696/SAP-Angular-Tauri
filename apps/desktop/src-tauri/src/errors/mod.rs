use serde::Serialize;
use std::fmt::{Display, Formatter};

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct AppError {
    pub code: &'static str,
    pub message: String,
}

impl AppError {
    pub fn invalid_input(message: impl Into<String>) -> Self {
        Self {
            code: "INVALID_INPUT",
            message: message.into(),
        }
    }

    pub fn not_connected() -> Self {
        Self {
            code: "NOT_CONNECTED",
            message: "The selected SAP adapter is disconnected.".into(),
        }
    }

    pub fn item_not_found() -> Self {
        Self {
            code: "ITEM_NOT_FOUND",
            message: "The item was not found.".into(),
        }
    }

    pub fn order_not_found() -> Self {
        Self {
            code: "ORDER_NOT_FOUND",
            message: "The sales order was not found.".into(),
        }
    }

    pub fn write_not_authorized() -> Self {
        Self {
            code: "WRITE_NOT_AUTHORIZED",
            message: "This operation is outside the approved SAP profile.".into(),
        }
    }

    pub fn order_not_in_session() -> Self {
        Self {
            code: "ORDER_NOT_IN_SESSION",
            message:
                "This operation is limited to a sales order created in the current host session."
                    .into(),
        }
    }

    pub fn host_unavailable() -> Self {
        Self {
            code: "HOST_UNAVAILABLE",
            message: "The authorized local SAP host is unavailable.".into(),
        }
    }

    pub fn host_disconnected() -> Self {
        Self {
            code: "HOST_DISCONNECTED",
            message: "The local SAP host disconnected during the request.".into(),
        }
    }

    pub fn host_identity_rejected() -> Self {
        Self {
            code: "HOST_IDENTITY_REJECTED",
            message: "The local host identity could not be verified.".into(),
        }
    }

    pub fn authentication_failed() -> Self {
        Self {
            code: "AUTHENTICATION_FAILED",
            message: "The local IPC authentication proof was rejected.".into(),
        }
    }

    pub fn protocol_error() -> Self {
        Self {
            code: "PROTOCOL_ERROR",
            message: "The local IPC response did not match the approved protocol.".into(),
        }
    }

    pub fn protocol_incompatible() -> Self {
        Self {
            code: "PROTOCOL_INCOMPATIBLE",
            message: "The local SAP host uses an unsupported protocol version.".into(),
        }
    }

    pub fn session_invalidated() -> Self {
        Self {
            code: "SESSION_INVALIDATED",
            message: "The SAP session changed. Reconnect before continuing.".into(),
        }
    }

    pub fn request_timeout() -> Self {
        Self {
            code: "REQUEST_TIMEOUT",
            message: "The local host did not respond before the request deadline.".into(),
        }
    }

    pub fn unauthorized_item() -> Self {
        Self {
            code: "UNAUTHORIZED_ITEM",
            message: "The item is outside the authorized live scope.".into(),
        }
    }

    pub fn unauthorized_company() -> Self {
        Self {
            code: "UNAUTHORIZED_COMPANY",
            message: "The SAP company is outside the authorized live scope.".into(),
        }
    }

    pub fn busy() -> Self {
        Self {
            code: "BUSY",
            message: "The SAP operation queue is busy. Try again shortly.".into(),
        }
    }

    pub fn backend_unavailable() -> Self {
        Self {
            code: "BACKEND_UNAVAILABLE",
            message: "The local Rust backend is unavailable.".into(),
        }
    }

    pub fn from_host_failure(code: &str, diagnostic_code: &str) -> Self {
        if code == "ACCESS_DENIED" && diagnostic_code == "IPC_REPORT_QUERY_NOT_AUTHORIZED" {
            return Self {
                code: "REPORT_NOT_AUTHORIZED",
                message: "Report query execution is not enabled for this SAP company.".into(),
            };
        }
        if code == "ACCESS_DENIED" && diagnostic_code == "IPC_ORDER_NOT_IN_SESSION" {
            return Self::order_not_in_session();
        }
        if code == "SDK_ERROR" {
            let safe_diagnostic = diagnostic_code.len() <= 80
                && diagnostic_code.starts_with("SDK_")
                && diagnostic_code
                    .bytes()
                    .all(|byte| byte.is_ascii_alphanumeric() || byte == b'_' || byte == b'-');
            return Self {
                code: "SDK_ERROR",
                message: if safe_diagnostic {
                    format!("SAP rejected the operation ({diagnostic_code}).")
                } else {
                    "SAP rejected the operation.".into()
                },
            };
        }
        Self::from_protocol(code)
    }

    pub fn from_protocol(code: &str) -> Self {
        match code {
            "INVALID_INPUT" => Self::invalid_input("The host rejected the request input."),
            "NOT_CONNECTED" => Self::not_connected(),
            "ITEM_NOT_FOUND" => Self {
                code: "ITEM_NOT_FOUND",
                message: "The item was not found.".into(),
            },
            "ORDER_NOT_FOUND" => Self::order_not_found(),
            "WRITE_NOT_AUTHORIZED" => Self::write_not_authorized(),
            "ACCESS_DENIED" => Self::unauthorized_item(),
            "UNAUTHORIZED_COMPANY" => Self::unauthorized_company(),
            "BUSY" => Self::busy(),
            "TIMEOUT" => Self::request_timeout(),
            "RESULT_TOO_LARGE" => Self {
                code: "RESULT_TOO_LARGE",
                message: "The report is too large. Add filters and run it again.".into(),
            },
            "SESSION_INVALIDATED" | "SESSION_CHANGED" => Self::session_invalidated(),
            "HOST_SHUTTING_DOWN" => Self::host_disconnected(),
            "PROTOCOL_ERROR" => Self::protocol_error(),
            _ => Self::backend_unavailable(),
        }
    }
}

impl Display for AppError {
    fn fmt(&self, formatter: &mut Formatter<'_>) -> std::fmt::Result {
        write!(formatter, "{}: {}", self.code, self.message)
    }
}

impl std::error::Error for AppError {}

#[cfg(test)]
mod tests {
    use super::AppError;

    #[test]
    fn serialized_error_is_structured_and_sanitized() {
        let json =
            serde_json::to_value(AppError::item_not_found()).expect("error should serialize");
        assert_eq!(json["code"], "ITEM_NOT_FOUND");
        assert_eq!(json["message"], "The item was not found.");
        assert_eq!(json.as_object().expect("object").len(), 2);
    }

    #[test]
    fn unauthorized_company_is_distinct_from_unauthorized_item() {
        assert_eq!(
            AppError::from_protocol("UNAUTHORIZED_COMPANY").code,
            "UNAUTHORIZED_COMPANY"
        );
        assert_eq!(
            AppError::from_protocol("ACCESS_DENIED").code,
            "UNAUTHORIZED_ITEM"
        );
    }

    #[test]
    fn out_of_session_order_has_a_specific_read_error() {
        let mapped = AppError::from_host_failure("ACCESS_DENIED", "IPC_ORDER_NOT_IN_SESSION");
        assert_eq!(mapped.code, "ORDER_NOT_IN_SESSION");
        assert!(mapped.message.contains("current host session"));
    }

    #[test]
    fn sdk_failure_keeps_a_sanitized_diagnostic_code() {
        let mapped = AppError::from_host_failure("SDK_ERROR", "SDK_ORDER_CREATE_-5002");
        assert_eq!(mapped.code, "SDK_ERROR");
        assert!(mapped.message.contains("SDK_ORDER_CREATE_-5002"));
        let unsafe_code = AppError::from_host_failure("SDK_ERROR", "SDK_ORDER_CREATE_\nsecret");
        assert_eq!(unsafe_code.message, "SAP rejected the operation.");
    }
}
