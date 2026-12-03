using System;

namespace SapHost.Core
{
    public sealed class SapCrudService
    {
        private readonly HostLifecycle lifecycle;
        private readonly ISapCrudAdapter adapter;

        public SapCrudService(HostLifecycle lifecycle, ISapCrudAdapter adapter)
        {
            this.lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
            this.adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        }

        public HostResult<string> CreateItem(SessionContext session, ItemDraft draft) =>
            Run(session, () => adapter.CreateItem(draft));

        public HostResult<bool> UpdateItem(SessionContext session, ItemDraft draft) =>
            Run(session, () => adapter.UpdateItem(draft));

        public HostResult<bool> RemoveItem(SessionContext session, string itemCode) =>
            Run(session, () => adapter.RemoveItem(itemCode));

        public HostResult<SalesOrderInfo> GetSalesOrder(SessionContext session, int docEntry) =>
            Run(session, () => adapter.GetSalesOrder(docEntry));

        public HostResult<int> CreateSalesOrder(SessionContext session, SalesOrderDraft draft) =>
            Run(session, () => adapter.CreateSalesOrder(draft));

        public HostResult<bool> UpdateSalesOrderDueDate(SessionContext session, int docEntry, DateTime dueDate) =>
            Run(session, () => adapter.UpdateSalesOrderDueDate(docEntry, dueDate));

        public HostResult<bool> CancelSalesOrder(SessionContext session, int docEntry) =>
            Run(session, () => adapter.CancelSalesOrder(docEntry));

        private HostResult<T> Run<T>(SessionContext session, Func<HostResult<T>> operation)
        {
            if (lifecycle.State != HostLifecycleState.Connected)
                return HostResult<T>.Failure(new HostError(
                    HostErrorCode.NotConnected, "No active SAP session is available.", "SESSION_NOT_CONNECTED"));
            if (!lifecycle.IsCurrent(session))
                return HostResult<T>.Failure(new HostError(
                    HostErrorCode.SessionChanged, "The SAP session changed. Refresh and try again.", "SESSION_STALE"));
            return operation();
        }
    }
}
