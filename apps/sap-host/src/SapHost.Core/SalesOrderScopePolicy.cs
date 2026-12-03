namespace SapHost.Core
{
    public static class SalesOrderScopePolicy
    {
        public static bool CanRead(bool allSalesOrderReads, int createdOrderDocEntry,
            int requestedDocEntry) =>
            requestedDocEntry > 0 &&
            (allSalesOrderReads || CanWrite(createdOrderDocEntry, requestedDocEntry));

        public static bool CanWrite(int createdOrderDocEntry, int requestedDocEntry) =>
            createdOrderDocEntry > 0 && requestedDocEntry == createdOrderDocEntry;
    }
}
