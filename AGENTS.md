# HomeAssistantX

C# client library for Home Assistant Core and Supervisor over REST and
WebSocket, with a PowerShell module and an MCP server (`homeassistantx-mcp`).

## Layout

- `Sources/HomeAssistantX/`: the library. `Rest/`, `WebSockets/`, `Protocol/`,
  `Authentication/` and `Subscriptions/` for transport; `Inventory/`,
  `Controls/`, `Services/` and one folder per Home Assistant area (`Energy/`,
  `Recorder/`, `Media/`, `Supervisor/` and so on).
- `Sources/HomeAssistantX.PowerShell/`: binary cmdlets (`Cmdlets/`) on the shared
  `AsyncPSCmdlet` base.
- `Module/HomeAssistantX/` contains the module manifest, loader, and generated help.
- `Sources/HomeAssistantX.Mcp/`: MCP server packaged as a .NET tool.
- `Tests/HomeAssistantX.Tests/`: xUnit contract tests against loopback peers in
  `Infrastructure/`. `Tests/HomeAssistantX.Mcp.Tests/`: MCP transport and tool tests.
- `Tests/HomeAssistantX.TestServer/`: cross-process fake Home Assistant used by tests.
- `Tests/HomeAssistantX.LiveTests/`: read-only tests against a real instance.
- `Examples/HomeAssistantX.Examples/`: sample console app.
- `Tests/HomeAssistantX.AotSmoke/`: Native AOT app run against the fake server by
  `Tests/NativeAot/Test-NativeAot.ps1`.
- `Tests/PowerShell/Test-Module.ps1` and `Tests/Packages/Test-PackageConsumers.ps1`:
  module and packed-package checks.
- `Docs/`: hand-written `MCP.md`, `POWERSHELL.md`,
  `ROADMAP.md` and `SUPPORT.md`.

## Build and test

```powershell
dotnet build HomeAssistantX.slnx -c Release
dotnet test Tests/HomeAssistantX.Tests/HomeAssistantX.Tests.csproj -c Release -f net10.0
dotnet test Tests/HomeAssistantX.Tests/HomeAssistantX.Tests.csproj -c Release -f net472
dotnet test Tests/HomeAssistantX.Mcp.Tests/HomeAssistantX.Mcp.Tests.csproj -c Release
./Tests/NativeAot/Test-NativeAot.ps1           # needs the C++ build tools
./Tests/PowerShell/Test-Module.ps1 -AssemblyPath ./Sources/HomeAssistantX.PowerShell/bin/Release/net10.0/HomeAssistantX.PowerShell.dll
./Tests/PowerShell/Test-Module.ps1 -ModuleManifest ./Module/HomeAssistantX/HomeAssistantX.psd1
dotnet pack Sources/HomeAssistantX/HomeAssistantX.csproj -c Release -o artifacts/packages
./Tests/Packages/Test-PackageConsumers.ps1 -PackagePath <path to HomeAssistantX.*.nupkg>
./Build/Build-Module.ps1 -SkipInstall          # PowerShell module, docs and help
./Build/Build-Project.ps1                      # NuGet packages (Build/project.build.json)
```

- Targets: `HomeAssistantX` and `HomeAssistantX.PowerShell` build `net472`,
  `netstandard2.0` and `net10.0`. Tests build `net472` and `net10.0`. MCP,
  TestServer, LiveTests and Examples are `net10.0`. SDK pinned in `global.json`.
- Run `Test-Module.ps1` under both Windows PowerShell 5.1 and PowerShell 7.
- `TreatWarningsAsErrors` and nullable are on for every project.
- Release only: `./Build/Build-Module.ps1 -RunMode Publish` and
  `./Build/Build-Project.ps1 -PublishNuget $true -PublishGitHub $true`.
  The build scripts need PSPublishModule 3.0.55 or later.

## Generated files

- `./Build/Build-Module.ps1` generates the manifest, loader, cmdlet reference,
  and external help under `Module/HomeAssistantX/` from the build configuration
  and cmdlet XML docs. Edit the owning source, then rebuild. Never edit the
  generated files by hand.
- `Tests/HomeAssistantX.Tests/Contracts/HomeAssistantX.PublicApi.txt` is the reviewed
  public API baseline. After an intended API change, run the `net10.0`
  `PublicApiCompatibilityTests` with `HOMEASSISTANTX_UPDATE_API_BASELINE=1` and
  review the diff.
- When adding a public type the module should expose, add it to
  `NETAssemblyTypeAccelerators` in `Build/Build-Module.ps1`.

## Ownership

- This repository owns reusable Home Assistant protocol behavior: authentication,
  REST and WebSocket transport, command correlation, events, subscriptions,
  reconnect, reconciliation, generic JSON models, diagnostics, classified
  failures, joined inventory, runtime action metadata and typed service
  payloads for common domains.
- Protocol validation that rejects payloads Home Assistant can't accept, or
  contradictory multi-call sequences, belongs here.
- Consumers own credential storage, provider-neutral device models,
  authorization and action safety policy, and presentation. Don't add
  consumer-, product- or UI-specific models here.

## Conventions

- Keep one package compatible with `net472`, `netstandard2.0` and `net10.0`.
  Add a dependency only for a clear protocol or compatibility benefit.
- The library is Native AOT compatible. Add new wire models to
  `Protocol/HomeAssistantJsonContext.cs` and read or write them through
  `HomeAssistantJson`; `GeneratedJsonContractTests` reports missing models.
- Preserve unknown Home Assistant JSON fields and offer raw escape hatches for
  evolving or integration-specific APIs.
- Public APIs are asynchronous and take a `CancellationToken`.
- C#: file-scoped namespaces, braces on every block, follow `.editorconfig`.
- Cmdlet help is XML docs on the class and parameters, with `<example>` blocks
  using placeholder hosts such as `https://home.example.net`.
- Commit and PR titles are short imperative sentences: `Add Energy Recorder
  and weather APIs`.

## Tests

- Prefer contract-shaped loopback HTTP/WebSocket peers over mock call counts.
  Cover protocol ordering, framing, concurrency, cancellation, reconnect and
  error classification.
- Prove service-call payloads against the local peer. Build every target
  framework and check the packed package installs without project references.

## Gotchas

- Live tests skip unless `HOME_ASSISTANT_URL` and `HOME_ASSISTANT_TOKEN` are set.
  They must stay read-only; never add a mutation unless the user authorizes
  that specific change. CI doesn't run them.
- The MCP server reads `HOMEASSISTANTX_URL` and `HOMEASSISTANTX_TOKEN`.
  Automation changes stay off unless `HOMEASSISTANTX_MCP_ALLOW_CHANGES=true`.
  `HOMEASSISTANTX_MCP_TEST_EXECUTABLE` runs the MCP tests against an installed tool.
- Never put access tokens, URLs of a real installation, entity inventories or
  response payloads from a real home in source, tests, logs, commits or issues.
