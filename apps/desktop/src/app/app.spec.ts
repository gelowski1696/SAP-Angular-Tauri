import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, expect, it, vi } from 'vitest';
import { App } from './app';
import { SapClientService } from './core/services/sap-client.service';

describe('App', () => {
  it('shows only the live connection boundary in persistent chrome', async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter([])],
    }).compileComponents();
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('LIVE · READ ONLY');
    expect(element.textContent).toContain('SAP disconnected');
    expect(element.textContent).not.toContain('Mock');
    fixture.destroy();
  });

  it('selects a theme from the header menu and saves it', async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter([])],
    }).compileComponents();
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const menu = (fixture.nativeElement as HTMLElement).querySelector<HTMLDetailsElement>(
      '.theme-menu',
    )!;
    menu.open = true;
    fixture.componentInstance.selectTheme('dark');
    expect(fixture.componentInstance.theme()).toBe('dark');
    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(window.localStorage.getItem('sap-b1-companion.theme')).toBe('dark');
    expect(menu.open).toBe(false);
    menu.open = true;
    fixture.componentInstance.selectPalette('ocean');
    expect(fixture.componentInstance.palette()).toBe('ocean');
    expect(document.documentElement.dataset['palette']).toBe('ocean');
    expect(menu.open).toBe(false);
    fixture.componentInstance.selectTheme('system');
    fixture.componentInstance.selectPalette('violet');
    fixture.destroy();
  });

  it('collapses and expands the sidebar without hiding navigation from assistive technology', async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter([])],
    }).compileComponents();
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const toggle = element.querySelector<HTMLButtonElement>('.sidebar-toggle')!;
    expect(toggle.getAttribute('aria-label')).toBe('Collapse sidebar');
    toggle.click();
    fixture.detectChanges();
    expect(element.querySelector('.app-shell')?.classList.contains('sidebar-collapsed')).toBe(true);
    expect(toggle.getAttribute('aria-label')).toBe('Expand sidebar');
    expect(element.querySelector('a[aria-label="Items"]')).not.toBeNull();
    toggle.click();
    fixture.detectChanges();
    expect(element.querySelector('.app-shell')?.classList.contains('sidebar-collapsed')).toBe(
      false,
    );
    fixture.destroy();
  });

  it('invalidates live item and dashboard generations after host loss', async () => {
    const modeGeneration = signal(0);
    const connected = {
      connected: true,
      hostConnected: true,
      authenticated: true,
      crudAuthorized: false,
      salesOrderAuthorized: false,
      salesOrderModifyAuthorized: false,
      salesOrderReadAuthorized: false,
      salesOrderCustomerCode: null,
      salesOrderItemCode: null,
      mode: 'LIVE' as const,
      label: 'Connected',
      uiApiStatus: 'CONNECTED',
      diApiStatus: 'CONNECTED',
      sessionState: 'CONNECTED',
      hostInstance: 'host-one',
      sessionGeneration: 1,
      lastSuccessfulRequestEpochMs: null,
    };
    const getConnectionStatus = vi.fn().mockResolvedValue({
      ...connected,
      connected: false,
      hostConnected: false,
      authenticated: false,
      crudAuthorized: false,
      salesOrderAuthorized: false,
      salesOrderModifyAuthorized: false,
      salesOrderReadAuthorized: false,
      salesOrderCustomerCode: null,
      salesOrderItemCode: null,
      uiApiStatus: 'DISCONNECTED',
      diApiStatus: 'DISCONNECTED',
      sessionState: 'HOST_UNAVAILABLE',
    });
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideRouter([]),
        {
          provide: SapClientService,
          useValue: { modeGeneration, getConnectionStatus },
        },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(App);
    fixture.componentInstance.connection.set(connected);
    fixture.componentInstance.modeError.set({
      code: 'HOST_UNAVAILABLE',
      message: 'Old host lost.',
    });
    await fixture.componentInstance.refreshLiveConnection();
    expect(fixture.componentInstance.connection()?.connected).toBe(false);
    expect(fixture.componentInstance.modeError()).toBeNull();
    expect(modeGeneration()).toBe(1);
    fixture.destroy();
  });

  it('invalidates live results when a new authenticated host replaces the old host', async () => {
    const modeGeneration = signal(0);
    const connected = {
      connected: true,
      hostConnected: true,
      authenticated: true,
      crudAuthorized: false,
      salesOrderAuthorized: false,
      salesOrderModifyAuthorized: false,
      salesOrderReadAuthorized: false,
      salesOrderCustomerCode: null,
      salesOrderItemCode: null,
      mode: 'LIVE' as const,
      label: 'Connected',
      uiApiStatus: 'CONNECTED',
      diApiStatus: 'CONNECTED',
      sessionState: 'CONNECTED',
      hostInstance: 'old-host',
      sessionGeneration: 1,
      lastSuccessfulRequestEpochMs: null,
    };
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideRouter([]),
        {
          provide: SapClientService,
          useValue: {
            modeGeneration,
            getConnectionStatus: vi
              .fn()
              .mockResolvedValue({ ...connected, hostInstance: 'new-host' }),
          },
        },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(App);
    fixture.componentInstance.connection.set(connected);
    await fixture.componentInstance.refreshLiveConnection();
    expect(modeGeneration()).toBe(1);
    expect(fixture.componentInstance.connection()?.hostInstance).toBe('new-host');
    fixture.destroy();
  });

  it('retains a connected session during a transient busy status poll', async () => {
    const modeGeneration = signal(0);
    const connected = {
      connected: true,
      hostConnected: true,
      authenticated: true,
      crudAuthorized: false,
      salesOrderAuthorized: false,
      salesOrderModifyAuthorized: false,
      salesOrderReadAuthorized: false,
      salesOrderCustomerCode: null,
      salesOrderItemCode: null,
      mode: 'LIVE' as const,
      label: 'Connected',
      uiApiStatus: 'CONNECTED',
      diApiStatus: 'CONNECTED',
      sessionState: 'CONNECTED',
      hostInstance: 'host-one',
      sessionGeneration: 1,
      lastSuccessfulRequestEpochMs: null,
    };
    const client = {
      modeGeneration,
      connection: signal<typeof connected | null>(connected),
      getConnectionStatus: vi.fn().mockResolvedValue({
        ...connected,
        connected: false,
        sessionState: 'BUSY',
      }),
    };
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter([]), { provide: SapClientService, useValue: client }],
    }).compileComponents();
    const fixture = TestBed.createComponent(App);
    fixture.componentInstance.connection.set(connected);
    await fixture.componentInstance.refreshLiveConnection();
    expect(fixture.componentInstance.connection()?.connected).toBe(true);
    expect(modeGeneration()).toBe(0);
    fixture.destroy();
  });
});
