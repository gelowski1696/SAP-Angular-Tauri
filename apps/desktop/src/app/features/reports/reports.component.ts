import { ChangeDetectionStrategy, Component, effect, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ButtonModule } from 'primeng/button';
import { SkeletonModule } from 'primeng/skeleton';
import { normalizeAppError } from '../../core/errors/app-error';
import {
  AppError,
  ItemCatalogPage,
  ItemRecord,
  ItemReportField,
  ReportDefinition,
  ReportQueryPlan,
  CompiledReportQuery,
  ReportQueryPage,
} from '../../core/models/contracts';
import { SapClientService } from '../../core/services/sap-client.service';
import { buildReportCsv } from './reports.csv';

const MAX_CSV_ROWS = 300;
const QUERY_FIELDS = [
  { id: 'itemCode', label: 'Item code', kind: 'text' },
  { id: 'itemName', label: 'Item name', kind: 'text' },
  { id: 'groupCode', label: 'Group code', kind: 'number' },
  { id: 'groupName', label: 'Group name', kind: 'text' },
  { id: 'inventoryUom', label: 'Inventory UoM', kind: 'text' },
  { id: 'onHand', label: 'On hand', kind: 'number' },
  { id: 'salesItem', label: 'Sales item', kind: 'boolean' },
  { id: 'purchaseItem', label: 'Purchase item', kind: 'boolean' },
  { id: 'inventoryItem', label: 'Inventory item', kind: 'boolean' },
] as const;
const FIELDS: { id: ItemReportField; label: string }[] = [
  { id: 'itemCode', label: 'Item code' },
  { id: 'itemName', label: 'Item name' },
  { id: 'itemGroup', label: 'Group' },
  { id: 'inventoryUom', label: 'Inventory UoM' },
  { id: 'active', label: 'Active' },
  { id: 'inventoryItem', label: 'Inventory item' },
  { id: 'salesItem', label: 'Sales item' },
  { id: 'purchaseItem', label: 'Purchase item' },
];

function newDefinition(): ReportDefinition {
  return {
    schemaVersion: 1,
    id: crypto.randomUUID(),
    kind: 'data',
    datasetId: 'items',
    title: 'Item report',
    columns: ['itemCode', 'itemName', 'itemGroup', 'active'],
    query: '',
    filterBy: 'all',
    sortBy: 'name',
    descending: false,
    pageSize: 15,
    modifiedAtEpochMs: 0,
  };
}

function newQueryDefinition(): ReportDefinition {
  return {
    ...newDefinition(),
    schemaVersion: 2,
    title: 'Item query',
    columns: [],
    queryPlan: {
      sourceId: 'items',
      columns: ['itemCode', 'itemName', 'groupName', 'onHand'],
      joins: ['itemGroup'],
      filters: [],
      sortBy: 'itemCode',
      descending: false,
      groupBy: [],
      includeCount: false,
      includeOnHandSum: false,
    },
  };
}

@Component({
  selector: 'app-reports',
  imports: [DatePipe, FormsModule, ButtonModule, SkeletonModule],
  templateUrl: './reports.component.html',
  styleUrl: './reports.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReportsComponent {
  private readonly sapClient = inject(SapClientService);
  private requestId = 0;
  private queryCompileId = 0;
  private libraryRequestId = 0;
  private libraryKey = '';
  readonly fields = FIELDS;
  readonly queryFields = QUERY_FIELDS;
  readonly company = signal('');
  readonly library = signal<ReportDefinition[]>([]);
  readonly libraryExpanded = signal(false);
  readonly draft = signal<ReportDefinition>(newDefinition());
  readonly preview = signal<ItemCatalogPage | null>(null);
  readonly compiled = signal<CompiledReportQuery | null>(null);
  readonly queryPreview = signal<ReportQueryPage | null>(null);
  readonly refreshedAt = signal<number | null>(null);
  readonly busy = signal(false);
  readonly error = signal<AppError | null>(null);
  readonly notice = signal('');
  readonly deletePending = signal<string | null>(null);
  readonly connected = () => this.sapClient.connection()?.connected ?? false;
  readonly queryReadAuthorized = () => this.sapClient.connection()?.reportReadAuthorized === true;
  readonly pageCount = () => {
    const preview = this.preview();
    return preview ? Math.max(1, Math.ceil(preview.total / preview.pageSize)) : 1;
  };
  readonly queryPageCount = () => {
    const preview = this.queryPreview();
    return preview ? Math.max(1, Math.ceil(preview.total / preview.pageSize)) : 1;
  };

  constructor() {
    effect(() => {
      const status = this.sapClient.connection();
      const generation = this.sapClient.modeGeneration();
      const key = status?.connected
        ? `${status.hostInstance ?? ''}:${status.sessionGeneration ?? ''}:${generation}`
        : '';
      if (key !== this.libraryKey) {
        this.libraryKey = key;
        this.requestId += 1;
        this.queryCompileId += 1;
        this.libraryRequestId += 1;
        this.preview.set(null);
        this.queryPreview.set(null);
        this.compiled.set(null);
        this.refreshedAt.set(null);
        this.library.set([]);
        this.company.set('');
        this.draft.set(newDefinition());
        this.error.set(null);
        if (key) queueMicrotask(() => void this.loadLibrary());
      }
    });
  }

  private patch(change: Partial<ReportDefinition>): void {
    this.requestId += 1;
    this.queryCompileId += 1;
    this.draft.update((current) => ({ ...current, ...change }));
    this.preview.set(null);
    this.queryPreview.set(null);
    this.compiled.set(null);
    this.refreshedAt.set(null);
    this.notice.set('');
  }

  changeTitle(value: string): void {
    this.patch({ title: value });
  }
  changeQuery(value: string): void {
    this.patch({ query: value });
  }
  changeFilter(value: 'all' | 'code' | 'name'): void {
    this.patch({ filterBy: value });
  }
  changeSort(value: 'code' | 'name'): void {
    this.patch({ sortBy: value });
  }
  changePageSize(value: 15 | 30): void {
    this.patch({ pageSize: value });
  }
  toggleDirection(): void {
    this.patch({ descending: !this.draft().descending });
  }
  toggleField(field: ItemReportField): void {
    const selected = this.draft().columns;
    if (selected.includes(field)) {
      if (selected.length > 1) this.patch({ columns: selected.filter((id) => id !== field) });
    } else {
      this.patch({ columns: [...selected, field] });
    }
  }
  moveField(field: ItemReportField, offset: -1 | 1): void {
    const columns = [...this.draft().columns];
    const index = columns.indexOf(field);
    const next = index + offset;
    if (index < 0 || next < 0 || next >= columns.length) return;
    [columns[index], columns[next]] = [columns[next], columns[index]];
    this.patch({ columns });
  }
  fieldLabel(field: ItemReportField): string {
    return FIELDS.find((item) => item.id === field)?.label ?? field;
  }
  cell(row: ItemRecord, field: ItemReportField): string {
    const value = row[field];
    if (typeof value === 'boolean') return value ? 'Yes' : 'No';
    return value == null || value === '' ? '—' : String(value);
  }

  private patchPlan(change: Partial<ReportQueryPlan>): void {
    const plan = this.draft().queryPlan;
    if (!plan) return;
    const updated = { ...plan, ...change };
    const needsJoin = [
      ...updated.columns,
      ...updated.groupBy,
      ...updated.filters.map((filter) => filter.fieldId),
    ].includes('groupName');
    updated.joins = needsJoin ? ['itemGroup'] : [];
    this.patch({ queryPlan: updated });
  }

  newQueryReport(): void {
    this.requestId += 1;
    this.queryCompileId += 1;
    this.draft.set(newQueryDefinition());
    this.preview.set(null);
    this.queryPreview.set(null);
    this.compiled.set(null);
    this.error.set(null);
    this.notice.set('');
    this.libraryExpanded.set(false);
  }

  toggleQueryField(field: string): void {
    const plan = this.draft().queryPlan;
    if (!plan || plan.groupBy.length) return;
    const columns = plan.columns.includes(field)
      ? plan.columns.filter((selected) => selected !== field)
      : [...plan.columns, field];
    if (!columns.length) return;
    this.patchPlan({ columns, sortBy: columns.includes(plan.sortBy) ? plan.sortBy : columns[0] });
  }

  moveQueryField(field: string, offset: -1 | 1): void {
    const plan = this.draft().queryPlan;
    if (!plan || plan.groupBy.length) return;
    const columns = [...plan.columns];
    const index = columns.indexOf(field);
    const next = index + offset;
    if (index < 0 || next < 0 || next >= columns.length) return;
    [columns[index], columns[next]] = [columns[next], columns[index]];
    this.patchPlan({ columns });
  }

  setQuerySort(field: string): void {
    this.patchPlan({ sortBy: field });
  }

  setQueryGroup(field: string): void {
    const plan = this.draft().queryPlan;
    if (!plan) return;
    if (!field) {
      this.patchPlan({
        groupBy: [],
        columns: ['itemCode', 'itemName', 'groupName'],
        sortBy: 'itemCode',
        includeCount: false,
        includeOnHandSum: false,
      });
    } else {
      this.patchPlan({
        groupBy: [field],
        columns: [field],
        sortBy: field,
        includeCount: true,
        includeOnHandSum: false,
      });
    }
  }

  toggleQueryDirection(): void {
    const plan = this.draft().queryPlan;
    if (plan) this.patchPlan({ descending: !plan.descending });
  }

  toggleOnHandSum(): void {
    const plan = this.draft().queryPlan;
    if (plan && plan.groupBy.length) this.patchPlan({ includeOnHandSum: !plan.includeOnHandSum });
  }

  addQueryFilter(): void {
    const plan = this.draft().queryPlan;
    if (plan && plan.filters.length < 6)
      this.patchPlan({
        filters: [...plan.filters, { fieldId: 'itemCode', comparison: 'eq', value: '' }],
      });
  }

  updateQueryFilter(index: number, change: Partial<ReportQueryPlan['filters'][number]>): void {
    const plan = this.draft().queryPlan;
    if (!plan) return;
    const filters = plan.filters.map((filter, current) =>
      current === index ? { ...filter, ...change } : filter,
    );
    if (change.fieldId) filters[index].comparison = 'eq';
    this.patchPlan({ filters });
  }

  removeQueryFilter(index: number): void {
    const plan = this.draft().queryPlan;
    if (plan) this.patchPlan({ filters: plan.filters.filter((_, current) => current !== index) });
  }

  queryFieldKind(field: string): string {
    return QUERY_FIELDS.find((entry) => entry.id === field)?.kind ?? 'text';
  }

  queryFieldLabel(field: string): string {
    if (field === 'rowCount') return 'Row count';
    if (field === 'onHandTotal') return 'On-hand total';
    return QUERY_FIELDS.find((entry) => entry.id === field)?.label ?? field;
  }

  queryDisplayFields(): string[] {
    const plan = this.draft().queryPlan;
    if (!plan) return [];
    return [
      ...plan.columns,
      ...(plan.includeCount ? ['rowCount'] : []),
      ...(plan.includeOnHandSum ? ['onHandTotal'] : []),
    ];
  }

  isQueryNumeric(field: string): boolean {
    return ['groupCode', 'onHand', 'rowCount', 'onHandTotal'].includes(field);
  }

  queryCell(value: string | null, field: string): string {
    if (value == null || value === '') return '—';
    if (['salesItem', 'purchaseItem', 'inventoryItem'].includes(field)) {
      if (value === 'Y') return 'Yes';
      if (value === 'N') return 'No';
    }
    return value;
  }

  async runQuery(page = 1): Promise<void> {
    const plan = this.draft().queryPlan;
    if (!plan || !this.connected() || !this.queryReadAuthorized() || this.busy()) return;
    const request = ++this.requestId;
    const generation = this.sapClient.modeGeneration();
    this.busy.set(true);
    this.error.set(null);
    this.notice.set('');
    this.queryPreview.set(null);
    try {
      const result = await this.sapClient.executeReportQuery(plan, page, this.draft().pageSize);
      if (request !== this.requestId || generation !== this.sapClient.modeGeneration()) return;
      this.queryPreview.set(result);
      this.refreshedAt.set(Date.now());
    } catch (error: unknown) {
      if (request === this.requestId && generation === this.sapClient.modeGeneration())
        this.error.set(normalizeAppError(error));
    } finally {
      this.busy.set(false);
    }
  }

  async checkQuery(): Promise<void> {
    const plan = this.draft().queryPlan;
    if (!plan || !this.connected() || this.busy()) return;
    const generation = this.sapClient.modeGeneration();
    const request = ++this.queryCompileId;
    this.busy.set(true);
    this.error.set(null);
    this.compiled.set(null);
    try {
      const result = await this.sapClient.compileReportQuery(plan);
      if (request === this.queryCompileId && generation === this.sapClient.modeGeneration()) {
        this.compiled.set(result);
        this.notice.set('Query validated by the SAP host.');
      }
    } catch (error: unknown) {
      if (request === this.queryCompileId && generation === this.sapClient.modeGeneration())
        this.error.set(normalizeAppError(error));
    } finally {
      this.busy.set(false);
    }
  }

  newReport(): void {
    this.requestId += 1;
    this.queryCompileId += 1;
    this.draft.set(newDefinition());
    this.preview.set(null);
    this.queryPreview.set(null);
    this.compiled.set(null);
    this.error.set(null);
    this.notice.set('');
    this.deletePending.set(null);
    this.libraryExpanded.set(false);
  }
  openReport(definition: ReportDefinition): void {
    this.requestId += 1;
    this.queryCompileId += 1;
    this.draft.set({
      ...definition,
      columns: [...definition.columns],
      queryPlan: definition.queryPlan
        ? {
            ...definition.queryPlan,
            columns: [...definition.queryPlan.columns],
            joins: [...definition.queryPlan.joins],
            filters: definition.queryPlan.filters.map((filter) => ({ ...filter })),
            groupBy: [...definition.queryPlan.groupBy],
          }
        : undefined,
    });
    this.preview.set(null);
    this.queryPreview.set(null);
    this.compiled.set(null);
    this.error.set(null);
    this.notice.set('');
    this.deletePending.set(null);
    this.libraryExpanded.set(false);
  }
  duplicateReport(definition: ReportDefinition): void {
    this.requestId += 1;
    this.queryCompileId += 1;
    this.draft.set({
      ...definition,
      id: crypto.randomUUID(),
      title: `${definition.title} copy`.slice(0, 80),
      columns: [...definition.columns],
      queryPlan: definition.queryPlan
        ? {
            ...definition.queryPlan,
            columns: [...definition.queryPlan.columns],
            joins: [...definition.queryPlan.joins],
            filters: definition.queryPlan.filters.map((filter) => ({ ...filter })),
            groupBy: [...definition.queryPlan.groupBy],
          }
        : undefined,
      modifiedAtEpochMs: 0,
    });
    this.preview.set(null);
    this.queryPreview.set(null);
    this.error.set(null);
    this.notice.set('Copy the report, then save it.');
  }

  async loadLibrary(): Promise<void> {
    const request = ++this.libraryRequestId;
    const generation = this.sapClient.modeGeneration();
    try {
      const company = await this.sapClient.getCompanyInfo();
      const library = await this.sapClient.listReportDefinitions();
      const verifiedCompany = await this.sapClient.getCompanyInfo();
      if (company.databaseName !== verifiedCompany.databaseName)
        throw { code: 'SESSION_INVALIDATED', message: 'The SAP company changed. Reload reports.' };
      if (request === this.libraryRequestId && generation === this.sapClient.modeGeneration()) {
        this.company.set(company.databaseName);
        this.library.set([...library].sort((a, b) => b.modifiedAtEpochMs - a.modifiedAtEpochMs));
        this.error.set(null);
      }
    } catch (error: unknown) {
      if (request === this.libraryRequestId && generation === this.sapClient.modeGeneration())
        this.error.set(normalizeAppError(error));
    }
  }

  async save(): Promise<void> {
    if (!this.connected() || this.busy()) return;
    const draft = { ...this.draft(), title: this.draft().title.trim() };
    if (
      !draft.title ||
      draft.title.length > 80 ||
      (!draft.queryPlan && draft.columns.length === 0)
    ) {
      this.error.set({ code: 'INVALID_INPUT', message: 'Enter a report name and select a field.' });
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    const generation = this.sapClient.modeGeneration();
    try {
      const saved = await this.sapClient.saveReportDefinition(draft);
      if (generation !== this.sapClient.modeGeneration()) return;
      this.draft.set(saved);
      this.notice.set('Report saved.');
      await this.loadLibrary();
    } catch (error: unknown) {
      if (generation === this.sapClient.modeGeneration()) this.error.set(normalizeAppError(error));
    } finally {
      this.busy.set(false);
    }
  }

  async deleteReport(definition: ReportDefinition): Promise<void> {
    if (this.deletePending() !== definition.id) {
      this.deletePending.set(definition.id);
      return;
    }
    if (!this.connected() || this.busy()) return;
    this.busy.set(true);
    try {
      await this.sapClient.deleteReportDefinition(definition.id);
      if (this.draft().id === definition.id) this.newReport();
      this.deletePending.set(null);
      await this.loadLibrary();
      this.notice.set('Report deleted.');
    } catch (error: unknown) {
      this.error.set(normalizeAppError(error));
    } finally {
      this.busy.set(false);
    }
  }

  async run(page = 1, refresh = false): Promise<void> {
    if (!this.connected() || this.busy() || this.draft().queryPlan) return;
    const request = ++this.requestId;
    const generation = this.sapClient.modeGeneration();
    const draft = this.draft();
    this.busy.set(true);
    this.error.set(null);
    this.preview.set(null);
    try {
      const result = await this.sapClient.listItems({
        query: draft.query.trim(),
        filterBy: draft.filterBy,
        sortBy: draft.sortBy,
        descending: draft.descending,
        page,
        pageSize: draft.pageSize,
        refresh,
      });
      if (request !== this.requestId || generation !== this.sapClient.modeGeneration()) return;
      this.preview.set(result);
      this.refreshedAt.set(Date.now());
    } catch (error: unknown) {
      if (request === this.requestId && generation === this.sapClient.modeGeneration())
        this.error.set(normalizeAppError(error));
    } finally {
      this.busy.set(false);
    }
  }

  async exportCsv(): Promise<void> {
    const preview = this.preview();
    if (!preview || this.busy()) return;
    if (preview.total > MAX_CSV_ROWS) {
      this.error.set({
        code: 'INVALID_INPUT',
        message: `Narrow the search to ${MAX_CSV_ROWS} rows or fewer before exporting.`,
      });
      return;
    }
    const generation = this.sapClient.modeGeneration();
    const draft = this.draft();
    this.busy.set(true);
    this.error.set(null);
    try {
      const rows: ItemRecord[] = [];
      const pages = Math.ceil(preview.total / draft.pageSize);
      for (let page = 1; page <= pages; page++) {
        const result =
          page === preview.page
            ? preview
            : await this.sapClient.listItems({
                query: draft.query.trim(),
                filterBy: draft.filterBy,
                sortBy: draft.sortBy,
                descending: draft.descending,
                page,
                pageSize: draft.pageSize,
                refresh: false,
              });
        if (generation !== this.sapClient.modeGeneration() || result.total !== preview.total)
          throw { code: 'SESSION_INVALIDATED', message: 'Refresh the report before exporting.' };
        rows.push(...result.items);
      }
      if (rows.length !== preview.total)
        throw { code: 'SESSION_INVALIDATED', message: 'Refresh the report before exporting.' };
      const csv = buildReportCsv(draft.columns, rows, (field) => this.fieldLabel(field));
      const blob = new Blob([csv], { type: 'text/csv;charset=utf-8' });
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement('a');
      anchor.href = url;
      anchor.download = `${draft.title.replace(/[^a-zA-Z0-9_-]+/g, '-') || 'item-report'}.csv`;
      document.body.append(anchor);
      anchor.click();
      anchor.remove();
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
      this.notice.set(`Exported ${rows.length} rows.`);
    } catch (error: unknown) {
      this.error.set(normalizeAppError(error));
    } finally {
      this.busy.set(false);
    }
  }
}
