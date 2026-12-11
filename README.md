# SAP Business One Companion

A Windows desktop add-on built with Angular, PrimeNG, Tauri 2, Rust, and a C# SAP Business One SDK host. SAP starts the host; its temporary **Angular Tauri POC > Open Companion** menu opens the desktop window. Angular calls Rust, Rust uses an authenticated local Windows Named Pipe, and the host runs SAP UI API and DI API calls on one STA thread.

The companion can find items and sales orders. When the package is assigned to a company, it can create sales orders, change their due dates, and cancel open orders under the logged-in SAP user's permissions. Item-master writes are disabled. Sales-order deletion means SAP DI API `Documents.Cancel()`, since [`Documents.Remove()` is not supported for sales orders](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~Documents~Remove.html).

The header's Theme menu offers Violet, Ocean, and Graphite palettes for the full interface, plus System, Light, and Dark display modes. Choices are stored in the current user's WebView profile; System follows Windows appearance changes. They do not change SAP Business One settings.

The manual order form covers customer, due date, item codes, and quantities. The [POS JSON import](docs/pos-order-import.md) maps the supplied B1IF sample's external reference, dates, address, comments, warehouse, and price after VAT into a DI API sales order after operator review. It does not implement database-wide duplicate detection, payment, or the full SAP document model. Validate those requirements before production use. The repository contains no SAP SDK DLLs, SAP startup values, credentials, or database data. It does not use Service Layer. Business transactions use DI objects; controlled read-only SQL is authorized only for Report Creator. The SQL executor is in the development build and has not been tested against live SAP.

## Requirements

- Windows x64 with SAP Business One client and compatible, licensed UI API and DI API components. The build PC also needs the matching SDK and SAP ExtensionPackage tool. Confirm compatibility with your SAP administrator; the repository does not assert support for untested SDK builds.
- Visual Studio 2022 Build Tools or Visual Studio with MSBuild, .NET Framework 4.8 targeting pack, C++ build tools, and Windows SDK.
- .NET SDK, Node.js matching `apps/desktop/package.json`, npm, Rust MSVC toolchain, and WebView2 Runtime.
- PowerShell 5.1 or later.

Check the machine before building:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\check-prerequisites.ps1 -Mode All
```

## Set up a development checkout

```powershell
git clone https://github.com/gelowski1696/SAP-Angular-Tauri.git
cd SAP-Angular-Tauri
Copy-Item .\addon.config.example.json .\addon.config.json
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\set-local-env.ps1 -InitializeEmpty
```

Edit the ignored `addon.config.json` for your add-on. Set its Extension Manager name, four-part version, provider, namespace, contact, and **verified** SAP build. Keep the namespace stable across upgrades. The generator currently writes an MSSQL ARD; other database types have not been tested. Company databases and item codes belong in the protected runtime profile, not in add-on metadata.

The first three version components must match the npm, Tauri, and Cargo desktop versions. The fourth is the ARD revision. For a desktop version change, update `apps/desktop/package.json` and its lockfile, `apps/desktop/src-tauri/tauri.conf.json`, and `apps/desktop/src-tauri/Cargo.toml` and its lockfile. For a packaging-only revision, change the fourth component. Check the result with:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\check-addon-version.ps1
```

The Angular brand, SAP menu caption, window title, and Tauri application identifier are separate source values. Change those too when renaming the application. Give a redistributed build its own Tauri identifier.

The ignored `.env` is for **local SDK development**, not an installed add-on. `set-local-env.ps1` creates it with a current-user-only ACL. To fill it, run that script without `-InitializeEmpty`; it prompts for `SAP_B1_ADDON_IDENTIFIER` and `SAP_B1_SDK_DEV_CONNECTION` with masked input. The development connection value is session-specific. The SAP-assigned package below leaves `SboGuiApi.AddonIdentifier` unset and does not use either `.env` value. Never put `.env` in a ZIP or commit it.

## Build and test without SAP attachment

```powershell
cd .\apps\desktop
npm ci
npm run test:all
npm run format:check
npm run build
cargo fmt --manifest-path .\src-tauri\Cargo.toml -- --check
cargo clippy --manifest-path .\src-tauri\Cargo.toml --all-targets --locked -- -D warnings
cargo test --manifest-path .\src-tauri\Cargo.toml --locked --lib
cd ..\..
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-sap-host.ps1 -Configuration Release -Windowless
.\apps\sap-host\tests\SapHost.Tests\bin\x64\Release\net48\SapHost.Tests.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\test-crud-ipc.ps1 -SkipBuild
```

The host build accepts `-SapBusinessOneSdkPath` if registry discovery fails; use only a verified local DLL path. `test-crud-ipc.ps1` runs cross-process tests against a fake C# host. These checks do not attach to SAP or write business data. `ng serve` alone cannot connect to the live host.

## Items

The Items screen lists the connected company's item master data in a compact table. Search matches item code or name; the filter can restrict matching to either field. Sort by name or code and page through 15 or 30 rows. Select a name for item details. **Refresh** rebuilds the catalog after changes made in SAP.

The host uses DI API `SBObob.GetItemList()` for the code and name catalog, then retrieves full details only for visible rows. The table shows code, name, group, inventory UoM, usage flags, and active status. Stock and price are omitted because they need a warehouse and price list context. The first catalog request may take longer while the host builds its snapshot; the client uses a bounded 20-second deadline. Catalog browsing has passed offline and cross-process tests but has not yet been verified against the installed SAP client.

## Reports in the development build

The Reports screen builds **item data reports** from fields already returned by the authenticated DI API item catalog. Select and reorder columns, filter by code or name, sort, preview pages, and save definitions for the current Windows user and active SAP company. The library stores report settings only; it does not store SAP rows. The CSV export code caps output at 300 matching rows and escapes values that could become spreadsheet formulas; its native download behavior still needs a packaged-client test. Close the companion before upgrading it so Windows can replace its executable.

The development build also has a [visual SQL query builder](docs/report-creator-query-builder.md) for approved Item Master fields and the Item Groups join. It saves structured definitions and uses the authenticated C# host to compile and execute a bounded read-only query through DI API. Packaged deployment requires the assigned company to have `B1AT_REPORTS=READ_ONLY` in addition to its existing scope. The operator accepted a five-second soft timeout: the companion stops waiting, but a SAP call already running can continue. Generated SQL syntax and results **have not been tested live**. Business Partner reports, printable Sales Order layouts, and PDF output remain under development. Raw SQL entry and SQL writes are outside scope. Existing Crystal/PLD reports are unaffected.

Before packaging a revision, set a new four-part add-on version in the ignored `addon.config.json`; do not reuse a version already installed in SAP. Run the offline build and package checks, then validate read-only reporting in an authorized SAP test company before wider assignment.

## Build an ARD and ZIP

From the repository root, build and verify a stage, then pass its printed path to ExtensionPackage:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\package-phase-04b.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\package-phase-04b-extension.ps1 -StageDirectory '<printed stage path>'
```

The second command prints the importable ZIP and its SHA-256. It uses the locally installed, signature-checked SAP ExtensionPackage tool. If discovery fails, pass its verified executable path with `-ExtensionPackagePath`. Review the generated ARD name, version, provider, SAP build, ZIP hash, and your extension security settings before import. Building a ZIP does not install an add-on or grant live SAP access.

## Import and start

1. Stop an older version of the add-on and close its companion.
2. In SAP Business One Extension Manager, import the generated **ZIP** and assign it only to companies approved for sales-order writes and read-only Item Master report queries. The ARD supplies `B1AT_SCOPE=SALES_ORDER_WRITE` and `B1AT_REPORTS=READ_ONLY`.
3. Start the add-on in SAP Add-On Manager. Open the companion from **Angular Tauri POC > Open Companion** in the left Main Menu.

The SAP-assigned package is designed for import-and-start deployment. It does **not** require `.env`, a SAP add-on identifier, or `provision-phase-04b-profile.ps1` on each Windows PC. Before borrowing DI API or opening IPC, the host checks its SAP-installed location, file ACLs and packaged SHA-256 values, then attaches to UI API and reads the company-specific assignment property. Only the company reported by that UI API session enters the runtime allowlist. If the required sales-order property is absent or changed, startup stops. A company change ends the session.

The assigned scope allows item and sales-order reads, creation for eligible customers and sales items, and due-date updates and cancellation for open sales orders. SAP user permissions and document rules still apply. The UI requires a second click before cancellation. Item-master writes remain disabled. Assignment to a company therefore grants potentially consequential sales-order actions to users who have the corresponding SAP permissions; review company assignments before enabling this version.

The package leaves `SboGuiApi.AddonIdentifier` unset. That attachment mode has been observed in one test environment, but cross-PC compatibility and retrieval of the report assignment property still require live validation. If startup fails, inspect the current user's `%LOCALAPPDATA%\SapB1AngularTauri\logs\host-*.log` for a diagnostic code. Do not share SAP startup arguments or secrets.

Older packages remain on the protected per-user profile path. The automatic package policy takes precedence when this version is installed; an older `profile.dpapi` can remain for rollback. Do not run the legacy provisioning script against an SAP-assigned automatic package ZIP.

An ambiguous create, update, or cancel timeout can occur after SAP commits the change. Check the native SAP document before retrying. Cancellation may be irreversible. No automated test in this repository performs a live SAP write.

## Local SDK development

The development launcher uses explicit company and smoke-item arguments and reads `.env` only with `-UseEnv`. It requires separate authorization for the live session. A packaged profile for the same Windows user takes precedence over development authorization.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\prepare-local-live.ps1 -ApproveLiveScope -ExpectedCompanyDatabase '<test database>' -SmokeItemCode '<test item>'
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\start-phase-04a-live.ps1 -ValidateOnly -ExpectedCompanyDatabase '<test database>' -SmokeItemCode '<test item>'
# Run only for an authorized SAP session with a current SDK connection value:
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\start-phase-04a-live.ps1 -UseEnv -ExpectedCompanyDatabase '<test database>' -SmokeItemCode '<test item>'
```

Stop the host before refreshing local authorization, then add `-ReplaceExistingAuthorization` to `prepare-local-live.ps1`. The launcher checks the active company and SDK build before serving requests. For the optional UI API identifier omission diagnostic, see `scripts/test-ui-without-identifier.ps1`; a pass on one client does not establish general compatibility.

## Security and contributions

The Named Pipe protocol validates Windows user and logon identity, host instance and per-launch proof, protocol version, request size, session generation, and replay state. The host checks the active company and approved operation scope, and serializes SAP COM calls. It does not expose remote IPC. Read [CONTRIBUTING.md](CONTRIBUTING.md) before submitting changes. Keep SDK DLLs, `.env`, protected profiles, local authorization, build artifacts, logs, and SAP data out of Git.

The code is licensed under [MIT](LICENSE). SAP software remains subject to SAP's own licenses. See [Deployment security](docs/deployment-security.md) for the automatic package trust checks and remaining risks. For an example of adding another document type, see [Adding purchase orders](docs/adding-purchase-orders.md); purchase-order operations are not implemented here.

The [Report Creator implementation plan](docs/report-creator-plan.md) tracks the remaining data-source, print, and live validation gates.
