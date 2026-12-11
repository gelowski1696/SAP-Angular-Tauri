use serde::{Deserialize, Serialize};

pub const APP_VERSION: &str = env!("CARGO_PKG_VERSION");
pub const COMMAND_NAMES: [&str; 19] = [
    "get_app_info",
    "get_connection_status",
    "get_company_info",
    "get_item_by_code",
    "list_items",
    "compile_report_query",
    "execute_report_query",
    "list_report_definitions",
    "save_report_definition",
    "delete_report_definition",
    "create_item",
    "update_item",
    "remove_item",
    "get_sales_order",
    "create_sales_order",
    "update_sales_order",
    "cancel_sales_order",
    "get_diagnostics",
    "test_connection",
];

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct AppInfo {
    pub name: String,
    pub version: String,
    pub runtime_mode: String,
    pub build_target: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ConnectionStatus {
    pub connected: bool,
    pub host_connected: bool,
    pub authenticated: bool,
    pub crud_authorized: bool,
    pub report_read_authorized: bool,
    pub sales_order_authorized: bool,
    pub sales_order_modify_authorized: bool,
    pub sales_order_read_authorized: bool,
    pub sales_order_customer_code: Option<String>,
    pub sales_order_item_code: Option<String>,
    pub mode: String,
    pub label: String,
    pub ui_api_status: String,
    pub di_api_status: String,
    pub session_state: String,
    pub host_instance: Option<String>,
    pub session_generation: Option<i64>,
    pub last_successful_request_epoch_ms: Option<u64>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct CompanyInfo {
    pub company_name: String,
    pub database_name: String,
    pub sap_version: String,
    pub connection_mode: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Item {
    pub item_code: String,
    pub item_name: String,
    pub item_group: String,
    pub manufacturer_code: i32,
    pub inventory_item: bool,
    pub sales_item: bool,
    pub purchase_item: bool,
    pub valid: bool,
    pub frozen: bool,
    pub valid_from: Option<String>,
    pub valid_to: Option<String>,
    pub frozen_from: Option<String>,
    pub frozen_to: Option<String>,
    pub active: bool,
    pub inventory_uom: Option<String>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct ItemCatalogPage {
    pub items: Vec<Item>,
    pub total: i32,
    pub page: i32,
    pub page_size: i32,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct ItemCatalogRequest {
    pub query: String,
    pub filter_by: String,
    pub sort_by: String,
    pub descending: bool,
    pub page: i32,
    pub page_size: i32,
    pub refresh: bool,
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct ReportDefinition {
    pub schema_version: u32,
    pub id: String,
    pub kind: String,
    pub dataset_id: String,
    pub title: String,
    pub columns: Vec<String>,
    pub query: String,
    pub filter_by: String,
    pub sort_by: String,
    pub descending: bool,
    pub page_size: i32,
    pub modified_at_epoch_ms: u64,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub query_plan: Option<ReportQueryPlan>,
}

#[derive(Debug, Clone, PartialEq, Eq, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct ReportQueryFilter {
    pub field_id: String,
    pub comparison: String,
    pub value: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct ReportQueryPlan {
    pub source_id: String,
    pub columns: Vec<String>,
    pub joins: Vec<String>,
    pub filters: Vec<ReportQueryFilter>,
    pub sort_by: String,
    pub descending: bool,
    pub group_by: Vec<String>,
    pub include_count: bool,
    pub include_on_hand_sum: bool,
}

#[derive(Debug, Clone, PartialEq, Eq, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct CompiledReportQuery {
    pub sql: String,
    pub result_fields: Vec<String>,
}

#[derive(Debug, Clone, PartialEq, Eq, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct ReportQueryPage {
    pub fields: Vec<String>,
    pub rows: Vec<Vec<Option<String>>>,
    pub total: i32,
    pub page: i32,
    pub page_size: i32,
    pub duration_ms: u64,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct ReportIdRequest {
    pub id: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Deserialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct ItemLookupRequest {
    pub item_code: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct ItemDraft {
    pub item_code: String,
    pub item_name: String,
    pub item_group: i32,
    pub manufacturer_code: i32,
    pub inventory_item: bool,
    pub sales_item: bool,
    pub purchase_item: bool,
}

#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct SalesOrderLineDraft {
    pub item_code: String,
    pub quantity: f64,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub price_after_vat: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub warehouse_code: Option<String>,
}

#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct SalesOrderDraft {
    pub card_code: String,
    pub due_date: String,
    pub lines: Vec<SalesOrderLineDraft>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub external_reference: Option<String>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub posting_date: Option<String>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub shipping_address: Option<String>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub comments: Option<String>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct OrderKeyRequest {
    pub doc_entry: i32,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct OrderUpdateRequest {
    pub doc_entry: i32,
    pub due_date: String,
}

#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
#[serde(deny_unknown_fields)]
pub struct SalesOrder {
    pub doc_entry: i32,
    pub doc_num: i32,
    pub card_code: String,
    pub due_date: String,
    pub status: String,
    pub lines: Vec<SalesOrderLineDraft>,
    #[serde(default)]
    pub external_reference: Option<String>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct DiagnosticEntry {
    pub name: String,
    pub status: String,
    pub detail: String,
    pub simulated: bool,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Diagnostics {
    pub app_version: String,
    pub operating_mode: String,
    pub rust_backend: String,
    pub tauri_commands: Vec<String>,
    pub last_connection_check_epoch_ms: Option<u64>,
    pub sap_live_status: String,
    pub entries: Vec<DiagnosticEntry>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ConnectionTestResult {
    pub success: bool,
    pub checked_at_epoch_ms: u64,
    pub message: String,
    pub simulated: bool,
}

#[cfg(test)]
mod tests {
    use super::{COMMAND_NAMES, Item, ItemLookupRequest};

    #[test]
    fn item_contract_uses_camel_case() {
        let item = Item {
            item_code: "TEST-001".into(),
            item_name: "Test item".into(),
            item_group: "Inventory".into(),
            manufacturer_code: -1,
            inventory_item: true,
            sales_item: true,
            purchase_item: true,
            valid: true,
            frozen: false,
            valid_from: None,
            valid_to: None,
            frozen_from: None,
            frozen_to: None,
            active: true,
            inventory_uom: Some("EA".into()),
        };

        let json = serde_json::to_value(item).expect("item should serialize");
        assert_eq!(json["itemCode"], "TEST-001");
        assert_eq!(json["inventoryUom"], "EA");
        assert_eq!(json["valid"], true);
        assert_eq!(json["frozen"], false);
        assert!(json["validFrom"].is_null());
        assert!(json.get("item_code").is_none());
    }

    #[test]
    fn command_contract_contains_the_phase_three_commands() {
        assert_eq!(COMMAND_NAMES.len(), 19);
        assert!(COMMAND_NAMES.contains(&"list_items"));
        assert!(COMMAND_NAMES.contains(&"save_report_definition"));
        assert!(COMMAND_NAMES.contains(&"get_item_by_code"));
        assert!(COMMAND_NAMES.contains(&"test_connection"));
    }

    #[test]
    fn item_lookup_request_rejects_missing_wrong_type_and_unknown_fields() {
        assert!(serde_json::from_str::<ItemLookupRequest>(r#"{}"#).is_err());
        assert!(serde_json::from_str::<ItemLookupRequest>(r#"{"itemCode":42}"#).is_err());
        assert!(
            serde_json::from_str::<ItemLookupRequest>(
                r#"{"itemCode":"TEST-001","unexpected":true}"#
            )
            .is_err()
        );
    }
}
