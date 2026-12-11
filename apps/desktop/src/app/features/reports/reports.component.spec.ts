import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it, vi } from 'vitest';
import { ConnectionStatus, ItemCatalogPage } from '../../core/models/contracts';
import { SapClientService } from '../../core/services/sap-client.service';
import { ReportsComponent } from './reports.component';

const connected: ConnectionStatus = {
  connected: true,
  hostConnected: true,
  authenticated: true,
  crudAuthorized: false,
  salesOrderAuthorized: false,
  salesOrderModifyAuthorized: false,
  salesOrderReadAuthorized: true,
  reportReadAuthorized: true,
  salesOrderCustomerCode: null,
  salesOrderItemCode: null,
  mode: 'LIVE',
  label: 'Connected',
  uiApiStatus: 'CONNECTED',
  diApiStatus: 'CONNECTED',
  sessionState: 'CONNECTED',
  hostInstance: 'host-one',
  sessionGeneration: 1,
  lastSuccessfulRequestEpochMs: null,
};

describe('ReportsComponent', () => {
  it('builds an approved query plan and clears generated SQL after a change', async () => {
    const compileReportQuery = vi.fn().mockResolvedValue({
      sql: 'SELECT TOP 501 T0.[ItemCode] AS [itemCode] FROM [OITM] T0 ORDER BY [itemCode] ASC',
      resultFields: ['itemCode'],
    });
    await TestBed.configureTestingModule({
      imports: [ReportsComponent],
      providers: [
        {
          provide: SapClientService,
          useValue: {
            connection: signal<ConnectionStatus | null>(connected),
            modeGeneration: signal(0),
            getCompanyInfo: vi.fn().mockResolvedValue({ databaseName: 'TEST_COMPANY' }),
            listReportDefinitions: vi.fn().mockResolvedValue([]),
            compileReportQuery,
          },
        },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(ReportsComponent);
    fixture.detectChanges();
    fixture.componentInstance.newQueryReport();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Generated SQL');
    expect(fixture.nativeElement.textContent).toContain('five-second deadline');
    expect(fixture.componentInstance.draft().queryPlan?.joins).toEqual(['itemGroup']);
    fixture.componentInstance.toggleQueryField('groupName');
    expect(fixture.componentInstance.draft().queryPlan?.joins).toEqual([]);
    await fixture.componentInstance.checkQuery();
    expect(compileReportQuery).toHaveBeenCalledOnce();
    expect(fixture.componentInstance.compiled()?.sql).toContain('SELECT TOP 501');
    fixture.componentInstance.addQueryFilter();
    expect(fixture.componentInstance.compiled()).toBeNull();
    fixture.destroy();
  });

  it('shows bounded SAP rows and clears them on a query change', async () => {
    const executeReportQuery = vi.fn().mockResolvedValue({
      fields: ['itemCode', 'itemName', 'groupName', 'onHand'],
      rows: [['ZPW001', 'Blister foil', 'Packaging', '12.5']],
      total: 1,
      page: 1,
      pageSize: 15,
      durationMs: 120,
    });
    await TestBed.configureTestingModule({
      imports: [ReportsComponent],
      providers: [
        {
          provide: SapClientService,
          useValue: {
            connection: signal<ConnectionStatus | null>(connected),
            modeGeneration: signal(0),
            getCompanyInfo: vi.fn().mockResolvedValue({ databaseName: 'TEST_COMPANY' }),
            listReportDefinitions: vi.fn().mockResolvedValue([]),
            executeReportQuery,
          },
        },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(ReportsComponent);
    fixture.detectChanges();
    fixture.componentInstance.newQueryReport();
    await fixture.componentInstance.runQuery();
    fixture.detectChanges();
    expect(executeReportQuery).toHaveBeenCalledOnce();
    expect(fixture.nativeElement.textContent).toContain('Blister foil');
    fixture.componentInstance.addQueryFilter();
    expect(fixture.componentInstance.queryPreview()).toBeNull();
    fixture.destroy();
  });

  it('runs an item report and clears SAP rows after session loss', async () => {
    const connection = signal<ConnectionStatus | null>(connected);
    const modeGeneration = signal(0);
    const page: ItemCatalogPage = {
      items: [
        {
          itemCode: 'ZPW001',
          itemName: 'Blister foil',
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
        },
      ],
      total: 1,
      page: 1,
      pageSize: 15,
    };
    await TestBed.configureTestingModule({
      imports: [ReportsComponent],
      providers: [
        {
          provide: SapClientService,
          useValue: {
            connection,
            modeGeneration,
            getCompanyInfo: vi.fn().mockResolvedValue({ databaseName: 'TEST_COMPANY' }),
            listReportDefinitions: vi.fn().mockResolvedValue([]),
            listItems: vi.fn().mockResolvedValue(page),
          },
        },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(ReportsComponent);
    fixture.detectChanges();
    await fixture.componentInstance.run();
    fixture.detectChanges();
    expect(fixture.componentInstance.preview()?.items[0].itemCode).toBe('ZPW001');
    connection.set({ ...connected, connected: false });
    modeGeneration.set(1);
    fixture.detectChanges();
    expect(fixture.componentInstance.preview()).toBeNull();
    fixture.destroy();
  });
});
