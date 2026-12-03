import {
  ChangeDetectionStrategy,
  Component,
  OnDestroy,
  effect,
  inject,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { SkeletonModule } from 'primeng/skeleton';
import { TagModule } from 'primeng/tag';
import { normalizeAppError } from '../../core/errors/app-error';
import { AppError, CompanyInfo } from '../../core/models/contracts';
import { SapClientService } from '../../core/services/sap-client.service';

@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, SkeletonModule, TagModule],
  templateUrl: './dashboard.component.html',
  styleUrl: './dashboard.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardComponent implements OnDestroy {
  private readonly sapClient = inject(SapClientService);
  readonly connection = this.sapClient.connection;
  readonly loading = signal(false);
  readonly company = signal<CompanyInfo | null>(null);
  readonly error = signal<AppError | null>(null);
  private activeLoad = 0;
  private sessionKey: string | null = null;

  constructor() {
    effect(() => {
      const status = this.connection();
      const key = status?.connected
        ? `${status.hostInstance ?? ''}:${status.sessionGeneration ?? ''}`
        : null;
      if (key === this.sessionKey) return;
      this.sessionKey = key;
      const load = ++this.activeLoad;
      this.company.set(null);
      this.error.set(null);
      this.loading.set(key !== null);
      if (key !== null) void this.loadCompany(key, load);
    });
  }

  ngOnDestroy(): void {
    this.activeLoad += 1;
  }

  retry(): void {
    if (!this.sessionKey) return;
    const load = ++this.activeLoad;
    this.error.set(null);
    this.loading.set(true);
    void this.loadCompany(this.sessionKey, load);
  }

  private async loadCompany(key: string, load: number): Promise<void> {
    for (let attempt = 0; attempt < 3; attempt++) {
      try {
        const company = await this.sapClient.getCompanyInfo();
        if (this.current(key, load)) this.company.set(company);
        break;
      } catch (error: unknown) {
        const normalized = normalizeAppError(error);
        if (normalized.code === 'BUSY' && attempt < 2 && this.current(key, load)) {
          await new Promise((resolve) => setTimeout(resolve, 150 * (attempt + 1)));
          continue;
        }
        if (this.current(key, load)) this.error.set(normalized);
        break;
      }
    }
    if (this.current(key, load)) this.loading.set(false);
  }

  private current(key: string, load: number): boolean {
    return this.sessionKey === key && this.activeLoad === load;
  }
}
