import { signal, WritableSignal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ConnectionStatus, ItemRecord } from '../../core/models/contracts';
import { SapClientService } from '../../core/services/sap-client.service';
import { ItemLookupComponent } from './item-lookup.component';

const item: ItemRecord = {
  itemCode: 'ITEM-001',
  itemName: 'Sample Item',
  itemGroup: '109',
  manufacturerCode: -1,
  inventoryItem: true,
  salesItem: false,
  purchaseItem: false,
  valid: true,
  frozen: false,
  validFrom: null,
  validTo: null,
  frozenFrom: null,
  frozenTo: null,
  active: true,
  inventoryUom: 'KG',
};
function deferred<T>(): { promise: Promise<T>; resolve: (value: T) => void } {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((resolvePromise) => {
    resolve = resolvePromise;
  });
  return { promise, resolve };
}

describe('ItemLookupComponent', () => {
  let getItemByCode: ReturnType<typeof vi.fn>;
  let listItems: ReturnType<typeof vi.fn>;
  let modeGeneration: ReturnType<typeof signal<number>>;
  let connection: WritableSignal<ConnectionStatus | null>;
  let createItem: ReturnType<typeof vi.fn>;
  let fixture: ComponentFixture<ItemLookupComponent>;
  let component: ItemLookupComponent;
  beforeEach(async () => {
    getItemByCode = vi.fn();
    listItems = vi.fn().mockResolvedValue({ items: [item], total: 1, page: 1, pageSize: 15 });
    createItem = vi.fn().mockResolvedValue('NEW-1');
    modeGeneration = signal(0);
    connection = signal<ConnectionStatus | null>(null);
    await TestBed.configureTestingModule({
      imports: [ItemLookupComponent],
      providers: [
        {
          provide: SapClientService,
          useValue: { getItemByCode, listItems, createItem, connection, modeGeneration },
        },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(ItemLookupComponent);
    component = fixture.componentInstance;
  });
  it('returns the authorized item', async () => {
    getItemByCode.mockResolvedValue(item);
    component.itemCode.setValue('ITEM-001');
    await component.submit();
    expect(component.item()).toEqual(item);
  });
  it('blocks item creation under the read-only profile', async () => {
    component.newItem();
    expect(component.editing()).toBeNull();
    await component.saveItem();
    expect(createItem).not.toHaveBeenCalled();
  });
  it('creates an item when the host reports CRUD authorization', async () => {
    connection.set({
      connected: true,
      hostConnected: true,
      authenticated: true,
      crudAuthorized: true,
      salesOrderAuthorized: false,
      salesOrderModifyAuthorized: false,
      salesOrderReadAuthorized: false,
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
    });
    getItemByCode.mockResolvedValue({ ...item, itemCode: 'NEW-1' });
    component.newItem();
    component.itemCode.setValue('NEW-1');
    component.itemName.setValue('New item');
    component.itemGroup.setValue(10);
    await component.saveItem();
    expect(createItem).toHaveBeenCalledWith({
      itemCode: 'NEW-1',
      itemName: 'New item',
      itemGroup: 10,
      manufacturerCode: -1,
      inventoryItem: true,
      salesItem: true,
      purchaseItem: true,
    });
    expect(component.item()?.itemCode).toBe('NEW-1');
  });
  it('does not display a post-save refresh from an invalidated session', async () => {
    connection.set({
      connected: true,
      hostConnected: true,
      authenticated: true,
      crudAuthorized: true,
      salesOrderAuthorized: false,
      salesOrderModifyAuthorized: false,
      salesOrderReadAuthorized: false,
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
    });
    const pending = deferred<ItemRecord>();
    getItemByCode.mockReturnValue(pending.promise);
    component.newItem();
    component.itemCode.setValue('NEW-1');
    component.itemName.setValue('New item');
    component.itemGroup.setValue(10);
    const save = component.saveItem();
    await Promise.resolve();
    modeGeneration.update((value) => value + 1);
    pending.resolve({ ...item, itemCode: 'NEW-1' });
    await save;
    expect(component.item()).toBeNull();
  });
  it('prevents native form navigation when Search is clicked', async () => {
    connection.set({
      connected: true,
      hostConnected: true,
      authenticated: true,
      crudAuthorized: false,
      salesOrderAuthorized: false,
      salesOrderModifyAuthorized: false,
      salesOrderReadAuthorized: false,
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
    });
    fixture.detectChanges();
    await fixture.whenStable();
    component.catalogSearch.setValue('ITEM-001');
    const form = fixture.nativeElement.querySelector('form') as HTMLFormElement;
    const event = new Event('submit', { bubbles: true, cancelable: true });
    form.dispatchEvent(event);
    expect(event.defaultPrevented).toBe(true);
    await Promise.resolve();
    expect(listItems).toHaveBeenCalledWith(
      expect.objectContaining({
        query: 'ITEM-001',
        filterBy: 'all',
        page: 1,
        pageSize: 15,
      }),
    );
  });
  it('sorts and pages the SAP item list', async () => {
    connection.set({
      connected: true,
      hostConnected: true,
      authenticated: true,
      crudAuthorized: false,
      salesOrderAuthorized: false,
      salesOrderModifyAuthorized: false,
      salesOrderReadAuthorized: false,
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
    });
    fixture.detectChanges();
    await fixture.whenStable();
    listItems.mockResolvedValue({ items: [item], total: 31, page: 2, pageSize: 15 });
    component.sortBy.setValue('code');
    component.filterBy.setValue('name');
    component.descending.set(true);
    await component.loadPage(2);
    expect(listItems).toHaveBeenLastCalledWith({
      query: '',
      filterBy: 'name',
      sortBy: 'code',
      descending: true,
      page: 2,
      pageSize: 15,
      refresh: false,
    });
    expect(component.firstVisible()).toBe(16);
    expect(component.pageCount()).toBe(3);
  });
  it('renders item skeleton and live validity fields', async () => {
    const pending = deferred<ItemRecord>();
    getItemByCode.mockReturnValue(pending.promise);
    fixture.detectChanges();
    component.itemCode.setValue('ITEM-001');
    const request = component.submit();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[aria-label="Loading item"]')).not.toBeNull();
    pending.resolve({
      ...item,
      itemCode: 'ITEM-001',
      validFrom: '2026-01-01',
      frozenTo: '2026-12-31',
    });
    await request;
    fixture.detectChanges();
    const rendered = fixture.nativeElement.textContent as string;
    expect(rendered).toContain('ITEM-001');
    expect(rendered).toContain('2026-01-01');
    expect(rendered).toContain('2026-12-31');
    expect(rendered).toContain('Read-only response from the authenticated SAP host.');
    expect(rendered).not.toContain('Loading item');
  });
  it('handles item not found as a structured state', async () => {
    getItemByCode.mockRejectedValue({
      code: 'ITEM_NOT_FOUND',
      message: 'The item was not found.',
    });
    component.itemCode.setValue('MISSING');
    await component.submit();
    expect(component.error()?.code).toBe('ITEM_NOT_FOUND');
  });
  it('rejects an empty item code before invoking Rust', async () => {
    component.itemCode.setValue('   ');
    await component.submit();
    expect(getItemByCode).not.toHaveBeenCalled();
    expect(component.error()?.code).toBe('INVALID_INPUT');
  });
  it('normalizes outer whitespace', async () => {
    getItemByCode.mockResolvedValue(item);
    component.itemCode.setValue('  ITEM-001  ');
    await component.submit();
    expect(getItemByCode).toHaveBeenCalledWith('ITEM-001');
  });
  it('rejects control characters as invalid input', async () => {
    component.itemCode.setValue('TEST\n001');
    await component.submit();
    expect(getItemByCode).not.toHaveBeenCalled();
    expect(component.validationMessage()).toContain('control characters');
  });
  it('rejects C1 control characters consistently with Rust', async () => {
    component.itemCode.setValue('TEST\u0085001');
    await component.submit();
    expect(getItemByCode).not.toHaveBeenCalled();
    expect(component.validationMessage()).toContain('control characters');
  });
  it('counts Unicode scalar values rather than UTF-16 code units', async () => {
    getItemByCode.mockResolvedValue(item);
    component.itemCode.setValue('😀'.repeat(50));
    await component.submit();
    expect(getItemByCode).toHaveBeenCalledTimes(1);

    component.itemCode.setValue('😀'.repeat(51));
    await component.submit();
    expect(getItemByCode).toHaveBeenCalledTimes(1);
    expect(component.validationMessage()).toContain('50 characters or fewer');
  });
  it('surfaces an unavailable host', async () => {
    getItemByCode.mockRejectedValue({
      code: 'HOST_UNAVAILABLE',
      message: 'The authorized local SAP host is unavailable.',
    });
    component.itemCode.setValue('ITEM-001');
    await component.submit();
    expect(component.error()?.code).toBe('HOST_UNAVAILABLE');
  });
  for (const code of [
    'HOST_UNAVAILABLE',
    'SESSION_INVALIDATED',
    'UNAUTHORIZED_ITEM',
    'UNAUTHORIZED_COMPANY',
    'REQUEST_TIMEOUT',
  ] as const) {
    it(`surfaces ${code} without substituting an item`, async () => {
      getItemByCode.mockRejectedValue({ code, message: `Sanitized ${code}` });
      component.itemCode.setValue('ITEM-001');
      await component.submit();
      expect(component.error()?.code).toBe(code);
      expect(component.item()).toBeNull();
    });
  }
  it('prevents duplicate submissions while loading', async () => {
    const pending = deferred<ItemRecord>();
    getItemByCode.mockReturnValue(pending.promise);
    component.itemCode.setValue('TEST-001');
    const first = component.submit();
    const duplicate = component.submit();
    expect(getItemByCode).toHaveBeenCalledTimes(1);
    pending.resolve(item);
    await Promise.all([first, duplicate]);
  });
  it('clears loading and result state', async () => {
    getItemByCode.mockResolvedValue(item);
    component.itemCode.setValue('TEST-001');
    await component.submit();
    component.clear();
    expect(component.item()).toBeNull();
    expect(component.itemCode.value).toBe('');
    expect(component.loading()).toBe(false);
  });
  it('ignores a stale response after reset and a newer search', async () => {
    const stale = deferred<ItemRecord>();
    const newer = { ...item, itemCode: 'TEST-002', itemName: 'Consulting Service' };
    getItemByCode.mockImplementation((code: string) =>
      code === 'TEST-001' ? stale.promise : Promise.resolve(newer),
    );
    component.itemCode.setValue('TEST-001');
    const first = component.submit();
    component.clear();
    component.itemCode.setValue('TEST-002');
    await component.submit();
    stale.resolve(item);
    await first;
    expect(component.item()?.itemCode).toBe('TEST-002');
  });
  it('discards a pending item response when the host session changes', async () => {
    const pending = deferred<ItemRecord>();
    getItemByCode.mockReturnValue(pending.promise);
    component.itemCode.setValue('TEST-001');
    const request = component.submit();
    modeGeneration.update((value) => value + 1);
    pending.resolve(item);
    await request;
    expect(component.item()).toBeNull();
  });
});
