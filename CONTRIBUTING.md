# Contributing

Use Windows x64 for host and Tauri builds. Follow the prerequisite and local setup steps in [README.md](README.md). Keep changes to the Angular, Rust, C#, and JSON contracts in sync; run `npm run test:all` from `apps/desktop` and the isolated host/IPC checks before opening a pull request.

Do not commit `.env`, `addon.config.json`, protected profiles, local authorization files, SAP SDK binaries, generated packages, logs, or company data. Use example values in tests and documentation. Report errors with diagnostic codes and sanitized steps; omit connection strings, add-on identifiers, process arguments, and bootstrap descriptors.

Live SAP writes require an exact approved profile and SAP validation. The default packaged profile supports one read-only item lookup. An expanded test profile can permit all-item lookup and one sales-order test bound to its customer, item, and host session. A separate company-wide read-only profile permits item and sales-order lookup but disables all writes. Item-master writes remain disabled in every packaged profile. The fake host exercises item and sales-order flows without SAP COM. Sales-order deletion is represented by cancellation where SAP permits it.

Keep changes small and explain behavior, verification, and any deployment impact in the pull request. Do not run live SAP tests as part of automated CI.
