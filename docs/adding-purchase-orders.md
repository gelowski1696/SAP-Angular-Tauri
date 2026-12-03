# Adding purchase orders

The current add-on has no purchase-order IPC operations or purchase-order write permission. This guide shows where to add them. Keep the installed runtime-company profile read-only until a separate purchase-order scope has been implemented and approved.

## DI API object and document identity

Use `SAPbobsCOM.BoObjectTypes.oPurchaseOrders` with the borrowed `SAPbobsCOM.Company` from the active SAP client. It returns a `Documents` object. `DocEntry` is the DI API lookup key; `DocNum` is the displayed document number. Purchase-order cancellation uses `Documents.Cancel()`. `Documents.Remove()` is not supported for purchase orders. For readback, use `CancelStatus` to distinguish a cancelled order from a merely closed order.

SAP SDK references: [purchase-order object type](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~Enumerations~BoObjectTypes_EN.html), [document Add](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~Documents~Add.html), [Update](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~Documents~Update.html), [Cancel](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~Documents~Cancel.html), [Remove limitation](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~Documents~Remove.html), and [cancel status](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~Documents~CancelStatus.html).

## Minimal SDK pattern

The following illustrates the DI API calls inside `SapSdkSession` in [`SapSdkCrud.cs`](../apps/sap-host/src/SapHost.Sdk/SapSdkCrud.cs). It assumes the draft, company, vendor, purchase-eligible item, and write scope have already been checked. Return structured `HostResult` errors as the sales-order methods do; do not expose SAP error text or connection details over IPC.

For create, run the following core calls on the host's serialized SAP STA thread, inside the existing `try`/`finally` COM cleanup pattern. `SapWriteError` converts a nonzero SDK result to a structured host error.

```csharp
SAPbobsCOM.Documents po = (SAPbobsCOM.Documents)diCompany.GetBusinessObject(
    SAPbobsCOM.BoObjectTypes.oPurchaseOrders);
SAPbobsCOM.Document_Lines lines = null;
try
{
    lines = po.Lines;
    po.CardCode = validatedSupplierCode;
    po.DocDueDate = validatedDueDate.Date;
    lines.ItemCode = validatedPurchaseItemCode;
    lines.Quantity = validatedQuantity;
    HostError error = SapWriteError(po.Add(), "SDK_PO_CREATE");
    if (error == null)
    {
        // Read immediately after Add, on this company and STA thread.
        string newDocEntry = diCompany.GetNewObjectKey();
    }
}
finally
{
    ReleaseRcw(lines);
    ReleaseRcw(po);
}
```

For update and cancellation, get a **fresh** `oPurchaseOrders` object for each operation. Return an `ORDER_NOT_FOUND` result when `GetByKey` is false, and check the result of `Update` or `Cancel` with `SapWriteError`.

```csharp
SAPbobsCOM.Documents po = (SAPbobsCOM.Documents)diCompany.GetBusinessObject(
    SAPbobsCOM.BoObjectTypes.oPurchaseOrders);
try
{
    if (po.GetByKey(docEntry))
    {
        po.DocDueDate = validatedDueDate.Date;
        HostError error = SapWriteError(po.Update(), "SDK_PO_UPDATE");
    }
}
finally { ReleaseRcw(po); }

// In a separate method, obtain a new Documents object for cancellation:
SAPbobsCOM.Documents toCancel = (SAPbobsCOM.Documents)diCompany.GetBusinessObject(
    SAPbobsCOM.BoObjectTypes.oPurchaseOrders);
try
{
    if (toCancel.GetByKey(docEntry))
    {
        HostError error = SapWriteError(toCancel.Cancel(), "SDK_PO_CANCEL");
    }
}
finally { ReleaseRcw(toCancel); }

// On a fresh read, check po.CancelStatus == SAPbobsCOM.CancelStatusEnum.csYes.
```

The create block is a one-line example, not a complete purchasing form. Validate the supplier's business-partner type (`cSupplier`), item purchase eligibility, dates, quantity, and any required warehouse, tax, currency, price, approval, and numbering fields for the target company. SAP may reject updates or cancellation under its document rules. After a timed-out or ambiguous create response, look up the document in SAP before retrying to avoid duplicates.

## Add the operation through every boundary

1. Add `PurchaseOrderDraft` and `PurchaseOrderInfo` contracts plus adapter methods in [`CrudContracts.cs`](../apps/sap-host/src/SapHost.Core/CrudContracts.cs), then pass them through [`SapCrudService.cs`](../apps/sap-host/src/SapHost.Core/SapCrudService.cs) with the existing session-generation check.
2. Implement read, create, update, and cancel in [`SapSdkCrud.cs`](../apps/sap-host/src/SapHost.Sdk/SapSdkCrud.cs). Keep all COM access on the existing STA dispatcher. Verify UI and borrowed DI API still identify the bound company; release each COM reference as the sales-order methods do.
3. Add an explicit, default-deny purchase-order scope to [`PackagedLiveProfile.cs`](../apps/sap-host/src/SapHost.Core/PackagedLiveProfile.cs) and [`provision-phase-04b-profile.ps1`](../scripts/provision-phase-04b-profile.ps1). Do not reuse the sales-order flag. The host must enforce approved supplier, item, company, allowed actions, and document identity in [`LiveIpcBackend.cs`](../apps/sap-host/src/SapHost.App/LiveIpcBackend.cs). For a single-order test, allow only the DocEntry created in that host session to be updated or cancelled.
4. Add purchase-order operation names and strict payload parsing to [`Protocol.cs`](../apps/sap-host/src/SapHost.Ipc/Protocol.cs) and [`SecureNamedPipeServer.cs`](../apps/sap-host/src/SapHost.Ipc/SecureNamedPipeServer.cs). Keep the request-size, authentication, replay, and session-generation checks. Reject unknown fields and out-of-scope requests before COM work.
5. Add matching types and commands in Rust under [`src-tauri/src`](../apps/desktop/src-tauri/src) and Angular under [`src/app`](../apps/desktop/src/app). Follow the sales-order gateway and form patterns. Read and write permissions should be separate connection-status fields so the UI can allow lookup while disabling create, update, and cancel.
6. Test parser denials, fake-host CRUD, authenticated cross-process IPC, and the UI. A later live test needs its own exact company, supplier, item, document, and action authorization. Do not test writes on another company by changing the current read-only allowlist.
