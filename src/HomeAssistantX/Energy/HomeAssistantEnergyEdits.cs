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

/// <summary>Changes one grid, solar, battery, or water source.</summary>
public sealed class HomeAssistantEnergySourceEdit
{
    /// <summary>The native Energy source type: grid, solar, battery, or water.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>An exact statistic on the existing source. Omit to add a source.</summary>
    public string? MatchStatisticId { get; set; }

    /// <summary>Native Energy source fields to change. Omit fields to retain them and use null to clear optional fields.</summary>
    public JsonElement Fields { get; set; }
}

/// <summary>Removes one electricity or water device from the dashboard.</summary>
public sealed class HomeAssistantEnergyDeviceRemoval
{
    public string StatisticId { get; set; } = string.Empty;
    public bool Water { get; set; }

    /// <summary>Move retained children to the nearest retained upstream meter, or to the top level.</summary>
    public bool ReparentChildren { get; set; }
}

/// <summary>A finding from read-only validation of a proposed source statistic.</summary>
public sealed class HomeAssistantEnergyPreviewIssue
{
    internal HomeAssistantEnergyPreviewIssue(string statisticId, string code, string message, bool isBlocking)
    {
        StatisticId = statisticId;
        Code = code;
        Message = message;
        IsBlocking = isBlocking;
    }

    public string StatisticId { get; }
    public string Code { get; }
    public string Message { get; }
    public bool IsBlocking { get; }
}

/// <summary>A batch of scoped Energy dashboard changes.</summary>
public sealed class HomeAssistantEnergyEdit
{
    public IReadOnlyList<HomeAssistantEnergyDeviceEdit> Devices { get; set; } = Array.Empty<HomeAssistantEnergyDeviceEdit>();
    public HomeAssistantGasSourceEdit? Gas { get; set; }
    public IReadOnlyList<HomeAssistantEnergySourceEdit> Sources { get; set; } = Array.Empty<HomeAssistantEnergySourceEdit>();
    public IReadOnlyList<HomeAssistantEnergyDeviceRemoval> DeviceRemovals { get; set; } = Array.Empty<HomeAssistantEnergyDeviceRemoval>();
}

/// <summary>Affected collections and the revision required to apply the edit.</summary>
public sealed class HomeAssistantEnergyEditPreview
{
    internal HomeAssistantEnergyEditPreview(
        string revision, HomeAssistantEnergyPreferencesUpdate update, IReadOnlyList<HomeAssistantEnergyPreviewIssue> validationIssues)
    {
        Revision = revision;
        Update = update;
        ValidationIssues = validationIssues;
    }

    public string Revision { get; }
    public HomeAssistantEnergyPreferencesUpdate Update { get; }
    public IReadOnlyList<HomeAssistantEnergyPreviewIssue> ValidationIssues { get; }
    public bool CanApply => !ValidationIssues.Any(issue => issue.IsBlocking);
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
