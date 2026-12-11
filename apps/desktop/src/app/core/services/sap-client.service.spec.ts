import { TestBed } from '@angular/core/testing';
import { invoke } from '@tauri-apps/api/core';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { SapClientService, TAURI_COMMANDS } from './sap-client.service';

vi.mock('@tauri-apps/api/core', () => ({ invoke: vi.fn() }));

describe('SapClientService', () => {
  let service: SapClientService;
  const invokeMock = vi.mocked(invoke);
  beforeEach(() => {
    TestBed.configureTestingModule({});
    service = TestBed.inject(SapClientService);
    invokeMock.mockReset();
  });

  it('uses the typed item command contract', async () => {
    invokeMock.mockResolvedValue({ itemCode: 'ITEM-001' });
    await service.getItemByCode('ITEM-001');
    expect(invokeMock).toHaveBeenCalledWith(TAURI_COMMANDS.itemByCode, {
      request: { itemCode: 'ITEM-001' },
    });
  });
  it('maps every required Tauri command name', () => {
    expect(Object.values(TAURI_COMMANDS)).toEqual([
      'get_app_info',
      'get_connection_status',
      'get_company_info',
      'get_item_by_code',
      'list_items',
      'compile_report_query',
      'execute_report_query',
      'list_report_definitions',
      'save_report_definition',
      'delete_report_definition',
      'create_item',
      'update_item',
      'remove_item',
      'get_sales_order',
      'create_sales_order',
      'update_sales_order',
      'cancel_sales_order',
      'get_diagnostics',
      'test_connection',
    ]);
  });
  it('routes item and order requests to their exact invoke commands', async () => {
    invokeMock.mockResolvedValue({});
    await service.getAppInfo();
    await service.getConnectionStatus();
    await service.getCompanyInfo();
    await service.getItemByCode('ITEM-001');
    const draft = {
      itemCode: 'TEST-1',
      itemName: 'Test',
      itemGroup: 1,
      manufacturerCode: -1,
      inventoryItem: true,
      salesItem: true,
      purchaseItem: false,
    };
    await service.createItem(draft);
    await service.updateItem(draft);
    await service.removeItem('TEST-1');
    await service.getSalesOrder(24);
    await service.createSalesOrder({
      cardCode: 'C001',
      dueDate: '2027-01-15',
      lines: [{ itemCode: 'TEST-1', quantity: 2 }],
    });
    await service.updateSalesOrder({ docEntry: 24, dueDate: '2027-01-20' });
    await service.cancelSalesOrder(24);
    await service.getDiagnostics();
    await service.testConnection();

    expect(invokeMock.mock.calls.map(([command]) => command)).toEqual([
      TAURI_COMMANDS.appInfo,
      TAURI_COMMANDS.connectionStatus,
      TAURI_COMMANDS.companyInfo,
      TAURI_COMMANDS.itemByCode,
      TAURI_COMMANDS.createItem,
      TAURI_COMMANDS.updateItem,
      TAURI_COMMANDS.removeItem,
      TAURI_COMMANDS.salesOrder,
      TAURI_COMMANDS.createSalesOrder,
      TAURI_COMMANDS.updateSalesOrder,
      TAURI_COMMANDS.cancelSalesOrder,
      TAURI_COMMANDS.diagnostics,
      TAURI_COMMANDS.testConnection,
    ]);
    expect(invokeMock.mock.calls[3]?.[1]).toEqual({ request: { itemCode: 'ITEM-001' } });
    expect(invokeMock.mock.calls[4]?.[1]).toEqual({ request: draft });
    expect(invokeMock.mock.calls[7]?.[1]).toEqual({ request: { docEntry: 24 } });
  });
  it('converts rejected invokes to sanitized errors', async () => {
    invokeMock.mockRejectedValue('raw internal failure');
    await expect(service.getCompanyInfo()).rejects.toMatchObject({ code: 'BACKEND_UNAVAILABLE' });
  });
  it('retries a busy item read without retrying a sales-order write', async () => {
    invokeMock
      .mockRejectedValueOnce({ code: 'BUSY', message: 'Host operation in progress.' })
      .mockResolvedValueOnce({ itemCode: 'ITEM-001' });
    await expect(service.getItemByCode('ITEM-001')).resolves.toMatchObject({
      itemCode: 'ITEM-001',
    });
    expect(invokeMock).toHaveBeenCalledTimes(2);
    invokeMock.mockRejectedValue({ code: 'BUSY', message: 'Host operation in progress.' });
    await expect(
      service.createSalesOrder({
        cardCode: 'C001',
        dueDate: '2027-01-15',
        lines: [{ itemCode: 'ITEM-001', quantity: 1 }],
      }),
    ).rejects.toMatchObject({ code: 'BUSY' });
    expect(invokeMock).toHaveBeenCalledTimes(3);
  });
});
