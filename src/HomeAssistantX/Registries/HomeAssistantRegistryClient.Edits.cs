using System.Text.Json;
using HomeAssistantX.Exceptions;
using HomeAssistantX.Models;
using HomeAssistantX.Protocol;

namespace HomeAssistantX.Registries;

public sealed partial class HomeAssistantRegistryClient
{
    /// <summary>Reads one exact registry entry, including its explicit area and disabled state.</summary>
    public async Task<HomeAssistantEntityRegistryEntry> GetEntityConfigurationAsync(
        string entityId, CancellationToken cancellationToken = default)
    {
        if (!HomeAssistantEntityId.TryNormalize(entityId, cancellationToken, out var normalized) || normalized != entityId)
        {
            throw new ArgumentException("Supply an exact Home Assistant entity ID.", nameof(entityId));
        }

        var raw = await _webSocket.RequestAsync("config/entity_registry/get_entries",
            new Dictionary<string, object?> { ["entity_ids"] = new[] { entityId } }, cancellationToken).ConfigureAwait(false);
        var entries = HomeAssistantJson.DeserializeResponse<Dictionary<string, HomeAssistantEntityRegistryEntry?>>(
            raw, "entity configuration", allowNullCollectionEntries: true, cancellationToken: cancellationToken);
        if (!entries.TryGetValue(entityId, out var entity) || entity is null || entity.EntityId != entityId)
        {
            throw new HomeAssistantConfigurationEditException("The selected entity does not exist in the registry.");
        }
        return entity;
    }

    /// <summary>Reads references known to Home Assistant's search index for one entity.</summary>
    public Task<JsonElement> GetEntityReferencesAsync(string entityId, CancellationToken cancellationToken = default) =>
        _webSocket.RequestAsync("search/related", new Dictionary<string, object?>
        {
            ["item_type"] = "entity",
            ["item_id"] = entityId
        }, cancellationToken);

    /// <summary>Moves an entity's explicit area to its device, preserving the entity's effective area.</summary>
    public async Task<HomeAssistantEntityRegistryEntry> MoveEntityAreaToDeviceAsync(
        string entityId, string expectedAreaId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(expectedAreaId))
        {
            throw new ArgumentException("Supply the expected current entity area ID.", nameof(expectedAreaId));
        }

        var entity = await GetEntityConfigurationAsync(entityId, cancellationToken).ConfigureAwait(false);
        var deviceId = entity.DeviceId ?? throw new HomeAssistantConfigurationEditException("The entity has no device.");
        var device = await GetDeviceConfigurationAsync(deviceId, cancellationToken).ConfigureAwait(false);
        if (device.AreaId == expectedAreaId && entity.AreaId is null)
        {
            return entity;
        }
        if (entity.AreaId != expectedAreaId || device.AreaId is not null && device.AreaId != expectedAreaId)
        {
            throw new HomeAssistantConfigurationEditException("The entity or device already has a different area. Review the current assignments.");
        }

        if (device.AreaId is null)
        {
            await _webSocket.RequestAsync("config/device_registry/update", new Dictionary<string, object?>
            {
                ["device_id"] = deviceId, ["area_id"] = expectedAreaId
            }, cancellationToken).ConfigureAwait(false);
        }

        var current = await GetEntityConfigurationAsync(entityId, cancellationToken).ConfigureAwait(false);
        device = await GetDeviceConfigurationAsync(deviceId, cancellationToken).ConfigureAwait(false);
        if (current.DeviceId != deviceId || current.AreaId != expectedAreaId || device.AreaId != expectedAreaId)
        {
            throw new HomeAssistantConfigurationEditException("The area move could not safely clear the override. Read current registry assignments before retrying.");
        }

        await _webSocket.RequestAsync("config/entity_registry/update", new Dictionary<string, object?>
        {
            ["entity_id"] = entityId, ["area_id"] = null
        }, cancellationToken).ConfigureAwait(false);
        var saved = await GetEntityConfigurationAsync(entityId, cancellationToken).ConfigureAwait(false);
        var savedDevice = await GetDeviceConfigurationAsync(deviceId, cancellationToken).ConfigureAwait(false);
        if (saved.DeviceId != deviceId || saved.AreaId is not null || savedDevice.AreaId != expectedAreaId)
        {
            throw new HomeAssistantConfigurationEditException("Home Assistant did not persist the expected entity area. Read current registry assignments before retrying.");
        }
        return saved;
    }

    /// <summary>Disables one exact entity through its registry entry, leaving other disable reasons intact.</summary>
    public async Task<HomeAssistantEntityRegistryEntry> DisableEntityAsync(
        string entityId, CancellationToken cancellationToken = default)
    {
        var existing = await GetEntityConfigurationAsync(entityId, cancellationToken).ConfigureAwait(false);
        if (existing.DisabledBy is not null)
        {
            return existing;
        }
        await _webSocket.RequestAsync("config/entity_registry/update", new Dictionary<string, object?>
        {
            ["entity_id"] = entityId, ["disabled_by"] = "user"
        }, cancellationToken).ConfigureAwait(false);
        var saved = await GetEntityConfigurationAsync(entityId, cancellationToken).ConfigureAwait(false);
        if (saved.DisabledBy is null)
        {
            throw new HomeAssistantConfigurationEditException("Home Assistant did not persist the requested disable operation.");
        }
        return saved;
    }

    /// <summary>Reads one device registry configuration by its exact ID.</summary>
    public async Task<HomeAssistantDeviceRegistryEntry> GetDeviceConfigurationAsync(
        string deviceId, CancellationToken cancellationToken = default)
    {
        var value = await _webSocket.RequestAsync("config/device_registry/list", null, cancellationToken).ConfigureAwait(false);
        var devices = DeserializeArray<HomeAssistantDeviceRegistryEntry>(value, "device registry", cancellationToken);
        return devices.SingleOrDefault(device => device.Id == deviceId)
            ?? throw new HomeAssistantConfigurationEditException("The selected device is no longer in the registry.");
    }
}
