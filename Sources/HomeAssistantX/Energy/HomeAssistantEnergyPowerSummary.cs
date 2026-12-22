using System.Text.Json.Serialization;

namespace HomeAssistantX.Energy;

/// <summary>Instantaneous electrical power reported by the configured Energy meters, in watts.</summary>
public sealed class HomeAssistantEnergyPowerSummary
{
    public DateTimeOffset ObservedAt { get; internal set; }
    public double? HomeConsumptionWatts { get; internal set; }
    public HomeAssistantEnergyHomePowerBasis HomeConsumptionBasis { get; internal set; }
    public double? GridImportWatts { get; internal set; }
    public double? GridExportWatts { get; internal set; }
    public double? SolarGenerationWatts { get; internal set; }
    public double? BatteryDischargeWatts { get; internal set; }
    public double? BatteryChargeWatts { get; internal set; }
    /// <summary>Subtotal of available device readings, with upstream and repeated readings counted once.</summary>
    public double? TrackedDeviceWatts { get; internal set; }
    /// <summary>Home consumption minus the tracked subtotal, when both are available and consistent.</summary>
    public double? UntrackedWatts { get; internal set; }
    public bool DeviceHierarchyValid { get; internal set; }
    public IReadOnlyList<HomeAssistantEnergySourcePower> Sources { get; internal set; } = Array.Empty<HomeAssistantEnergySourcePower>();
    public IReadOnlyList<HomeAssistantEnergyDevicePower> Devices { get; internal set; } = Array.Empty<HomeAssistantEnergyDevicePower>();
}

[JsonConverter(typeof(JsonStringEnumConverter<HomeAssistantEnergyHomePowerBasis>))]
public enum HomeAssistantEnergyHomePowerBasis
{
    Unavailable,
    HomeMeter,
    ConfiguredSourceBalance
}

/// <summary>One configured electrical supply, storage, or whole-home meter.</summary>
public sealed class HomeAssistantEnergySourcePower
{
    public string Type { get; internal set; } = string.Empty;
    public string? Name { get; internal set; }
    /// <summary>Grid import and battery discharge are positive. Export and charging are negative.</summary>
    public HomeAssistantEnergyPowerReading Reading { get; internal set; } = new();
    /// <summary>The separate import or discharge reading when a split meter is configured.</summary>
    public HomeAssistantEnergyPowerReading? FromReading { get; internal set; }
    /// <summary>The separate export or charging reading when a split meter is configured.</summary>
    public HomeAssistantEnergyPowerReading? ToReading { get; internal set; }
}

/// <summary>One configured device meter and its role in the tracked power subtotal.</summary>
public sealed class HomeAssistantEnergyDevicePower
{
    public string StatisticId { get; internal set; } = string.Empty;
    public string? UpstreamStatisticId { get; internal set; }
    public string? Name { get; internal set; }
    public HomeAssistantEnergyPowerReading Reading { get; internal set; } = new();
    public bool CountedInTrackedPower { get; internal set; }
}

/// <summary>A current power state projected from Home Assistant's state machine.</summary>
public sealed class HomeAssistantEnergyPowerReading
{
    public string? EntityId { get; internal set; }
    public double? Watts { get; internal set; }
    /// <summary>The entity's last report timestamp, falling back to last updated on older versions.</summary>
    public DateTimeOffset? LastReported { get; internal set; }
    public HomeAssistantEnergyPowerReadingStatus Status { get; internal set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<HomeAssistantEnergyPowerReadingStatus>))]
public enum HomeAssistantEnergyPowerReadingStatus
{
    NotConfigured,
    MissingEntity,
    Unavailable,
    UnsupportedUnit,
    InvalidValue,
    Available
}
