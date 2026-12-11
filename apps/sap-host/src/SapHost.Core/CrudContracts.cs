using System;
using System.Collections.Generic;

namespace SapHost.Core
{
    public sealed class ItemDraft
    {
        public ItemDraft(string itemCode, string itemName, int itemGroup,
            int manufacturerCode, bool inventoryItem, bool salesItem, bool purchaseItem)
        {
            ItemCode = itemCode;
            ItemName = itemName;
            ItemGroup = itemGroup;
            ManufacturerCode = manufacturerCode;
            InventoryItem = inventoryItem;
            SalesItem = salesItem;
            PurchaseItem = purchaseItem;
        }

        public string ItemCode { get; }
        public string ItemName { get; }
        public int ItemGroup { get; }
        public int ManufacturerCode { get; }
        public bool InventoryItem { get; }
        public bool SalesItem { get; }
        public bool PurchaseItem { get; }
    }

    public sealed class SalesOrderLineDraft
    {
        public SalesOrderLineDraft(string itemCode, double quantity,
            double? priceAfterVat = null, string warehouseCode = null)
        {
            ItemCode = itemCode;
            Quantity = quantity;
            PriceAfterVat = priceAfterVat;
            WarehouseCode = warehouseCode;
        }

        public string ItemCode { get; }
        public double Quantity { get; }
        public double? PriceAfterVat { get; }
        public string WarehouseCode { get; }
    }

    public sealed class SalesOrderDraft
    {
        public SalesOrderDraft(string cardCode, DateTime dueDate, IReadOnlyList<SalesOrderLineDraft> lines,
            string externalReference = null, DateTime? postingDate = null,
            string shippingAddress = null, string comments = null)
        {
            CardCode = cardCode;
            DueDate = dueDate;
            Lines = lines;
            ExternalReference = externalReference;
            PostingDate = postingDate;
            ShippingAddress = shippingAddress;
            Comments = comments;
        }

        public string CardCode { get; }
        public DateTime DueDate { get; }
        public IReadOnlyList<SalesOrderLineDraft> Lines { get; }
        public string ExternalReference { get; }
        public DateTime? PostingDate { get; }
        public string ShippingAddress { get; }
        public string Comments { get; }
    }

    public sealed class SalesOrderInfo
    {
        public SalesOrderInfo(int docEntry, int docNum, string cardCode, DateTime dueDate,
            string status, IReadOnlyList<SalesOrderLineDraft> lines, string externalReference = null)
        {
            DocEntry = docEntry;
            DocNum = docNum;
            CardCode = cardCode;
            DueDate = dueDate;
            Status = status;
            Lines = lines;
            ExternalReference = externalReference;
        }

        public int DocEntry { get; }
        public int DocNum { get; }
        public string CardCode { get; }
        public DateTime DueDate { get; }
        public string Status { get; }
        public IReadOnlyList<SalesOrderLineDraft> Lines { get; }
        public string ExternalReference { get; }
    }

    public interface ISapCrudAdapter
    {
        HostResult<string> CreateItem(ItemDraft draft);
        HostResult<bool> UpdateItem(ItemDraft draft);
        HostResult<bool> RemoveItem(string itemCode);
        HostResult<SalesOrderInfo> GetSalesOrder(int docEntry);
        HostResult<int> CreateSalesOrder(SalesOrderDraft draft);
        HostResult<bool> UpdateSalesOrderDueDate(int docEntry, DateTime dueDate);
        HostResult<bool> CancelSalesOrder(int docEntry);
    }
}
