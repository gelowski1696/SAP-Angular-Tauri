use std::{
    fs::{self, OpenOptions},
    io::{Read, Write},
    os::windows::ffi::OsStrExt,
    path::{Path, PathBuf},
    time::{SystemTime, UNIX_EPOCH},
};

use crate::{
    domain::{ReportDefinition, ReportQueryPlan},
    errors::AppError,
};
use windows_sys::Win32::Storage::FileSystem::{
    MOVEFILE_REPLACE_EXISTING, MOVEFILE_WRITE_THROUGH, MoveFileExW,
};

const MAX_DEFINITIONS: usize = 50;
const MAX_STORE_BYTES: u64 = 64 * 1024;
const FIELDS: &[&str] = &[
    "itemCode",
    "itemName",
    "itemGroup",
    "inventoryUom",
    "active",
    "inventoryItem",
    "salesItem",
    "purchaseItem",
];

impl ReportDefinition {
    pub(crate) fn validate(&self) -> Result<(), AppError> {
        let valid_id = self.id.len() == 36
            && self.id.chars().enumerate().all(|(index, value)| {
                if [8, 13, 18, 23].contains(&index) {
                    value == '-'
                } else {
                    value.is_ascii_hexdigit()
                }
            });
        let valid_title = !self.title.trim().is_empty()
            && self.title.trim() == self.title
            && self.title.chars().count() <= 80
            && !self.title.chars().any(char::is_control);
        let valid_columns = !self.columns.is_empty()
            && self.columns.len() <= FIELDS.len()
            && self
                .columns
                .iter()
                .all(|field| FIELDS.contains(&field.as_str()))
            && self
                .columns
                .iter()
                .enumerate()
                .all(|(index, field)| !self.columns[..index].contains(field));
        if (self.query_plan.is_none() && self.schema_version != 1)
            || (self.query_plan.is_some() && self.schema_version != 2)
            || !valid_id
            || self.kind != "data"
            || self.dataset_id != "items"
            || !valid_title
            || (self.query_plan.is_none() && !valid_columns)
            || (self.query_plan.is_some() && !self.columns.is_empty())
            || self.query.chars().count() > 100
            || self.query.chars().any(char::is_control)
            || !matches!(self.filter_by.as_str(), "all" | "code" | "name")
            || !matches!(self.sort_by.as_str(), "code" | "name")
            || !matches!(self.page_size, 15 | 30)
        {
            return Err(AppError::invalid_input(
                "The report definition is not supported.",
            ));
        }
        if let Some(plan) = &self.query_plan {
            plan.validate()?;
        }
        Ok(())
    }
}

impl ReportQueryPlan {
    pub(crate) fn validate(&self) -> Result<(), AppError> {
        const FIELDS: &[&str] = &[
            "itemCode",
            "itemName",
            "groupCode",
            "groupName",
            "inventoryUom",
            "onHand",
            "salesItem",
            "purchaseItem",
            "inventoryItem",
        ];
        let known = |id: &String| FIELDS.contains(&id.as_str());
        let unique = |values: &Vec<String>| {
            values
                .iter()
                .enumerate()
                .all(|(index, value)| !values[..index].contains(value))
        };
        let grouped = !self.group_by.is_empty();
        let join_needed = self
            .columns
            .iter()
            .chain(self.group_by.iter())
            .any(|field| field == "groupName")
            || self
                .filters
                .iter()
                .any(|filter| filter.field_id == "groupName");
        let valid_sort = self.columns.contains(&self.sort_by)
            || (grouped && self.sort_by == "rowCount" && self.include_count)
            || (grouped && self.sort_by == "onHandTotal" && self.include_on_hand_sum);
        if self.source_id != "items"
            || self.columns.is_empty()
            || self.columns.len() > 8
            || !self.columns.iter().all(known)
            || !unique(&self.columns)
            || self.joins.len() > 1
            || self.joins.iter().any(|join| join != "itemGroup")
            || join_needed != self.joins.contains(&"itemGroup".to_string())
            || self.filters.len() > 6
            || self.filters.iter().any(|filter| {
                if !FIELDS.contains(&filter.field_id.as_str())
                    || filter.value.trim().is_empty()
                    || filter.value.chars().count() > 100
                    || filter.value.chars().any(char::is_control)
                {
                    return true;
                }
                match filter.field_id.as_str() {
                    "salesItem" | "purchaseItem" | "inventoryItem" => {
                        filter.comparison != "eq" || !matches!(filter.value.as_str(), "yes" | "no")
                    }
                    "groupCode" | "onHand" => {
                        let valid_operator =
                            matches!(filter.comparison.as_str(), "eq" | "gte" | "lte");
                        let number = filter.value.parse::<f64>();
                        !valid_operator
                            || !filter.value.bytes().all(|byte| {
                                byte.is_ascii_digit() || matches!(byte, b'-' | b'+' | b'.')
                            })
                            || !number.is_ok_and(|value| {
                                value.is_finite()
                                    && value.abs() <= 1_000_000_000.0
                                    && (filter.field_id != "groupCode" || value.fract() == 0.0)
                            })
                    }
                    _ => filter.comparison != "eq",
                }
            })
            || self.group_by.len() > 3
            || !self.group_by.iter().all(known)
            || !unique(&self.group_by)
            || (grouped
                && (!self.include_count && !self.include_on_hand_sum
                    || self.columns != self.group_by))
            || (!grouped && (self.include_count || self.include_on_hand_sum))
            || !valid_sort
        {
            return Err(AppError::invalid_input(
                "The report query definition is not supported.",
            ));
        }
        Ok(())
    }
}

fn company_path(root: &Path, company: &str) -> Result<PathBuf, AppError> {
    if company.is_empty()
        || company.len() > 128
        || !company
            .bytes()
            .all(|value| value.is_ascii_alphanumeric() || value == b'_' || value == b'-')
    {
        return Err(AppError::invalid_input("The SAP company name is invalid."));
    }
    Ok(root.join(company).join("definitions.json"))
}

fn store_root() -> Result<PathBuf, AppError> {
    let local = std::env::var_os("LOCALAPPDATA").ok_or_else(AppError::backend_unavailable)?;
    Ok(PathBuf::from(local)
        .join("SapB1AngularTauri")
        .join("reports"))
}

fn read_definitions(file: &Path) -> Result<Vec<ReportDefinition>, AppError> {
    if !file.exists() {
        return Ok(Vec::new());
    }
    let metadata = fs::metadata(file).map_err(|_| AppError::backend_unavailable())?;
    if !metadata.is_file() || metadata.len() > MAX_STORE_BYTES {
        return Err(AppError::invalid_input(
            "The saved report library is invalid.",
        ));
    }
    let mut bytes = Vec::with_capacity(metadata.len() as usize);
    fs::File::open(file)
        .and_then(|input| input.take(MAX_STORE_BYTES + 1).read_to_end(&mut bytes))
        .map_err(|_| AppError::backend_unavailable())?;
    if bytes.len() as u64 > MAX_STORE_BYTES {
        return Err(AppError::invalid_input(
            "The saved report library is too large.",
        ));
    }
    let definitions: Vec<ReportDefinition> = serde_json::from_slice(&bytes)
        .map_err(|_| AppError::invalid_input("The saved report library is invalid."))?;
    if definitions.len() > MAX_DEFINITIONS {
        return Err(AppError::invalid_input(
            "The saved report library is too large.",
        ));
    }
    for (index, definition) in definitions.iter().enumerate() {
        definition.validate()?;
        if definitions[..index]
            .iter()
            .any(|previous| previous.id == definition.id)
        {
            return Err(AppError::invalid_input(
                "The saved report library is invalid.",
            ));
        }
    }
    Ok(definitions)
}

fn write_definitions(file: &Path, definitions: &[ReportDefinition]) -> Result<(), AppError> {
    let bytes = serde_json::to_vec(definitions).map_err(|_| AppError::backend_unavailable())?;
    if bytes.len() as u64 > MAX_STORE_BYTES {
        return Err(AppError::invalid_input(
            "The saved report library is too large.",
        ));
    }
    let parent = file.parent().ok_or_else(AppError::backend_unavailable)?;
    fs::create_dir_all(parent).map_err(|_| AppError::backend_unavailable())?;
    let mut suffix = [0u8; 8];
    getrandom::fill(&mut suffix).map_err(|_| AppError::backend_unavailable())?;
    let temporary = parent.join(format!("definitions-{}.tmp", u64::from_le_bytes(suffix)));
    let result = (|| {
        let mut output = OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(&temporary)
            .map_err(|_| AppError::backend_unavailable())?;
        output
            .write_all(&bytes)
            .and_then(|_| output.sync_all())
            .map_err(|_| AppError::backend_unavailable())?;
        let source: Vec<u16> = temporary.as_os_str().encode_wide().chain([0]).collect();
        let destination: Vec<u16> = file.as_os_str().encode_wide().chain([0]).collect();
        // Keep the previous library intact if replacement fails. Both files are
        // in the same directory, so the rename is confined to one volume.
        let moved = unsafe {
            MoveFileExW(
                source.as_ptr(),
                destination.as_ptr(),
                MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH,
            )
        };
        if moved == 0 {
            return Err(AppError::backend_unavailable());
        }
        Ok(())
    })();
    if result.is_err() {
        let _ = fs::remove_file(&temporary);
    }
    result
}

pub fn list(company: &str) -> Result<Vec<ReportDefinition>, AppError> {
    let file = company_path(&store_root()?, company)?;
    read_definitions(&file)
}

pub fn save(company: &str, mut definition: ReportDefinition) -> Result<ReportDefinition, AppError> {
    definition.validate()?;
    let file = company_path(&store_root()?, company)?;
    let mut definitions = read_definitions(&file)?;
    definition.modified_at_epoch_ms = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map_err(|_| AppError::backend_unavailable())?
        .as_millis()
        .try_into()
        .map_err(|_| AppError::backend_unavailable())?;
    if let Some(existing) = definitions.iter_mut().find(|item| item.id == definition.id) {
        *existing = definition.clone();
    } else {
        if definitions.len() >= MAX_DEFINITIONS {
            return Err(AppError::invalid_input("The report library is full."));
        }
        definitions.push(definition.clone());
    }
    write_definitions(&file, &definitions)?;
    Ok(definition)
}

pub fn remove(company: &str, id: &str) -> Result<bool, AppError> {
    if id.len() != 36
        || !id
            .bytes()
            .all(|value| value.is_ascii_hexdigit() || value == b'-')
    {
        return Err(AppError::invalid_input("The report ID is invalid."));
    }
    let file = company_path(&store_root()?, company)?;
    let mut definitions = read_definitions(&file)?;
    let before = definitions.len();
    definitions.retain(|definition| definition.id != id);
    if definitions.len() == before {
        return Ok(false);
    }
    write_definitions(&file, &definitions)?;
    Ok(true)
}

#[cfg(test)]
mod tests {
    use super::{company_path, read_definitions, write_definitions};
    use crate::domain::{ReportDefinition, ReportQueryFilter, ReportQueryPlan};
    use std::path::Path;

    #[test]
    fn rejects_unknown_fields_and_versions() {
        let mut value = ReportDefinition {
            schema_version: 1,
            id: "00000000-0000-0000-0000-000000000001".into(),
            kind: "data".into(),
            dataset_id: "items".into(),
            title: "Item report".into(),
            columns: vec!["itemCode".into(), "itemName".into()],
            query: String::new(),
            filter_by: "all".into(),
            sort_by: "code".into(),
            descending: false,
            page_size: 15,
            modified_at_epoch_ms: 0,
            query_plan: None,
        };
        assert!(value.validate().is_ok());
        value.columns.push("sql".into());
        assert!(value.validate().is_err());
        value.columns.pop();
        value.schema_version = 2;
        assert!(value.validate().is_err());
    }

    #[test]
    fn query_plan_rejects_unregistered_fields_and_mismatched_joins() {
        let mut plan = ReportQueryPlan {
            source_id: "items".into(),
            columns: vec!["itemCode".into(), "groupName".into()],
            joins: vec!["itemGroup".into()],
            filters: vec![ReportQueryFilter {
                field_id: "groupCode".into(),
                comparison: "gte".into(),
                value: "10".into(),
            }],
            sort_by: "itemCode".into(),
            descending: false,
            group_by: vec![],
            include_count: false,
            include_on_hand_sum: false,
        };
        assert!(plan.validate().is_ok());
        let mut definition = ReportDefinition {
            schema_version: 2,
            id: "00000000-0000-0000-0000-000000000002".into(),
            kind: "data".into(),
            dataset_id: "items".into(),
            title: "Item query".into(),
            columns: vec![],
            query: String::new(),
            filter_by: "all".into(),
            sort_by: "code".into(),
            descending: false,
            page_size: 15,
            modified_at_epoch_ms: 0,
            query_plan: Some(plan.clone()),
        };
        assert!(definition.validate().is_ok());
        let saved = serde_json::to_vec(&definition).unwrap();
        definition = serde_json::from_slice(&saved).unwrap();
        assert_eq!(definition.query_plan, Some(plan.clone()));
        plan.joins.clear();
        assert!(plan.validate().is_err());
        plan.joins.push("itemGroup".into());
        plan.filters[0].value = "10;DELETE".into();
        assert!(plan.validate().is_err());
        plan.filters[0].value = "10".into();
        plan.columns.push("T0.ItemCode".into());
        assert!(plan.validate().is_err());
    }

    #[test]
    fn company_name_cannot_escape_its_directory() {
        assert!(company_path(Path::new("C:\\reports"), "TEST_COMPANY").is_ok());
        assert!(company_path(Path::new("C:\\reports"), "..\\another").is_err());
    }

    #[test]
    fn updates_existing_library_on_windows() {
        let folder = std::env::temp_dir().join(format!("sap-report-test-{}", std::process::id()));
        let file = folder.join("definitions.json");
        let mut value = ReportDefinition {
            schema_version: 1,
            id: "00000000-0000-0000-0000-000000000001".into(),
            kind: "data".into(),
            dataset_id: "items".into(),
            title: "Item report".into(),
            columns: vec!["itemCode".into()],
            query: String::new(),
            filter_by: "all".into(),
            sort_by: "code".into(),
            descending: false,
            page_size: 15,
            modified_at_epoch_ms: 1,
            query_plan: None,
        };
        write_definitions(&file, &[value.clone()]).unwrap();
        value.title = "Updated item report".into();
        write_definitions(&file, &[value]).unwrap();
        assert_eq!(
            read_definitions(&file).unwrap()[0].title,
            "Updated item report"
        );
        std::fs::remove_file(file).unwrap();
        std::fs::remove_dir(folder).unwrap();
    }
}
