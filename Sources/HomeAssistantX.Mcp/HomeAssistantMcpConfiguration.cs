using HomeAssistantX.Exceptions;
using ModelContextProtocol;

namespace HomeAssistantX.Mcp;

internal static class HomeAssistantMcpConfiguration
{
    internal static async Task<T> RunAsync<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (HomeAssistantConfigurationEditException exception)
        {
            // The SDK raises this exception only with local, actionable messages.
            throw new McpException(exception.Message);
        }
        catch (ArgumentException exception)
        {
            throw new McpException(exception.Message);
        }
    }
}
