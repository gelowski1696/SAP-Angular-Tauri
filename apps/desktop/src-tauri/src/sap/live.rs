use std::sync::Mutex;

use serde::Deserialize;
use serde_json::json;

use crate::{
    domain::{
        APP_VERSION, COMMAND_NAMES, CompanyInfo, CompiledReportQuery, ConnectionStatus,
        ConnectionTestResult, DiagnosticEntry, Diagnostics, Item, ItemCatalogPage,
        ItemCatalogRequest, ItemDraft, ReportQueryPage, ReportQueryPlan, SalesOrder,
        SalesOrderDraft,
    },
    errors::AppError,
    ipc::client::AuthenticatedIpcClient,
    sap::gateway::SapGateway,
};

pub struct LiveSapGateway {
    client: AuthenticatedIpcClient,
    last_successful_request_epoch_ms: Mutex<Option<u64>>,
}

impl LiveSapGateway {
    pub fn new() -> Self {
        Self {
            client: AuthenticatedIpcClient::live(),
            last_successful_request_epoch_ms: Mutex::new(None),
        }
    }

    #[cfg(test)]
    pub fn phase3a_test() -> Self {
        Self {
            client: AuthenticatedIpcClient::phase3a_test(),
            last_successful_request_epoch_ms: Mutex::new(None),
        }
    }

    fn record_success(&self, epoch_ms: Option<u64>) {
        let value = epoch_ms.unwrap_or_else(now_epoch_ms);
        *self
            .last_successful_request_epoch_ms
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner()) = Some(value);
    }

    fn last_success(&self) -> Option<u64> {
        *self
            .last_successful_request_epoch_ms
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner())
    }
}

impl Default for LiveSapGateway {
    fn default() -> Self {
        Self::new()
    }
}

impl SapGateway for LiveSapGateway {
    fn connection_status(&self) -> Result<ConnectionStatus, AppError> {
        match self.client.request("get_connection_status", json!({})) {
            Ok(value) => {
                let status: LiveConnectionStatus =
                    serde_json::from_value(value).map_err(|_| AppError::protocol_error())?;
                self.record_success(status.last_successful_request_epoch_ms);
                Ok(ConnectionStatus {
                    connected: status.ui_api_connected && status.di_api_connected,
                    host_connected: status.host_connected,
                    authenticated: status.authenticated,
                    crud_authorized: status.crud_authorized,
                    report_read_authorized: status.report_read_authorized,
                    sales_order_authorized: status.sales_order_authorized,
                    sales_order_modify_authorized: status.sales_order_modify_authorized,
                    sales_order_read_authorized: status.sales_order_read_authorized,
                    sales_order_customer_code: status.sales_order_customer_code,
                    sales_order_item_code: status.sales_order_item_code,
                    mode: "LIVE".into(),
                    label: status.label,
                    ui_api_status: if status.ui_api_connected {
                        "CONNECTED"
                    } else {
                        "DISCONNECTED"
                    }
                    .into(),
                    di_api_status: if status.di_api_connected {
                        "CONNECTED"
                    } else {
                        "DISCONNECTED"
                    }
                    .into(),
                    session_state: status.session_state,
                    host_instance: Some(status.host_instance),
                    session_generation: Some(status.session_generation),
                    last_successful_request_epoch_ms: self.last_success(),
                })
            }
            Err(error) => Ok(ConnectionStatus {
                connected: false,
                host_connected: false,
                authenticated: false,
                crud_authorized: false,
                report_read_authorized: false,
                sales_order_authorized: false,
                sales_order_modify_authorized: false,
                sales_order_read_authorized: false,
                sales_order_customer_code: None,
                sales_order_item_code: None,
                mode: "LIVE".into(),
                label: error.message,
                ui_api_status: "DISCONNECTED".into(),
                di_api_status: "DISCONNECTED".into(),
                session_state: error.code.into(),
                host_instance: None,
                session_generation: None,
                last_successful_request_epoch_ms: self.last_success(),
            }),
        }
    }

    fn company_info(&self) -> Result<CompanyInfo, AppError> {
        let company: LiveCompany =
            serde_json::from_value(self.client.request("get_company_info", json!({}))?)
                .map_err(|_| AppError::protocol_error())?;
        if company.database_name.is_empty() {
            return Err(AppError::protocol_error());
        }
        self.record_success(None);
        Ok(CompanyInfo {
            company_name: company.company_name,
            database_name: company.database_name,
            sap_version: company.sap_version,
            connection_mode: "LIVE".into(),
        })
    }

    fn item_by_code(&self, item_code: &str) -> Result<Item, AppError> {
        let item: LiveItem = serde_json::from_value(
            self.client
                .request("get_item_by_code", json!({ "itemCode": item_code }))?,
        )
        .map_err(|_| AppError::protocol_error())?;
        if item.item_code != item_code {
            return Err(AppError::protocol_error());
        }
        self.record_success(None);
        Ok(Item {
            item_code: item.item_code,
            item_name: item.item_name,
            item_group: item.item_group,
            manufacturer_code: item.manufacturer_code,
            inventory_item: item.inventory_item,
            sales_item: item.sales_item,
            purchase_item: item.purchase_item,
            valid: item.valid,
            frozen: item.frozen,
            valid_from: item.valid_from,
            valid_to: item.valid_to,
            frozen_from: item.frozen_from,
            frozen_to: item.frozen_to,
            active: item.active,
            inventory_uom: item.inventory_uom,
        })
    }

    fn list_items(&self, request: ItemCatalogRequest) -> Result<ItemCatalogPage, AppError> {
        let expected_page = request.page;
        let expected_size = request.page_size;
        let result: ItemCatalogPage =
            serde_json::from_value(self.client.request("list_items", json!(request))?)
                .map_err(|_| AppError::protocol_error())?;
        if result.page != expected_page
            || result.page_size != expected_size
            || result.total < 0
            || result.items.len() > expected_size as usize
            || result.items.iter().any(|item| item.item_code.is_empty())
        {
            return Err(AppError::protocol_error());
        }
        self.record_success(None);
        Ok(result)
    }

    fn compile_report_query(&self, plan: ReportQueryPlan) -> Result<CompiledReportQuery, AppError> {
        let result: CompiledReportQuery =
            serde_json::from_value(self.client.request("compile_report_query", json!(plan))?)
                .map_err(|_| AppError::protocol_error())?;
        if result.sql.len() > 8_192
            || !result.sql.starts_with("SELECT TOP 501 ")
            || result.result_fields
                != plan
                    .columns
                    .iter()
                    .cloned()
                    .chain(if plan.include_count {
                        Some("rowCount".to_string())
                    } else {
                        None
                    })
                    .chain(if plan.include_on_hand_sum {
                        Some("onHandTotal".to_string())
                    } else {
                        None
                    })
                    .collect::<Vec<_>>()
        {
            return Err(AppError::protocol_error());
        }
        self.record_success(None);
        Ok(result)
    }

    fn execute_report_query(
        &self,
        plan: ReportQueryPlan,
        page: i32,
        page_size: i32,
    ) -> Result<ReportQueryPage, AppError> {
        let expected_fields = plan
            .columns
            .iter()
            .cloned()
            .chain(if plan.include_count {
                Some("rowCount".to_string())
            } else {
                None
            })
            .chain(if plan.include_on_hand_sum {
                Some("onHandTotal".to_string())
            } else {
                None
            })
            .collect::<Vec<_>>();
        let result: ReportQueryPage = serde_json::from_value(self.client.request(
            "execute_report_query",
            json!({ "plan": plan, "page": page, "pageSize": page_size }),
        )?)
        .map_err(|_| AppError::protocol_error())?;
        if result.fields != expected_fields
            || result.page != page
            || result.page_size != page_size
            || result.total < 0
            || result.total > 500
            || result.rows.len() > page_size as usize
            || result.duration_ms > 5000
            || result.rows.iter().any(|row| {
                row.len() != expected_fields.len()
                    || row.iter().flatten().any(|cell| {
                        cell.chars().count() > 512 || cell.chars().any(char::is_control)
                    })
            })
        {
            return Err(AppError::protocol_error());
        }
        self.record_success(None);
        Ok(result)
    }

    fn create_item(&self, draft: ItemDraft) -> Result<String, AppError> {
        let requested_code = draft.item_code.clone();
        let value = self.client.request("create_item", json!(draft))?;
        let code = value.as_str().ok_or_else(AppError::protocol_error)?;
        if code != requested_code {
            return Err(AppError::protocol_error());
        }
        self.record_success(None);
        Ok(code.to_owned())
    }

    fn update_item(&self, draft: ItemDraft) -> Result<bool, AppError> {
        let result = self.client.request("update_item", json!(draft))?;
        self.record_success(None);
        confirmed(result)
    }

    fn remove_item(&self, item_code: &str) -> Result<bool, AppError> {
        let result = self
            .client
            .request("remove_item", json!({ "itemCode": item_code }))?;
        self.record_success(None);
        confirmed(result)
    }

    fn sales_order(&self, doc_entry: i32) -> Result<SalesOrder, AppError> {
        let order: SalesOrder = serde_json::from_value(
            self.client
                .request("get_sales_order", json!({ "docEntry": doc_entry }))?,
        )
        .map_err(|_| AppError::protocol_error())?;
        if order.doc_entry != doc_entry {
            return Err(AppError::protocol_error());
        }
        self.record_success(None);
        Ok(order)
    }

    fn create_sales_order(&self, draft: SalesOrderDraft) -> Result<i32, AppError> {
        let value = self.client.request("create_sales_order", json!(draft))?;
        let entry = value.as_i64().ok_or_else(AppError::protocol_error)?;
        if entry <= 0 || entry > i32::MAX as i64 {
            return Err(AppError::protocol_error());
        }
        self.record_success(None);
        Ok(entry as i32)
    }

    fn update_sales_order(&self, doc_entry: i32, due_date: &str) -> Result<bool, AppError> {
        let result = self.client.request(
            "update_sales_order",
            json!({ "docEntry": doc_entry, "dueDate": due_date }),
        )?;
        self.record_success(None);
        confirmed(result)
    }

    fn cancel_sales_order(&self, doc_entry: i32) -> Result<bool, AppError> {
        let result = self
            .client
            .request("cancel_sales_order", json!({ "docEntry": doc_entry }))?;
        self.record_success(None);
        confirmed(result)
    }

    fn diagnostics(&self) -> Result<Diagnostics, AppError> {
        let diagnostics: LiveDiagnostics =
            serde_json::from_value(self.client.request("get_diagnostics", json!({}))?)
                .map_err(|_| AppError::protocol_error())?;
        self.record_success(None);
        Ok(Diagnostics {
            app_version: APP_VERSION.into(),
            operating_mode: "LIVE".into(),
            rust_backend: "AVAILABLE".into(),
            tauri_commands: COMMAND_NAMES.iter().map(|name| (*name).into()).collect(),
            last_connection_check_epoch_ms: self.last_success(),
            sap_live_status: diagnostics.runtime_mode,
            entries: vec![
                DiagnosticEntry {
                    name: "Named pipe host".into(),
                    status: "AUTHENTICATED".into(),
                    detail: format!(
                        "Protocol-bound host {}; generation {}; backend concurrency limit {}.",
                        diagnostics.host_version,
                        diagnostics.session_generation,
                        diagnostics
                            .maximum_concurrent_backend_operations
                            .unwrap_or(1)
                    ),
                    simulated: diagnostics.sap_com_activated == Some(false),
                },
                DiagnosticEntry {
                    name: "SAP COM".into(),
                    status: if diagnostics.sap_com_activated == Some(true) {
                        "ACTIVE"
                    } else {
                        "NOT ACTIVE"
                    }
                    .into(),
                    detail: diagnostics.diagnostic_codes.join(", "),
                    simulated: diagnostics.sap_com_activated == Some(false),
                },
            ],
        })
    }

    fn test_connection(&self) -> Result<ConnectionTestResult, AppError> {
        let result: LiveConnectionTest =
            serde_json::from_value(self.client.request("test_connection", json!({}))?)
                .map_err(|_| AppError::protocol_error())?;
        self.record_success(Some(result.checked_at_epoch_ms));
        Ok(ConnectionTestResult {
            success: result.success,
            checked_at_epoch_ms: result.checked_at_epoch_ms,
            message: result.message,
            simulated: result.simulated,
        })
    }
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct LiveConnectionStatus {
    host_connected: bool,
    authenticated: bool,
    #[serde(default)]
    crud_authorized: bool,
    #[serde(default)]
    report_read_authorized: bool,
    #[serde(default)]
    sales_order_authorized: bool,
    #[serde(default)]
    sales_order_modify_authorized: bool,
    #[serde(default)]
    sales_order_read_authorized: bool,
    #[serde(default)]
    sales_order_customer_code: Option<String>,
    #[serde(default)]
    sales_order_item_code: Option<String>,
    ui_api_connected: bool,
    di_api_connected: bool,
    session_state: String,
    host_instance: String,
    session_generation: i64,
    label: String,
    last_successful_request_epoch_ms: Option<u64>,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct LiveCompany {
    company_name: String,
    database_name: String,
    sap_version: String,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct LiveItem {
    item_code: String,
    item_name: String,
    item_group: String,
    #[serde(default = "unknown_manufacturer")]
    manufacturer_code: i32,
    inventory_item: bool,
    sales_item: bool,
    purchase_item: bool,
    valid: bool,
    frozen: bool,
    valid_from: Option<String>,
    valid_to: Option<String>,
    frozen_from: Option<String>,
    frozen_to: Option<String>,
    active: bool,
    inventory_uom: Option<String>,
}

fn unknown_manufacturer() -> i32 {
    -1
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct LiveDiagnostics {
    host_version: String,
    runtime_mode: String,
    session_generation: i64,
    sap_com_activated: Option<bool>,
    maximum_concurrent_backend_operations: Option<u64>,
    diagnostic_codes: Vec<String>,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct LiveConnectionTest {
    success: bool,
    checked_at_epoch_ms: u64,
    message: String,
    simulated: bool,
}

fn now_epoch_ms() -> u64 {
    use std::time::{SystemTime, UNIX_EPOCH};
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_millis()
        .try_into()
        .unwrap_or(u64::MAX)
}

fn confirmed(value: serde_json::Value) -> Result<bool, AppError> {
    match value.as_bool() {
        Some(true) => Ok(true),
        _ => Err(AppError::protocol_error()),
    }
}

#[cfg(test)]
mod tests {
    use super::LiveSapGateway;
    use crate::ipc::security::BootstrapDescriptor;
    use crate::sap::gateway::SapGateway;
    use serde_json::json;

    #[test]
    #[ignore = "requires SapHost.Ipc.TestHost started by scripts/test-crud-ipc.ps1"]
    fn cross_process_fake_host_round_trip() {
        let bootstrap = BootstrapDescriptor::load_latest(true).expect("fake host bootstrap");
        let gateway = LiveSapGateway::phase3a_test();
        let host_info = gateway
            .client
            .request("get_host_info", json!({}))
            .expect("host info");
        assert_eq!(host_info["runtimeMode"], "PHASE3A_FAKE");
        let status = gateway.connection_status().expect("fake host status");
        assert!(status.host_connected);
        assert!(status.authenticated);
        assert!(!status.connected);
        assert_eq!(
            status.host_instance.as_deref(),
            Some(bootstrap.host_instance.as_str())
        );
        assert_eq!(
            status.session_generation,
            Some(bootstrap.session_generation)
        );
        let company = gateway
            .company_info()
            .expect("fake company over named pipe");
        assert_eq!(company.database_name, "PHASE3A_FAKE_DB");
        let item = gateway
            .item_by_code("ITEM-001")
            .expect("fake item over named pipe");
        assert_eq!(item.item_code, "ITEM-001");
        assert!(item.item_name.contains("FAKE"));
        let report_plan = crate::domain::ReportQueryPlan {
            source_id: "items".into(),
            columns: vec!["itemCode".into(), "groupName".into()],
            joins: vec!["itemGroup".into()],
            filters: vec![crate::domain::ReportQueryFilter {
                field_id: "itemCode".into(),
                comparison: "eq".into(),
                value: "ITEM-001".into(),
            }],
            sort_by: "itemCode".into(),
            descending: false,
            group_by: vec![],
            include_count: false,
            include_on_hand_sum: false,
        };
        let compiled = gateway
            .compile_report_query(report_plan.clone())
            .expect("compile approved report over authenticated pipe");
        assert!(compiled.sql.starts_with("SELECT TOP 501 "));
        assert!(compiled.sql.contains("LEFT JOIN [OITB]"));
        let page = gateway
            .execute_report_query(report_plan.clone(), 1, 15)
            .expect("execute bounded fake report over authenticated pipe");
        assert_eq!(page.fields, report_plan.columns);
        assert_eq!(page.total, 1);
        assert_eq!(page.rows[0][0].as_deref(), Some("FAKE"));
        let mut rejected_plan = report_plan;
        rejected_plan
            .columns
            .push("ItemCode; DELETE FROM OITM".into());
        assert!(gateway.compile_report_query(rejected_plan).is_err());
        let created_code = gateway
            .create_item(crate::domain::ItemDraft {
                item_code: "TEST-NEW".into(),
                item_name: "Test item".into(),
                item_group: 10,
                manufacturer_code: -1,
                inventory_item: true,
                sales_item: true,
                purchase_item: false,
            })
            .expect("create fake item over named pipe");
        assert_eq!(created_code, "TEST-NEW");
        assert_eq!(
            gateway.item_by_code("TEST-NEW").unwrap().item_name,
            "Test item"
        );
        let catalog = gateway
            .list_items(crate::domain::ItemCatalogRequest {
                query: "TEST".into(),
                filter_by: "all".into(),
                sort_by: "code".into(),
                descending: false,
                page: 1,
                page_size: 15,
                refresh: false,
            })
            .expect("list fake items over named pipe");
        assert_eq!(catalog.total, 1);
        assert_eq!(catalog.items[0].item_code, "TEST-NEW");
        gateway
            .update_item(crate::domain::ItemDraft {
                item_code: "TEST-NEW".into(),
                item_name: "Updated item".into(),
                item_group: 10,
                manufacturer_code: -1,
                inventory_item: true,
                sales_item: true,
                purchase_item: false,
            })
            .expect("update fake item over named pipe");
        assert_eq!(
            gateway.item_by_code("TEST-NEW").unwrap().item_name,
            "Updated item"
        );
        gateway
            .remove_item("TEST-NEW")
            .expect("remove fake item over named pipe");

        let entry = gateway
            .create_sales_order(crate::domain::SalesOrderDraft {
                card_code: "C001".into(),
                due_date: "2027-01-15".into(),
                lines: vec![crate::domain::SalesOrderLineDraft {
                    item_code: "TEST-001".into(),
                    quantity: 2.0,
                    price_after_vat: None,
                    warehouse_code: None,
                }],
                external_reference: None,
                posting_date: None,
                shipping_address: None,
                comments: None,
            })
            .expect("create fake order over named pipe");
        assert_eq!(gateway.sales_order(entry).unwrap().card_code, "C001");
        gateway
            .update_sales_order(entry, "2027-01-20")
            .expect("update fake order");
        assert_eq!(gateway.sales_order(entry).unwrap().due_date, "2027-01-20");
        gateway
            .cancel_sales_order(entry)
            .expect("cancel fake order");
        assert_eq!(gateway.sales_order(entry).unwrap().status, "Cancelled");
        assert_eq!(
            gateway
                .client
                .request("get_item_by_code", json!({ "itemCode": "OTHER" }))
                .expect_err("unauthorized fake item")
                .code,
            "UNAUTHORIZED_ITEM"
        );
        let diagnostics = gateway.diagnostics().expect("fake diagnostics");
        assert_eq!(diagnostics.sap_live_status, "PHASE3A_FAKE");
        let test = gateway.test_connection().expect("connection test");
        assert!(test.success);
        assert!(test.simulated);
    }
}
