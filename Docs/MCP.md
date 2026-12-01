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
| Read current home, grid, solar, battery and device power | `get_home_live_power` |
| Check units, sums and means for exact IDs | `get_home_statistic_metadata` |
| Read bounded and dated consumption or power aggregates | `get_home_statistics` |
| Edit grid, solar, battery, gas, or water and maintain the device hierarchy | `preview_home_energy_edit`, `apply_home_energy_edit` |
| Inspect registry assignment and indexed references | `get_home_entity_configuration` |
| Move an explicit entity area to its device or disable one entity | `move_home_entity_area_to_device`, `disable_home_entity` |

Recorder queries use explicit start and end times with offsets. Use `Change` for cumulative consumption and `Mean` for power. Use a short window for five-minute samples.

Use `get_home_live_power` or the SDK's `Energy.GetLivePowerSummaryAsync` for instantaneous watts. The summary uses the whole-home meter when it is reporting. Otherwise it balances the configured grid, solar and battery sources when all of their live readings are usable. Split grid and battery meters preserve readings in both directions. A directional total is unavailable when any required reading for that direction is missing. The result supports both grid meter formats and includes each meter's report timestamp when Home Assistant provides it.

The tracked device subtotal counts a reporting upstream meter once. Its descendants are still listed for detail. When an upstream reading is missing, the highest reporting descendants contribute instead. Meters must be linked in the Energy dashboard for physical overlap to be recognized. A missing upstream link target, duplicate device statistic or cycle makes the tracked subtotal unavailable. Untracked watts are the difference between home consumption and the available tracked subtotal when both are consistent. This difference can include devices with missing readings.

`maxDevices` limits the displayed meters, ordered by power, and leaves all totals based on the full configured list. This tool reports watts. Use Recorder for kWh today or any other period.

History and logbook reads take one exact entity ID, explicit timestamps, and a window up to seven days. They return up to 50 entries by default and accept a limit up to 200. If the result is truncated, narrow the window. History uses Home Assistant's significant-change behavior and may include the state at the start of the window. Use `includeAttributes` on an exact state read when the state value and timestamps are insufficient.

Use the dashboard summary to find view paths. Omit `urlPath` for the default Lovelace dashboard. Supply `viewPath` to read one named view's raw configuration, or use `includeConfiguration` to inspect the whole dashboard, including views without paths or custom configuration. For an automatically generated dashboard without saved configuration, choose another dashboard from the list.

### Energy edits

Read the current configuration with `get_home_energy`. Use `sources` for grid, solar, battery and water. Each entry takes a lowercase `type`, a `fields` object, and an optional `matchStatisticId`. Match one existing source by its exact usage or power statistic. Omit the match to add a source. The SDK retains omitted fields and clears optional fields set to null.

| Source | Editable fields |
| --- | --- |
| Grid | `stat_energy_from` (import), `stat_energy_to` (export), `stat_rate` or `power_config`, `cost_adjustment_day`, `stat_cost`, `stat_compensation`, and the entity or fixed prices `entity_energy_price`, `number_energy_price`, `entity_energy_price_export`, `number_energy_price_export` |
| Solar | `stat_energy_from` (production), `stat_rate`, `config_entry_solar_forecast` |
| Battery | `stat_energy_from` (discharge), `stat_energy_to` (charge), `stat_rate` or `power_config`, `stat_soc`, `capacity` |
| Water | `stat_energy_from` (volume), `stat_rate` (flow), `stat_cost`, `entity_energy_price`, `number_energy_price` |

Each source also accepts `name`. Grid edits use the unified grid format. In `power_config`, use one `stat_rate`, one `stat_rate_inverted`, or a pair of `stat_rate_from` and `stat_rate_to`. To switch from that configuration to a standalone `stat_rate`, send `"power_config": null` with the new rate.

Use `gas` to replace the sole configured gas meter and select an optional unit-price entity. Use `devices` to edit electricity meters and their upstream relationships. In `deviceRemovals`, supply an exact `statisticId`. Set `water` for the water-device list. If the target still has a retained child, either edit the child's upstream link in the same batch or opt in with `reparentChildren`. That option moves retained children to the nearest retained upstream meter, or to the top level. A removal changes the dashboard entry.

```json
{
  "sources": [
    {
      "type": "grid",
      "matchStatisticId": "sensor.grid_import",
      "fields": { "stat_energy_to": "sensor.grid_export" }
    },
    {
      "type": "water",
      "fields": { "stat_energy_from": "sensor.water_total" }
    }
  ],
  "deviceRemovals": [{ "statisticId": "sensor.retired_outlet" }]
}
```

Preview checks the proposed source shape and edited device relationships. It also checks available Recorder metadata for the edited sources' totals, rates, and cost statistics. Missing metadata is reported as a warning because a newly configured statistic may still be pending. Review `validationIssues` and `canApply` before using the revision. The SDK rechecks blocking findings before applying and reads back the affected collections afterward.

Core's `energy/validate` checks saved preferences. Its findings appear in the apply result. A preview uses SDK checks and makes no saves. Home Assistant lacks an atomic compare-and-swap, so concurrent editors can still race during the save itself. If the revision is stale, review a new preview.

For registry changes check automations, templates and dashboards. The reference index covers references the server can discover. Disabling an entity does not issue its device action. A subsequent restart or reload is a separate operation.

## Prepare an automation

Use `get_home_actions` to inspect available actions. Read the editable definition with `get_home_automation_definition`, then run `validate_home_automation_draft` on the draft. Submit the full definition to `save_home_automation_definition` with its current revision, or the literal `new` for creation. Validation checks the definition fragments. Home Assistant validates the complete definition when saving.

Writes are off by default. Launch the local server with `HOMEASSISTANTX_MCP_ALLOW_CHANGES=true` only for authorized changes. The connected Home Assistant token also needs administrator access. Logs, traces and configuration can contain private information.

## PowerShell and .NET

Use `Get-HomeAssistantEnergy`, `Get-HomeAssistantStatistic`, `Get-HomeAssistantEntity` and `Get-HomeAssistantIssue` from PowerShell. Preview with `Edit-HomeAssistantEnergy -EditJson`, then pass the returned revision to apply. The apply supports `-WhatIf` and `-Confirm`. Use `Set-HomeAssistantEnergy` when intentionally replacing an entire preferences collection.

The .NET equivalents are `HomeAssistantClient.Energy`, `.Recorder`, `.Registries`, `.Inventory`, `.Operations` and `.Automations`.
