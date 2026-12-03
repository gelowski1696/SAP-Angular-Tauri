import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import {
  AbstractControl,
  FormControl,
  ReactiveFormsModule,
  ValidationErrors,
  ValidatorFn,
  Validators,
} from '@angular/forms';
import { normalizeAppError } from '../../core/errors/app-error';
import { AppError, ItemDraft, ItemRecord } from '../../core/models/contracts';
import { SapClientService } from '../../core/services/sap-client.service';
import { ButtonModule } from 'primeng/button';
import { InputTextModule } from 'primeng/inputtext';
import { SkeletonModule } from 'primeng/skeleton';
import { TagModule } from 'primeng/tag';

const MAX_ITEM_CODE_LENGTH = 50;
function noControlCharacters(control: AbstractControl<string>): ValidationErrors | null {
  return [...control.value].some((character) => /\p{Cc}/u.test(character))
    ? { controlCharacter: true }
    : null;
}

function maxUnicodeScalarLength(maxLength: number): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null =>
    [...String(control.value ?? '')].length > maxLength
      ? { maxUnicodeScalarLength: { requiredLength: maxLength } }
      : null;
}

@Component({
  selector: 'app-item-lookup',
  imports: [ReactiveFormsModule, ButtonModule, InputTextModule, SkeletonModule, TagModule],
  templateUrl: './item-lookup.component.html',
  styleUrl: './item-lookup.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ItemLookupComponent {
  private readonly sapClient = inject(SapClientService);
  private activeRequest = 0;
  readonly itemCode = new FormControl('', {
    nonNullable: true,
    validators: [
      Validators.required,
      maxUnicodeScalarLength(MAX_ITEM_CODE_LENGTH),
      noControlCharacters,
    ],
  });
  readonly loading = signal(false);
  readonly item = signal<ItemRecord | null>(null);
  readonly error = signal<AppError | null>(null);
  readonly searchedCode = signal<string | null>(null);
  readonly hasResult = computed(() => this.item() !== null);
  readonly canWrite = computed(() => this.sapClient.connection?.()?.crudAuthorized ?? false);
  readonly editing = signal<'create' | 'update' | null>(null);
  readonly notice = signal<string | null>(null);
  readonly confirmRemoval = signal(false);
  readonly itemName = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.maxLength(200)],
  });
  readonly itemGroup = new FormControl(0, { nonNullable: true, validators: [Validators.min(0)] });
  readonly manufacturerCode = new FormControl(-1, {
    nonNullable: true,
    validators: [Validators.min(-1)],
  });
  readonly inventoryItem = new FormControl(true, { nonNullable: true });
  readonly salesItem = new FormControl(true, { nonNullable: true });
  readonly purchaseItem = new FormControl(true, { nonNullable: true });
  constructor() {
    effect(() => {
      this.sapClient.modeGeneration?.();
      this.clear();
    });
  }
  async submit(event?: Event): Promise<void> {
    event?.preventDefault();
    if (this.loading()) return;
    const normalized = this.itemCode.value.trim();
    this.itemCode.setValue(normalized);
    this.itemCode.markAsTouched();
    if (this.itemCode.invalid) {
      this.item.set(null);
      this.error.set({ code: 'INVALID_INPUT', message: this.validationMessage() });
      return;
    }
    const requestId = ++this.activeRequest;
    const generation = this.sapClient.modeGeneration?.() ?? 0;
    this.loading.set(true);
    this.item.set(null);
    this.error.set(null);
    this.searchedCode.set(normalized);
    try {
      const item = await this.sapClient.getItemByCode(normalized);
      if (
        requestId === this.activeRequest &&
        generation === (this.sapClient.modeGeneration?.() ?? 0)
      ) {
        this.item.set(item);
        this.editing.set(null);
        this.notice.set(null);
      }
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
  clear(): void {
    this.activeRequest += 1;
    this.itemCode.reset('');
    this.loading.set(false);
    this.item.set(null);
    this.error.set(null);
    this.searchedCode.set(null);
    this.editing.set(null);
    this.notice.set(null);
    this.confirmRemoval.set(false);
  }
  newItem(): void {
    if (!this.canWrite()) return;
    this.clear();
    this.editing.set('create');
  }
  editItem(): void {
    const current = this.item();
    if (!current || !this.canWrite()) return;
    this.itemName.setValue(current.itemName);
    this.itemGroup.setValue(Number(current.itemGroup));
    this.manufacturerCode.setValue(current.manufacturerCode);
    this.inventoryItem.setValue(current.inventoryItem);
    this.salesItem.setValue(current.salesItem);
    this.purchaseItem.setValue(current.purchaseItem);
    this.editing.set('update');
    this.confirmRemoval.set(false);
  }
  async saveItem(): Promise<void> {
    if (!this.canWrite() || !this.editing() || this.loading()) return;
    const code = this.itemCode.value.trim();
    this.itemCode.setValue(code);
    this.itemCode.markAsTouched();
    this.itemName.markAsTouched();
    if (
      this.itemCode.invalid ||
      this.itemName.invalid ||
      this.itemGroup.invalid ||
      this.manufacturerCode.invalid
    ) {
      this.error.set({
        code: 'INVALID_INPUT',
        message: 'Enter a valid item code, name, and group.',
      });
      return;
    }
    const draft: ItemDraft = {
      itemCode: code,
      itemName: this.itemName.value.trim(),
      itemGroup: this.itemGroup.value,
      manufacturerCode: this.manufacturerCode.value,
      inventoryItem: this.inventoryItem.value,
      salesItem: this.salesItem.value,
      purchaseItem: this.purchaseItem.value,
    };
    const generation = this.sapClient.modeGeneration();
    const requestId = ++this.activeRequest;
    this.loading.set(true);
    this.error.set(null);
    try {
      if (this.editing() === 'create') await this.sapClient.createItem(draft);
      else await this.sapClient.updateItem(draft);
      if (generation !== this.sapClient.modeGeneration() || requestId !== this.activeRequest)
        return;
      this.editing.set(null);
      this.notice.set('Item saved.');
      this.item.set(null);
      const refreshed = await this.sapClient.getItemByCode(code);
      if (generation === this.sapClient.modeGeneration() && requestId === this.activeRequest)
        this.item.set(refreshed);
    } catch (error: unknown) {
      if (generation === this.sapClient.modeGeneration() && requestId === this.activeRequest)
        this.error.set(normalizeAppError(error));
    } finally {
      if (generation === this.sapClient.modeGeneration() && requestId === this.activeRequest)
        this.loading.set(false);
    }
  }
  async removeItem(): Promise<void> {
    if (!this.canWrite() || !this.item() || this.loading()) return;
    if (!this.confirmRemoval()) {
      this.confirmRemoval.set(true);
      return;
    }
    const generation = this.sapClient.modeGeneration();
    const requestId = ++this.activeRequest;
    this.loading.set(true);
    this.error.set(null);
    try {
      await this.sapClient.removeItem(this.item()!.itemCode);
      if (generation !== this.sapClient.modeGeneration() || requestId !== this.activeRequest)
        return;
      this.item.set(null);
      this.editing.set(null);
      this.confirmRemoval.set(false);
      this.notice.set('Item removed.');
    } catch (error: unknown) {
      if (generation === this.sapClient.modeGeneration() && requestId === this.activeRequest)
        this.error.set(normalizeAppError(error));
    } finally {
      if (generation === this.sapClient.modeGeneration() && requestId === this.activeRequest)
        this.loading.set(false);
    }
  }
  validationMessage(): string {
    if (this.itemCode.hasError('required')) return 'Enter an item code.';
    if (this.itemCode.hasError('maxUnicodeScalarLength'))
      return `Item code must be ${MAX_ITEM_CODE_LENGTH} characters or fewer.`;
    if (this.itemCode.hasError('controlCharacter'))
      return 'Item code cannot contain control characters.';
    return 'The item code is invalid.';
  }
}
