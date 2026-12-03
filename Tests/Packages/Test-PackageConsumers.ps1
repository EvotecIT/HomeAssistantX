param(
    [Parameter(Mandatory = $true)]
    [string] $PackagePath
)

$ErrorActionPreference = 'Stop'
$resolvedPackage = (Resolve-Path -LiteralPath $PackagePath).Path
$packageName = [IO.Path]::GetFileName($resolvedPackage)
if ($packageName -notmatch '^HomeAssistantX\.(?<version>\d+\.\d+\.\d+(?:[-+][^.]+)?)\.nupkg$') {
    throw "Could not determine the HomeAssistantX package version from '$packageName'."
}

$version = $Matches.version
$packageDirectory = Split-Path -Parent $resolvedPackage
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::Combine([IO.Path]::GetTempPath(), 'HomeAssistantX-PackageConsumer-' + [Guid]::NewGuid().ToString('N')))
$isolatedPackages = Join-Path $temporaryRoot 'packages'
$expectedRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
if (-not $temporaryRoot.StartsWith($expectedRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The package-consumer test directory escaped the system temporary directory.'
}

try {
    $null = New-Item -ItemType Directory -Path $temporaryRoot
    $nugetConfig = Join-Path $temporaryRoot 'NuGet.config'
    @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="HomeAssistantXArtifact" value="$packageDirectory" />
    <add key="NuGet.org" value="https://api.nuget.org/v3/index.json" protocolVersion="3" />
  </packageSources>
</configuration>
"@ | Set-Content -LiteralPath $nugetConfig -Encoding UTF8

    foreach ($framework in 'net472', 'netstandard2.0', 'net10.0') {
        $projectDirectory = Join-Path $temporaryRoot $framework
        $null = New-Item -ItemType Directory -Path $projectDirectory
        $projectPath = Join-Path $projectDirectory 'Consumer.csproj'
        $sourcePath = Join-Path $projectDirectory 'Contract.cs'
        @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>$framework</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="HomeAssistantX" Version="$version" />
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $projectPath -Encoding UTF8
        @'
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HomeAssistantX;
using HomeAssistantX.Authentication;
using HomeAssistantX.Configuration;
using HomeAssistantX.Controls;
using HomeAssistantX.Discovery;
using HomeAssistantX.Inventory;
using HomeAssistantX.MobileApp;
using HomeAssistantX.Operations;
using HomeAssistantX.Services;
using HomeAssistantX.Supervisor;

public static class PackageContract
{
    public static RefreshingAccessTokenProvider CreateRefreshProvider(
        HomeAssistantOAuthClient oauth,
        Uri clientId,
        HomeAssistantOAuthTokens tokens)
    {
        IHomeAssistantAccessTokenRecovery recovery =
            new RefreshingAccessTokenProvider(oauth, clientId, tokens);
        return (RefreshingAccessTokenProvider)recovery;
    }

    public static HomeAssistantClient CreateClient(HomeAssistantClientOptions options, HttpClient httpClient)
    {
        return new HomeAssistantClient(options, httpClient);
    }

    public static void ConfigureCoalescedTransport(HomeAssistantClientOptions options)
    {
        options.EnableWebSocketMessageCoalescing = true;
        options.MaximumCoalescedWebSocketMessages = 512;
        options.ControlServiceCallTransport = HomeAssistantServiceCallTransport.Rest;
    }

    public static async Task<HomeAssistantCapabilityReport> ReadAsync(
        Uri uri,
        string token,
        CancellationToken cancellationToken)
    {
        using (var client = HomeAssistantClient.Create(uri, token))
        {
            var capabilities = await client.Operations.GetCapabilitiesAsync(cancellationToken);
            await client.Supervisor.GetAppsAsync(cancellationToken);
            return capabilities;
        }
    }

    public static async Task<HomeAssistantInventorySnapshot> DiscoverAsync(
        Uri uri,
        string token,
        CancellationToken cancellationToken)
    {
        using (var client = HomeAssistantClient.Create(uri, token))
        {
            var inventory = await client.Inventory.GetSnapshotAsync(cancellationToken);
            await client.Inventory.GetEntitiesAsync(
                new HomeAssistantEntityQuery { Area = "Kitchen", Domain = "light" },
                cancellationToken);
            await client.Services.GetActionsAsync(cancellationToken);
            return inventory;
        }
    }

    public static async Task<HomeAssistantServiceCallResult> TurnOnAsync(
        Uri uri,
        string token,
        string areaId,
        CancellationToken cancellationToken)
    {
        using (var client = HomeAssistantClient.Create(uri, token))
        {
            return await client.Controls.Lights.TurnOnAsync(
                HomeAssistantTarget.ForArea(areaId),
                new HomeAssistantLightOptions { BrightnessPercent = 45 },
                cancellationToken);
        }
    }

    public static async Task<HomeAssistantMediaPlayerStatus> ReadMediaAsync(
        Uri uri,
        string token,
        string entityId,
        CancellationToken cancellationToken)
    {
        using (var client = HomeAssistantClient.Create(uri, token))
        {
            return await client.Controls.MediaPlayers.GetAsync(entityId, cancellationToken);
        }
    }

    public static async Task<HomeAssistantServiceCallResult> SendRemoteAsync(
        Uri uri,
        string token,
        string entityId,
        CancellationToken cancellationToken)
    {
        using (var client = HomeAssistantClient.Create(uri, token))
        {
            return await client.Controls.Remotes.SendCommandsAsync(
                HomeAssistantTarget.ForEntity(entityId),
                new[] { "Power" },
                new HomeAssistantRemoteSendOptions { RepeatCount = 2 },
                cancellationToken);
        }
    }

    public static Task<IReadOnlyList<HomeAssistantDiscoveredInstance>> DiscoverLocalAsync(
        CancellationToken cancellationToken)
    {
        return new HomeAssistantDiscoveryClient().DiscoverAsync(
            TimeSpan.FromSeconds(2),
            cancellationToken);
    }

    public static async Task<HomeAssistantServiceCallResult> SetFanAsync(
        Uri uri,
        string token,
        string entityId,
        CancellationToken cancellationToken)
    {
        using (var client = HomeAssistantClient.Create(uri, token))
        {
            return await client.Controls.Fans.SetPercentageAsync(
                HomeAssistantTarget.ForEntity(entityId),
                35,
                cancellationToken);
        }
    }

    public static HomeAssistantMobileAppWebhookClient CreateCompanionWebhook(
        HomeAssistantClient client,
        HomeAssistantMobileAppRegistration registration,
        IHomeAssistantMobileAppPayloadProtector protector)
    {
        return client.MobileApp.CreateWebhookClient(registration, protector);
    }
}
'@ | Set-Content -LiteralPath $sourcePath -Encoding UTF8

        dotnet restore $projectPath --packages $isolatedPackages --configfile $nugetConfig
        if ($LASTEXITCODE -ne 0) { throw "Package restore failed for $framework." }
        dotnet build $projectPath --configuration Release --no-restore
        if ($LASTEXITCODE -ne 0) { throw "Package consumer build failed for $framework." }
    }

    "PASS package consumers net472, netstandard2.0, net10.0"
} finally {
    if (Test-Path -LiteralPath $temporaryRoot) {
        $verifiedRoot = [IO.Path]::GetFullPath($temporaryRoot)
        if ($verifiedRoot.StartsWith($expectedRoot, [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $verifiedRoot -Recurse -Force
        }
    }
}
