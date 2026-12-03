using System;
using System.Collections.Generic;
using SapHost.Core;
using SapHost.Ipc;
using SapHost.Sdk;

namespace SapHost.App
{
    internal sealed class LiveIpcBackend : IIpcBackend
    {
        private readonly StaDispatcher dispatcher;
        private readonly HostLifecycle lifecycle;
        private readonly SapReadService reads;
        private readonly SapCrudService crud;
        private readonly SapSdkSession sdkSession;
        private readonly SessionContext session;
        private readonly string expectedCompany;
        private readonly string allowedItemCode;
        private readonly bool allItemReads;
        private readonly bool allSalesOrderReads;
        private readonly bool allSalesOrderCreates;
        private readonly string salesOrderCustomerCode;
        private readonly string salesOrderItemCode;
        private int createdOrderDocEntry;
        private bool orderCreationAttempted;

        public LiveIpcBackend(
            StaDispatcher dispatcher,
            HostLifecycle lifecycle,
            SapReadService reads,
            SapCrudService crud,
            SapSdkSession sdkSession,
            SessionContext session,
            string expectedCompany,
            string allowedItemCode,
            bool allItemReads,
            bool allSalesOrderReads,
            bool allSalesOrderCreates,
            string salesOrderCustomerCode,
            string salesOrderItemCode)
        {
            this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            this.lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
            this.reads = reads ?? throw new ArgumentNullException(nameof(reads));
            this.crud = crud ?? throw new ArgumentNullException(nameof(crud));
            this.sdkSession = sdkSession ?? throw new ArgumentNullException(nameof(sdkSession));
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            this.expectedCompany = expectedCompany ?? throw new ArgumentNullException(nameof(expectedCompany));
            this.allowedItemCode = allowedItemCode ?? throw new ArgumentNullException(nameof(allowedItemCode));
            this.allItemReads = allItemReads;
            this.allSalesOrderReads = allSalesOrderReads;
            this.allSalesOrderCreates = allSalesOrderCreates;
            this.salesOrderCustomerCode = salesOrderCustomerCode;
            this.salesOrderItemCode = salesOrderItemCode;
        }

        public string RuntimeMode => "LIVE";
        public string SessionId => session.SessionId;
        public long SessionGeneration => session.Generation;

        public bool IsSessionCurrent(string sessionId, long generation) =>
            lifecycle.IsCurrent(new SessionContext(sessionId ?? string.Empty, generation));

        public HostResult<CompanyInfo> GetCompanyInfo() =>
            dispatcher.InvokeAsync(VerifiedCompany).GetAwaiter().GetResult();

        private HostResult<CompanyInfo> VerifiedCompany()
        {
            HostResult<CompanyInfo> company = reads.GetCompanyInfo(session);
            if (!company.IsSuccess)
            {
                return company;
            }
            if (!string.Equals(company.Value.DatabaseName, expectedCompany, StringComparison.Ordinal))
            {
                return HostResult<CompanyInfo>.Failure(new HostError(
                    HostErrorCode.CompanyNotAuthorized,
                    "The current SAP company is outside the authorized live scope.",
                    "IPC_COMPANY_NOT_AUTHORIZED"));
            }
            return company;
        }

        public HostResult<ItemInfo> GetItem(string itemCode)
        {
            HostResult<string> normalized = ItemCodeValidator.Normalize(itemCode);
            if (!normalized.IsSuccess)
            {
                return HostResult<ItemInfo>.Failure(normalized.Error);
            }
            if (!allItemReads && !string.Equals(normalized.Value, allowedItemCode, StringComparison.Ordinal))
            {
                return HostResult<ItemInfo>.Failure(new HostError(
                    HostErrorCode.AccessDenied,
                    "The requested item is outside the authorized live allowlist.",
                    "IPC_ITEM_NOT_AUTHORIZED"));
            }
            return dispatcher.InvokeAsync(() =>
            {
                HostResult<CompanyInfo> company = VerifiedCompany();
                return company.IsSuccess
                    ? reads.GetItem(session, normalized.Value)
                    : HostResult<ItemInfo>.Failure(company.Error);
            }).GetAwaiter().GetResult();
        }

        public HostResult<string> CreateItem(ItemDraft draft) => WriteDenied<string>();
        public HostResult<bool> UpdateItem(ItemDraft draft) => WriteDenied<bool>();
        public HostResult<bool> RemoveItem(string itemCode) => WriteDenied<bool>();
        public HostResult<SalesOrderInfo> GetSalesOrder(int docEntry)
        {
            if (!allSalesOrderReads && !SalesOrderAuthorized)
                return WriteDenied<SalesOrderInfo>();
            if (!SalesOrderScopePolicy.CanRead(allSalesOrderReads, createdOrderDocEntry, docEntry))
                return OrderNotInSession<SalesOrderInfo>();
            return dispatcher.InvokeAsync(() =>
            {
                HostResult<CompanyInfo> company = VerifiedCompany();
                return company.IsSuccess
                    ? crud.GetSalesOrder(session, docEntry)
                    : HostResult<SalesOrderInfo>.Failure(company.Error);
            }).GetAwaiter().GetResult();
        }

        public HostResult<int> CreateSalesOrder(SalesOrderDraft draft)
        {
            if (allSalesOrderCreates)
            {
                if (draft == null || string.IsNullOrWhiteSpace(draft.CardCode) ||
                    draft.Lines == null || draft.Lines.Count == 0 || draft.Lines.Count > 100)
                    return InvalidOrder<int>();
                return dispatcher.InvokeAsync(() =>
                {
                    HostResult<CompanyInfo> company = VerifiedCompany();
                    if (!company.IsSuccess) return HostResult<int>.Failure(company.Error);
                    HostResult<bool> customer = sdkSession.IsEligibleSalesCustomer(draft.CardCode.Trim());
                    if (!customer.IsSuccess) return HostResult<int>.Failure(customer.Error);
                    if (!customer.Value) return InvalidOrder<int>();
                    foreach (SalesOrderLineDraft line in draft.Lines)
                    {
                        if (line == null) return InvalidOrder<int>();
                        HostResult<ItemInfo> item = reads.GetItem(session, line.ItemCode);
                        if (!item.IsSuccess) return HostResult<int>.Failure(item.Error);
                        if (!item.Value.SalesItem || !item.Value.Active || item.Value.Frozen)
                            return InvalidOrder<int>();
                    }
                    return crud.CreateSalesOrder(session, draft);
                }).GetAwaiter().GetResult();
            }
            if (!SalesOrderAuthorized || orderCreationAttempted || draft == null ||
                !string.Equals(draft.CardCode?.Trim(), salesOrderCustomerCode, StringComparison.Ordinal) ||
                draft.Lines == null || draft.Lines.Count != 1 ||
                draft.Lines[0] == null ||
                !string.Equals(draft.Lines[0]?.ItemCode?.Trim(), salesOrderItemCode, StringComparison.Ordinal) ||
                draft.Lines[0].Quantity != 1)
                return WriteDenied<int>();
            return RunOrder(() =>
            {
                if (orderCreationAttempted) return WriteDenied<int>();
                orderCreationAttempted = true;
                HostResult<int> result = crud.CreateSalesOrder(session, draft);
                if (result.IsSuccess) createdOrderDocEntry = result.Value;
                return result;
            });
        }

        public HostResult<bool> UpdateSalesOrderDueDate(int docEntry, DateTime dueDate) =>
            RunOrder(() => crud.UpdateSalesOrderDueDate(session, docEntry, dueDate), docEntry);

        public HostResult<bool> CancelSalesOrder(int docEntry) =>
            RunOrder(() => crud.CancelSalesOrder(session, docEntry), docEntry);

        private bool SalesOrderAuthorized => salesOrderCustomerCode != null && salesOrderItemCode != null;

        private HostResult<T> RunOrder<T>(Func<HostResult<T>> operation, int docEntry = 0)
        {
            if (!SalesOrderAuthorized) return WriteDenied<T>();
            if (docEntry != 0 && !SalesOrderScopePolicy.CanWrite(createdOrderDocEntry, docEntry))
                return OrderNotInSession<T>();
            return dispatcher.InvokeAsync(() =>
            {
                HostResult<CompanyInfo> company = VerifiedCompany();
                return company.IsSuccess ? operation() : HostResult<T>.Failure(company.Error);
            }).GetAwaiter().GetResult();
        }

        private static HostResult<T> WriteDenied<T>() => HostResult<T>.Failure(new HostError(
            HostErrorCode.WriteNotAuthorized,
            "The requested operation is outside the approved live profile.",
            "IPC_CRUD_NOT_AUTHORIZED"));

        private static HostResult<T> InvalidOrder<T>() => HostResult<T>.Failure(new HostError(
            HostErrorCode.InvalidInput,
            "The sales order customer or item is not eligible.",
            "IPC_ORDER_NOT_ELIGIBLE"));

        private static HostResult<T> OrderNotInSession<T>() => HostResult<T>.Failure(new HostError(
            HostErrorCode.AccessDenied,
            "This operation is limited to a sales order created in the current host session.",
            "IPC_ORDER_NOT_IN_SESSION"));

        public IDictionary<string, object> GetConnectionStatus()
        {
            bool sessionCurrent = lifecycle.IsCurrent(session);
            HostResult<CompanyInfo> company = sessionCurrent ? GetCompanyInfo() : null;
            bool authorized = sessionCurrent && company.IsSuccess;
            string state = !sessionCurrent ? "SESSION_INVALIDATED" :
                company.Error?.Code == HostErrorCode.CompanyNotAuthorized ? "UNAUTHORIZED_COMPANY" :
                authorized ? "CONNECTED" : "SAP_DISCONNECTED";
            return new Dictionary<string, object>
            {
                { "hostConnected", true },
                { "authenticated", true },
                { "uiApiConnected", sessionCurrent },
                { "diApiConnected", authorized },
                { "crudAuthorized", false },
                { "salesOrderAuthorized", authorized && (SalesOrderAuthorized || allSalesOrderCreates) },
                { "salesOrderModifyAuthorized", authorized && SalesOrderAuthorized },
                { "salesOrderReadAuthorized", authorized && (allSalesOrderReads || SalesOrderAuthorized) },
                { "salesOrderCustomerCode", authorized && SalesOrderAuthorized ? salesOrderCustomerCode : null },
                { "salesOrderItemCode", authorized && SalesOrderAuthorized ? salesOrderItemCode : null },
                { "sessionState", state },
                { "label", authorized ? "Authenticated host and authorized SAP company are connected." : "The authorized SAP company is unavailable." },
                { "lastSuccessfulRequestEpochMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }
            };
        }

        public IDictionary<string, object> GetDiagnostics() => new Dictionary<string, object>
        {
            { "hostVersion", IpcProtocol.HostVersion },
            { "runtimeMode", RuntimeMode },
            { "sessionGeneration", SessionGeneration },
            { "sapComActivated", lifecycle.IsCurrent(session) },
            { "maximumConcurrentBackendOperations", 1 },
            { "diagnosticCodes", new[] { "LIVE_BORROWED_SAP_SESSION", "STA_DISPATCH_ENFORCED" } }
        };

        public IDictionary<string, object> TestConnection()
        {
            HostResult<CompanyInfo> company = GetCompanyInfo();
            return new Dictionary<string, object>
            {
                { "success", company.IsSuccess },
                { "checkedAtEpochMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() },
                { "message", company.IsSuccess ? "Authenticated live host and SAP company are available." : "The live SAP company is unavailable." },
                { "simulated", false }
            };
        }
    }

}
