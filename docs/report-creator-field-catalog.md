# Report Creator field catalog

This catalog records the first read-only fields available to the companion. It is a source check, not a live SAP result or a compatibility certification. The local build uses the installed `SAPBusinessOneSDK.dll` discovered through the SDK registration; its assembly metadata reports version `1.1.0.1`. That assembly version is not the SAP Business One client version.

| Dataset | Read path | First fields | Current state |
| --- | --- | --- | --- |
| Items | DI API `SBObob.GetItemList()` for codes and names, then `Items.GetByKey()` for visible rows | Code, name, group, inventory UoM, active state, inventory/sales/purchase flags | Implemented in the existing host and the new item-report preview; live report validation pending |
| Business Partners | DI API `SBObob.GetBPList(BoCardTypes)` | Code, name, type | Signature and returned fields verified against installed SDK metadata and [SAP SDK help](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~SBObob~GetBPList.html); not implemented or live-tested |
| Sales Order document | DI API `Documents.GetByKey(DocEntry)` | Candidate header: DocEntry, DocNum, CardCode, CardName, DocDate, DocDueDate, DocCurrency, DocTotal, VatSum. Candidate lines: ItemCode, Quantity, PriceAfterVAT, WarehouseCode, VatGroup, LineTotal, TaxTotal. | Properties verified in installed SDK metadata; values, currency and tax semantics, and print layout not yet validated against a native SAP document |

The item list returned by [`GetItemList()`](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-us/sdkhelp/SAPbobsCOM~SBObob~GetItemList.html) contains code and name only. The current host reads other item fields from the DI item object. `GetBPList()` returns CardCode, CardName, and CardType and supports filtering by Business Partner type. No report uses arbitrary tables, SQL, Recordset queries, or Service Layer.

## Data and export limits to validate

- The development item report previews 15 or 30 rows per page. CSV export is capped at 300 matching rows. These are implementation limits, not measured capacity limits for a customer's database.
- The existing item catalog enumerates the company's item list into host memory. Measure first load time and memory on a representative large company before setting a production limit.
- Confirm the native Tauri/WebView2 CSV download behavior in a packaged test client. The pinned Tauri crate exposes a WebView print method, but print-to-PDF behavior and multi-page output have not been tested in the packaged runtime.
- Collect one current Crystal/PLD item report and one Sales Order layout to map fields, grouping, calculations, page settings, and required totals. Do not modify the original layouts.
