import { TestBed } from '@angular/core/testing';
import { describe, expect, it, vi } from 'vitest';
import { SapClientService } from '../../core/services/sap-client.service';
import { DiagnosticsComponent } from './diagnostics.component';

describe('DiagnosticsComponent', () => {
  it('records an authenticated live connection check', async () => {
    const diagnostics = {
      appVersion: '0.1.1',
      operatingMode: 'LIVE',
      rustBackend: 'AVAILABLE',
      tauriCommands: [],
      lastConnectionCheckEpochMs: null,
      sapLiveStatus: 'CONNECTED',
      entries: [],
    };
    const client = {
      getDiagnostics: vi.fn().mockResolvedValue(diagnostics),
      testConnection: vi.fn().mockResolvedValue({
        success: true,
        checkedAtEpochMs: 1,
        message: 'Authenticated host responded.',
        simulated: false,
      }),
    };
    await TestBed.configureTestingModule({
      imports: [DiagnosticsComponent],
      providers: [{ provide: SapClientService, useValue: client }],
    }).compileComponents();
    const fixture = TestBed.createComponent(DiagnosticsComponent);
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[aria-label="Loading diagnostics"]'),
    ).not.toBeNull();
    const component = fixture.componentInstance;
    await component.runConnectionTest();
    expect(component.testResult()?.simulated).toBe(false);
    expect(component.testResult()?.message).toContain('Authenticated host');
  });
});
