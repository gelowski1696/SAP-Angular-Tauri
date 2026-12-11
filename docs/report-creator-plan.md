# Report Creator implementation plan

Status: implementation in progress. The item data-report slice and visual SQL query builder are in the working tree. The builder can save a definition, obtain generated SQL, and request a bounded SAP preview through the authenticated C# host. The executor is implemented but has not been packaged, imported, or tested against a live SAP session. Existing SAP configurations and reports have not been changed.

The operator has superseded the earlier no-direct-SQL rule **for Report Creator read-only queries only**. Query execution may use the borrowed DI API company's `Recordset.DoQuery()` after the host compiles an approved query definition. This does not authorize raw SQL entry, SQL from Angular or Rust, SQL writes, stored procedures, schema changes, direct database connections, or Service Layer. [SAP's Recordset documentation](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~Recordset.html) notes that `DoQuery()` is capable of data-changing statements; therefore the compiler and source registry are mandatory security boundaries, not optional UI checks.

## Current implementation

- The companion has a collapsible navigation sidebar and a Reports workspace with a private library, item field selection and ordering, code/name filtering, sorting, paged preview, save, duplicate, rename, and delete.
- Item views use schema version 1 and query plans use schema version 2. Both are stored under the current Windows user's `%LOCALAPPDATA%\SapB1AngularTauri\reports\<company>\definitions.json`. The Rust backend derives `<company>` from the authenticated SAP host on every library operation. It validates the dataset, fields, title, filter and sort options, page size, count, and file size. It writes by same-directory atomic replacement. SAP result rows are never persisted in that library.
- Preview uses the existing read-only, authenticated `list_items` operation. The C# host filters and sorts its DI API item catalog before paging, then reads detail objects only for visible rows. Export gathers at most 300 matching rows and protects CSV cells from spreadsheet formulas. A changed total or SAP session cancels export.
- The query builder stores structured definitions beside item views. Rust validates their source, fields, join, filters, grouping, and sort. The C# compiler accepts only registered identifiers and generates a single SQL Server `SELECT TOP 501`. The host executor recompiles the plan and calls `DoQuery()` on its STA worker only when the active company has the separate report-read assignment property. It counts at most 501 rows, then returns one bounded page. Saved filter values may contain business identifiers, although result rows are never saved.
- Angular build and tests, Rust unit tests, and the command contract check pass locally. The Windows native download behavior, live SAP result accuracy, and visual layout still require validation in the packaged client.

**Remaining gates:** package and live validation of the executor and per-company report-read property, representative Crystal/PLD examples and field mapping, Business Partner and Sales Order sources, measured large-company limits, print/PDF export feasibility, multi-page print validation, and live read-only SAP regression. Offline compilation does not prove SAP `DoQuery()` compatibility. R1 and R2 exit gates are not yet met. R3 has not started.

The verified source candidates and open checks are recorded in [the field catalog](report-creator-field-catalog.md).

## Goal and boundary

Add a report builder to the existing Angular, Tauri, Rust, and C# companion. Users will choose an approved SAP dataset, select fields, apply filters and sorting, preview the result, save a reusable report definition, and export or print it. Build filtered data reports first, then printable document layouts.

This is a companion-owned feature. It will not silently replace or register Crystal Reports or Print Layout Designer (PLD) layouts in SAP Business One. Existing SAP reports continue to work. Confirm whether the team's term “PDA” refers to PLD during discovery. SAP's [Report and Layout Manager](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~ReportLayoutsService.html) treats PLD and Crystal layouts as SAP-managed objects; importing a native Crystal report is a separate DI API workflow, not part of this creator.

Keep UI API and borrowed DI API through the C# host, authenticated local Named Pipe, company derived from the active SAP session, and serialized STA COM execution. The read-only SQL exception is limited to the report compiler described above. Report creation changes neither SAP configuration nor business data.

## Data-source constraint

The visual query builder uses a host-owned registry of approved sources, fields, join paths, filter operators, grouping rules, and aggregates. Users select from that registry and enter typed parameter values; they cannot enter SQL text, identifiers, join predicates, functions, or expressions. The C# host validates the complete definition and compiles a single bounded `SELECT` for the active company. Only the compiler output reaches `DoQuery()`. SQL Server is the first dialect; a different database type fails closed until its dialect and behavior are tested. See [Query builder architecture](report-creator-query-builder.md).

## Release sequence

### R0 — Source and export feasibility

1. Inventory the team's existing Crystal and PLD reports. Record the source objects, selection criteria, calculations, grouping, page layout, export format, and users for a few representative reports. Do not alter the originals.
2. Verify, against the installed SDK, the exact DI API properties and permissions needed for Item and Business Partner reports and one Sales Order document layout. Record unsupported fields and any fields that require a warehouse, price list, currency, or tax context.
3. Prototype a print-ready Angular view and PDF export on the packaged Windows/Tauri runtime. WebView2 exposes [PrintToPdfAsync](https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/winrt/microsoft_web_webview2_core/corewebview2?view=webview2-winrt-1.0.3856.49), but verify how the current Tauri build can access it. If it cannot, select a maintained renderer with an acceptable open-source license and verify pagination and fonts before committing to it.

**Exit gate:** field catalog, sample-report mapping, export decision, and measured data limits reviewed. No report is marked supported without a working read path.

### R1 — Filtered data reports

Build the report library and visual SQL creator for curated sources: Items and Item Groups, then Business Partners, Sales Orders, and Sales Order Lines. The builder offers a searchable field list, approved joins, selected columns in display order, typed parameters and filters, sorting, grouping, numeric totals where meaningful, a compact preview table, and page setup. Expose fields only after checking their meaning and permissions on the installed SDK and a representative company.

The C# host owns the source registry, query compiler, and DI API read. Angular sends a structured definition and page request through Rust and the existing IPC security boundary. The host validates source ID, field IDs, join paths, operators, parameter types, group/aggregate rules, limits, company, and session before executing. Apply filters in SQL before paging; do not silently filter only the displayed page. Keep COM calls on the existing STA queue. Use a hard result-row cap and an explicit “result too large” response. A client timeout does not necessarily cancel a blocked COM query; measure and document query duration in a test company before enabling wider sources.

Save versioned report definitions under the current Windows user's application data, separated by SAP company. Store layout and filter configuration only; do not persist SAP result rows. Import/export of definitions can be added after validating schema and removing company-specific or sensitive values. CSV export should use the report's visible field order and protect spreadsheet consumers from formula injection.

**Exit gate:** users can create, rename, duplicate, run, and delete their own definitions; two datasets return accurate filtered totals and pages; saved definitions reopen in the same company; disconnect and company change clear results; CSV matches the preview; no raw SAP data is cached on disk.

### R2 — Printable document layouts

Add a Sales Order layout using an explicitly selected DocEntry. Extend the read-only sales-order DTO only with verified fields needed for the layout: company header, document/customer references, dates, line details, currency, and SAP-calculated totals and taxes. Do not recalculate SAP accounting totals in Angular. Let users choose approved sections, labels, columns, page size, orientation, and footer text. Include a print preview with repeatable table headers, page breaks, and a PDF export route proven in R0.

Definitions remain companion-owned and versioned. A template created in one company must be reviewed before use in another. Printing or exporting must not register a SAP layout or change a document.

**Exit gate:** a known sales order renders correctly across one- and multi-page examples; values reconcile with the native SAP document; PDF/print layout is legible; the saved definition reopens; no SAP write or layout registration occurs.

### R3 — More sources and controlled sharing

Add purchase orders, inventory transfers, or other datasets one at a time after confirming a supported read path and field semantics. A single-document layout may be possible before a company-wide list. Consider administrator-distributed, data-free template packs for multi-user sharing. Company-wide reports, scheduled execution, SAP menu registration of generated reports, and migration of existing `.rpt` files require separate designs and authorization.

## Report definition contract

Use a versioned JSON schema with `id`, `schemaVersion`, `kind` (`data` or `document`), `datasetId`, title, selected field IDs, typed filters, sort/group/aggregate rules, page layout, and optional fixed text. Dataset IDs and field IDs come from the host registry. Reject unknown fields and operators, invalid ranges, oversized definitions, expressions, scripts, SQL fragments, and unbounded requests. Migrate old schema versions explicitly; never reinterpret an unknown version.

## Interface

Add **Reports** to the companion navigation. Use a dense report library table with name, dataset, kind, modified date, and actions. The creator should keep dataset/field choices on the left, preview in the main workspace, and formatting properties on the right when space allows. Keep **Run**, **Save**, **Print**, and **Export** visible in a sticky action bar. Support keyboard-driven field selection, filter entry, and column reordering; provide touch-sized targets without inflating the desktop layout. Show loading, row count, company, and last refresh near the preview.

## Security and quality gates

- Use only the active, authenticated SAP company and the logged-in user's existing SAP permissions. Report preview and export are read-only SAP operations.
- Validate every report request again in Rust and the C# host. Keep the existing pipe ACL, identity checks, per-launch proof, protocol/version checks, replay protection, and request limits.
- Escape SAP text in HTML and PDF. Treat report titles and fixed text as data, never executable markup. Bound result size and output file size. Confirm overwrite paths; export only after an explicit user action.
- Do not log customer details, report rows, full filters, or exported file contents. Include only diagnostic codes and timings in host logs.
- Test report-schema validation, filter/group/total semantics, pagination, company/session invalidation, CSV escaping, PDF page breaks, and fake-host cross-process IPC. Run a separately authorized read-only SAP test with representative records before release. No live SAP write is needed for this feature.

## Decisions to confirm before R1

1. Which current Crystal/PLD reports are the first migration targets, and which fields are essential?
2. Are report definitions private to each Windows user for the first release, or must several users share them immediately?
3. Which export formats are required at launch: CSV and PDF are planned; native Excel is deferred.
4. What maximum row count and acceptable preview time should apply on typical customer databases?
