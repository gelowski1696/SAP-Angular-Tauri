# Contributing

Use Windows x64 for host and Tauri builds. Follow the prerequisite and local setup steps in [README.md](README.md). Keep changes to the Angular, Rust, C#, and JSON contracts in sync; run `npm run test:all` from `apps/desktop` and the isolated host/IPC checks before opening a pull request.

Do not commit `.env`, `addon.config.json`, protected profiles, local authorization files, SAP SDK binaries, generated packages, logs, or company data. Use example values in tests and documentation. Report errors with diagnostic codes and sanitized steps; omit connection strings, add-on identifiers, process arguments, and bootstrap descriptors.

The automatic package grants sales-order writes only after SAP starts it in an assigned company and the host verifies the package files and exact assignment property. Company assignment is an administrative authorization for eligible users to create orders and update or cancel open orders; SAP permissions still apply. The older fixed-company test profile limits changes to one order created in the current host session. Item-master writes remain disabled. The fake host exercises item and sales-order flows without SAP COM. Sales-order deletion is represented by cancellation where SAP permits it.

Keep changes small and explain behavior, verification, and any deployment impact in the pull request. Do not run live SAP tests as part of automated CI.
