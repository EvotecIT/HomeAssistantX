using System.Management.Automation;
using System.Text.Json;
using HomeAssistantX.Energy;

namespace HomeAssistantX.PowerShell;

/// <summary>Previews or applies scoped source and device changes to the Energy dashboard.</summary>
/// <example>
///   <summary>Preview moving one outlet under its meter</summary>
///   <code>Edit-HomeAssistantEnergy -EditJson '{"devices":[{"statisticId":"sensor.outlet_energy","powerEntityId":"sensor.outlet_power","upstreamStatisticId":"sensor.circuit_energy"}]}'</code>
/// </example>
[Cmdlet(VerbsData.Edit, "HomeAssistantEnergy", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
[OutputType(typeof(HomeAssistantEnergyEditPreview), typeof(HomeAssistantEnergyEditResult))]
public sealed class EditHomeAssistantEnergyCommand : HomeAssistantCmdlet
{
    /// <summary>An Energy source edit, device edit, or device removal in JSON. Omit the revision to preview.</summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string EditJson { get; set; } = string.Empty;

    /// <summary>The revision returned by preview. Supply it to apply the same edit.</summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string? ExpectedRevision { get; set; }

    protected override async Task ProcessRecordAsync()
    {
        var edit = JsonSerializer.Deserialize<HomeAssistantEnergyEdit>(EditJson,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new ArgumentException("Supply an Energy edit object.", nameof(EditJson));

        if (ExpectedRevision is null)
        {
            WriteObject(await Client.Energy.PreviewEditAsync(edit, CancelToken).ConfigureAwait(false));
        }
        else if (ShouldProcess(ConnectionDisplayName, "Apply scoped Energy dashboard edit"))
        {
            WriteObject(await Client.Energy.ApplyEditAsync(edit, ExpectedRevision, CancelToken).ConfigureAwait(false));
        }
    }
}
