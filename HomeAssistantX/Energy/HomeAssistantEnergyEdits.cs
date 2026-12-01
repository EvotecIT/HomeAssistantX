using System.Text.Json;

namespace HomeAssistantX.Energy;

/// <summary>Upserts a device meter, optionally replacing its former energy statistic.</summary>
public sealed class HomeAssistantEnergyDeviceEdit
{
    public string StatisticId { get; set; } = string.Empty;
    public string? ReplacesStatisticId { get; set; }
    public string? PowerEntityId { get; set; }
    public string? UpstreamStatisticId { get; set; }
    public bool ClearPower { get; set; }
    public bool ClearUpstream { get; set; }
    public string? Name { get; set; }
}

/// <summary>Changes the sole gas source to use volume and an optional unit-price entity.</summary>
public sealed class HomeAssistantGasSourceEdit
{
    public string StatisticId { get; set; } = string.Empty;
    public string? UnitPriceEntityId { get; set; }
}

/// <summary>A batch of scoped Energy dashboard changes.</summary>
public sealed class HomeAssistantEnergyEdit
{
    public IReadOnlyList<HomeAssistantEnergyDeviceEdit> Devices { get; set; } = Array.Empty<HomeAssistantEnergyDeviceEdit>();
    public HomeAssistantGasSourceEdit? Gas { get; set; }
}

/// <summary>Affected collections and the revision required to apply the edit.</summary>
public sealed class HomeAssistantEnergyEditPreview
{
    internal HomeAssistantEnergyEditPreview(string revision, HomeAssistantEnergyPreferencesUpdate update)
    {
        Revision = revision;
        Update = update;
    }

    public string Revision { get; }
    public HomeAssistantEnergyPreferencesUpdate Update { get; }
}

/// <summary>The independently read saved preferences and Home Assistant's validation response.</summary>
public sealed class HomeAssistantEnergyEditResult
{
    internal HomeAssistantEnergyEditResult(HomeAssistantEnergyPreferences preferences, JsonElement validation, bool changed)
    {
        Preferences = preferences;
        Validation = validation;
        Changed = changed;
    }

    public HomeAssistantEnergyPreferences Preferences { get; }
    public JsonElement Validation { get; }
    public bool Changed { get; }
}
