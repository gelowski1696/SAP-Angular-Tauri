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
        public SalesOrderLineDraft(string itemCode, double quantity)
        {
            ItemCode = itemCode;
            Quantity = quantity;
        }

        public string ItemCode { get; }
        public double Quantity { get; }
    }

    public sealed class SalesOrderDraft
    {
        public SalesOrderDraft(string cardCode, DateTime dueDate, IReadOnlyList<SalesOrderLineDraft> lines)
        {
            CardCode = cardCode;
            DueDate = dueDate;
            Lines = lines;
        }

        public string CardCode { get; }
        public DateTime DueDate { get; }
        public IReadOnlyList<SalesOrderLineDraft> Lines { get; }
    }

    public sealed class SalesOrderInfo
    {
        public SalesOrderInfo(int docEntry, int docNum, string cardCode, DateTime dueDate,
            string status, IReadOnlyList<SalesOrderLineDraft> lines)
        {
            DocEntry = docEntry;
            DocNum = docNum;
            CardCode = cardCode;
            DueDate = dueDate;
            Status = status;
            Lines = lines;
        }

        public int DocEntry { get; }
        public int DocNum { get; }
        public string CardCode { get; }
        public DateTime DueDate { get; }
        public string Status { get; }
        public IReadOnlyList<SalesOrderLineDraft> Lines { get; }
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
