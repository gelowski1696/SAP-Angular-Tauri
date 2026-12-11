import { Injectable, signal } from '@angular/core';
import { invoke } from '@tauri-apps/api/core';
import { normalizeAppError } from '../errors/app-error';
import {
  AppInfo,
  CompanyInfo,
  ConnectionStatus,
  ConnectionTestResult,
  Diagnostics,
  ItemLookupRequest,
  ItemRecord,
  ItemCatalogPage,
  ItemCatalogRequest,
  ItemDraft,
  ReportDefinition,
  ReportQueryPlan,
  CompiledReportQuery,
  ReportQueryPage,
  SalesOrder,
  SalesOrderDraft,
  OrderKeyRequest,
  OrderUpdateRequest,
} from '../models/contracts';

export const TAURI_COMMANDS = {
  appInfo: 'get_app_info',
  connectionStatus: 'get_connection_status',
  companyInfo: 'get_company_info',
  itemByCode: 'get_item_by_code',
  listItems: 'list_items',
  compileReportQuery: 'compile_report_query',
  executeReportQuery: 'execute_report_query',
  listReportDefinitions: 'list_report_definitions',
  saveReportDefinition: 'save_report_definition',
  deleteReportDefinition: 'delete_report_definition',
  createItem: 'create_item',
  updateItem: 'update_item',
  removeItem: 'remove_item',
  salesOrder: 'get_sales_order',
  createSalesOrder: 'create_sales_order',
  updateSalesOrder: 'update_sales_order',
  cancelSalesOrder: 'cancel_sales_order',
  diagnostics: 'get_diagnostics',
  testConnection: 'test_connection',
} as const;

@Injectable({ providedIn: 'root' })
export class SapClientService {
  readonly modeGeneration = signal(0);
  readonly connection = signal<ConnectionStatus | null>(null);
  getAppInfo(): Promise<AppInfo> {
    return this.call<AppInfo>(TAURI_COMMANDS.appInfo);
  }
  getConnectionStatus(): Promise<ConnectionStatus> {
    return this.call<ConnectionStatus>(TAURI_COMMANDS.connectionStatus);
  }
  getCompanyInfo(): Promise<CompanyInfo> {
    return this.readWithBusyRetry<CompanyInfo>(TAURI_COMMANDS.companyInfo, {});
  }
  getItemByCode(itemCode: string): Promise<ItemRecord> {
    const request: ItemLookupRequest = { itemCode };
    return this.readWithBusyRetry<ItemRecord>(TAURI_COMMANDS.itemByCode, { request });
  }
  listItems(request: ItemCatalogRequest): Promise<ItemCatalogPage> {
    return this.readWithBusyRetry<ItemCatalogPage>(TAURI_COMMANDS.listItems, { request });
  }
  compileReportQuery(plan: ReportQueryPlan): Promise<CompiledReportQuery> {
    return this.readWithBusyRetry<CompiledReportQuery>(TAURI_COMMANDS.compileReportQuery, { plan });
  }
  executeReportQuery(
    plan: ReportQueryPlan,
    page: number,
    pageSize: 15 | 30,
  ): Promise<ReportQueryPage> {
    return this.readWithBusyRetry<ReportQueryPage>(TAURI_COMMANDS.executeReportQuery, {
      plan,
      page,
      pageSize,
    });
  }
  listReportDefinitions(): Promise<ReportDefinition[]> {
    return this.readWithBusyRetry<ReportDefinition[]>(TAURI_COMMANDS.listReportDefinitions, {});
  }
  saveReportDefinition(definition: ReportDefinition): Promise<ReportDefinition> {
    return this.call<ReportDefinition>(TAURI_COMMANDS.saveReportDefinition, { definition });
  }
  deleteReportDefinition(id: string): Promise<boolean> {
    return this.call<boolean>(TAURI_COMMANDS.deleteReportDefinition, { request: { id } });
  }
  createItem(request: ItemDraft): Promise<string> {
    return this.call<string>(TAURI_COMMANDS.createItem, { request });
  }
  updateItem(request: ItemDraft): Promise<boolean> {
    return this.call<boolean>(TAURI_COMMANDS.updateItem, { request });
  }
  removeItem(itemCode: string): Promise<boolean> {
    return this.call<boolean>(TAURI_COMMANDS.removeItem, { request: { itemCode } });
  }
  getSalesOrder(docEntry: number): Promise<SalesOrder> {
    const request: OrderKeyRequest = { docEntry };
    return this.readWithBusyRetry<SalesOrder>(TAURI_COMMANDS.salesOrder, { request });
  }
  createSalesOrder(request: SalesOrderDraft): Promise<number> {
    return this.call<number>(TAURI_COMMANDS.createSalesOrder, { request });
  }
  updateSalesOrder(request: OrderUpdateRequest): Promise<boolean> {
    return this.call<boolean>(TAURI_COMMANDS.updateSalesOrder, { request });
  }
  cancelSalesOrder(docEntry: number): Promise<boolean> {
    const request: OrderKeyRequest = { docEntry };
    return this.call<boolean>(TAURI_COMMANDS.cancelSalesOrder, { request });
  }
  getDiagnostics(): Promise<Diagnostics> {
    return this.call<Diagnostics>(TAURI_COMMANDS.diagnostics);
  }
  testConnection(): Promise<ConnectionTestResult> {
    return this.call<ConnectionTestResult>(TAURI_COMMANDS.testConnection);
  }
  private async call<T>(command: string, args?: Record<string, unknown>): Promise<T> {
    try {
      return await invoke<T>(command, args);
    } catch (error: unknown) {
      throw normalizeAppError(error);
    }
  }

  private async readWithBusyRetry<T>(command: string, args: Record<string, unknown>): Promise<T> {
    for (let attempt = 0; ; attempt++) {
      try {
        return await this.call<T>(command, args);
      } catch (error: unknown) {
        const normalized = normalizeAppError(error);
        if (normalized.code !== 'BUSY' || attempt >= 2) throw normalized;
        await new Promise((resolve) => setTimeout(resolve, 150 * (attempt + 1)));
      }
    }
  }
}
