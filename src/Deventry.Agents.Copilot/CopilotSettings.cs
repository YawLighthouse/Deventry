using Deventry.Core.Agents;

namespace Deventry.Agents.Copilot;

/// <summary>
/// Settings → Agents → GitHub Copilot (<c>agents.copilot</c>; DESIGN.md §18, "GitHub Copilot CLI, a third agent"): where
/// <c>copilot</c> is, the GitHub host it signs in to, and how its new tabs start. Its new tabs' mode is one of
/// <see cref="CopilotModes"/>; null for Agent.
/// </summary>
public sealed class CopilotSettings : AgentSettings
{
    /// <summary>
    /// A GitHub Enterprise Cloud host with data residency, such as <c>https://example.ghe.com</c>, which every
    /// <c>copilot</c> Deventry starts signs in to (<see cref="CopilotHost"/>); null for github.com.
    /// </summary>
    public string? Host { get; set; }
}

/// <summary>Copilot's settings among the agents'.</summary>
public static class CopilotSettingsExtensions
{
    /// <summary>Copilot's own settings (<c>agents.copilot</c>).</summary>
    public static CopilotSettings Copilot(this AgentsSettings settings) => settings.Get<CopilotSettings>(CopilotAgent.KindName);
}
