# HomeAssistantX MCP server

HomeAssistantX provides a local stdio MCP server for Home Assistant discovery, diagnostics, Energy and Recorder queries, and reviewed configuration edits. It uses the same SDK as the PowerShell module and needs .NET 10.

## Connect

Install the published [.NET tool](https://www.nuget.org/packages/HomeAssistantX.Mcp) using the .NET 10 SDK.

```powershell
dotnet tool install --global HomeAssistantX.Mcp
```

Configure the client to launch `homeassistantx-mcp` with `HOMEASSISTANTX_URL` and `HOMEASSISTANTX_TOKEN` in its process environment. Supply credentials from a local secret store. The server sends protocol messages to stdout and diagnostics to stderr.

Version 0.1.1 covers discovery, Repairs, logs, traces and automations. Use the plugin built from this checkout for the entity inspection, history, logbook, dashboard, Energy, Recorder and registry tools until they reach the published tool.

## Package the Codex plugin

```powershell
./Build/Build-CodexPlugin.ps1 -Destination ./artifacts/homeassistantx
```

The output is a local marketplace with the packaged plugin under `plugins/homeassistantx`. It contains the Codex manifest, the operating skill, the MCP configuration, and the framework-dependent server. Codex launches the bundled server with `dotnet` from PATH and forwards `HOMEASSISTANTX_URL`, `HOMEASSISTANTX_TOKEN`, and the optional `HOMEASSISTANTX_MCP_ALLOW_CHANGES` from its launch environment. Set those variables through your trusted local launcher before starting Codex. The plugin configuration contains only the variable names.

```powershell
codex plugin marketplace add ./artifacts/homeassistantx
codex plugin add homeassistantx@homeassistantx-local
```

You can also install HomeAssistantX from the local catalog in the desktop app. See [local plugin setup](https://developers.openai.com/plugins/build/plugins#install-a-local-plugin-manually) for marketplace details.

If Codex starts outside your credential-aware shell, use a launcher in your local marketplace copy. Set the server's `command` and `args` in `.mcp.json` to invoke the launcher. Have it read the connection from your OS credential store and start `dotnet server/HomeAssistantX.Mcp.dll` with that environment on the inherited stdin, stdout, and stderr. The launcher must run without interactive prompts or logging on stdout. Keep this configuration local and rebuild it when replacing the marketplace copy.

For development, use the same environment and run `dotnet run --project HomeAssistantX.Mcp --configuration Release`.

## Inspect and edit Home Assistant

| Task | Tools |
| --- | --- |
| Discover entities and check availability | `get_home_overview`, `find_home_entities` |
| Read the current state of an exact entity | `get_home_entity_state` |
| Inspect recorded state changes and logbook events for an exact entity | `get_home_history`, `get_home_logbook` |
| List Lovelace dashboards and inspect views or raw configuration | `list_home_dashboards`, `get_home_dashboard` |
| Diagnose issues, logs and executions | `get_home_issues`, `get_home_errors`, `get_home_traces`, `get_home_trace` |
| Read Energy sources, device hierarchy and validation | `get_home_energy` |
| Check units, sums and means for exact IDs | `get_home_statistic_metadata` |
| Read bounded and dated consumption or power aggregates | `get_home_statistics` |
| Add or replace meters, change upstream links, or switch the existing gas source and unit price | `preview_home_energy_edit`, `apply_home_energy_edit` |
| Inspect registry assignment and indexed references | `get_home_entity_configuration` |
| Move an explicit entity area to its device or disable one entity | `move_home_entity_area_to_device`, `disable_home_entity` |

Recorder queries use explicit start and end times with offsets. Use `Change` for cumulative consumption and `Mean` for power. Use a short window for five-minute samples.

History and logbook reads take one exact entity ID, explicit timestamps, and a window up to seven days. They return up to 50 entries by default and accept a limit up to 200. If the result is truncated, narrow the window. History uses Home Assistant's significant-change behavior and may include the state at the start of the window. Use `includeAttributes` on an exact state read when the state value and timestamps are insufficient.

Use the dashboard summary to find view paths. Omit `urlPath` for the default Lovelace dashboard. Supply `viewPath` to read one named view's raw configuration, or use `includeConfiguration` to inspect the whole dashboard, including views without paths or custom configuration. For an automatically generated dashboard without saved configuration, choose another dashboard from the list.

For Energy edits use the same edit reviewed in preview with the returned revision. If the revision is stale, review a new preview. The SDK preserves fields outside the edit, rejects invalid upstream relationships, rereads the affected collections and returns Home Assistant validation. Home Assistant lacks an atomic compare-and-swap, so concurrent editors can still race during the save itself. Validation warnings in a successful response describe the saved state.

For registry changes check automations, templates and dashboards. The reference index covers references the server can discover. Disabling an entity does not issue its device action. A subsequent restart or reload is a separate operation.

## Prepare an automation

Use `get_home_actions` to inspect available actions. Read the editable definition with `get_home_automation_definition`, then run `validate_home_automation_draft` on the draft. Submit the full definition to `save_home_automation_definition` with its current revision, or the literal `new` for creation. Validation checks the definition fragments. Home Assistant validates the complete definition when saving.

Writes are off by default. Launch the local server with `HOMEASSISTANTX_MCP_ALLOW_CHANGES=true` only for authorized changes. The connected Home Assistant token also needs administrator access. Logs, traces and configuration can contain private information.

## PowerShell and .NET

Use `Get-HomeAssistantEnergy`, `Get-HomeAssistantStatistic`, `Get-HomeAssistantEntity` and `Get-HomeAssistantIssue` from PowerShell. Preview with `Edit-HomeAssistantEnergy -EditJson`, then pass the returned revision to apply. The apply supports `-WhatIf` and `-Confirm`. Use `Set-HomeAssistantEnergy` when intentionally replacing an entire preferences collection.

The .NET equivalents are `HomeAssistantClient.Energy`, `.Recorder`, `.Registries`, `.Inventory`, `.Operations` and `.Automations`.
