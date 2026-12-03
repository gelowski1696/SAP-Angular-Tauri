# SAP Business One Companion

Windows desktop add-on built with Angular, PrimeNG, Tauri 2, Rust, and a C# SAP Business One SDK host. The host attaches to the running SAP client through UI API, borrows its DI API company, and serves the companion through an authenticated local Windows Named Pipe. The installed add-on starts from SAP Business One and opens the companion from a temporary menu.

## Current scope

The desktop has item and sales-order screens. Item lookup accepts any item code when an expanded packaged profile is provisioned. Item-master create, update, and removal remain disabled in the live host. The sales-order screen supports create, read, due-date update, and cancellation through DI API. The earlier single-order test profile permits one order per host session with an approved customer, item, and quantity; only that order can be updated or cancelled. A separate read-only profile permits item and sales-order lookup. The runtime-company profile binds to the company reported by the running SAP UI API client and checks a protected allowlist. Its optional create scope permits new sales orders for eligible customers and sales items in that company while keeping updates and cancellations disabled. The runtime-company profile omits `SboGuiApi.AddonIdentifier`. Offline fake-host tests exercise the broader CRUD paths without SAP COM. An offline build does not change an installed add-on.

[SAP does not support `Documents.Remove()` for sales orders](https://help.sap.com/doc/089315d8d0f8475a9fc84fb919b501a3/10.0/en-US/SDKHelp/SAPbobsCOM~Documents~Remove.html). The sales-order delete action uses `Documents.Cancel()` and remains subject to SAP document rules. The sales-order form is intentionally small: customer code, due date, item codes, and quantities. It does not cover pricing, tax, warehouse, payment, or the full SAP sales-order model. Do not use it for production transactions without completing field design, write authorization, and SAP validation.

The repository contains no SAP SDK binaries, SAP startup values, or credentials. Developers need their own licensed SAP Business One client and SDK installation for live development.

### Sales-order permissions

Version `0.2.0.6` adds an optional create-only runtime profile. It reports separate create and modify permissions; **New order** is enabled only when the create scope is provisioned. The host checks the bound company, customer type, and item sales eligibility before calling DI API. Update and cancellation remain denied in that profile. A read-only profile reports `salesOrderAuthorized=false`, which disables **New order** and causes the host to reject write requests. A UI change alone cannot grant write access.

For an example of extending this architecture with purchase-order create, due-date update, and cancellation, see [Adding purchase orders](docs/adding-purchase-orders.md). The example is implementation guidance; purchase-order operations are not enabled in this release.

## Prerequisites

Use a Windows x64 development machine. Install:

- SAP Business One client and a matching, licensed SAP Business One SDK with UI API, DI API, and the ExtensionPackage tool. Check installed components and compatibility with your SAP administrator; this repository does not claim support for an untested SDK build.
- Visual Studio 2022 or Build Tools with MSBuild, .NET Framework 4.8 targeting pack, C++ build tools, and Windows SDK.
- .NET SDK, Node.js satisfying `apps/desktop/package.json` (`^22.12.0` at this revision), npm, Rust MSVC toolchain, and WebView2 Runtime.
- PowerShell 5.1 or later for the repository scripts.

Check the machine before building:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\check-prerequisites.ps1 -Mode All
```

Review any `BLOCKED` checks. A missing SDK prevents the live host build; it does not justify copying SAP DLLs into Git.

## Local setup

```powershell
git clone https://github.com/gelowski1696/SAP-Angular-Tauri.git
cd SAP-Angular-Tauri
Copy-Item .\addon.config.example.json .\addon.config.json
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\set-local-env.ps1
```

The last command prompts for the SAP Implementation Add-On Identifier and SDK development connection value without echoing them. It writes an ignored `.env` with a current-user-only Windows ACL. Use `-InitializeEmpty` if you do not yet have those values. `.env.example` documents the two key names. The identifier is optional only for the runtime-company packaged profile described below; development and older packaged profiles still require it. The SDK development connection value is supplied by SAP for a session; do not assume it is reusable. `.env` is **not** copied into an ARD or ZIP and is not required to start an already provisioned add-on.

For an explicitly authorized local read-only development session, build the Release host and companion, then prepare local authorization files using explicit company and item arguments. This records approval for that company, item, temporary SAP menu, and authenticated local IPC without attaching to SAP. The launcher reads `.env` only when `-UseEnv` is supplied. A packaged profile for the same Windows user takes precedence and blocks this development path; use a separate development Windows account or the packaged flow instead of modifying an installed profile.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\prepare-local-live.ps1 -ApproveLiveScope -ExpectedCompanyDatabase '<test database>' -SmokeItemCode '<test item>'
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\start-phase-04a-live.ps1 -ValidateOnly -ExpectedCompanyDatabase '<test database>' -SmokeItemCode '<test item>'
# Only when a live SAP session is separately authorized and the connection value is current:
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\start-phase-04a-live.ps1 -UseEnv -ExpectedCompanyDatabase '<test database>' -SmokeItemCode '<test item>'
```

To refresh existing local authorization after changing a binary or scope, stop the host and add `-ReplaceExistingAuthorization` to the preparation command. The preparation script refuses to run while a host is active. The launcher still verifies the active SAP company and SDK build before serving the companion.

Keep `.env`, local authorization files, build output, SDK DLLs, package ZIPs, and protected profiles out of commits. Never paste the identifier or connection value into issues, logs, screenshots, or chat.

### Add-on name and version

Edit the ignored `addon.config.json` before packaging. Its fields set the Extension Manager display name, four-part ARD version, provider, provider namespace, contact, and tested SAP build. Company databases and smoke items are supplied to local development commands or protected profile provisioning, not stored in add-on metadata. Replace all placeholders with your own verified values. Keep the provider namespace stable for upgrades; use a different namespace for an unrelated add-on. The contact may be a domain or HTTP(S) URL. `sapBuild` is the build shown by the connected SAP client, not a guessed SDK version. The package generator currently targets an MSSQL-based SAP B1 client; other database types are untested.

```json
{
  "name": "My SAP Add-on",
  "version": "1.0.0.0",
  "provider": "Example Company",
  "namespace": "ExampleCompany.MySapAddon",
  "contact": "https://example.com/support",
  "sapBuild": "10.00.000"
}
```

The first three version components must match the desktop's npm, Tauri, and Cargo package versions. The fourth is the SAP ARD revision. For example, `1.0.0.2` packages desktop version `1.0.0` as ARD revision `2`. For a desktop release change, run `npm version 1.0.0 --no-git-tag-version` in `apps/desktop`, set `version = "1.0.0"` in `apps/desktop/src-tauri/Cargo.toml`, set `"version": "1.0.0"` in `apps/desktop/src-tauri/tauri.conf.json`, run `cargo check --manifest-path apps/desktop/src-tauri/Cargo.toml` to update `Cargo.lock`, and then set `addon.config.json` to `1.0.0.0`. For an ARD-only revision, change only the fourth component. Verify before packaging:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\check-addon-version.ps1
```

The Angular brand, SAP menu caption, Tauri window title, and Tauri application identifier are separate source values. Changing the ARD name alone does not rename those surfaces. Set a unique Tauri identifier before distributing your own build; `com.example.sapb1companion` is an example. Search for the old text in `apps/desktop/src/app`, `apps/desktop/src-tauri/tauri.conf.json`, and `apps/sap-host/src/SapHost.Core/MenuManagement.cs` when rebranding the whole application. `addon.config.json` is local and ignored, so each developer must create it.

## Build and test

Run checks without a live SAP session:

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

The host build can use `-SapBusinessOneSdkPath` if registry discovery fails; pass the verified local `SAPBusinessOneSDK.dll` path. `test-crud-ipc.ps1` starts a fake C# host under an isolated temporary `LOCALAPPDATA`, exercises Rust/C# IPC in another process, then removes its bootstrap. It does not activate SAP COM or write business data. A normal Angular development server does not provide a live SAP connection.

To check whether the current SAP client accepts a UI API attachment without `SboGuiApi.AddonIdentifier`, run the following optional diagnostic in the same interactive Windows session. It requires the current SDK development connection value in the protected local `.env` and an explicit expected company argument. It connects to UI API, verifies the company, and releases its COM objects. It does not attach DI API, register a menu, or change business data. A pass applies only to the tested SAP client and licensing environment; it does not prove that the packaged add-on works without an identifier.

```powershell
powershell -NoProfile -STA -ExecutionPolicy Bypass -File .\scripts\test-ui-without-identifier.ps1 -ExpectedCompanyDatabase '<test database>'
```

## Build ARD and ZIP offline

The first command builds the host and desktop, then creates a verified stage. Copy the `stage=...` path from its output into the second command. The second command runs the installed, signed SAP ExtensionPackage tool and produces a root ARD plus seven allowlisted x64 payload files in a ZIP. If the tool is elsewhere, pass its verified path with `-ExtensionPackagePath`.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\package-phase-04b.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\package-phase-04b-extension.ps1 -StageDirectory '<stage path>'
```

The output directory and ZIP SHA-256 are printed. Packaging is offline: it does not import, assign, start, or attach to SAP. Before import, verify the generated ARD name/version/provider, ZIP hash, SDK compatibility, and your organization's extension security settings. The protected profile controls company and operation scope; changing `addon.config.json` does not change a provisioned profile or installed add-on.

### Import and first start

Import and company assignment are administrator actions performed in SAP Business One Extension Manager. Use the generated ZIP, not the stage directory. After importing and assigning the extension, stop any existing host before provisioning a new profile. Run the following with the printed ZIP path and SHA-256, then enter the SAP Implementation Add-On Identifier at the masked prompt. The default profile is bound to the current Windows user and ZIP hashes; it remains single-item and read-only.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\provision-phase-04b-profile.ps1 -PackageZip '<generated ZIP>' -ExpectedZipSha256 '<printed SHA-256>' -ApproveLiveScope -ExpectedCompanyDatabase '<test database>' -SmokeItemCode '<test item>'
```

If `.env` was created with `scripts/set-local-env.ps1`, add `-UseEnv` to read the identifier from that current-user-only file without a prompt. The SDK development connection value is not used for packaged profile provisioning. If a profile already exists and the registered host is stopped, add `-ReplaceExistingProfile`. Provision again only when the packaged host or companion hash changes, the approved scope changes, or a different Windows operator will run the add-on. It is not needed at every start. Start the assigned add-on in SAP Add-On Manager, then use **SAP B1 Companion → Open Companion** in the left Main Menu. Import, assignment, profile provisioning, and startup are separate steps; the build scripts do none of them.

For an explicitly approved one-order test, add `-ApproveExpandedReadScope -ApproveSingleSalesOrderTest -SalesOrderCustomerCode '<approved customer>' -SalesOrderItemCode '<sales-eligible item>'` to the provisioning command. The host verifies the sales item at startup and refuses to run if it is not active and sales-eligible. The profile permits lookup of any item code in the approved company and one sales order with the configured customer and item, quantity 1. A creation attempt consumes the one-order allowance for that host session. Only the created DocEntry may be retrieved, updated, or cancelled. Item-master writes remain disabled. Verify the customer and item in SAP before attempting the write. SAP may reject creation or cancellation under its business rules; check the returned diagnostic code.

For company-wide **read-only** lookup of items and sales orders, instead add `-ApproveExpandedReadScope -ApproveAllSalesOrderReads`. Do not add `-ApproveSingleSalesOrderTest` or customer/item write parameters. This profile allows lookup by DocEntry across host restarts while keeping item and order create, update, and cancel disabled.

### Runtime company and omitted UI identifier

The same ARD and ZIP can be assigned to different companies without rebuilding it. For each Windows operator, provision a protected profile listing the permitted SAP company databases. The host reads the active database from the attached UI API session, checks it against that list, borrows the DI API company, verifies that both APIs report the same database, and binds IPC to it. A company change ends the session. The profile also leaves `SboGuiApi.AddonIdentifier` unset. This is an opt-in compatibility path; confirm it with the installed SAP client and licensing configuration before deployment. The SDK development connection value is not used when SAP starts the packaged add-on.

After stopping the existing host, run this command with the verified ZIP and SHA-256. Replace the database list with the exact databases authorized for that operator; it can contain up to 16 names. The first is recorded as the profile's primary company. No add-on identifier prompt appears. The example below authorizes only the test company and no SAP writes:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\provision-phase-04b-profile.ps1 -PackageZip '<generated ZIP>' -ExpectedZipSha256 '<printed SHA-256>' -ApproveLiveScope -ApproveExpandedReadScope -ApproveAllSalesOrderReads -ApproveRuntimeCompanyScope -AllowedCompanyDatabases 'SBOTEST_ANSI' -OmitUiIdentifier -ReplaceExistingProfile
```

The ZIP and profile are separate. Import and assign the ZIP through Extension Manager, provision the profile for the Windows user who will run SAP, then start the add-on. This mode permits read-only item and sales-order lookup in the selected allowed company. Sales-order and item-master writes are disabled. The earlier fixed-company profiles retain their identifier requirement and behavior. A profile for another company requires its own explicit allowlist and SAP authorization; do not use a wildcard.

To enable **New order** for any eligible customer and sales item in the allowed company, add `-ApproveAllSalesOrderCreates` to that runtime-company provisioning command. This is a distinct create-only profile: it does not allow sales-order update or cancellation, and item-master writes remain disabled. Stop the existing host before replacing the profile. The host checks customer and item eligibility through DI API before each create. After an ambiguous timeout, inspect SAP for the order before retrying; a response failure can occur after SAP commits a document.

## Architecture and safety

Angular calls Tauri commands; Rust authenticates to the local C# host; the host serializes SAP COM work on one STA thread. The current protocol limits request size, validates host and Windows logon identity, rejects stale sessions and replayed requests, and checks the company and profile scope. The default packaged profile remains read-only. It has no remote IPC or Service Layer dependency. Do not use direct SQL for business data.

This project is licensed under [MIT](LICENSE). SAP SDK and client components remain subject to SAP's own licenses and must be installed separately.
