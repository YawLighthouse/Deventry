using Deventry.Core.Agents;

namespace Deventry.Agents.Codex;

/// <summary>
/// Settings → Agents → Codex (<c>agents.codex</c>; DESIGN.md §18, "Codex, a second agent"): where <c>codex</c> is and how
/// its new tabs start. Its new tabs' mode is one of <c>CodexModes</c>; null for Auto.
/// </summary>
public sealed class CodexSettings : AgentSettings
{
}

/// <summary>Codex's settings among the agents'.</summary>
public static class CodexSettingsExtensions
{
    /// <summary>Codex's own settings (<c>agents.codex</c>).</summary>
    public static CodexSettings Codex(this AgentsSettings settings) => settings.Get<CodexSettings>(CodexAgent.KindName);
}
