# Report query builder

The development build has a visual Item Master query builder. Users can choose registered fields, the approved Item Groups join, typed filters, sorting, one grouping field, row count, and on-hand totals. They can save the definition and preview a bounded result. SQL CSV export and printable layouts remain to be built.

## Execution path

Angular sends a structured plan to Rust. Rust validates the source, field IDs, join ID, operators, value types, grouping, page, and size. The authenticated Named Pipe carries that plan to the C# host. The host validates it again and compiles SQL from fixed table and column identifiers. `compile_report_query` returns generated SQL for review. `execute_report_query` recompiles the plan and calls `Recordset.DoQuery()` through the borrowed DI API company on the existing STA worker. Neither Angular nor Rust can send SQL text for execution. The application opens no direct database connection.

SAP [documents](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKhelp/SAPbobsCOM~Recordset~DoQuery.html) that `DoQuery()` runs against the current logon company database. The [Recordset reference](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~Recordset.html) also documents data-changing capability. The host compiler therefore allows only a single generated `SELECT` with registered sources, fields, operators, and joins. Raw SQL, procedures, arbitrary functions, user-defined joins, SQL writes, cross-company queries, Service Layer, and direct database connections are outside scope.

## Current source and limits

The first registry contains `OITM` Item Master and the optional `OITB` Item Groups join on item group code. Approved fields are item code, name, group code/name, inventory UoM, company-wide on-hand quantity, and sales/purchase/inventory flags. `OITM.OnHand` is not warehouse-specific stock. SQL Server is the only implemented dialect. HANA and unknown database types fail closed.

The compiler emits `TOP 501`. The executor counts rows and returns `RESULT_TOO_LARGE` above 500; it sends only the selected 15- or 30-row page. It bounds cell length, page payload, and IPC frame size. Each page request reruns the query, so a changed SAP dataset can move rows between pages. Saved schema version 2 definitions contain the query plan and entered filter values, but no SQL or result rows. Existing version 1 item views remain readable. The definition library is scoped to the current Windows user and SAP company.

For packaged deployment, the assigned company must supply `B1AT_SCOPE=SALES_ORDER_WRITE` and the separate `B1AT_REPORTS=READ_ONLY` property. A missing or changed report property disables query execution while the rest of the add-on can still start. Older installed packages do not gain SQL report access. SAP user permissions continue to apply.

## Accepted soft timeout

The operator accepted a five-second soft timeout. The companion stops waiting after five seconds. The host checks elapsed time after `DoQuery()` returns and while reading rows, and discards a late result. SAP does not document a cancellation method for this synchronous call. The timeout **does not stop a query already running in SAP**; that call may continue on the serialized STA queue and briefly make other SAP operations busy. No live timing claim is made from offline tests.

## Validation before deployment

The C# compiler, Rust validation, Angular editor, authenticated compile/execute IPC, and fake-host cross-process flow pass offline tests. The DI API executor builds against the installed SDK without activating COM during tests. Before packaging and importing this revision, verify generated SQL syntax and field values on an authorized SQL Server SAP company, compare grouped totals with native SAP, and exercise no-match, over-500, timeout, disconnect, and company-change cases. Existing Crystal and PLD layouts remain untouched.

## Next report sources

Add Business Partners and Sales Order header and line datasets only after confirming field meaning, row grain, currency, tax, and permissions. A later printable layout should use the same bounded result model as the table preview. The field catalog should carry SAP meaning, source grain, units, supported filters, and required scope. Calculated fields need a restricted host-owned expression tree so preview, CSV, and PDF remain consistent. Sharing and version rollback should operate on definitions only, without changing SAP-managed Crystal or PLD reports.
