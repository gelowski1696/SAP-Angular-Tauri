use tauri::State;

use crate::{
    AppState,
    domain::{
        APP_VERSION, AppInfo, CompanyInfo, ConnectionStatus, ConnectionTestResult, Diagnostics,
        Item, ItemDraft, ItemLookupRequest, OrderKeyRequest, OrderUpdateRequest, SalesOrder,
        SalesOrderDraft,
    },
    errors::AppError,
    sap::gateway::SapGateway,
    services::normalize_item_code,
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
    }
    Ok(draft)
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
