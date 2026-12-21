namespace Deventry.Core.Protocol;

/// <summary>A control request that Claude Code answered with an error.</summary>
public sealed class ControlRequestException(string subtype, string error)
    : Exception($"Claude Code rejected the '{subtype}' control request: {error}")
{
    public string Subtype { get; } = subtype;

    public string Error { get; } = error;
}
