[CmdletBinding()]
param(
    [string] $Configuration = 'Release',
    [string] $OutputPath
)

# Publishes the smoke app as Native AOT, which fails on any trim or AOT warning, then runs it against the fake server.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (-not $OutputPath) {
    $OutputPath = Join-Path $root 'artifacts/aot-smoke'
}

dotnet build (Join-Path $root 'Tests/HomeAssistantX.TestServer/HomeAssistantX.TestServer.csproj') --configuration $Configuration
if ($LASTEXITCODE -ne 0) { throw 'The fake Home Assistant server did not build.' }

$onWindows = $IsWindows -or $PSEdition -eq 'Desktop'
if ($onWindows -and -not (Get-Command vswhere.exe -ErrorAction SilentlyContinue)) {
    # The Native AOT targets call vswhere.exe by name to find the C++ linker.
    $installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer'
    if (-not (Test-Path -LiteralPath (Join-Path $installer 'vswhere.exe'))) {
        throw 'Native AOT needs Visual Studio Build Tools with the C++ x64 tools.'
    }

    $env:PATH = $installer + [IO.Path]::PathSeparator + $env:PATH
}

dotnet publish (Join-Path $root 'Tests/HomeAssistantX.AotSmoke/HomeAssistantX.AotSmoke.csproj') --configuration $Configuration --use-current-runtime --output $OutputPath
if ($LASTEXITCODE -ne 0) { throw 'The Native AOT smoke app did not publish cleanly.' }

$extension = if ($onWindows) { '.exe' } else { '' }
$server = Join-Path $root "Tests/HomeAssistantX.TestServer/bin/$Configuration/net10.0/HomeAssistantX.TestServer$extension"
& (Join-Path $OutputPath "HomeAssistantX.AotSmoke$extension") $server
if ($LASTEXITCODE -ne 0) { throw 'The Native AOT smoke app failed.' }

'PASS Native AOT'
