export type RuntimeMode = 'LIVE';
export interface AppInfo {
  name: string;
  version: string;
  runtimeMode: RuntimeMode;
  buildTarget: string;
}
export interface ConnectionStatus {
  connected: boolean;
  hostConnected: boolean;
  authenticated: boolean;
  crudAuthorized: boolean;
  salesOrderAuthorized: boolean;
  salesOrderModifyAuthorized: boolean;
  salesOrderReadAuthorized: boolean;
  salesOrderCustomerCode: string | null;
  salesOrderItemCode: string | null;
  mode: RuntimeMode;
  label: string;
  uiApiStatus: string;
  diApiStatus: string;
  sessionState: string;
  hostInstance: string | null;
  sessionGeneration: number | null;
  lastSuccessfulRequestEpochMs: number | null;
}
export interface CompanyInfo {
  companyName: string;
  databaseName: string;
  sapVersion: string;
  connectionMode: RuntimeMode;
}
export interface ItemRecord {
  itemCode: string;
  itemName: string;
  itemGroup: string;
  manufacturerCode: number;
  inventoryItem: boolean;
  salesItem: boolean;
  purchaseItem: boolean;
  valid: boolean;
  frozen: boolean;
  validFrom: string | null;
  validTo: string | null;
  frozenFrom: string | null;
  frozenTo: string | null;
  active: boolean;
  inventoryUom: string | null;
}
export interface ItemLookupRequest {
  itemCode: string;
}
export interface ItemDraft {
  itemCode: string;
  itemName: string;
  itemGroup: number;
  manufacturerCode: number;
  inventoryItem: boolean;
  salesItem: boolean;
  purchaseItem: boolean;
}
export interface SalesOrderLineDraft {
  itemCode: string;
  quantity: number;
}
export interface SalesOrderDraft {
  cardCode: string;
  dueDate: string;
  lines: SalesOrderLineDraft[];
}
export interface OrderKeyRequest {
  docEntry: number;
}
export interface OrderUpdateRequest {
  docEntry: number;
  dueDate: string;
}
export interface SalesOrder {
  docEntry: number;
  docNum: number;
  cardCode: string;
  dueDate: string;
  status: string;
  lines: SalesOrderLineDraft[];
}
export interface DiagnosticEntry {
  name: string;
  status: string;
  detail: string;
  simulated: boolean;
}
export interface Diagnostics {
  appVersion: string;
  operatingMode: RuntimeMode;
  rustBackend: string;
  tauriCommands: string[];
  lastConnectionCheckEpochMs: number | null;
  sapLiveStatus: string;
  entries: DiagnosticEntry[];
}
export interface ConnectionTestResult {
  success: boolean;
  checkedAtEpochMs: number;
  message: string;
  simulated: boolean;
}
export type AppErrorCode =
  | 'INVALID_INPUT'
  | 'NOT_CONNECTED'
  | 'ITEM_NOT_FOUND'
  | 'ORDER_NOT_FOUND'
  | 'ORDER_NOT_IN_SESSION'
  | 'WRITE_NOT_AUTHORIZED'
  | 'HOST_UNAVAILABLE'
  | 'HOST_DISCONNECTED'
  | 'HOST_IDENTITY_REJECTED'
  | 'AUTHENTICATION_FAILED'
  | 'PROTOCOL_ERROR'
  | 'PROTOCOL_INCOMPATIBLE'
  | 'SESSION_INVALIDATED'
  | 'REQUEST_TIMEOUT'
  | 'UNAUTHORIZED_ITEM'
  | 'UNAUTHORIZED_COMPANY'
  | 'BUSY'
  | 'BACKEND_UNAVAILABLE'
  | 'SDK_ERROR';
export interface AppError {
  code: AppErrorCode;
  message: string;
}
