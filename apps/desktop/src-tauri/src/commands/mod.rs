use tauri::State;

use crate::{
    AppState,
    domain::{
        APP_VERSION, AppInfo, CompanyInfo, CompiledReportQuery, ConnectionStatus,
        ConnectionTestResult, Diagnostics, Item, ItemCatalogPage, ItemCatalogRequest, ItemDraft,
        ItemLookupRequest, OrderKeyRequest, OrderUpdateRequest, ReportDefinition, ReportIdRequest,
        ReportQueryPage, ReportQueryPlan, SalesOrder, SalesOrderDraft,
    },
    errors::AppError,
    sap::gateway::SapGateway,
    services::normalize_item_code,
    services::reports,
};

#[tauri::command]
pub fn get_app_info() -> AppInfo {
    AppInfo {
        name: "SAP Business One Companion".into(),
        version: APP_VERSION.into(),
        runtime_mode: "LIVE".into(),
        build_target: "Windows x64 / WebView2".into(),
    }
}

#[tauri::command]
pub async fn get_connection_status(
    state: State<'_, AppState>,
) -> Result<ConnectionStatus, AppError> {
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.connection_status())
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn get_company_info(state: State<'_, AppState>) -> Result<CompanyInfo, AppError> {
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.company_info())
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn get_item_by_code(
    state: State<'_, AppState>,
    request: ItemLookupRequest,
) -> Result<Item, AppError> {
    let item_code = normalize_item_code(&request.item_code)?;
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.item_by_code(&item_code))
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn list_items(
    state: State<'_, AppState>,
    request: ItemCatalogRequest,
) -> Result<ItemCatalogPage, AppError> {
    if request.query.chars().count() > 100
        || request.query.chars().any(char::is_control)
        || !matches!(request.filter_by.as_str(), "all" | "code" | "name")
        || (request.sort_by != "code" && request.sort_by != "name")
        || request.page < 1
        || (request.page_size != 15 && request.page_size != 30)
    {
        return Err(AppError::invalid_input("Enter valid item list options."));
    }
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.list_items(request))
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn compile_report_query(
    state: State<'_, AppState>,
    plan: ReportQueryPlan,
) -> Result<CompiledReportQuery, AppError> {
    plan.validate()?;
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.compile_report_query(plan))
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn execute_report_query(
    state: State<'_, AppState>,
    plan: ReportQueryPlan,
    page: i32,
    page_size: i32,
) -> Result<ReportQueryPage, AppError> {
    plan.validate()?;
    if !(1..=34).contains(&page) || !matches!(page_size, 15 | 30) {
        return Err(AppError::invalid_input("Enter valid report page options."));
    }
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || {
        gateway.execute_report_query(plan, page, page_size)
    })
    .await
    .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn list_report_definitions(
    state: State<'_, AppState>,
) -> Result<Vec<ReportDefinition>, AppError> {
    let gateway = state.gateway.clone();
    let lock = state.report_lock.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let company = gateway.company_info()?;
        let _guard = lock.lock().map_err(|_| AppError::backend_unavailable())?;
        reports::list(&company.database_name)
    })
    .await
    .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn save_report_definition(
    state: State<'_, AppState>,
    definition: ReportDefinition,
) -> Result<ReportDefinition, AppError> {
    let gateway = state.gateway.clone();
    let lock = state.report_lock.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let company = gateway.company_info()?;
        let _guard = lock.lock().map_err(|_| AppError::backend_unavailable())?;
        reports::save(&company.database_name, definition)
    })
    .await
    .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn delete_report_definition(
    state: State<'_, AppState>,
    request: ReportIdRequest,
) -> Result<bool, AppError> {
    let gateway = state.gateway.clone();
    let lock = state.report_lock.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let company = gateway.company_info()?;
        let _guard = lock.lock().map_err(|_| AppError::backend_unavailable())?;
        reports::remove(&company.database_name, &request.id)
    })
    .await
    .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn create_item(
    state: State<'_, AppState>,
    request: ItemDraft,
) -> Result<String, AppError> {
    let draft = validate_item_draft(request)?;
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.create_item(draft))
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn update_item(state: State<'_, AppState>, request: ItemDraft) -> Result<bool, AppError> {
    let draft = validate_item_draft(request)?;
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.update_item(draft))
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn remove_item(
    state: State<'_, AppState>,
    request: ItemLookupRequest,
) -> Result<bool, AppError> {
    let code = normalize_item_code(&request.item_code)?;
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.remove_item(&code))
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn get_sales_order(
    state: State<'_, AppState>,
    request: OrderKeyRequest,
) -> Result<SalesOrder, AppError> {
    let entry = positive_doc_entry(request.doc_entry)?;
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.sales_order(entry))
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn create_sales_order(
    state: State<'_, AppState>,
    request: SalesOrderDraft,
) -> Result<i32, AppError> {
    let draft = validate_order_draft(request)?;
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.create_sales_order(draft))
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn update_sales_order(
    state: State<'_, AppState>,
    request: OrderUpdateRequest,
) -> Result<bool, AppError> {
    let entry = positive_doc_entry(request.doc_entry)?;
    if !iso_date(&request.due_date) {
        return Err(AppError::invalid_input("Enter a valid due date."));
    }
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || {
        gateway.update_sales_order(entry, &request.due_date)
    })
    .await
    .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn cancel_sales_order(
    state: State<'_, AppState>,
    request: OrderKeyRequest,
) -> Result<bool, AppError> {
    let entry = positive_doc_entry(request.doc_entry)?;
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.cancel_sales_order(entry))
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

fn validate_item_draft(mut draft: ItemDraft) -> Result<ItemDraft, AppError> {
    draft.item_code = normalize_item_code(&draft.item_code)?;
    draft.item_name = draft.item_name.trim().to_owned();
    if draft.item_name.is_empty()
        || draft.item_name.chars().count() > 200
        || draft.item_name.chars().any(char::is_control)
        || draft.item_group < 0
        || draft.manufacturer_code < -1
    {
        return Err(AppError::invalid_input(
            "Enter a valid item name and group.",
        ));
    }
    Ok(draft)
}

fn validate_order_draft(mut draft: SalesOrderDraft) -> Result<SalesOrderDraft, AppError> {
    draft.card_code = draft.card_code.trim().to_owned();
    if draft.card_code.is_empty()
        || draft.card_code.chars().count() > 15
        || draft.card_code.chars().any(char::is_control)
        || !iso_date(&draft.due_date)
        || draft
            .posting_date
            .as_deref()
            .is_some_and(|date| !iso_date(date))
        || !valid_optional_text(&draft.external_reference, 100)
        || !valid_optional_text(&draft.shipping_address, 254)
        || !valid_optional_text(&draft.comments, 254)
        || draft.lines.is_empty()
        || draft.lines.len() > 100
    {
        return Err(AppError::invalid_input("Enter valid sales order details."));
    }
    for line in &mut draft.lines {
        line.item_code = normalize_item_code(&line.item_code)?;
        if !line.quantity.is_finite() || line.quantity <= 0.0 {
            return Err(AppError::invalid_input(
                "Enter a positive quantity for each line.",
            ));
        }
        if line
            .price_after_vat
            .is_some_and(|price| !price.is_finite() || price < 0.0)
            || !valid_optional_text(&line.warehouse_code, 8)
        {
            return Err(AppError::invalid_input(
                "Enter valid order line pricing and warehouse.",
            ));
        }
    }
    Ok(draft)
}

fn valid_optional_text(value: &Option<String>, max_chars: usize) -> bool {
    value.as_ref().is_none_or(|text| {
        !text.trim().is_empty()
            && text.chars().count() <= max_chars
            && !text.chars().any(char::is_control)
    })
}

fn positive_doc_entry(value: i32) -> Result<i32, AppError> {
    if value <= 0 {
        Err(AppError::invalid_input("Enter a valid DocEntry."))
    } else {
        Ok(value)
    }
}

fn iso_date(value: &str) -> bool {
    let bytes = value.as_bytes();
    bytes.len() == 10
        && bytes[4] == b'-'
        && bytes[7] == b'-'
        && bytes
            .iter()
            .enumerate()
            .all(|(index, byte)| index == 4 || index == 7 || byte.is_ascii_digit())
}

#[tauri::command]
pub async fn get_diagnostics(state: State<'_, AppState>) -> Result<Diagnostics, AppError> {
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.diagnostics())
        .await
        .map_err(|_| AppError::backend_unavailable())?
}

#[tauri::command]
pub async fn test_connection(state: State<'_, AppState>) -> Result<ConnectionTestResult, AppError> {
    let gateway = state.gateway.clone();
    tauri::async_runtime::spawn_blocking(move || gateway.test_connection())
        .await
        .map_err(|_| AppError::backend_unavailable())?
}
