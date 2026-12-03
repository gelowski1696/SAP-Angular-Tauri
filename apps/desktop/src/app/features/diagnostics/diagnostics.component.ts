import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, effect, inject, signal } from '@angular/core';
import { normalizeAppError } from '../../core/errors/app-error';
import { AppError, ConnectionTestResult, Diagnostics } from '../../core/models/contracts';
import { SapClientService } from '../../core/services/sap-client.service';
import { ButtonModule } from 'primeng/button';
import { SkeletonModule } from 'primeng/skeleton';
import { TagModule } from 'primeng/tag';

@Component({
  selector: 'app-diagnostics',
  imports: [DatePipe, ButtonModule, SkeletonModule, TagModule],
  templateUrl: './diagnostics.component.html',
  styleUrl: './diagnostics.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DiagnosticsComponent implements OnInit {
  private readonly sapClient = inject(SapClientService);
  readonly loading = signal(true);
  readonly testing = signal(false);
  readonly diagnostics = signal<Diagnostics | null>(null);
  readonly testResult = signal<ConnectionTestResult | null>(null);
  readonly error = signal<AppError | null>(null);
  private initialized = false;
  private activeRequest = 0;
  constructor() {
    effect(() => {
      this.sapClient.modeGeneration?.();
      this.testResult.set(null);
      this.testing.set(false);
      if (this.initialized) void this.load();
    });
  }
  ngOnInit(): void {
    this.initialized = true;
    void this.load();
  }
  async load(): Promise<void> {
    const requestId = ++this.activeRequest;
    const generation = this.sapClient.modeGeneration?.() ?? 0;
    this.loading.set(true);
    this.error.set(null);
    this.diagnostics.set(null);
    try {
      const diagnostics = await this.sapClient.getDiagnostics();
      if (
        requestId === this.activeRequest &&
        generation === (this.sapClient.modeGeneration?.() ?? 0)
      )
        this.diagnostics.set(diagnostics);
    } catch (error: unknown) {
      if (
        requestId === this.activeRequest &&
        generation === (this.sapClient.modeGeneration?.() ?? 0)
      )
        this.error.set(normalizeAppError(error));
    } finally {
      if (
        requestId === this.activeRequest &&
        generation === (this.sapClient.modeGeneration?.() ?? 0)
      )
        this.loading.set(false);
    }
  }
  async runConnectionTest(): Promise<void> {
    if (this.testing()) return;
    const requestId = ++this.activeRequest;
    const generation = this.sapClient.modeGeneration?.() ?? 0;
    this.testing.set(true);
    this.error.set(null);
    try {
      const result = await this.sapClient.testConnection();
      if (
        requestId !== this.activeRequest ||
        generation !== (this.sapClient.modeGeneration?.() ?? 0)
      )
        return;
      const diagnostics = await this.sapClient.getDiagnostics();
      if (
        requestId !== this.activeRequest ||
        generation !== (this.sapClient.modeGeneration?.() ?? 0)
      )
        return;
      this.testResult.set(result);
      this.diagnostics.set(diagnostics);
    } catch (error: unknown) {
      if (
        requestId === this.activeRequest &&
        generation === (this.sapClient.modeGeneration?.() ?? 0)
      )
        this.error.set(normalizeAppError(error));
    } finally {
      if (
        requestId === this.activeRequest &&
        generation === (this.sapClient.modeGeneration?.() ?? 0)
      )
        this.testing.set(false);
    }
  }
}
