import {
  ChangeDetectionStrategy,
  Component,
  OnDestroy,
  computed,
  inject,
  signal,
} from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { normalizeAppError } from './core/errors/app-error';
import { AppError, ConnectionStatus } from './core/models/contracts';
import { SapClientService } from './core/services/sap-client.service';
import { ButtonModule } from 'primeng/button';
import { TagModule } from 'primeng/tag';

@Component({
  selector: 'app-root',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, ButtonModule, TagModule],
  templateUrl: './app.html',
  styleUrl: './app.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App implements OnDestroy {
  private readonly sapClient = inject(SapClientService);
  readonly theme = signal<'light' | 'dark'>('light');
  readonly connection = signal<ConnectionStatus | null>(null);
  readonly modeError = signal<AppError | null>(null);
  private readonly connectionMonitor: ReturnType<typeof setInterval>;
  private monitoring = false;
  readonly themeLabel = computed(() =>
    this.theme() === 'light' ? 'Switch to dark theme' : 'Switch to light theme',
  );

  constructor() {
    document.documentElement.dataset['theme'] = this.theme();
    this.connectionMonitor = setInterval(() => void this.refreshLiveConnection(), 3000);
    void this.refreshLiveConnection();
  }

  ngOnDestroy(): void {
    clearInterval(this.connectionMonitor);
  }

  toggleTheme(): void {
    this.theme.update((theme) => (theme === 'light' ? 'dark' : 'light'));
    document.documentElement.dataset['theme'] = this.theme();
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
