using System;
using System.Collections.Generic;
using System.Threading;
using SapHost.Core;

namespace SapHost.Ipc
{
    public interface IIpcBackend
    {
        string RuntimeMode { get; }
        string SessionId { get; }
        long SessionGeneration { get; }
        bool IsSessionCurrent(string sessionId, long generation);
        HostResult<CompanyInfo> GetCompanyInfo();
        HostResult<ItemInfo> GetItem(string itemCode);
        HostResult<ItemCatalogPage> ListItems(string query, string filterBy, string sortBy,
            bool descending, int page, int pageSize, bool refresh);
        HostResult<CompiledReportQuery> CompileReportQuery(ReportQueryDefinition definition);
        HostResult<ReportQueryPage> ExecuteReportQuery(ReportQueryDefinition definition,
            int page, int pageSize);
        HostResult<string> CreateItem(ItemDraft draft);
        HostResult<bool> UpdateItem(ItemDraft draft);
        HostResult<bool> RemoveItem(string itemCode);
        HostResult<SalesOrderInfo> GetSalesOrder(int docEntry);
        HostResult<int> CreateSalesOrder(SalesOrderDraft draft);
        HostResult<bool> UpdateSalesOrderDueDate(int docEntry, DateTime dueDate);
        HostResult<bool> CancelSalesOrder(int docEntry);
        IDictionary<string, object> GetConnectionStatus();
        IDictionary<string, object> GetDiagnostics();
        IDictionary<string, object> TestConnection();
    }

    public sealed class FakeIpcBackend : IIpcBackend
    {
        private readonly object gate = new object();
        private readonly int operationDelayMilliseconds;
        private readonly string sessionId = Guid.NewGuid().ToString("N");
        private long generation = 1;
        private bool valid = true;
        private int activeOperations;
        private int maximumConcurrentOperations;
        private readonly Dictionary<string, ItemDraft> items = new Dictionary<string, ItemDraft>(StringComparer.Ordinal);
        private readonly Dictionary<int, SalesOrderInfo> orders = new Dictionary<int, SalesOrderInfo>();
        private const string FakeAllowedItemCode = "ITEM-001";
        private int nextDocEntry = 1;

        public FakeIpcBackend(int operationDelayMilliseconds = 0)
        {
            this.operationDelayMilliseconds = Math.Max(0, operationDelayMilliseconds);
        }

        public string RuntimeMode => "PHASE3A_FAKE";
        public string SessionId => sessionId;
        public long SessionGeneration => Interlocked.Read(ref generation);
        public int MaximumConcurrentOperations => maximumConcurrentOperations;

        public bool IsSessionCurrent(string candidateSessionId, long candidateGeneration)
        {
            lock (gate)
            {
                return valid &&
                       string.Equals(sessionId, candidateSessionId, StringComparison.Ordinal) &&
                       generation == candidateGeneration;
            }
        }

        public HostResult<CompanyInfo> GetCompanyInfo()
        {
            return Execute(() => HostResult<CompanyInfo>.Success(new CompanyInfo(
                "Phase 3A Fake Company",
                "PHASE3A_FAKE_DB",
                "FAKE-NO-SAP-COM")));
        }

        public HostResult<ItemInfo> GetItem(string itemCode)
        {
            return Execute(() =>
            {
                HostResult<string> normalized = ItemCodeValidator.Normalize(itemCode);
                if (!normalized.IsSuccess)
                {
                    return HostResult<ItemInfo>.Failure(normalized.Error);
                }

                lock (gate)
                {
                    ItemDraft created;
                    if (items.TryGetValue(normalized.Value, out created))
                        return HostResult<ItemInfo>.Success(new ItemInfo(created.ItemCode,
                            created.ItemName, created.ItemGroup.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            created.InventoryItem, created.SalesItem, created.PurchaseItem,
                            true, false, null, null, null, null, true, null, created.ManufacturerCode));
                }

                if (!string.Equals(normalized.Value, FakeAllowedItemCode, StringComparison.Ordinal))
                {
                    return HostResult<ItemInfo>.Failure(new HostError(
                        HostErrorCode.AccessDenied,
                        "The requested item is outside the Phase 3 allowlist.",
                        "IPC_ITEM_NOT_AUTHORIZED"));
                }

                return HostResult<ItemInfo>.Success(new ItemInfo(
                    FakeAllowedItemCode,
                    "PHASE 3A FAKE ITEM - NO SAP COM",
                    "PHASE3A-FAKE-GROUP",
                    true,
                    false,
                    false,
                    true,
                    false,
                    null,
                    null,
                    null,
                    null,
                    true,
                    "FAKE-UOM"));
            });
        }

        public HostResult<ItemCatalogPage> ListItems(string query, string filterBy, string sortBy,
            bool descending, int page, int pageSize, bool refresh)
        {
            var catalog = new List<ItemCatalogEntry>
            {
                new ItemCatalogEntry(FakeAllowedItemCode, "PHASE 3A FAKE ITEM - NO SAP COM")
            };
            lock (gate)
            {
                foreach (ItemDraft draft in items.Values)
                    catalog.Add(new ItemCatalogEntry(draft.ItemCode, draft.ItemName));
            }
            HostResult<ItemCatalogSelection> selection = ItemCatalog.Select(
                catalog, query, filterBy, sortBy, descending, page, pageSize);
            if (!selection.IsSuccess) return HostResult<ItemCatalogPage>.Failure(selection.Error);
            var rows = new List<ItemInfo>();
            foreach (ItemCatalogEntry entry in selection.Value.Items)
            {
                HostResult<ItemInfo> item = GetItem(entry.ItemCode);
                if (!item.IsSuccess) return HostResult<ItemCatalogPage>.Failure(item.Error);
                rows.Add(item.Value);
            }
            return HostResult<ItemCatalogPage>.Success(new ItemCatalogPage(
                rows, selection.Value.Total, page, pageSize));
        }

        public HostResult<CompiledReportQuery> CompileReportQuery(ReportQueryDefinition definition) =>
            Execute(() => ReportQueryCompiler.Compile(definition));

        public HostResult<ReportQueryPage> ExecuteReportQuery(ReportQueryDefinition definition,
            int page, int pageSize) => Execute(() =>
        {
            HostResult<CompiledReportQuery> compiled = ReportQueryCompiler.Compile(definition);
            if (!compiled.IsSuccess) return HostResult<ReportQueryPage>.Failure(compiled.Error);
            var values = new string[compiled.Value.ResultFields.Count];
            for (int index = 0; index < values.Length; index++)
                values[index] = compiled.Value.ResultFields[index] == "rowCount" ? "1" : "FAKE";
            return ReportQueryLimits.SelectPage(compiled.Value, new[] { values }, page, pageSize, 1);
        });

        public HostResult<string> CreateItem(ItemDraft draft) => Execute(() =>
        {
            if (draft == null || !ItemCodeValidator.Normalize(draft.ItemCode).IsSuccess ||
                string.IsNullOrWhiteSpace(draft.ItemName) || draft.ItemGroup < 0 || draft.ManufacturerCode < -1)
                return Invalid<string>();
            lock (gate)
            {
                if (items.ContainsKey(draft.ItemCode)) return Invalid<string>();
                items.Add(draft.ItemCode, draft);
                return HostResult<string>.Success(draft.ItemCode);
            }
        });

        public HostResult<bool> UpdateItem(ItemDraft draft) => Execute(() =>
        {
            if (draft == null || !ItemCodeValidator.Normalize(draft.ItemCode).IsSuccess ||
                string.IsNullOrWhiteSpace(draft.ItemName) || draft.ItemGroup < 0 || draft.ManufacturerCode < -1)
                return Invalid<bool>();
            lock (gate)
            {
                if (!items.ContainsKey(draft.ItemCode)) return MissingItem<bool>();
                items[draft.ItemCode] = draft;
                return HostResult<bool>.Success(true);
            }
        });

        public HostResult<bool> RemoveItem(string itemCode) => Execute(() =>
        {
            if (!ItemCodeValidator.Normalize(itemCode).IsSuccess) return Invalid<bool>();
            lock (gate)
            {
                if (!items.Remove(itemCode)) return MissingItem<bool>();
                return HostResult<bool>.Success(true);
            }
        });

        public HostResult<SalesOrderInfo> GetSalesOrder(int docEntry) => Execute(() =>
        {
            lock (gate)
            {
                SalesOrderInfo order;
                return orders.TryGetValue(docEntry, out order)
                    ? HostResult<SalesOrderInfo>.Success(order)
                    : MissingOrder<SalesOrderInfo>();
            }
        });

        public HostResult<int> CreateSalesOrder(SalesOrderDraft draft) => Execute(() =>
        {
            if (draft == null || string.IsNullOrWhiteSpace(draft.CardCode) ||
                draft.DueDate == default(DateTime) || draft.Lines == null || draft.Lines.Count == 0)
                return Invalid<int>();
            lock (gate)
            {
                int entry = nextDocEntry++;
                orders.Add(entry, new SalesOrderInfo(entry, entry, draft.CardCode,
                    draft.DueDate, "Open", draft.Lines));
                return HostResult<int>.Success(entry);
            }
        });

        public HostResult<bool> UpdateSalesOrderDueDate(int docEntry, DateTime dueDate) => Execute(() =>
        {
            if (dueDate == default(DateTime)) return Invalid<bool>();
            lock (gate)
            {
                SalesOrderInfo order;
                if (!orders.TryGetValue(docEntry, out order)) return MissingOrder<bool>();
                orders[docEntry] = new SalesOrderInfo(order.DocEntry, order.DocNum,
                    order.CardCode, dueDate, order.Status, order.Lines);
                return HostResult<bool>.Success(true);
            }
        });

        public HostResult<bool> CancelSalesOrder(int docEntry) => Execute(() =>
        {
            lock (gate)
            {
                SalesOrderInfo order;
                if (!orders.TryGetValue(docEntry, out order)) return MissingOrder<bool>();
                orders[docEntry] = new SalesOrderInfo(order.DocEntry, order.DocNum,
                    order.CardCode, order.DueDate, "Cancelled", order.Lines);
                return HostResult<bool>.Success(true);
            }
        });

        private static HostResult<T> Invalid<T>() => HostResult<T>.Failure(new HostError(
            HostErrorCode.InvalidInput, "The request is invalid.", "FAKE_INPUT_INVALID"));

        private static HostResult<T> MissingItem<T>() => HostResult<T>.Failure(new HostError(
            HostErrorCode.ItemNotFound, "The item was not found.", "FAKE_ITEM_NOT_FOUND"));

        private static HostResult<T> MissingOrder<T>() => HostResult<T>.Failure(new HostError(
            HostErrorCode.OrderNotFound, "The sales order was not found.", "FAKE_ORDER_NOT_FOUND"));

        public IDictionary<string, object> GetConnectionStatus()
        {
            return Execute(() => (IDictionary<string, object>)new Dictionary<string, object>
            {
                { "hostConnected", true },
                { "authenticated", true },
                { "uiApiConnected", false },
                { "diApiConnected", false },
                { "crudAuthorized", true },
                { "salesOrderAuthorized", true },
                { "salesOrderModifyAuthorized", true },
                { "salesOrderReadAuthorized", true },
                { "salesOrderCustomerCode", null },
                { "salesOrderItemCode", null },
                { "sessionState", valid ? "FAKE_READY" : "SESSION_INVALIDATED" },
                { "label", "Phase 3A fake-backed transport; SAP COM is not active." },
                { "lastSuccessfulRequestEpochMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }
            });
        }

        public IDictionary<string, object> GetDiagnostics()
        {
            return Execute(() => (IDictionary<string, object>)new Dictionary<string, object>
            {
                { "hostVersion", IpcProtocol.HostVersion },
                { "runtimeMode", RuntimeMode },
                { "sessionGeneration", SessionGeneration },
                { "sapComActivated", false },
                { "maximumConcurrentBackendOperations", MaximumConcurrentOperations },
                { "diagnosticCodes", new[] { "PHASE3A_FAKE_BACKEND", "SAP_COM_NOT_ACTIVATED" } }
            });
        }

        public IDictionary<string, object> TestConnection()
        {
            return Execute(() => (IDictionary<string, object>)new Dictionary<string, object>
            {
                { "success", true },
                { "checkedAtEpochMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() },
                { "message", "Authenticated Phase 3A fake host reached; no SAP system was contacted." },
                { "simulated", true }
            });
        }

        public void Invalidate()
        {
            lock (gate)
            {
                valid = false;
                generation++;
            }
        }

        private T Execute<T>(Func<T> action)
        {
            int current = Interlocked.Increment(ref activeOperations);
            int observed;
            do
            {
                observed = maximumConcurrentOperations;
                if (observed >= current)
                {
                    break;
                }
            }
            while (Interlocked.CompareExchange(ref maximumConcurrentOperations, current, observed) != observed);

            try
            {
                if (operationDelayMilliseconds > 0)
                {
                    Thread.Sleep(operationDelayMilliseconds);
                }

                return action();
            }
            finally
            {
                Interlocked.Decrement(ref activeOperations);
            }
        }
    }
}
