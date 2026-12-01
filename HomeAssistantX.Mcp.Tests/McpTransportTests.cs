using HomeAssistantX.Authentication;
using HomeAssistantX.Configuration;
using HomeAssistantX.Mcp;
using HomeAssistantX.Tests.Infrastructure;
using ModelContextProtocol.Client;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HomeAssistantX.Mcp.Tests;

public sealed class McpTransportTests
{
    [Fact]
    public async Task StdioHandshakeExposesFocusedToolsAndBlocksWritesByDefault()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var assemblyPath = typeof(HomeAssistantMcpAccess).Assembly.Location;
        var executablePath = Environment.GetEnvironmentVariable("HOMEASSISTANTX_MCP_TEST_EXECUTABLE")
            ?? Path.Combine(
                Path.GetDirectoryName(assemblyPath)!,
                "HomeAssistantX.Mcp" + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "HomeAssistantX contract test",
            Command = executablePath,
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["HOMEASSISTANTX_URL"] = "http://127.0.0.1:1/",
                ["HOMEASSISTANTX_TOKEN"] = "test-token",
                ["HOMEASSISTANTX_MCP_ALLOW_CHANGES"] = "false"
            }
        });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: timeout.Token);
        var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);

        var overview = Assert.Single(tools, tool => tool.Name == "get_home_overview");
        Assert.True(overview.ProtocolTool.Annotations?.ReadOnlyHint);
        var find = Assert.Single(tools, tool => tool.Name == "find_home_entities");
        if (find.JsonSchema.TryGetProperty("required", out var required))
        {
            var requiredNames = required.EnumerateArray().Select(value => value.GetString()).ToArray();
            Assert.DoesNotContain("name", requiredNames);
            Assert.DoesNotContain("area", requiredNames);
            Assert.DoesNotContain("domain", requiredNames);
        }
        Assert.True(Assert.Single(tools, tool => tool.Name == "get_home_traces").ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.True(Assert.Single(tools, tool => tool.Name == "get_home_trace").ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.Contains(tools, tool => tool.Name == "validate_home_automation_draft");
        var save = Assert.Single(tools, tool => tool.Name == "save_home_automation_definition");
        Assert.True(save.ProtocolTool.Annotations?.DestructiveHint);
        var schema = save.JsonSchema.GetRawText();
        Assert.Contains("expectedRevision", schema);
        Assert.DoesNotContain("HomeAssistantClient", schema);
        Assert.DoesNotContain("HomeAssistantMcpAccess", schema);

        var result = await client.CallToolAsync(
            save.Name,
            new Dictionary<string, object?>
            {
                ["automationId"] = "contract-test",
                ["definitionJson"] = "{\"alias\":\"Contract test\",\"triggers\":[],\"actions\":[]}",
                ["expectedRevision"] = "new"
            },
            cancellationToken: timeout.Token);
        Assert.True(result.IsError);

        var preview = Assert.Single(tools, tool => tool.Name == "preview_home_energy_edit");
        Assert.True(preview.ProtocolTool.Annotations?.ReadOnlyHint);
        var energySave = Assert.Single(tools, tool => tool.Name == "apply_home_energy_edit");
        var energyResult = await client.CallToolAsync(
            energySave.Name,
            new Dictionary<string, object?>
            {
                ["edit"] = new { devices = new[] { new { statisticId = "sensor.contract_energy" } } },
                ["expectedRevision"] = "previous"
            },
            cancellationToken: timeout.Token);
        Assert.True(energyResult.IsError);
        Assert.Contains("disabled", string.Join(" ", energyResult.Content.Select(content => content.ToString())), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AutomationWriteGateFailsBeforeContactingHomeAssistant()
    {
        using var client = HomeAssistantClient.Create(new Uri("http://127.0.0.1:1/"), "test-token");
        var exception = await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() =>
            HomeAssistantMcpTools.SaveHomeAutomationDefinition(
                client,
                new HomeAssistantMcpAccess(false),
                "contract-test",
                "{\"alias\":\"Contract test\",\"triggers\":[],\"actions\":[]}",
                "new",
                CancellationToken.None));
        Assert.Contains("disabled", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OperatorToolsReadLoopbackHomeAndValidateDraft()
    {
        using var server = new TestHomeAssistantServer
        {
            RepairIssuesResponseJson = "{\"issues\":[{\"domain\":\"test\",\"issue_id\":\"warning-1\",\"active\":true,\"ignored\":false},{\"domain\":\"test\",\"issue_id\":\"resolved-1\",\"active\":false,\"ignored\":false},{\"domain\":\"test\",\"issue_id\":\"ignored-1\",\"active\":true,\"ignored\":true}]}"
        };
        using var client = HomeAssistantClient.Create(server.BaseUri, TestHomeAssistantServer.AccessToken);

        var overview = JsonSerializer.SerializeToElement(
            await HomeAssistantMcpTools.GetHomeOverview(client, CancellationToken.None));
        Assert.Equal("NotInstalled", overview.GetProperty("RepairsAvailability").GetString());
        Assert.Equal(JsonValueKind.Null, overview.GetProperty("ActiveIssueCount").ValueKind);

        var issues = await HomeAssistantMcpTools.GetHomeIssues(client, CancellationToken.None);
        Assert.Single(issues);
        Assert.Equal("warning-1", issues[0].IssueId);

        var draft = JsonSerializer.SerializeToElement(
            await HomeAssistantMcpTools.ValidateHomeAutomationDraft(
                client,
                "{\"alias\":\"Test\",\"triggers\":[],\"actions\":[]}",
                CancellationToken.None));
        Assert.Equal("Test", draft.GetProperty("Definition").GetProperty("alias").GetString());
        Assert.Equal(JsonValueKind.Object, draft.GetProperty("Validation").ValueKind);

        var traces = JsonSerializer.SerializeToElement(
            await HomeAssistantMcpTools.GetHomeTraces(client, "automation", "night", CancellationToken.None));
        Assert.Equal("Test failure", traces.GetProperty("Runs")[0].GetProperty("Error").GetString());
        var trace = await HomeAssistantMcpTools.GetHomeTrace(
            client, "automation", "night", "run-1", CancellationToken.None);
        Assert.Equal("Test failure", trace.GetProperty("trace").GetProperty("action/0")[0].GetProperty("error").GetString());

        var current = JsonSerializer.SerializeToElement(
            await HomeAssistantMcpTools.GetHomeAutomationDefinition(
                client, "morning-routine", CancellationToken.None));
        var revision = current.GetProperty("Revision").GetString()!;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            HomeAssistantMcpTools.SaveHomeAutomationDefinition(
                client,
                new HomeAssistantMcpAccess(true),
                "morning-routine",
                "{\"alias\":\"Edited\",\"triggers\":[],\"actions\":[]}",
                "new",
                CancellationToken.None));

        await HomeAssistantMcpTools.SaveHomeAutomationDefinition(
            client,
            new HomeAssistantMcpAccess(true),
            "morning-routine",
            "{\"alias\":\"Edited\",\"triggers\":[],\"actions\":[]}",
            revision,
            CancellationToken.None);
        Assert.Contains("\"alias\":\"Edited\"", server.LastRequestBody);

        var created = JsonSerializer.SerializeToElement(
            await HomeAssistantMcpTools.SaveHomeAutomationDefinition(
                client,
                new HomeAssistantMcpAccess(true),
                "new-routine",
                "{\"id\":\"new-routine\",\"alias\":\"New\",\"triggers\":[],\"actions\":[]}",
                "new",
                CancellationToken.None));
        Assert.True(created.GetProperty("Created").GetBoolean());
        Assert.Contains("\"alias\":\"New\"", server.LastRequestBody);
    }

    [Fact]
    public async Task AutomationRevisionPreservesRawJsonHashAcrossUtf8Chunks()
    {
        using var server = new TestHomeAssistantServer
        {
            AutomationConfigurationResponseJson =
                "{\"id\":\"morning-routine\",\"alias\":\"" + new string('a', 8_180) + "🙂\",\"triggers\":[],\"actions\":[]}"
        };
        using var client = HomeAssistantClient.Create(server.BaseUri, TestHomeAssistantServer.AccessToken);
        var configuration = await client.Automations.GetConfigurationAsync("morning-routine");
        var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(configuration.Definition.GetRawText())));

        var result = JsonSerializer.SerializeToElement(
            await HomeAssistantMcpTools.GetHomeAutomationDefinition(client, "morning-routine", CancellationToken.None));

        Assert.Equal(expected, result.GetProperty("Revision").GetString());
    }

    [Fact]
    public async Task AutomationRevisionRejectsCanceledRequests()
    {
        using var document = JsonDocument.Parse("{\"alias\":\"Morning routine\"}");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HomeAssistantMcpRevision.CreateAsync(document.RootElement, canceled.Token));
        Assert.Equal(canceled.Token, exception.CancellationToken);
    }

    [Fact]
    public async Task AutomationDefinitionReadCancelsWhileWaitingForHomeAssistant()
    {
        var handler = new PendingAutomationResponse();
        using var transport = new HttpClient(handler);
        using var client = new HomeAssistantClient(
            new HomeAssistantClientOptions(
                new Uri("http://127.0.0.1"), new StaticAccessTokenProvider(TestHomeAssistantServer.AccessToken)),
            transport);
        using var cancellation = new CancellationTokenSource();

        var read = HomeAssistantMcpTools.GetHomeAutomationDefinition(client, "morning-routine", cancellation.Token);
        var path = await handler.RequestPath.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("/api/config/automation/config/morning-routine", path);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private sealed class PendingAutomationResponse : HttpMessageHandler
    {
        private readonly TaskCompletionSource<string> _requestPath = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<HttpResponseMessage> _response = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<string> RequestPath => _requestPath.Task;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _requestPath.TrySetResult(request.RequestUri!.AbsolutePath);
            return _response.Task.WaitAsync(cancellationToken);
        }
    }
}
