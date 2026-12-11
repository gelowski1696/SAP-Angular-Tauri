using System;
using System.Collections.Generic;
using System.Globalization;
using SapHost.Core;

namespace SapHost.Sdk
{
    public sealed partial class SapSdkSession
    {
        public HostResult<bool> IsEligibleSalesCustomer(string cardCode)
        {
            dispatcher.AssertAccess();
            if (!HasUsableCompany()) return NotConnected<bool>();
            if (string.IsNullOrWhiteSpace(cardCode) || cardCode.Length > 15)
                return Invalid<bool>("ORDER_CUSTOMER_INVALID");
            SAPbobsCOM.BusinessPartners partner = null;
            try
            {
                partner = (SAPbobsCOM.BusinessPartners)diCompany.GetBusinessObject(
                    SAPbobsCOM.BoObjectTypes.oBusinessPartners);
                return HostResult<bool>.Success(partner.GetByKey(cardCode) &&
                    partner.CardType == SAPbobsCOM.BoCardTypes.cCustomer);
            }
            catch (Exception exception) { return HostResult<bool>.Failure(MapException(exception, "SDK_CUSTOMER_LOOKUP")); }
            finally { ReleaseRcw(partner); }
        }

        public HostResult<string> CreateItem(ItemDraft draft)
        {
            dispatcher.AssertAccess();
            if (!HasUsableCompany()) return NotConnected<string>();
            HostError validation = ValidateItemDraft(draft);
            if (validation != null) return HostResult<string>.Failure(validation);

            SAPbobsCOM.Items item = null;
            try
            {
                item = (SAPbobsCOM.Items)diCompany.GetBusinessObject(SAPbobsCOM.BoObjectTypes.oItems);
                ApplyItemDraft(item, draft);
                HostError error = SapWriteError(item.Add(), "SDK_ITEM_CREATE");
                if (error == null) itemCatalog = null;
                return error == null
                    ? HostResult<string>.Success(draft.ItemCode.Trim())
                    : HostResult<string>.Failure(error);
            }
            catch (Exception exception) { return HostResult<string>.Failure(MapException(exception, "SDK_ITEM_CREATE")); }
            finally { ReleaseRcw(item); }
        }

        public HostResult<bool> UpdateItem(ItemDraft draft)
        {
            dispatcher.AssertAccess();
            if (!HasUsableCompany()) return NotConnected<bool>();
            HostError validation = ValidateItemDraft(draft);
            if (validation != null) return HostResult<bool>.Failure(validation);

            SAPbobsCOM.Items item = null;
            try
            {
                item = (SAPbobsCOM.Items)diCompany.GetBusinessObject(SAPbobsCOM.BoObjectTypes.oItems);
                if (!item.GetByKey(draft.ItemCode.Trim())) return Missing<bool>("SDK_ITEM_NOT_FOUND");
                ApplyItemDraft(item, draft);
                HostError error = SapWriteError(item.Update(), "SDK_ITEM_UPDATE");
                if (error == null) itemCatalog = null;
                return error == null ? HostResult<bool>.Success(true) : HostResult<bool>.Failure(error);
            }
            catch (Exception exception) { return HostResult<bool>.Failure(MapException(exception, "SDK_ITEM_UPDATE")); }
            finally { ReleaseRcw(item); }
        }

        public HostResult<bool> RemoveItem(string itemCode)
        {
            dispatcher.AssertAccess();
            if (!HasUsableCompany()) return NotConnected<bool>();
            HostResult<string> code = ItemCodeValidator.Normalize(itemCode);
            if (!code.IsSuccess) return HostResult<bool>.Failure(code.Error);

            SAPbobsCOM.Items item = null;
            try
            {
                item = (SAPbobsCOM.Items)diCompany.GetBusinessObject(SAPbobsCOM.BoObjectTypes.oItems);
                if (!item.GetByKey(code.Value)) return Missing<bool>("SDK_ITEM_NOT_FOUND");
                HostError error = SapWriteError(item.Remove(), "SDK_ITEM_REMOVE");
                if (error == null) itemCatalog = null;
                return error == null ? HostResult<bool>.Success(true) : HostResult<bool>.Failure(error);
            }
            catch (Exception exception) { return HostResult<bool>.Failure(MapException(exception, "SDK_ITEM_REMOVE")); }
            finally { ReleaseRcw(item); }
        }

        public HostResult<SalesOrderInfo> GetSalesOrder(int docEntry)
        {
            dispatcher.AssertAccess();
            if (!HasUsableCompany()) return NotConnected<SalesOrderInfo>();
            if (docEntry <= 0) return Invalid<SalesOrderInfo>("ORDER_DOC_ENTRY_INVALID");

            SAPbobsCOM.Documents order = null;
            SAPbobsCOM.Document_Lines lines = null;
            try
            {
                order = (SAPbobsCOM.Documents)diCompany.GetBusinessObject(SAPbobsCOM.BoObjectTypes.oOrders);
                if (!order.GetByKey(docEntry)) return MissingOrder<SalesOrderInfo>();
                lines = order.Lines;
                var values = new List<SalesOrderLineDraft>();
                for (int index = 0; index < lines.Count; index++)
                {
                    lines.SetCurrentLine(index);
                    values.Add(new SalesOrderLineDraft(lines.ItemCode, lines.Quantity));
                }
                string status = order.CancelStatus == SAPbobsCOM.CancelStatusEnum.csYes
                    ? "Cancelled"
                    : order.DocumentStatus == SAPbobsCOM.BoStatus.bost_Open ? "Open" : "Closed";
                return HostResult<SalesOrderInfo>.Success(new SalesOrderInfo(
                    order.DocEntry, order.DocNum, order.CardCode, order.DocDueDate,
                    status, values, order.NumAtCard));
            }
            catch (Exception exception) { return HostResult<SalesOrderInfo>.Failure(MapException(exception, "SDK_ORDER_LOOKUP")); }
            finally { ReleaseRcw(lines); ReleaseRcw(order); }
        }

        public HostResult<int> CreateSalesOrder(SalesOrderDraft draft)
        {
            dispatcher.AssertAccess();
            if (!HasUsableCompany()) return NotConnected<int>();
            HostError validation = ValidateOrderDraft(draft);
            if (validation != null) return HostResult<int>.Failure(validation);

            SAPbobsCOM.Documents order = null;
            SAPbobsCOM.Document_Lines lines = null;
            try
            {
                order = (SAPbobsCOM.Documents)diCompany.GetBusinessObject(SAPbobsCOM.BoObjectTypes.oOrders);
                order.CardCode = draft.CardCode.Trim();
                order.DocDueDate = draft.DueDate.Date;
                if (draft.ExternalReference != null) order.NumAtCard = draft.ExternalReference.Trim();
                if (draft.PostingDate.HasValue) order.DocDate = draft.PostingDate.Value.Date;
                if (draft.ShippingAddress != null) order.Address2 = draft.ShippingAddress.Trim();
                if (draft.Comments != null) order.Comments = draft.Comments.Trim();
                lines = order.Lines;
                for (int index = 0; index < draft.Lines.Count; index++)
                {
                    if (index > 0) lines.Add();
                    lines.ItemCode = draft.Lines[index].ItemCode.Trim();
                    lines.Quantity = draft.Lines[index].Quantity;
                    if (draft.Lines[index].PriceAfterVat.HasValue)
                        lines.PriceAfterVAT = draft.Lines[index].PriceAfterVat.Value;
                    if (draft.Lines[index].WarehouseCode != null)
                        lines.WarehouseCode = draft.Lines[index].WarehouseCode.Trim();
                }
                HostError error = SapWriteError(order.Add(), "SDK_ORDER_CREATE");
                if (error != null) return HostResult<int>.Failure(error);
                int newDocEntry;
                if (!int.TryParse(diCompany.GetNewObjectKey(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out newDocEntry) || newDocEntry <= 0)
                    return Invalid<int>("SDK_ORDER_KEY_INVALID");
                return HostResult<int>.Success(newDocEntry);
            }
            catch (Exception exception) { return HostResult<int>.Failure(MapException(exception, "SDK_ORDER_CREATE")); }
            finally { ReleaseRcw(lines); ReleaseRcw(order); }
        }

        public HostResult<bool> UpdateSalesOrderDueDate(int docEntry, DateTime dueDate)
        {
            dispatcher.AssertAccess();
            if (!HasUsableCompany()) return NotConnected<bool>();
            if (docEntry <= 0 || dueDate == default(DateTime)) return Invalid<bool>("ORDER_UPDATE_INVALID");

            SAPbobsCOM.Documents order = null;
            try
            {
                order = (SAPbobsCOM.Documents)diCompany.GetBusinessObject(SAPbobsCOM.BoObjectTypes.oOrders);
                if (!order.GetByKey(docEntry)) return MissingOrder<bool>();
                order.DocDueDate = dueDate.Date;
                HostError error = SapWriteError(order.Update(), "SDK_ORDER_UPDATE");
                return error == null ? HostResult<bool>.Success(true) : HostResult<bool>.Failure(error);
            }
            catch (Exception exception) { return HostResult<bool>.Failure(MapException(exception, "SDK_ORDER_UPDATE")); }
            finally { ReleaseRcw(order); }
        }

        public HostResult<bool> CancelSalesOrder(int docEntry)
        {
            dispatcher.AssertAccess();
            if (!HasUsableCompany()) return NotConnected<bool>();
            if (docEntry <= 0) return Invalid<bool>("ORDER_DOC_ENTRY_INVALID");

            SAPbobsCOM.Documents order = null;
            try
            {
                order = (SAPbobsCOM.Documents)diCompany.GetBusinessObject(SAPbobsCOM.BoObjectTypes.oOrders);
                if (!order.GetByKey(docEntry)) return MissingOrder<bool>();
                HostError error = SapWriteError(order.Cancel(), "SDK_ORDER_CANCEL");
                return error == null ? HostResult<bool>.Success(true) : HostResult<bool>.Failure(error);
            }
            catch (Exception exception) { return HostResult<bool>.Failure(MapException(exception, "SDK_ORDER_CANCEL")); }
            finally { ReleaseRcw(order); }
        }

        private static void ApplyItemDraft(SAPbobsCOM.Items item, ItemDraft draft)
        {
            item.ItemCode = draft.ItemCode.Trim();
            item.ItemName = draft.ItemName.Trim();
            item.ItemsGroupCode = draft.ItemGroup;
            item.Manufacturer = draft.ManufacturerCode;
            item.InventoryItem = draft.InventoryItem ? SAPbobsCOM.BoYesNoEnum.tYES : SAPbobsCOM.BoYesNoEnum.tNO;
            item.SalesItem = draft.SalesItem ? SAPbobsCOM.BoYesNoEnum.tYES : SAPbobsCOM.BoYesNoEnum.tNO;
            item.PurchaseItem = draft.PurchaseItem ? SAPbobsCOM.BoYesNoEnum.tYES : SAPbobsCOM.BoYesNoEnum.tNO;
        }

        private static HostError ValidateItemDraft(ItemDraft draft)
        {
            if (draft == null) return new HostError(HostErrorCode.InvalidInput, "Enter item details.", "ITEM_DRAFT_MISSING");
            HostResult<string> code = ItemCodeValidator.Normalize(draft.ItemCode);
            if (!code.IsSuccess) return code.Error;
            if (string.IsNullOrWhiteSpace(draft.ItemName) || draft.ItemName.Trim().Length > 200 ||
                draft.ItemGroup < 0 || draft.ManufacturerCode < -1)
                return new HostError(HostErrorCode.InvalidInput, "Enter a valid name and group.", "ITEM_DRAFT_INVALID");
            return null;
        }

        private static HostError ValidateOrderDraft(SalesOrderDraft draft)
        {
            if (draft == null || string.IsNullOrWhiteSpace(draft.CardCode) ||
                draft.CardCode.Trim().Length > 15 || draft.DueDate == default(DateTime) ||
                draft.Lines == null || draft.Lines.Count == 0 || draft.Lines.Count > 100 ||
                !ValidOptionalText(draft.ExternalReference, 100) ||
                !ValidOptionalText(draft.ShippingAddress, 254) ||
                !ValidOptionalText(draft.Comments, 254))
                return new HostError(HostErrorCode.InvalidInput, "Enter valid sales order details.", "ORDER_DRAFT_INVALID");
            foreach (SalesOrderLineDraft line in draft.Lines)
            {
                if (line == null || !ItemCodeValidator.Normalize(line.ItemCode).IsSuccess ||
                    double.IsNaN(line.Quantity) || double.IsInfinity(line.Quantity) || line.Quantity <= 0 ||
                    (line.PriceAfterVat.HasValue &&
                        (double.IsNaN(line.PriceAfterVat.Value) || double.IsInfinity(line.PriceAfterVat.Value) ||
                         line.PriceAfterVat.Value < 0)) || !ValidOptionalText(line.WarehouseCode, 8))
                    return new HostError(HostErrorCode.InvalidInput, "Enter valid sales order lines.", "ORDER_LINE_INVALID");
            }
            return null;
        }

        private static bool ValidOptionalText(string value, int maximumLength) =>
            value == null || (value.Trim().Length > 0 && value.Length <= maximumLength &&
                value.IndexOfAny(new[] { '\r', '\n', '\0' }) < 0);

        private HostError SapWriteError(int result, string operation)
        {
            if (result == 0) return null;
            int code;
            string description;
            diCompany.GetLastError(out code, out description);
            return new HostError(HostErrorCode.SdkError, "SAP rejected the operation.",
                operation + "_" + code.ToString(CultureInfo.InvariantCulture));
        }

        private static HostResult<T> Invalid<T>(string code) => HostResult<T>.Failure(new HostError(
            HostErrorCode.InvalidInput, "The request is invalid.", code));

        private static HostResult<T> Missing<T>(string code) => HostResult<T>.Failure(new HostError(
            HostErrorCode.ItemNotFound, "The record was not found.", code));

        private static HostResult<T> MissingOrder<T>() => HostResult<T>.Failure(new HostError(
            HostErrorCode.OrderNotFound, "The sales order was not found.", "SDK_ORDER_NOT_FOUND"));
    }
}
