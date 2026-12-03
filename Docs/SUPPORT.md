# Home Assistant support matrix

This matrix was checked against the official Home Assistant developer documentation and current frontend contracts on 26 August 2026. “Core coverage” means the documented external [REST API](https://developers.home-assistant.io/docs/api/rest/), [WebSocket API](https://developers.home-assistant.io/docs/api/websocket/), [Authentication API](https://developers.home-assistant.io/docs/auth_api/), and [Conversation API](https://developers.home-assistant.io/docs/intent_conversation_api/). Frontend operational commands and the [Supervisor API](https://developers.home-assistant.io/docs/api/supervisor/endpoints/) are marked separately because their compatibility and privilege boundaries differ.

## Status language

- **First class** — a named .NET API validates the request and decodes stable response fields.
- **Extensible** — a named .NET API owns the transport contract and returns `JsonElement` for deliberately open-ended data.
- **Raw** — available through the bounded, authenticated REST or WebSocket escape hatch, but without a named API.
- **Not supported** — the transport or lifecycle is not implemented and must not be claimed by consumers.

## Authentication

| Capability | Status | Public surface |
| --- | --- | --- |
| Long-lived token supplied by the host | First class | `StaticAccessTokenProvider` |
| OAuth authorization URL and code exchange | First class | `HomeAssistantOAuthClient` |
| OAuth refresh and refresh-token revocation | First class | `HomeAssistantOAuthClient` |
| Serialized proactive refresh and host-owned persistence | First class | `RefreshingAccessTokenProvider` |
| Rejected-token recovery | First class | Refresh-capable providers retry REST once after HTTP 401; WebSocket recovery opens a fresh session after `auth_invalid` |
| Temporary signed paths | First class | `HomeAssistantSystemClient.SignPathAsync` |
| Create a long-lived token | First class | `CreateLongLivedAccessTokenAsync`; sensitive and never used by live tests |
| Companion-app registration | First class / extensible | Authenticated `mobile_app` registration with stable fields and open app data; registration is an explicit mutation |
| Secure credential storage | Host-owned | Keychain, Credential Manager, or another platform store implements the provider/persistence callback |
| Custom recovery policy | Extensible | A custom token provider implements `IHomeAssistantAccessTokenRecovery`; static long-lived tokens remain fail-closed |

OAuth tokens are never logged or persisted by HomeAssistantX. A native application still needs an approved redirect URI advertised by its web client identifier.

## REST API

All endpoints currently listed in the official REST API reference have named methods.

| Endpoint family | Status | Notes |
| --- | --- | --- |
| API status, configuration, components | First class | Stable models preserve unknown fields |
| Event and service/action catalogs | First class / extensible | Action definitions and fields are typed; raw selectors, targets, responses, and unknown integration data are preserved |
| History and logbook | First class | Time ranges, entity filters, and history performance flags are supported |
| State list/read/create/update/delete | First class | State writes alter HA's state representation; they do not control the device |
| Service/action calls | First class / extensible | Fluent entity, device, area, floor, and label targets; optional response data preserved; typed controls can select WebSocket or REST at client configuration time |
| Fire event | Extensible | Named method with open event-data object |
| Camera proxy | First class | Bounded binary response with optional paired width/height request |
| Editable automation definitions | First class / extensible | Administrator-only get/save/delete of ID-backed automation definitions; future fields retained as JSON; runtime execution is separate |
| Calendars and calendar events | First class | REST discovery/read plus WebSocket create, update, delete, and reconnect-safe event-list subscriptions; timed and all-day boundaries supported |
| Error log | First class | Bounded plaintext response; consumers must treat log content as sensitive |
| Template rendering | First class | Bounded plaintext response and optional variables |
| Configuration check | First class | Typed valid/invalid result |
| Intent handling and conversation | Extensible | Named methods with forward-compatible JSON results |
| Integration-specific REST endpoints | Raw | `SendAsync<T>`, `SendTextAsync`, and `GetBytesAsync` retain authentication, same-origin, timeout, error, and size protections |

## WebSocket API and notifications

| Capability | Status | Notes |
| --- | --- | --- |
| Authentication and standard message frames | First class | Concurrent commands are correlated by identifier; fragmented frames are reassembled |
| Supported-features negotiation | First class | `supported_features` is command ID 1 and enables `coalesce_messages` version 1 by default |
| Ping/pong | First class | `PingAsync` |
| Subscribe/unsubscribe to events | First class | Bounded consumer queue and explicit completion |
| Subscribe to triggers | First class | Open trigger definitions; no polling |
| State snapshot plus live reconciliation | First class | Subscribes before snapshot, buffers races, reconnects, and emits missed changes |
| Fire event and call service/action | First class / extensible | Typed command construction with flexible results |
| Get states, config, services, panels | First class / extensible | Stable data typed where useful; open schemas preserved as JSON |
| Validate config | Extensible | Trigger, condition, and action fragments supported |
| Extract target and get applicable triggers/conditions/services | Extensible | Full HA target shape and `expand_group` supported |
| Entity registry list for display | Extensible | Compact HA response remains JSON to preserve its evolving abbreviated schema |
| List/change voice-assistant exposure | Extensible | Uses documented plural entity and assistant arrays |
| Signed paths and long-lived token creation | First class | Authentication commands with explicit secret boundary |
| Conversation processing | Extensible | REST and WebSocket entry points |
| Persistent notifications | First class | List, create/update by stable ID, dismiss one/all, and reconnect-safe current/added/updated/removed subscriptions |
| Notify entities | First class | Standard `notify.send_message` with typed entity, device, area, floor, or label targets; integration-specific legacy notify services remain generic actions |
| Calendar event management | First class | Create, update, delete, recurring-event references, and live range subscriptions |
| Energy dashboard | First class / extensible | Named preference read/update, capabilities, validation, provider forecasts, and fossil-energy calculations; integration-owned source/forecast fields are preserved as JSON |
| Recorder statistics | First class | Catalog and metadata, aggregated periods, validation, issue refresh, metadata/unit/sum maintenance, import, and explicit clearing |
| Weather | First class | Current observations, convertible units, service-response forecasts, and reconnect-safe daily/hourly/twice-daily subscriptions |
| Cameras | First class / extensible | Typed state/features, bounded snapshots, capabilities, HLS request, preferences, signed image/MJPEG paths, and reconnect-safe state updates |
| Media browsing | First class / extensible | Global media-source and per-player browse/search plus signed media resolution; recursive stable fields are typed and provider additions retained |
| Lovelace dashboards | First class / extensible | Panels, dashboard/resource collections, mode information, configuration read/write/delete; collection mutations require an administrator and storage mode |
| Companion-app webhooks | First class / extensible | Typed registration update, configuration, zones, and camera-stream calls plus a bounded raw command; encrypted registrations require a host-supplied NaCl SecretBox protector and fail closed without one |
| Other/custom commands | Raw | `RequestAsync` and `SubscribeAsync` |
| Coalesced message batches | First class | Object and array frames are decoded; byte and message-count limits reject oversized batches |

## Operations and troubleshooting

These APIs are grouped under `client.Operations`. Stable fields are typed while
open-ended Home Assistant payloads remain `JsonElement`.

| Capability | Status | Public surface |
| --- | --- | --- |
| Capability discovery | First class | `GetCapabilitiesAsync` reports available, unavailable, and permission-dependent capabilities |
| Structured system log | First class | `Logs.GetSystemLogAsync`; legacy plaintext endpoint remains separate |
| Repairs | First class / extensible | List issues, include ignored issues, get issue data, set ignored state |
| System health | Extensible | Collects the streamed `system_health/info` response into a bounded snapshot |
| Configuration entries | First class / extensible | List/filter/get, reload, enable/disable, start user-initiated reconfiguration, and continue an existing flow |
| Automation and script traces | First class / extensible | List summaries, retrieve one run, inspect related contexts |
| Update entities | First class | Discover update states, release notes, and invoke `update.install` |
| Diagnostics | First class / binary | List diagnostic handlers and download redacted config-entry or device diagnostics |
| Recorder history and maintenance | First class | REST history/logbook plus typed long-term statistics; purge, entity purge, enable/disable, import, correction, and clear operations are explicit mutations |

## Supervisor and Home Assistant OS

`client.Supervisor` supports two transports: the administrator-only Core
frontend proxy for normal remote clients and a separate direct Supervisor
bearer-token client for trusted app/add-on contexts.

| Capability | Status | Notes |
| --- | --- | --- |
| Supervisor and Core information | First class / extensible | `GetInfoAsync` models Supervisor component health/version, `GetOverviewAsync` models the combined installation, and Core-specific data remains extensible |
| Available updates | First class | Core, Supervisor, OS, and installed app targets |
| Apps/add-ons | First class / extensible | List/get plus install, update, start, stop, restart, and uninstall |
| Backups | First class / extensible | List and create full backups, including compression, location, password, database exclusion, and background mode |
| Jobs | First class / extensible | List recent jobs and retrieve one job |
| Resolution issues | Extensible | Supervisor resolution payload preserved |
| Logs | First class | Bounded Core, Supervisor, host, and app plaintext log retrieval |
| Restarts and updates | First class | Explicit typed targets with caller-owned confirmation |
| Raw endpoint | Protected raw | Root-relative paths only, authenticated transport, bounded response, error classification |
| Restore, wipe, recovery, shutdown | Deliberately unmodeled | Destructive recovery operations require an explicitly owned raw call and policy |

Supervisor capabilities require Home Assistant OS or a supervised installation
and suitable permissions. They are unavailable on Container and Core-only
installations. The direct transport uses a separate credential and never
reuses a Core bearer token against another origin.

## PowerShell

The binary module supports Windows PowerShell 5.1 and PowerShell 7. It exposes
task-level cmdlets over the .NET engine, a runspace-local default plus explicit
pipeline-capable connections, joined inventory discovery, typed controls,
target-oriented parameter sets, notification/calendar streaming, and `ShouldProcess`
for mutations. See [POWERSHELL.md](POWERSHELL.md).

## Registries and platform boundaries

`Registries.GetSnapshotAsync` provides raw typed area, floor, device, entity,
config-entry, and label data. The registry client also manages labels and
categories within caller-supplied scopes; tri-state updates distinguish omitted
fields from fields explicitly cleared to `null`. `Inventory.GetSnapshotAsync` joins those registries with live
states and the runtime action catalog. It applies Home Assistant's entity-area
fallback, resolves friendly names/aliases or native IDs, rejects ambiguous
matches, and retains raw objects for forward compatibility.

`Controls` provides typed standard calls for lights, switches, climate, covers,
media players, remotes, locks, routines, fans, valves, vacuums, lawn mowers,
alarms, sirens, humidifiers, water heaters, and common helpers. Media-player coverage includes state and
feature decoding, playback position, artwork, source and sound-mode lists,
queue/announcement playback, grouping, seek, repeat, shuffle, and playlist
operations. Remote coverage includes state/activity decoding plus typed power,
send, learn, and delete operations. These are validated service builders, not a second
product device model; runtime action discovery and the generic service client
remain available for every integration-defined action.

Most registry commands are frontend-facing Home Assistant commands rather than
the stable external API documented alongside the Core WebSocket commands. They
are therefore compatibility-sensitive even though loopback and live tests cover
them. Label/category lists are readable to ordinary users; create, update, and
delete operations require a Home Assistant administrator.

The following boundaries are intentional:

| Area | Status | Reason |
| --- | --- | --- |
| Instance discovery over mDNS | First class for IPv4 | Dependency-free bounded `_home-assistant._tcp.local` discovery returns untrusted hints and never auto-connects; IPv6-only discovery is not claimed |
| Native companion-app registration and webhook lifecycle | First class / extensible | Registration and stable webhook commands are typed; host owns secret storage, app lifecycle, and the NaCl SecretBox implementation used for encryption |
| HACS/custom repository package installation | Not modeled | Not a stable Core package-management contract; Supervisor apps are supported separately |
| Full streaming transport and transcoding | Consumer-owned | HomeAssistantX returns HA stream/media paths and metadata; playback, codecs, buffering, and rendering belong to Tactra/CasaRay hosts |
| Product device-domain normalization | Consumer-owned | CasaRay/Tactra map joined HA inventory into their own product models and safety/UI policy |
| HomeKit protocol/bridge | Out of scope | Separate protocol and credential model; not part of HomeAssistantX |

## Calendar time-zone data

Recorder and Energy use the compiled IANA time-zone table bundled in
`HomeAssistantX.dll` to validate calendar periods. The table includes IANA
rules and Unicode CLDR Windows mappings. Windows identifiers use the system's
rules when available. The [data notices](../Sources/HomeAssistantX/Protocol/TimeZones/TimeZoneData.Notices.txt)
record the bundled versions and are included in the assembly and NuGet package.

To refresh the table, update the version and SHA-256 pins in
[`Build/Generate-TimeZoneData.py`](../Build/Generate-TimeZoneData.py) and run
`python3 Build/Generate-TimeZoneData.py` from the repository root on Linux or
WSL with Python 3.12 or later, Make, and a C compiler. Commit the generated
table and notices with the pin changes. The generator verifies the Gregorian
400-year recurrence before it stores a single cycle of future transitions.

## Evidence

The normal contract suite runs against a real loopback HTTP/WebSocket peer, including rejected-token recovery, exactly-once retry, fragmented and coalesced frames, malformed and oversized batch rejection, out-of-order responses, bounded bodies, OAuth refresh concurrency, cancellation, subscription failure, reconnect, and missed-state reconciliation. It runs on .NET Framework 4.7.2 and .NET 10.

The optional live suite is read-only. It validates the configured real instance's API status, configuration, components, event and service catalogs, state REST/WebSocket parity, panels, registries, signed paths, subscription setup, recent history and Recorder statistics when available, Energy preferences/validation/forecasts when configured, current weather and forecast subscriptions when available, operational capability discovery, system logs, Repairs, diagnostics handlers, configuration entries, update discovery, and accessible Supervisor inventory. Local mDNS discovery is also read-only. It does not register a companion app, call services, fire events, create tokens, alter Energy or Recorder data, install updates, restart components, create backups, expose entities, or otherwise mutate the home.
