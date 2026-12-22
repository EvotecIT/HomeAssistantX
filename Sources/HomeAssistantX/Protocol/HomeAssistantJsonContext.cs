using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HomeAssistantX.Authentication;
using HomeAssistantX.Cameras;
using HomeAssistantX.Dashboards;
using HomeAssistantX.Energy;
using HomeAssistantX.Media;
using HomeAssistantX.MobileApp;
using HomeAssistantX.Models;
using HomeAssistantX.Notifications;
using HomeAssistantX.Operations;
using HomeAssistantX.Recorder;
using HomeAssistantX.Registries;
using HomeAssistantX.Rest;
using HomeAssistantX.Services;
using HomeAssistantX.Supervisor;
using HomeAssistantX.Weather;

namespace HomeAssistantX.Protocol;

/// <summary>
/// Source-generated metadata for every built-in model and for the common value types callers place in payloads.
/// Behavior comes from the options in <see cref="HomeAssistantJson"/>; this context only supplies the type shapes.
/// </summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
// Values used in payloads and by HomeAssistantState.TryGetAttribute<T>.
[JsonSerializable(typeof(object))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool?))]
[JsonSerializable(typeof(char?))]
[JsonSerializable(typeof(sbyte?))]
[JsonSerializable(typeof(byte?))]
[JsonSerializable(typeof(short?))]
[JsonSerializable(typeof(ushort?))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(uint?))]
[JsonSerializable(typeof(long?))]
[JsonSerializable(typeof(ulong?))]
[JsonSerializable(typeof(float?))]
[JsonSerializable(typeof(double?))]
[JsonSerializable(typeof(decimal?))]
[JsonSerializable(typeof(DateTime?))]
[JsonSerializable(typeof(DateTimeOffset?))]
[JsonSerializable(typeof(TimeSpan?))]
[JsonSerializable(typeof(Guid?))]
#if NET
[JsonSerializable(typeof(DateOnly?))]
[JsonSerializable(typeof(TimeOnly?))]
#endif
[JsonSerializable(typeof(Uri))]
[JsonSerializable(typeof(Version))]
[JsonSerializable(typeof(JsonElement?))]
[JsonSerializable(typeof(JsonDocument))]
[JsonSerializable(typeof(JsonNode))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(JsonArray))]
[JsonSerializable(typeof(byte[]))]
[JsonSerializable(typeof(object[]))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(bool[]))]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(long[]))]
[JsonSerializable(typeof(double[]))]
[JsonSerializable(typeof(JsonElement[]))]
[JsonSerializable(typeof(List<object>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(List<bool>))]
[JsonSerializable(typeof(List<int>))]
[JsonSerializable(typeof(List<long>))]
[JsonSerializable(typeof(List<double>))]
[JsonSerializable(typeof(List<JsonElement>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(Dictionary<string, object>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, object>))]
// Requests and responses.
[JsonSerializable(typeof(HomeAssistantOAuthTokens))]
[JsonSerializable(typeof(HomeAssistantCameraCapabilities))]
[JsonSerializable(typeof(HomeAssistantCameraPreferences))]
[JsonSerializable(typeof(HomeAssistantCameraStream))]
[JsonSerializable(typeof(HomeAssistantPanel))]
[JsonSerializable(typeof(HomeAssistantDashboard[]))]
[JsonSerializable(typeof(HomeAssistantDashboardResource[]))]
[JsonSerializable(typeof(HomeAssistantLovelaceInfo))]
[JsonSerializable(typeof(HomeAssistantEnergyInfo))]
[JsonSerializable(typeof(HomeAssistantEnergyPreferences))]
[JsonSerializable(typeof(HomeAssistantEnergyPreferencesUpdate))]
[JsonSerializable(typeof(HomeAssistantMediaItem))]
[JsonSerializable(typeof(HomeAssistantMediaSearchResponse))]
[JsonSerializable(typeof(HomeAssistantResolvedMedia))]
[JsonSerializable(typeof(HomeAssistantMobileAppCameraStream))]
[JsonSerializable(typeof(HomeAssistantMobileAppRegistration))]
[JsonSerializable(typeof(HomeAssistantMobileAppRegistrationRequest))]
[JsonSerializable(typeof(HomeAssistantMobileAppRegistrationUpdate))]
[JsonSerializable(typeof(HomeAssistantApiStatus))]
[JsonSerializable(typeof(HomeAssistantConfiguration))]
[JsonSerializable(typeof(HomeAssistantContext))]
[JsonSerializable(typeof(HomeAssistantEvent))]
[JsonSerializable(typeof(HomeAssistantState[][]))]
[JsonSerializable(typeof(HomeAssistantPersistentNotification[]))]
[JsonSerializable(typeof(Dictionary<string, HomeAssistantPersistentNotification>))]
[JsonSerializable(typeof(HomeAssistantDiagnosticHandler[]))]
[JsonSerializable(typeof(HomeAssistantIntegrationOperationResult))]
[JsonSerializable(typeof(HomeAssistantRepairIssue[]))]
[JsonSerializable(typeof(HomeAssistantSystemLogEntry[]))]
[JsonSerializable(typeof(HomeAssistantTraceSummary[]))]
[JsonSerializable(typeof(HomeAssistantStatisticMetadata[]))]
[JsonSerializable(typeof(HomeAssistantStatisticRow[]))]
[JsonSerializable(typeof(HomeAssistantArea[]))]
[JsonSerializable(typeof(HomeAssistantCategory[]))]
[JsonSerializable(typeof(HomeAssistantConfigEntry[]))]
[JsonSerializable(typeof(HomeAssistantDeviceRegistryEntry[]))]
[JsonSerializable(typeof(HomeAssistantEntityRegistryEntry[]))]
[JsonSerializable(typeof(Dictionary<string, HomeAssistantEntityRegistryEntry>))]
[JsonSerializable(typeof(HomeAssistantFloor[]))]
[JsonSerializable(typeof(HomeAssistantLabel[]))]
[JsonSerializable(typeof(HomeAssistantCalendar[]))]
[JsonSerializable(typeof(HomeAssistantCalendarBoundary))]
[JsonSerializable(typeof(HomeAssistantCalendarEvent[]))]
[JsonSerializable(typeof(HomeAssistantConfigurationCheck))]
[JsonSerializable(typeof(HomeAssistantEventType[]))]
[JsonSerializable(typeof(HomeAssistantLogbookEntry[]))]
[JsonSerializable(typeof(HomeAssistantStateUpdate))]
[JsonSerializable(typeof(HomeAssistantTarget))]
[JsonSerializable(typeof(HomeAssistantApp[]))]
[JsonSerializable(typeof(HomeAssistantBackup[]))]
[JsonSerializable(typeof(HomeAssistantBackupRequest))]
[JsonSerializable(typeof(HomeAssistantSupervisorInfo))]
[JsonSerializable(typeof(HomeAssistantSupervisorJob[]))]
[JsonSerializable(typeof(HomeAssistantSupervisorOverview))]
[JsonSerializable(typeof(HomeAssistantSupervisorUpdate[]))]
[JsonSerializable(typeof(HomeAssistantWeatherForecast[]))]
internal sealed partial class HomeAssistantJsonContext : JsonSerializerContext
{
}

/// <summary>Metadata for JSON written with the serializer's default options.</summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(JsonArray))]
[JsonSerializable(typeof(HomeAssistantEnergyRevisionInput))]
internal sealed partial class HomeAssistantDefaultJsonContext : JsonSerializerContext
{
}
