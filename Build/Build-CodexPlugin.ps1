[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Destination
)

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$source = Join-Path $repository 'plugins/homeassistantx'
$target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if (Test-Path -LiteralPath $target) {
    throw 'Choose a new marketplace destination.'
}

$package = Join-Path $target 'plugins/homeassistantx'
$catalog = Join-Path $target '.agents/plugins'
New-Item -ItemType Directory -Path $package, $catalog | Out-Null
foreach ($item in '.codex-plugin', '.mcp.json', 'skills') {
    Copy-Item -LiteralPath (Join-Path $source $item) -Destination $package -Recurse
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'CodexMarketplace.json') -Destination (Join-Path $catalog 'marketplace.json')

& dotnet publish (Join-Path $repository 'Sources/HomeAssistantX.Mcp/HomeAssistantX.Mcp.csproj') --configuration Release --no-self-contained -p:UseAppHost=false --output (Join-Path $package 'server')
if ($LASTEXITCODE -ne 0) {
    throw 'HomeAssistantX MCP publish failed.'
}
