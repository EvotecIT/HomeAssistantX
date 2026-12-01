---
name: homeassistantx
description: Inspect Home Assistant entities, Repairs, Energy and Recorder data, and apply authorized scoped dashboard or entity registry edits through HomeAssistantX. Use for meter and device hierarchy audits, cost sources, and live Home Assistant troubleshooting.
---

# HomeAssistantX

Use the connected HomeAssistantX MCP server first for the workflows it exposes. Start with targeted entity lookup, then read the current dashboard or registry configuration. Use the installed HomeAssistantX PowerShell module or SDK for operations absent from MCP.

## Entities and dashboards

- Once you know the exact entity ID, use `get_home_entity_state` for current state and timestamps. Request attributes when they are relevant.
- Use `get_home_history` for recorded state changes and `get_home_logbook` for activity entries. Give the exact entity ID and a short window with UTC offsets. Narrow the window if the result is truncated.
- Use `list_home_dashboards` for Lovelace paths and `get_home_dashboard` for view summaries. Request a specific view's configuration when checking cards for an entity reference.

## Energy and Recorder

- Use `get_home_live_power` for current watts, the main power flows, and top measured loads. Use the returned tracked subtotal and upstream links when describing nested meters. Missing readings are unavailable, and a device subtotal can cover only part of the home. Use Recorder for energy in kWh over a period.
- Use `get_home_energy` to read configured sources, device hierarchy and validation.
- Use `get_home_statistic_metadata` to check units and statistics. A cumulative energy meter needs a sum in kWh or the applicable volume unit. A power sensor uses W or kW and a mean. For recorded use query `get_home_statistics` with `Change`. For power history use `Mean`. Compare aligned time windows and distinguish provider update times from meter reading timestamps.
- Use `preview_home_energy_edit` for grid, solar, battery and water sources, the existing gas source, device changes, and device removal. Start from the exact statistics in `get_home_energy`. Review the proposed collections and `validationIssues`. Resolve blocking issues and check any Recorder warnings before applying.
- An outlet metered by an upstream circuit or another outlet belongs beneath that meter. If removing a meter with retained children, plan their upstream links explicitly or review the effect of `reparentChildren`. Set `water` for a removal from the water device list.
- After user authorization, submit the same edit with the preview's revision to `apply_home_energy_edit`. On a stale revision, read current preferences and review a new preview before retrying. Check the returned Home Assistant validation after saving.
- For gas costs, verify the provider's current meter, reading timestamp, and the currency-per-volume or currency-per-energy price. Vendor invoice totals and unit prices have different meanings.

## Repairs

Use `get_home_issues` and `get_home_entity_configuration`. The reference index covers known references. Inspect dashboard cards and dynamic templates when replacing or disabling an entity. Keep the existing entity ID when moving an entity's explicit area to its device. Related entities may inherit that area. Treat a restart and any device action as separate operations.

## Connection and write access

The bundled .NET 10 server reads `HOMEASSISTANTX_URL` and `HOMEASSISTANTX_TOKEN` from its launch environment. Keep the token in an approved local secret store and pass it only to the intended instance. Write tools require an administrator token, local `HOMEASSISTANTX_MCP_ALLOW_CHANGES=true` opt-in, and user authorization for the change. Verify write workflows against a disposable Home Assistant instance or a loopback test peer.
