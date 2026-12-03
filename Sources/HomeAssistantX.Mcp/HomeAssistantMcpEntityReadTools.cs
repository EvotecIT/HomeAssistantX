using System.ComponentModel;
using HomeAssistantX.Models;
using HomeAssistantX.Protocol;
using HomeAssistantX.Rest;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace HomeAssistantX.Mcp;

[McpServerToolType]
public sealed class HomeAssistantMcpEntityReadTools
{
    [McpServerTool(Name = "get_home_entity_state", ReadOnly = true), Description("Read the current state and timestamps of one exact Home Assistant entity.")]
    public static async Task<object> GetEntityState(
        HomeAssistantClient client,
        [Description("Exact Home Assistant entity ID.")] string entityId,
        CancellationToken cancellationToken,
        [Description("Include the entity's state attributes when needed.")] bool includeAttributes = false)
    {
        var state = await HomeAssistantMcpConfiguration.RunAsync(() => client.States.GetAsync(entityId, cancellationToken));
        return new
        {
            state.EntityId,
            state.State,
            state.LastChanged,
            state.LastUpdated,
            state.LastReported,
            Attributes = includeAttributes ? state.Attributes : null
        };
    }

    [McpServerTool(Name = "get_home_history", ReadOnly = true), Description("Read Recorder's significant state history for one exact entity over a positive window of up to seven days. The result can include the state at the start of the window.")]
    public static async Task<object> GetHistory(
        HomeAssistantClient client,
        [Description("Exact Home Assistant entity ID.")] string entityId,
        [Description("Start timestamp in ISO 8601 with a UTC offset or Z.")] string startTime,
        [Description("End timestamp in ISO 8601 with a UTC offset or Z.")] string endTime,
        CancellationToken cancellationToken,
        [Description("Maximum rows returned, from 1 to 200.")] int limit = 50)
    {
        var (start, end) = ParseWindow(startTime, endTime, limit);
        var (query, groups) = await HomeAssistantMcpConfiguration.RunAsync(async () =>
        {
            var historyQuery = new HomeAssistantHistoryQuery(entityId)
            {
                StartTime = start,
                EndTime = end,
                NoAttributes = true
            };
            return (historyQuery, await client.Rest.GetHistoryAsync(historyQuery, cancellationToken));
        });
        var rows = groups.SelectMany(group => group).Take(limit + 1)
            .Select(row => HomeAssistantEntityId.RequireResponseEntity(row, query.EntityIds[0], cancellationToken))
            .ToArray();
        return new
        {
            Entries = rows.Take(limit).Select(row => new { row.EntityId, row.State, row.LastChanged, row.LastUpdated }),
            Truncated = rows.Length > limit
        };
    }

    [McpServerTool(Name = "get_home_logbook", ReadOnly = true), Description("Read Home Assistant logbook events for one exact entity over a positive window of up to seven days.")]
    public static async Task<object> GetLogbook(
        HomeAssistantClient client,
        [Description("Exact Home Assistant entity ID.")] string entityId,
        [Description("Start timestamp in ISO 8601 with a UTC offset or Z.")] string startTime,
        [Description("End timestamp in ISO 8601 with a UTC offset or Z.")] string endTime,
        CancellationToken cancellationToken,
        [Description("Maximum rows returned, from 1 to 200.")] int limit = 50)
    {
        var (start, end) = ParseWindow(startTime, endTime, limit);
        if (string.IsNullOrWhiteSpace(entityId))
        {
            throw new McpException("Provide one exact entity ID for the logbook.");
        }

        var entries = await HomeAssistantMcpConfiguration.RunAsync(() =>
            client.Rest.GetLogbookAsync(new HomeAssistantLogbookQuery
            {
                EntityId = entityId,
                StartTime = start,
                EndTime = end
            }, cancellationToken));
        return new { Entries = entries.Take(limit), Truncated = entries.Count > limit };
    }

    private static (DateTimeOffset Start, DateTimeOffset End) ParseWindow(string startTime, string endTime, int limit)
    {
        if (!HomeAssistantTimestamp.TryParse(startTime, out var start) || !HomeAssistantTimestamp.TryParse(endTime, out var end))
        {
            throw new McpException("Provide ISO 8601 start and end timestamps with explicit UTC offsets or Z.");
        }

        if (end <= start || end - start > TimeSpan.FromDays(7))
        {
            throw new McpException("Choose a positive time window of up to seven days.");
        }

        if (limit is < 1 or > 200)
        {
            throw new McpException("Choose a row limit between 1 and 200.");
        }

        return (start, end);
    }
}
