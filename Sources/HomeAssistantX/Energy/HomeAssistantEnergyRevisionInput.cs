using System.Text.Json;
using System.Text.Json.Serialization;

namespace HomeAssistantX.Energy;

/// <summary>The content hashed into an Energy edit revision. Member names and order are part of the hash.</summary>
internal sealed class HomeAssistantEnergyRevisionInput
{
    public JsonElement EnergySources { get; set; }

    public JsonElement DeviceConsumption { get; set; }

    public JsonElement? Water { get; set; }

    [JsonPropertyName("update")]
    public HomeAssistantEnergyPreferencesUpdate? Update { get; set; }
}
