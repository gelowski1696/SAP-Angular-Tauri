pub mod commands;
pub mod domain;
pub mod errors;
pub mod ipc;
pub mod sap;
pub mod services;

use std::sync::{Arc, Mutex};

use sap::live::LiveSapGateway;
use tauri::Manager;

pub struct AppState {
    pub gateway: Arc<LiveSapGateway>,
    pub report_lock: Arc<Mutex<()>>,
}

impl AppState {
    pub fn from_startup() -> Self {
        Self {
            gateway: Arc::new(LiveSapGateway::new()),
            report_lock: Arc::new(Mutex::new(())),
        }
    }
}

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    tauri::Builder::default()
        .manage(AppState::from_startup())
        .on_window_event(|window, event| {
            if window.label() == "main" && matches!(event, tauri::WindowEvent::Destroyed) {
                window.app_handle().exit(0);
            }
        })
        .invoke_handler(tauri::generate_handler![
            commands::get_app_info,
            commands::get_connection_status,
            commands::get_company_info,
            commands::get_item_by_code,
            commands::list_items,
            commands::compile_report_query,
            commands::execute_report_query,
            commands::list_report_definitions,
            commands::save_report_definition,
            commands::delete_report_definition,
            commands::create_item,
            commands::update_item,
            commands::remove_item,
            commands::get_sales_order,
            commands::create_sales_order,
            commands::update_sales_order,
            commands::cancel_sales_order,
            commands::get_diagnostics,
            commands::test_connection,
        ])
        .run(tauri::generate_context!())
        .expect("failed to start the SAP B1 companion");
}
