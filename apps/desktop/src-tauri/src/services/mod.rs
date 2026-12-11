use crate::errors::AppError;

pub mod reports;

pub const MAX_ITEM_CODE_LENGTH: usize = 50;

pub fn normalize_item_code(input: &str) -> Result<String, AppError> {
    let normalized = input.trim();
    if normalized.is_empty() {
        return Err(AppError::invalid_input("Enter an item code."));
    }
    if normalized.chars().count() > MAX_ITEM_CODE_LENGTH {
        return Err(AppError::invalid_input(format!(
            "Item code must be {MAX_ITEM_CODE_LENGTH} characters or fewer."
        )));
    }
    if normalized.chars().any(char::is_control) {
        return Err(AppError::invalid_input(
            "Item code cannot contain control characters.",
        ));
    }
    Ok(normalized.to_owned())
}

#[cfg(test)]
mod tests {
    use super::normalize_item_code;

    #[test]
    fn trims_outer_whitespace() {
        assert_eq!(
            normalize_item_code("  TEST-001  ").expect("valid"),
            "TEST-001"
        );
    }

    #[test]
    fn rejects_empty_input() {
        assert_eq!(
            normalize_item_code("   ").expect_err("invalid").code,
            "INVALID_INPUT"
        );
    }

    #[test]
    fn preserves_unicode_and_punctuation() {
        assert_eq!(
            normalize_item_code("部品-01.A").expect("valid"),
            "部品-01.A"
        );
    }

    #[test]
    fn rejects_control_characters() {
        assert_eq!(
            normalize_item_code("TEST\n001").expect_err("invalid").code,
            "INVALID_INPUT"
        );
    }
}
