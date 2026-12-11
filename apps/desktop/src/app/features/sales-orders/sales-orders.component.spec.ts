import { signal, WritableSignal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ConnectionStatus, SalesOrder } from '../../core/models/contracts';
import { SapClientService } from '../../core/services/sap-client.service';
import { SalesOrdersComponent } from './sales-orders.component';

const order: SalesOrder = {
  docEntry: 24,
  docNum: 10024,
  cardCode: 'C001',
  dueDate: '2027-01-15',
  status: 'Open',
  lines: [{ itemCode: 'ITEM-1', quantity: 2 }],
};

function status(salesOrderAuthorized: boolean): ConnectionStatus {
  return {
    connected: true,
    hostConnected: true,
    authenticated: true,
    crudAuthorized: false,
    salesOrderAuthorized,
    salesOrderModifyAuthorized: salesOrderAuthorized,
    salesOrderReadAuthorized: salesOrderAuthorized,
    salesOrderCustomerCode: null,
    salesOrderItemCode: null,
    mode: 'LIVE',
    label: 'Connected',
    uiApiStatus: 'CONNECTED',
    diApiStatus: 'CONNECTED',
    sessionState: 'CONNECTED',
    hostInstance: 'host',
    sessionGeneration: 1,
    lastSuccessfulRequestEpochMs: null,
  };
}

describe('SalesOrdersComponent', () => {
  let fixture: ComponentFixture<SalesOrdersComponent>;
  let component: SalesOrdersComponent;
  let connection: WritableSignal<ConnectionStatus | null>;
  let createSalesOrder: ReturnType<typeof vi.fn>;
  let getSalesOrder: ReturnType<typeof vi.fn>;
  let updateSalesOrder: ReturnType<typeof vi.fn>;
  let cancelSalesOrder: ReturnType<typeof vi.fn>;

  beforeEach(async () => {
    connection = signal<ConnectionStatus | null>(status(true));
    createSalesOrder = vi.fn().mockResolvedValue(24);
    getSalesOrder = vi.fn().mockResolvedValue(order);
    updateSalesOrder = vi.fn().mockResolvedValue(true);
    cancelSalesOrder = vi.fn().mockResolvedValue(true);
    await TestBed.configureTestingModule({
      imports: [SalesOrdersComponent],
      providers: [
        {
          provide: SapClientService,
          useValue: {
            connection,
            modeGeneration: signal(0),
            createSalesOrder,
            getSalesOrder,
            updateSalesOrder,
            cancelSalesOrder,
          },
        },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(SalesOrdersComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('keeps order operations unavailable under a read-only profile', async () => {
    connection.set(status(false));
    fixture.detectChanges();
    component.newOrder();
    component.docEntry.setValue(24);
    await component.lookup();
    expect(component.creating()).toBe(false);
    expect(getSalesOrder).not.toHaveBeenCalled();
    expect(createSalesOrder).not.toHaveBeenCalled();
  });

  it('opens an existing order under read-only company scope without enabling changes', async () => {
    connection.set({ ...status(false), salesOrderReadAuthorized: true });
    fixture.detectChanges();
    component.docEntry.setValue(24);
    await component.lookup();
    expect(getSalesOrder).toHaveBeenCalledWith(24);
    expect(component.order()?.docEntry).toBe(24);
    component.newOrder();
    expect(component.creating()).toBe(false);
    component.dueDate.setValue('2027-01-20');
    await component.updateDueDate();
    await component.cancelOrder();
    expect(createSalesOrder).not.toHaveBeenCalled();
    expect(updateSalesOrder).not.toHaveBeenCalled();
    expect(cancelSalesOrder).not.toHaveBeenCalled();
  });

  it('prefills and enforces the packaged one-line order scope', () => {
    connection.set({
      ...status(true),
      salesOrderCustomerCode: 'C001',
      salesOrderItemCode: 'ITEM-1',
    });
    fixture.detectChanges();
    component.newOrder();
    expect(component.customerCode.value).toBe('C001');
    expect(component.lineItemCode.value).toBe('ITEM-1');
    component.addLine();
    expect(component.lines()).toEqual([{ itemCode: 'ITEM-1', quantity: 1 }]);
    component.addLine();
    expect(component.lines()).toHaveLength(1);
    expect(component.error()?.code).toBe('INVALID_INPUT');
  });

  it('allows creation but keeps update and cancellation unavailable in create-only scope', async () => {
    connection.set({ ...status(true), salesOrderModifyAuthorized: false });
    fixture.detectChanges();
    component.newOrder();
    expect(component.creating()).toBe(true);
    component.customerCode.setValue('C002');
    component.dueDate.setValue('2027-02-01');
    component.lineItemCode.setValue('ITEM-2');
    component.lineQuantity.setValue(2);
    component.addLine();
    await component.saveNew();
    expect(createSalesOrder).toHaveBeenCalledOnce();
    expect(component.order()?.docEntry).toBe(24);
    component.dueDate.setValue('2027-02-02');
    await component.updateDueDate();
    await component.cancelOrder();
    expect(updateSalesOrder).not.toHaveBeenCalled();
    expect(cancelSalesOrder).not.toHaveBeenCalled();
  });

  it('creates a multi-line order and refreshes from the host', async () => {
    component.newOrder();
    component.customerCode.setValue('C001');
    component.dueDate.setValue('2027-01-15');
    component.lineItemCode.setValue('ITEM-1');
    component.lineQuantity.setValue(2);
    component.addLine();
    component.lineItemCode.setValue('ITEM-2');
    component.lineQuantity.setValue(3.5);
    component.addLine();
    await component.saveNew();
    expect(createSalesOrder).toHaveBeenCalledWith({
      cardCode: 'C001',
      dueDate: '2027-01-15',
      lines: [
        { itemCode: 'ITEM-1', quantity: 2 },
        { itemCode: 'ITEM-2', quantity: 3.5 },
      ],
    });
    expect(getSalesOrder).toHaveBeenCalledWith(24);
    expect(component.order()?.docEntry).toBe(24);
  });

  it('sends reviewed POS fields once and blocks a blind retry after an uncertain result', async () => {
    component.importJson.setValue(
      JSON.stringify({
        OrderNo: 42,
        StoreCode: 'WH01',
        SrcType: 'C001',
        TranDate: '2027-01-15',
        PostDate: '2027-01-14',
        Items: [{ ItemCode: 'ITEM-1', ItemQty: 2, ItemAmt: 12.5 }],
      }),
    );
    component.loadPosOrder();
    expect(component.importDraft()?.externalReference).toBe('WH01-42');
    createSalesOrder.mockRejectedValueOnce({
      code: 'REQUEST_TIMEOUT',
      message: 'Uncertain result',
    });
    await component.saveNew();
    await component.saveNew();
    expect(createSalesOrder).toHaveBeenCalledOnce();
    expect(component.importAttempted()).toBe(true);
    expect(createSalesOrder).toHaveBeenCalledWith(
      expect.objectContaining({
        externalReference: 'WH01-42',
        postingDate: '2027-01-14',
        lines: [{ itemCode: 'ITEM-1', quantity: 2, priceAfterVat: 12.5, warehouseCode: 'WH01' }],
      }),
    );
  });

  it('updates due date and requires a second action before cancellation', async () => {
    component.docEntry.setValue(24);
    await component.lookup();
    component.dueDate.setValue('2027-01-20');
    await component.updateDueDate();
    expect(updateSalesOrder).toHaveBeenCalledWith({ docEntry: 24, dueDate: '2027-01-20' });
    await component.cancelOrder();
    expect(cancelSalesOrder).not.toHaveBeenCalled();
    await component.cancelOrder();
    expect(cancelSalesOrder).toHaveBeenCalledWith(24);
  });
});
