import { AppError, AppErrorCode } from '../models/contracts';

const knownCodes = new Set<AppErrorCode>([
  'INVALID_INPUT',
  'NOT_CONNECTED',
  'ITEM_NOT_FOUND',
  'ORDER_NOT_FOUND',
  'ORDER_NOT_IN_SESSION',
  'WRITE_NOT_AUTHORIZED',
  'HOST_UNAVAILABLE',
  'HOST_DISCONNECTED',
  'HOST_IDENTITY_REJECTED',
  'AUTHENTICATION_FAILED',
  'PROTOCOL_ERROR',
  'PROTOCOL_INCOMPATIBLE',
  'SESSION_INVALIDATED',
  'REQUEST_TIMEOUT',
  'RESULT_TOO_LARGE',
  'REPORT_NOT_AUTHORIZED',
  'UNAUTHORIZED_ITEM',
  'UNAUTHORIZED_COMPANY',
  'BUSY',
  'BACKEND_UNAVAILABLE',
  'SDK_ERROR',
]);

export function normalizeAppError(error: unknown): AppError {
  if (
    isRecord(error) &&
    typeof error['code'] === 'string' &&
    typeof error['message'] === 'string'
  ) {
    const code = knownCodes.has(error['code'] as AppErrorCode)
      ? (error['code'] as AppErrorCode)
      : 'BACKEND_UNAVAILABLE';
    return { code, message: sanitizeMessage(code, error['message']) };
  }
  return {
    code: 'BACKEND_UNAVAILABLE',
    message:
      'The local Rust backend is unavailable. Start the application through Tauri and try again.',
  };
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}

function sanitizeMessage(code: AppErrorCode, message: string): string {
  const trimmed = message.trim();
  if (trimmed.length > 0 && trimmed.length <= 240) return trimmed;
  const defaults: Record<AppErrorCode, string> = {
    INVALID_INPUT: 'The item code is invalid.',
    NOT_CONNECTED: 'The SAP host is disconnected.',
    ITEM_NOT_FOUND: 'The item was not found.',
    ORDER_NOT_FOUND: 'The sales order was not found.',
    ORDER_NOT_IN_SESSION: 'This operation is limited to an order created in this host session.',
    WRITE_NOT_AUTHORIZED: 'This operation is disabled by the current SAP profile.',
    HOST_UNAVAILABLE: 'The authorized local SAP host is unavailable.',
    HOST_DISCONNECTED: 'The local SAP host disconnected during the request.',
    HOST_IDENTITY_REJECTED: 'The local host identity did not match the approved session.',
    AUTHENTICATION_FAILED: 'Local IPC authentication failed.',
    PROTOCOL_ERROR: 'The local IPC response was rejected.',
    PROTOCOL_INCOMPATIBLE: 'The local host uses an incompatible protocol version.',
    SESSION_INVALIDATED: 'The SAP session was invalidated. Reconnect with fresh authorization.',
    REQUEST_TIMEOUT: 'The request timed out while waiting for the local host.',
    RESULT_TOO_LARGE: 'The report is too large. Add filters and run it again.',
    REPORT_NOT_AUTHORIZED: 'Report query execution is not enabled for this SAP company.',
    UNAUTHORIZED_ITEM: 'The item is outside the approved live allowlist.',
    UNAUTHORIZED_COMPANY: 'The SAP company is outside the approved live scope.',
    BUSY: 'The SAP host is busy. Try again after the current request completes.',
    BACKEND_UNAVAILABLE: 'The local Rust backend is unavailable.',
    SDK_ERROR: 'SAP rejected the operation.',
  };
  return defaults[code];
}
