use crate::{
    domain::{
        CompanyInfo, ConnectionStatus, ConnectionTestResult, Diagnostics, Item, ItemDraft,
        SalesOrder, SalesOrderDraft,
    },
    errors::AppError,
};

pub trait SapGateway: Send + Sync {
    fn connection_status(&self) -> Result<ConnectionStatus, AppError>;
    fn company_info(&self) -> Result<CompanyInfo, AppError>;
    fn item_by_code(&self, item_code: &str) -> Result<Item, AppError>;
    fn create_item(&self, draft: ItemDraft) -> Result<String, AppError>;
    fn update_item(&self, draft: ItemDraft) -> Result<bool, AppError>;
    fn remove_item(&self, item_code: &str) -> Result<bool, AppError>;
    fn sales_order(&self, doc_entry: i32) -> Result<SalesOrder, AppError>;
    fn create_sales_order(&self, draft: SalesOrderDraft) -> Result<i32, AppError>;
    fn update_sales_order(&self, doc_entry: i32, due_date: &str) -> Result<bool, AppError>;
    fn cancel_sales_order(&self, doc_entry: i32) -> Result<bool, AppError>;
    fn diagnostics(&self) -> Result<Diagnostics, AppError>;
    fn test_connection(&self) -> Result<ConnectionTestResult, AppError>;
}
