using System.ComponentModel;
using ModelContextProtocol.Server;

namespace HomeAssistantX.Mcp;

[McpServerToolType]
public sealed class HomeAssistantMcpRegistryTools
{
    [McpServerTool(Name = "get_home_entity_configuration", ReadOnly = true), Description("Read an exact entity's registry assignment and the references known to Home Assistant's search index. Dashboard and templated references may require separate inspection.")]
    public static async Task<object> GetEntityConfiguration(
        HomeAssistantClient client,
        [Description("Exact Home Assistant entity ID.")] string entityId,
        CancellationToken cancellationToken)
    {
        var entity = await client.Registries.GetEntityConfigurationAsync(entityId, cancellationToken);
        var references = await client.Registries.GetEntityReferencesAsync(entityId, cancellationToken);
        var device = entity.DeviceId is null ? null : await client.Registries.GetDeviceConfigurationAsync(entity.DeviceId, cancellationToken);
        return new { entity.EntityId, entity.DeviceId, entity.AreaId, DeviceAreaId = device?.AreaId, entity.Platform, entity.DisabledBy, References = references };
    }

    [McpServerTool(Name = "move_home_entity_area_to_device", Destructive = false), Description("Move one entity's current area assignment to its device. Refuses a conflicting device area. Requires write opt-in and admin access. Other entities of the device can inherit the area.")]
    public static async Task<object> MoveArea(
        HomeAssistantClient client, HomeAssistantMcpAccess access,
        string entityId, string expectedAreaId, CancellationToken cancellationToken)
    {
        access.RequireChanges();
        var result = await HomeAssistantMcpConfiguration.RunAsync(() =>
            client.Registries.MoveEntityAreaToDeviceAsync(entityId, expectedAreaId, cancellationToken));
        return new { result.EntityId, result.DeviceId, DeviceAreaId = expectedAreaId, EntityAreaId = result.AreaId };
    }

    [McpServerTool(Name = "disable_home_entity", Destructive = true), Description("Disable one entity in the registry. Check existing automations, templates and dashboards before using. Requires write opt-in and an administrator token.")]
    public static async Task<object> Disable(
        HomeAssistantClient client, HomeAssistantMcpAccess access, string entityId, CancellationToken cancellationToken)
    {
        access.RequireChanges();
        var result = await HomeAssistantMcpConfiguration.RunAsync(() =>
            client.Registries.DisableEntityAsync(entityId, cancellationToken));
        return new { result.EntityId, result.DisabledBy };
    }
}
