using System;
using System.Collections.Generic;

namespace SapHost.Core
{
    public static class HostProtocol
    {
        public const string ProtocolVersion = "0.1.0-draft";
        public const string HostVersion = "0.2.1-phase2b-preflight";
        public const int MaximumMessageBytes = 16384;
        public const int MaximumItemCodeScalars = 50;
    }

    public enum HostErrorCode
    {
        InvalidInput,
        NotConnected,
        ItemNotFound,
        OrderNotFound,
        AccessDenied,
        WriteNotAuthorized,
        SdkError,
        SessionChanged,
        ProtocolError,
        UnauthorizedLiveStartup,
        CompanyNotAuthorized,
        HostShuttingDown,
        Timeout,
        ResultTooLarge
    }

    public sealed class HostError
    {
        public HostError(HostErrorCode code, string message, string diagnosticCode)
        {
            Code = code;
            Message = message ?? throw new ArgumentNullException(nameof(message));
            DiagnosticCode = diagnosticCode ?? throw new ArgumentNullException(nameof(diagnosticCode));
        }

        public HostErrorCode Code { get; }

        public string Message { get; }

        public string DiagnosticCode { get; }
    }

    public sealed class HostResult<T>
    {
        private HostResult(T value, HostError error)
        {
            Value = value;
            Error = error;
        }

        public bool IsSuccess => Error == null;

        public T Value { get; }

        public HostError Error { get; }

        public static HostResult<T> Success(T value) => new HostResult<T>(value, null);

        public static HostResult<T> Failure(HostError error) =>
            new HostResult<T>(default(T), error ?? throw new ArgumentNullException(nameof(error)));
    }

    public sealed class CompanyInfo
    {
        public CompanyInfo(string companyName, string databaseName, string sapVersion)
        {
            CompanyName = companyName ?? string.Empty;
            DatabaseName = databaseName ?? string.Empty;
            SapVersion = sapVersion ?? string.Empty;
        }

        public string CompanyName { get; }

        public string DatabaseName { get; }

        public string SapVersion { get; }
    }

    public sealed class UiConnectionInfo
    {
        public UiConnectionInfo(string companyName, string databaseName)
        {
            CompanyName = companyName ?? string.Empty;
            DatabaseName = databaseName ?? string.Empty;
        }

        public string CompanyName { get; }

        public string DatabaseName { get; }
    }

    public sealed class ItemInfo
    {
        public ItemInfo(
            string itemCode,
            string itemName,
            string itemGroup,
            bool inventoryItem,
            bool salesItem,
            bool purchaseItem,
            bool valid,
            bool frozen,
            DateTime? validFrom,
            DateTime? validTo,
            DateTime? frozenFrom,
            DateTime? frozenTo,
            bool active,
            string inventoryUom,
            int manufacturerCode = -1)
        {
            ItemCode = itemCode ?? string.Empty;
            ItemName = itemName ?? string.Empty;
            ItemGroup = itemGroup ?? string.Empty;
            InventoryItem = inventoryItem;
            SalesItem = salesItem;
            PurchaseItem = purchaseItem;
            Valid = valid;
            Frozen = frozen;
            ValidFrom = validFrom;
            ValidTo = validTo;
            FrozenFrom = frozenFrom;
            FrozenTo = frozenTo;
            Active = active;
            InventoryUom = inventoryUom;
            ManufacturerCode = manufacturerCode;
        }

        public string ItemCode { get; }
        public string ItemName { get; }
        public string ItemGroup { get; }
        public bool InventoryItem { get; }
        public bool SalesItem { get; }
        public bool PurchaseItem { get; }
        public bool Valid { get; }
        public bool Frozen { get; }
        public DateTime? ValidFrom { get; }
        public DateTime? ValidTo { get; }
        public DateTime? FrozenFrom { get; }
        public DateTime? FrozenTo { get; }
        public bool Active { get; }
        public string InventoryUom { get; }
        public int ManufacturerCode { get; }
    }

    public sealed class ItemCatalogEntry
    {
        public ItemCatalogEntry(string itemCode, string itemName)
        {
            ItemCode = itemCode ?? string.Empty;
            ItemName = itemName ?? string.Empty;
        }

        public string ItemCode { get; }
        public string ItemName { get; }
    }

    public sealed class ItemCatalogPage
    {
        public ItemCatalogPage(IReadOnlyList<ItemInfo> items, int total, int page, int pageSize)
        {
            Items = items ?? throw new ArgumentNullException(nameof(items));
            Total = total;
            Page = page;
            PageSize = pageSize;
        }

        public IReadOnlyList<ItemInfo> Items { get; }
        public int Total { get; }
        public int Page { get; }
        public int PageSize { get; }
    }

    public sealed class SessionContext
    {
        public SessionContext(string sessionId, long generation)
        {
            SessionId = sessionId ?? throw new ArgumentNullException(nameof(sessionId));
            Generation = generation;
        }

        public string SessionId { get; }

        public long Generation { get; }
    }

    public interface ISapReadAdapter
    {
        HostResult<CompanyInfo> GetCompanyInfo();

        HostResult<ItemInfo> GetItem(string itemCode);

        HostResult<ItemCatalogPage> ListItems(string query, string filterBy, string sortBy,
            bool descending, int page, int pageSize, bool refresh);
    }

    public interface ICompanionLauncher
    {
        void RequestOpen();
    }
}
