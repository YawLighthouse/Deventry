using Deventry.Core.Agents;

namespace Deventry.App.ViewModels.Settings;

/// <summary>An agent's <b>Updates</b> on its page in Settings → Agents (DESIGN.md §12, "Each agent's updates").</summary>
public sealed record AgentUpdateChoice(AgentUpdateMode Mode)
{
    public static IReadOnlyList<AgentUpdateChoice> All { get; } =
        [new(AgentUpdateMode.Tell), new(AgentUpdateMode.Install), new(AgentUpdateMode.Off)];

    public static AgentUpdateChoice Of(AgentUpdateMode mode) => All.FirstOrDefault(c => c.Mode == mode) ?? All[0];

    /// <summary>What the dropdown says, and what Settings' search finds.</summary>
    public static string Label(AgentUpdateMode mode) => mode switch
    {
        AgentUpdateMode.Install => "Install them automatically",
        AgentUpdateMode.Off => "Don't check",
        _ => "Tell me when there's one",
    };

    /// <summary>The setting's description, the same on every agent's page.</summary>
    public const string Description =
        "Checks at launch and every few hours. Installing them automatically doesn't wait to be asked, and open tabs keep the version they started with.";

    public static IReadOnlyList<string> Keywords { get; } =
        ["update", "upgrade", "version", "new version", "check for updates", "install automatically", "auto-update", "what's new"];

    public override string ToString() => Label(Mode);
}
