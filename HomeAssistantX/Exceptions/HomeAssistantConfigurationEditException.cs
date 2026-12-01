namespace HomeAssistantX.Exceptions;

/// <summary>A configuration edit cannot be applied or verified against the current Home Assistant state.</summary>
public sealed class HomeAssistantConfigurationEditException : InvalidOperationException
{
    internal HomeAssistantConfigurationEditException(string message) : base(message) { }
}
