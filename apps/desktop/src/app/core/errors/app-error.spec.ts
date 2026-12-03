import { describe, expect, it } from 'vitest';
import { normalizeAppError } from './app-error';

describe('normalizeAppError', () => {
  it('preserves a known structured error', () => {
    expect(
      normalizeAppError({ code: 'ITEM_NOT_FOUND', message: 'The item was not found.' }),
    ).toEqual({ code: 'ITEM_NOT_FOUND', message: 'The item was not found.' });
  });
  it('keeps a sanitized SAP SDK diagnostic distinct from a Rust failure', () => {
    expect(
      normalizeAppError({
        code: 'SDK_ERROR',
        message: 'SAP rejected the operation (SDK_ORDER_CREATE_-5002).',
      }),
    ).toEqual({
      code: 'SDK_ERROR',
      message: 'SAP rejected the operation (SDK_ORDER_CREATE_-5002).',
    });
  });
  it('keeps the session-scoped order error distinct from disabled writes', () => {
    expect(
      normalizeAppError({
        code: 'ORDER_NOT_IN_SESSION',
        message: 'This operation is limited to a sales order created in the current host session.',
      }).code,
    ).toBe('ORDER_NOT_IN_SESSION');
  });
  it('sanitizes unknown or unstructured errors', () => {
    expect(normalizeAppError(new Error('internal stack detail'))).toEqual({
      code: 'BACKEND_UNAVAILABLE',
      message:
        'The local Rust backend is unavailable. Start the application through Tauri and try again.',
    });
  });
  it('does not expose oversized backend messages', () => {
    expect(normalizeAppError({ code: 'ITEM_NOT_FOUND', message: 'x'.repeat(500) }).message).toBe(
      'The item was not found.',
    );
  });
});
