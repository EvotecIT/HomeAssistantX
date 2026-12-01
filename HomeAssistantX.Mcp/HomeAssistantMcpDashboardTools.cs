using System.ComponentModel;
using System.Text.Json;
using HomeAssistantX.Dashboards;
using HomeAssistantX.Exceptions;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace HomeAssistantX.Mcp;

[McpServerToolType]
public sealed class HomeAssistantMcpDashboardTools
{
    [McpServerTool(Name = "list_home_dashboards", ReadOnly = true), Description("List registered Home Assistant Lovelace dashboards and their URL paths. The built-in default dashboard may be absent from this list.")]
    public static Task<IReadOnlyList<HomeAssistantDashboard>> ListDashboards(
        HomeAssistantClient client, CancellationToken cancellationToken) =>
        client.Dashboards.GetDashboardsAsync(cancellationToken);

    [McpServerTool(Name = "get_home_dashboard", ReadOnly = true), Description("Inspect a Home Assistant Lovelace dashboard. Returns view summaries by default, with optional raw configuration for one view or the entire dashboard.")]
    public static async Task<object> GetDashboard(
        HomeAssistantClient client,
        CancellationToken cancellationToken,
        [Description("Dashboard URL path from list_home_dashboards. Omit for the default dashboard.")] string? urlPath = null,
        [Description("Exact view path to return only that view's raw configuration.")] string? viewPath = null,
        [Description("Include the full dashboard configuration. An exact view path takes precedence.")] bool includeConfiguration = false)
    {
        if (viewPath is not null && string.IsNullOrWhiteSpace(viewPath))
        {
            throw new McpException("Use an exact nonempty view path or omit viewPath.");
        }

        JsonElement dashboard;
        try
        {
            dashboard = await HomeAssistantMcpConfiguration.RunAsync(() =>
                client.Dashboards.GetConfigurationAsync(urlPath, cancellationToken: cancellationToken));
        }
        catch (HomeAssistantCommandException exception) when (exception.Code == "config_not_found")
        {
            throw new McpException("Home Assistant has no saved configuration for this dashboard. Use list_home_dashboards to choose another dashboard.");
        }

        var views = dashboard.TryGetProperty("views", out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(view => view.ValueKind == JsonValueKind.Object).ToArray()
            : Array.Empty<JsonElement>();

        if (viewPath is not null)
        {
            var matches = views.Where(view => ReadString(view, "path") == viewPath).Take(2).ToArray();
            if (matches.Length != 1)
            {
                throw new McpException("Expected one view with that path. Read the dashboard summary to find its view paths.");
            }

            return new { UrlPath = urlPath, ViewPath = viewPath, Configuration = matches[0] };
        }

        return new
        {
            UrlPath = urlPath,
            HasStrategy = dashboard.TryGetProperty("strategy", out var strategy) && strategy.ValueKind == JsonValueKind.Object,
            Views = views.Select(view => new
            {
                Path = ReadString(view, "path"),
                Title = ReadString(view, "title"),
                Type = ReadString(view, "type")
            }),
            Configuration = includeConfiguration ? dashboard : (JsonElement?)null
        };
    }

    private static string? ReadString(JsonElement view, string name) =>
        view.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
