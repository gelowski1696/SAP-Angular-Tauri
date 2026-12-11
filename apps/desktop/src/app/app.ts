import {
  ChangeDetectionStrategy,
  Component,
  AfterViewInit,
  ElementRef,
  HostListener,
  OnDestroy,
  ViewChild,
  inject,
  signal,
} from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { normalizeAppError } from './core/errors/app-error';
import { AppError, ConnectionStatus } from './core/models/contracts';
import { SapClientService } from './core/services/sap-client.service';
import {
  ThemeService,
  type ThemePreference,
  type VisualTheme,
} from './core/services/theme.service';
import { TagModule } from 'primeng/tag';

@Component({
  selector: 'app-root',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, TagModule],
  templateUrl: './app.html',
  styleUrl: './app.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App implements AfterViewInit, OnDestroy {
  private readonly sapClient = inject(SapClientService);
  private readonly themeService = inject(ThemeService);
  @ViewChild('themeMenu') private themeMenu?: ElementRef<HTMLDetailsElement>;
  readonly theme = this.themeService.resolved;
  readonly themePreference = this.themeService.preference;
  readonly palette = this.themeService.palette;
  readonly sidebarCollapsed = signal(false);
  readonly connection = signal<ConnectionStatus | null>(null);
  readonly modeError = signal<AppError | null>(null);
  private readonly connectionMonitor: ReturnType<typeof setInterval>;
  private monitoring = false;
  constructor() {
    this.connectionMonitor = setInterval(() => void this.refreshLiveConnection(), 3000);
    void this.refreshLiveConnection();
  }

  ngAfterViewInit(): void {
    // PrimeNG registers its token stylesheet when components first render.
    this.themeService.refreshPalette();
  }

  ngOnDestroy(): void {
    clearInterval(this.connectionMonitor);
  }

  selectTheme(preference: ThemePreference): void {
    this.themeService.setPreference(preference);
    if (this.themeMenu) this.themeMenu.nativeElement.open = false;
  }

  selectPalette(palette: VisualTheme): void {
    this.themeService.setPalette(palette);
    if (this.themeMenu) this.themeMenu.nativeElement.open = false;
  }

  @HostListener('document:click', ['$event'])
  closeThemeMenuOnOutsideClick(event: MouseEvent): void {
    const menu = this.themeMenu?.nativeElement;
    if (menu?.open && !menu.contains(event.target as Node)) menu.open = false;
  }

  toggleSidebar(): void {
    this.sidebarCollapsed.update((collapsed) => !collapsed);
  }

  async refreshLiveConnection(): Promise<void> {
    if (this.monitoring) return;
    this.monitoring = true;
    const generation = this.sapClient.modeGeneration();
    try {
      const status = await this.sapClient.getConnectionStatus();
      if (this.sapClient.modeGeneration() !== generation) return;
      const previous = this.connection();
      // The host serializes SAP operations. A busy poll is transient and must not
      // discard a verified session or clear an in-progress item/order response.
      if (status.sessionState === 'BUSY' && previous?.connected) return;
      this.connection.set(status);
      this.sapClient.connection?.set(status);
      this.modeError.set(null);
      if (
        previous &&
        (previous.connected !== status.connected ||
          previous.sessionState !== status.sessionState ||
          previous.hostInstance !== status.hostInstance ||
          previous.sessionGeneration !== status.sessionGeneration)
      ) {
        this.sapClient.modeGeneration.update((value) => value + 1);
      }
    } catch (error: unknown) {
      if (this.sapClient.modeGeneration() !== generation) return;
      if (this.connection() !== null) this.sapClient.modeGeneration.update((value) => value + 1);
      this.connection.set(null);
      this.sapClient.connection?.set(null);
      this.modeError.set(normalizeAppError(error));
    } finally {
      this.monitoring = false;
    }
  }
}
