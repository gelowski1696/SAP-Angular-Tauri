import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { normalizeAppError } from '../../core/errors/app-error';
import {
  AppError,
  SalesOrder,
  SalesOrderDraft,
  SalesOrderLineDraft,
} from '../../core/models/contracts';
import { SapClientService } from '../../core/services/sap-client.service';
import { parsePosOrderJson } from './pos-order-import';
import { ButtonModule } from 'primeng/button';
import { InputTextModule } from 'primeng/inputtext';
import { SkeletonModule } from 'primeng/skeleton';
import { TagModule } from 'primeng/tag';

@Component({
  selector: 'app-sales-orders',
  imports: [ReactiveFormsModule, ButtonModule, InputTextModule, SkeletonModule, TagModule],
  templateUrl: './sales-orders.component.html',
  styleUrl: './sales-orders.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SalesOrdersComponent {
  private readonly sapClient = inject(SapClientService);
  private requestId = 0;
  private readonly importedReferences = new Set<string>();
  readonly canRead = computed(
    () => this.sapClient.connection?.()?.salesOrderReadAuthorized ?? false,
  );
  readonly canWrite = computed(() => this.sapClient.connection?.()?.salesOrderAuthorized ?? false);
  readonly canModify = computed(
    () => this.sapClient.connection?.()?.salesOrderModifyAuthorized ?? false,
  );
  readonly testScope = computed(() => {
    const status = this.sapClient.connection?.();
    return status?.salesOrderAuthorized &&
      status.salesOrderCustomerCode &&
      status.salesOrderItemCode
      ? { customerCode: status.salesOrderCustomerCode, itemCode: status.salesOrderItemCode }
      : null;
  });
  readonly docEntry = new FormControl<number | null>(null, {
    validators: [Validators.required, Validators.min(1)],
  });
  readonly customerCode = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.maxLength(15)],
  });
  readonly dueDate = new FormControl('', { nonNullable: true, validators: [Validators.required] });
  readonly lineItemCode = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required],
  });
  readonly lineQuantity = new FormControl<number | null>(1, {
    validators: [Validators.required, Validators.min(0.000001)],
  });
  readonly lines = signal<SalesOrderLineDraft[]>([]);
  readonly order = signal<SalesOrder | null>(null);
  readonly creating = signal(false);
  readonly loading = signal(false);
  readonly error = signal<AppError | null>(null);
  readonly notice = signal<string | null>(null);
  readonly confirmCancel = signal(false);
  readonly importVisible = signal(false);
  readonly importJson = new FormControl('', { nonNullable: true });
  readonly importDraft = signal<SalesOrderDraft | null>(null);
  readonly importAttempted = signal(false);

  constructor() {
    effect(() => {
      this.sapClient.modeGeneration?.();
      this.reset();
    });
  }

  reset(): void {
    this.requestId += 1;
    this.docEntry.reset(null);
    this.customerCode.reset('');
    this.dueDate.reset('');
    this.lineItemCode.reset('');
    this.lineQuantity.reset(1);
    this.lines.set([]);
    this.order.set(null);
    this.creating.set(false);
    this.loading.set(false);
    this.error.set(null);
    this.notice.set(null);
    this.confirmCancel.set(false);
    this.importVisible.set(false);
    this.importJson.reset('');
    this.importDraft.set(null);
    this.importAttempted.set(false);
  }

  newOrder(): void {
    if (!this.canWrite()) return;
    this.reset();
    this.creating.set(true);
    const scope = this.testScope();
    if (scope) {
      this.customerCode.setValue(scope.customerCode);
      this.lineItemCode.setValue(scope.itemCode);
      this.lineQuantity.setValue(1);
    }
  }

  loadPosOrder(): void {
    if (!this.canWrite() || this.loading()) return;
    try {
      const draft = parsePosOrderJson(this.importJson.value);
      if (this.importedReferences.has(draft.externalReference!)) {
        throw new Error('This POS reference was already imported in this companion session.');
      }
      this.newOrder();
      this.importDraft.set(draft);
      this.customerCode.setValue(draft.cardCode);
      this.dueDate.setValue(draft.dueDate);
      this.lines.set(draft.lines);
      this.importVisible.set(false);
      this.error.set(null);
    } catch (error) {
      this.error.set({
        code: 'INVALID_INPUT',
        message: error instanceof Error ? error.message : 'Invalid POS order.',
      });
    }
  }

  async lookup(event?: Event): Promise<void> {
    event?.preventDefault();
    if (!this.canRead() || this.loading()) return;
    const entry = Number(this.docEntry.value);
    if (!Number.isSafeInteger(entry) || entry <= 0) {
      this.error.set({ code: 'INVALID_INPUT', message: 'Enter a valid DocEntry.' });
      return;
    }
    const currentRequest = ++this.requestId;
    const generation = this.sapClient.modeGeneration?.() ?? 0;
    this.loading.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      const order = await this.sapClient.getSalesOrder(entry);
      if (this.current(currentRequest, generation)) this.showOrder(order);
    } catch (error: unknown) {
      if (this.current(currentRequest, generation)) this.error.set(normalizeAppError(error));
    } finally {
      if (this.current(currentRequest, generation)) this.loading.set(false);
    }
  }

  addLine(event?: Event): void {
    event?.preventDefault();
    if (!this.canWrite() || !this.creating() || this.loading() || this.importDraft()) return;
    const itemCode = this.lineItemCode.value.trim();
    const quantity = Number(this.lineQuantity.value);
    const scope = this.testScope();
    if (scope && (itemCode !== scope.itemCode || quantity !== 1 || this.lines().length > 0)) {
      this.error.set({
        code: 'INVALID_INPUT',
        message: 'This test allows one line with the approved item and quantity 1.',
      });
      return;
    }
    if (!itemCode || [...itemCode].length > 50 || !Number.isFinite(quantity) || quantity <= 0) {
      this.error.set({
        code: 'INVALID_INPUT',
        message: 'Enter an item code and a positive quantity.',
      });
      return;
    }
    if (this.lines().length >= 100) {
      this.error.set({
        code: 'INVALID_INPUT',
        message: 'An order can contain at most 100 lines here.',
      });
      return;
    }
    this.lines.update((rows) => [...rows, { itemCode, quantity }]);
    this.lineItemCode.reset('');
    this.lineQuantity.reset(1);
    if (scope) this.lineItemCode.setValue(scope.itemCode);
    this.error.set(null);
  }

  removeLine(index: number): void {
    if (!this.canWrite() || !this.creating() || this.loading() || this.importDraft()) return;
    this.lines.update((rows) => rows.filter((_, rowIndex) => rowIndex !== index));
  }

  async saveNew(): Promise<void> {
    if (!this.canWrite() || !this.creating() || this.loading() || this.importAttempted()) return;
    const cardCode = this.customerCode.value.trim();
    const dueDate = this.dueDate.value;
    if (
      !cardCode ||
      cardCode.length > 15 ||
      !/^\d{4}-\d{2}-\d{2}$/.test(dueDate) ||
      !this.lines().length ||
      (this.testScope() !== null && cardCode !== this.testScope()!.customerCode)
    ) {
      this.error.set({
        code: 'INVALID_INPUT',
        message: 'Enter a customer, due date, and at least one line.',
      });
      return;
    }
    const currentRequest = ++this.requestId;
    const generation = this.sapClient.modeGeneration?.() ?? 0;
    this.loading.set(true);
    this.error.set(null);
    try {
      const imported = this.importDraft();
      if (imported) {
        this.importAttempted.set(true);
        this.importedReferences.add(imported.externalReference!);
      }
      const entry = await this.sapClient.createSalesOrder(
        imported ?? {
          cardCode,
          dueDate,
          lines: this.lines(),
        },
      );
      if (!this.current(currentRequest, generation)) return;
      const order = await this.sapClient.getSalesOrder(entry);
      if (this.current(currentRequest, generation)) {
        this.showOrder(order);
        this.notice.set('Sales order created.');
      }
    } catch (error: unknown) {
      if (this.current(currentRequest, generation)) this.error.set(normalizeAppError(error));
    } finally {
      if (this.current(currentRequest, generation)) this.loading.set(false);
    }
  }

  async updateDueDate(): Promise<void> {
    const current = this.order();
    if (!this.canModify() || !current || current.status !== 'Open' || this.loading()) return;
    if (!/^\d{4}-\d{2}-\d{2}$/.test(this.dueDate.value)) {
      this.error.set({ code: 'INVALID_INPUT', message: 'Enter a valid due date.' });
      return;
    }
    const currentRequest = ++this.requestId;
    const generation = this.sapClient.modeGeneration?.() ?? 0;
    this.loading.set(true);
    this.error.set(null);
    try {
      await this.sapClient.updateSalesOrder({
        docEntry: current.docEntry,
        dueDate: this.dueDate.value,
      });
      if (!this.current(currentRequest, generation)) return;
      const refreshed = await this.sapClient.getSalesOrder(current.docEntry);
      if (this.current(currentRequest, generation)) {
        this.showOrder(refreshed);
        this.notice.set('Due date updated.');
      }
    } catch (error: unknown) {
      if (this.current(currentRequest, generation)) this.error.set(normalizeAppError(error));
    } finally {
      if (this.current(currentRequest, generation)) this.loading.set(false);
    }
  }

  async cancelOrder(): Promise<void> {
    const current = this.order();
    if (!this.canModify() || !current || current.status !== 'Open' || this.loading()) return;
    if (!this.confirmCancel()) {
      this.confirmCancel.set(true);
      return;
    }
    const currentRequest = ++this.requestId;
    const generation = this.sapClient.modeGeneration?.() ?? 0;
    this.loading.set(true);
    this.error.set(null);
    try {
      await this.sapClient.cancelSalesOrder(current.docEntry);
      if (!this.current(currentRequest, generation)) return;
      const refreshed = await this.sapClient.getSalesOrder(current.docEntry);
      if (this.current(currentRequest, generation)) {
        this.showOrder(refreshed);
        this.notice.set('Sales order cancelled.');
      }
    } catch (error: unknown) {
      if (this.current(currentRequest, generation)) this.error.set(normalizeAppError(error));
    } finally {
      if (this.current(currentRequest, generation)) this.loading.set(false);
    }
  }

  private showOrder(order: SalesOrder): void {
    this.importDraft.set(null);
    this.importAttempted.set(false);
    this.order.set(order);
    this.docEntry.setValue(order.docEntry);
    this.customerCode.setValue(order.cardCode);
    this.dueDate.setValue(order.dueDate);
    this.lines.set(order.lines);
    this.creating.set(false);
    this.confirmCancel.set(false);
  }

  private current(request: number, generation: number): boolean {
    return request === this.requestId && generation === (this.sapClient.modeGeneration?.() ?? 0);
  }
}
