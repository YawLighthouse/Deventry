using Deventry.Agents.ClaudeCode;
using Deventry.Core.Agents;
using Deventry.Core.Claude;

namespace Deventry.App.ViewModels;

/// <summary>Claude Code's permission modes, with the names Deventry shows for them.</summary>
public static class PermissionModeInfo
{
    /// <summary>Manual mode, whose config value is <c>default</c>.</summary>
    public const string Manual = StartingPermissionMode.Manual;

    public const string Auto = StartingPermissionMode.Auto;

    public const string Bypass = ClaudeCodeAgent.BypassMode;

    public static IReadOnlyList<AgentMode> Choices => ClaudeCodeAgent.Instance.Modes.Choices;

    /// <summary>"Accept edits" for <c>acceptEdits</c>; modes Deventry doesn't offer (such as <c>dontAsk</c>) keep their name.</summary>
    public static string Label(string? mode) => ClaudeCodeAgent.Instance.Modes.Label(mode);
}
