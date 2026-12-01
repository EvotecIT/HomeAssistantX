using System.Text.Json;
using System.Text.Json.Nodes;
using HomeAssistantX.Energy;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace HomeAssistantX.Mcp;

internal static class HomeAssistantMcpEnergySchema
{
    internal static IMcpServerBuilder WithHomeAssistantEnergyTools(this IMcpServerBuilder builder)
    {
        Delegate[] tools =
        {
            HomeAssistantMcpEnergyTools.GetEnergy,
            HomeAssistantMcpEnergyTools.GetLivePower,
            HomeAssistantMcpEnergyTools.PreviewEdit,
            HomeAssistantMcpEnergyTools.ApplyEdit,
            HomeAssistantMcpEnergyTools.GetMetadata,
            HomeAssistantMcpEnergyTools.GetStatistics
        };
        var schemaOptions = new AIJsonSchemaCreateOptions { TransformSchemaNode = DescribeEnergyEdit };
        foreach (var tool in tools)
        {
            builder.Services.AddSingleton<McpServerTool>(services => McpServerTool.Create(tool,
                new McpServerToolCreateOptions { Services = services, SchemaCreateOptions = schemaOptions }));
        }
        return builder;
    }

    private static JsonNode DescribeEnergyEdit(AIJsonSchemaCreateContext context, JsonNode schema)
    {
        if (context.TypeInfo.Type == typeof(HomeAssistantEnergySourceEdit) && schema is JsonObject source)
        {
            source["required"] = new JsonArray("type", "fields");
            return source;
        }
        if (context.TypeInfo.Type != typeof(JsonElement)
            || !string.Equals(context.PropertyInfo?.Name, "fields", StringComparison.OrdinalIgnoreCase))
        {
            return schema;
        }

        // Describe native keys explicitly so clients can generate the patch while preserving omitted versus null fields.
        var fields = new JsonObject();
        foreach (var name in HomeAssistantEnergyClient.EditableSourceFields)
        {
            fields[name] = HomeAssistantEnergyClient.GetSourceFieldKind(name) switch
            {
                JsonValueKind.Number => new JsonObject { ["type"] = new JsonArray("number", "null") },
                JsonValueKind.Array => new JsonObject
                {
                    ["type"] = new JsonArray("array", "null"),
                    ["items"] = new JsonObject { ["type"] = "string" }
                },
                JsonValueKind.Object => DescribePowerConfiguration(),
                _ => new JsonObject { ["type"] = new JsonArray("string", "null") }
            };
        }
        return new JsonObject { ["type"] = "object", ["properties"] = fields, ["additionalProperties"] = false };
    }

    private static JsonObject DescribePowerConfiguration()
    {
        var fields = new JsonObject();
        foreach (var name in HomeAssistantEnergyClient.PowerConfigurationFields)
        {
            fields[name] = new JsonObject { ["type"] = "string" };
        }
        return new JsonObject
        {
            ["type"] = new JsonArray("object", "null"),
            ["properties"] = fields,
            ["additionalProperties"] = false
        };
    }
}
