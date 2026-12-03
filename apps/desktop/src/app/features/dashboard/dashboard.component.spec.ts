import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, expect, it, vi } from 'vitest';
import { ConnectionStatus } from '../../core/models/contracts';
import { SapClientService } from '../../core/services/sap-client.service';
import { DashboardComponent } from './dashboard.component';

const connected: ConnectionStatus = {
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
  label: 'SAP connected',
  uiApiStatus: 'CONNECTED',
  diApiStatus: 'CONNECTED',
  sessionState: 'CONNECTED',
  hostInstance: 'host-one',
  sessionGeneration: 1,
  lastSuccessfulRequestEpochMs: null,
};

describe('DashboardComponent', () => {
  it('uses the shared session status and loads the company once', async () => {
    const connection = signal<ConnectionStatus | null>(null);
    const client = {
      connection,
      getCompanyInfo: vi.fn().mockResolvedValue({
        companyName: 'Example Company',
        databaseName: 'TEST_COMPANY',
        sapVersion: '1000281',
        connectionMode: 'LIVE',
      }),
    };
    await TestBed.configureTestingModule({
      imports: [DashboardComponent],
      providers: [provideRouter([]), { provide: SapClientService, useValue: client }],
    }).compileComponents();
    const fixture = TestBed.createComponent(DashboardComponent);
    fixture.detectChanges();
    connection.set(connected);
    fixture.detectChanges();
    await Promise.resolve();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Example Company');
    expect(fixture.nativeElement.textContent).toContain('TEST_COMPANY');
    expect(client.getCompanyInfo).toHaveBeenCalledTimes(1);
    connection.set({ ...connected, lastSuccessfulRequestEpochMs: 123 });
    fixture.detectChanges();
    expect(client.getCompanyInfo).toHaveBeenCalledTimes(1);
    connection.set({
      ...connected,
      connected: false,
      uiApiStatus: 'DISCONNECTED',
      diApiStatus: 'DISCONNECTED',
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('SAP disconnected');
    expect(fixture.nativeElement.textContent).not.toContain('Example Company');
  });
});
