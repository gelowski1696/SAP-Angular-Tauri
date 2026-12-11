# POS order import

The local B1IF sample contains one active scenario, `ansi.ResponseAPI` / `ansi.APIRes`. It accepts POS order JSON over HTTP, splits orders, checks `ORDR.NumAtCard` for an existing `StoreCode-OrderNo`, creates a sales order through the B1DI adapter when none is found, and returns `OrderNo`, `TranType`, `StoreCode`, `result`, and `message` for each input. The mapping comes from `GetSO.xsl`, `AddToSO.xsl`, `GetResult.xsl`, and `SO1.xsl`.

The companion implements a **desktop import through its existing authenticated Named Pipe and DI API host**. It does not call the B1IF endpoint. On Sales orders, choose **Import POS JSON**, paste one POS order, select **Load for review**, check the customer, dates, warehouse, item, and price, then select **Create order** once. The import uses the active SAP company and the host's assigned sales-order write permission. No live SAP import has been run for this feature.

The companion shows the created SAP DocEntry and DocNum through its normal order readback. It does not emit the sample B1IF HTTP response envelope or process a batch without operator review.

| POS field | SAP DI API field | Handling |
| --- | --- | --- |
| `StoreCode` + `OrderNo` | `Documents.NumAtCard` | Stored as `StoreCode-OrderNo`; shown as external reference on readback. |
| `SrcType` | `Documents.CardCode` | Must be an eligible SAP customer. The source field name is misleading. |
| `TranDate` | `Documents.DocDueDate` | Requires `YYYY-MM-DD`. |
| `PostDate` | `Documents.DocDate` | Requires `YYYY-MM-DD`. |
| `CustAddress` | `Documents.Address2` | Optional shipping address. |
| `Note` | `Documents.Comments` | Optional. The sample also copies `Note` to `CardName`; this import does not override the SAP customer name. |
| `ItemCode`, `ItemQty` | `Document_Lines.ItemCode`, `Quantity` | Required on every line. |
| `ItemAmt` | `Document_Lines.PriceAfterVAT` | Required nonnegative price after VAT. Review the source's currency and tax meaning before importing. |
| `StoreCode` | `Document_Lines.WarehouseCode` | Must be an actual SAP warehouse code for every line. |
| `RowNum`, `TranType` | — | Row order is retained; `TranType` is not mapped to a SAP document field. |

The JSON may be one object or a one-element array. It must contain exactly one array of item objects with `ItemCode`, `ItemQty`, and `ItemAmt`; the source package does not name that array in its XSL. Import limits are 60 KB, 100 lines, and the existing 64 KB IPC frame. The companion never sends the JSON to a remote endpoint.

```json
{
  "OrderNo": 42,
  "StoreCode": "WH01",
  "SrcType": "C001",
  "TranDate": "2027-01-15",
  "PostDate": "2027-01-14",
  "CustAddress": "Example shipping address",
  "Note": "POS reference",
  "Items": [
    { "RowNum": 0, "ItemCode": "I001", "ItemQty": 2, "ItemAmt": 12.5 }
  ]
}
```

## Duplicate handling

The sample's duplicate check is a JDBC SQL query against `ORDR`. Direct SQL is outside this repository's SAP access rules. The desktop import therefore rejects the same external reference after an attempt in the current host session and warns before creation. **This does not provide database-wide idempotency.** Before selecting Create, check the external reference in SAP's native Sales Orders Find UI. After any timeout or uncertain result, check SAP again; do not retry blindly. A restart or another PC can submit the same reference. Do not use this import for unattended or high-volume synchronization until a SAP-supported, company-wide idempotency mechanism is designed and tested.

The local B1IF export includes adapter connection fields and may contain credentials. Its directory is ignored by Git. Do not commit the export, paste its connection values into issues, or copy them into `.env`.
