using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.App.Agents;
using Deventry.App.Agents.ClaudeCode;
using Deventry.App.Agents.Codex;
using Deventry.App.Agents.Copilot;
using Deventry.Core.Agents;
using Deventry.Core.Settings;

namespace Deventry.App.Services;

/// <summary>
/// The agents a tab can run (DESIGN.md §18, "Codex, a second agent"), as <c>ProjectToolsService.AllTypes</c> lists the
/// project types: Claude Code, the one Deventry is made for and every tab's default, then Codex, then GitHub Copilot. A
/// folder remembers the agent its last new tab used. This and each agent's folder in <c>Agents/</c> are the only places
/// that name an agent (DESIGN.md §13, "Agents as plugins").
/// </summary>
public static class AgentsService
{
    public static IReadOnlyList<IAgentType> AllTypes { get; } = [ClaudeCodeAgent.Instance, CodexAgent.Instance, CopilotAgent.Instance];

    /// <summary>The agent a tab runs when it names none, and every new tab's until a folder remembers another: Claude Code.</summary>
    public static IAgentType Default => ClaudeCodeAgent.Instance;

    /// <summary>Each agent's half in the App, in the same order (DESIGN.md §13, "Agents as plugins").</summary>
    public static IReadOnlyList<IAgentUi> AllUis { get; } = [new ClaudeCodeUi(), new CodexUi(), new CopilotUi()];

    /// <summary>The App's half of <paramref name="agent"/>.</summary>
    public static IAgentUi Ui(IAgentType agent) => AllUis.FirstOrDefault(ui => ui.Type.Kind == agent.Kind) ?? AllUis[0];

    /// <summary>The agent of a kind; Claude Code for null, or a kind this Deventry doesn't know.</summary>
    public static IAgentType Find(string? kind) => AllTypes.FirstOrDefault(a => a.Kind == kind) ?? ClaudeCodeAgent.Instance;

    /// <summary>The agent a tab's work goes on in at its agent's limit: Claude Code from any other, the next one from Claude Code.</summary>
    public static IAgentType OtherThan(IAgentType agent) =>
        agent.Kind == AllTypes[0].Kind ? AllTypes[1] : AllTypes[0];

    /// <summary>A tab of <paramref name="agent"/> can start: Deventry has found it.</summary>
    public static bool CanStart(AppServices services, IAgentType agent) => services.Agents.For(agent).IsReady;

    /// <summary>The kind a tab's state keeps: null for Claude Code, so a state saved before agents reads the same.</summary>
    public static string? StateKind(IAgentType agent) => agent.Kind == AgentKinds.ClaudeCode ? null : agent.Kind;

    /// <summary>
    /// The agent a new tab in <paramref name="folder"/> starts with: the one its last new tab used, or for a folder that
    /// remembers none, <paramref name="otherwise"/> (<see cref="AppServices.NewTabAgent"/>), Claude Code when not given.
    /// </summary>
    public static IAgentType ForFolder(AppState state, string folder, IAgentType? otherwise = null) =>
        state.FolderAgents.FirstOrDefault(e => FolderHistory.SamePath(e.Key, folder)).Value is { } kind ? Find(kind) : otherwise ?? Default;

    /// <summary>Remembers <paramref name="agent"/> for <paramref name="folder"/>'s next new tab.</summary>
    public static void Remember(AppState state, string folder, IAgentType agent)
    {
        foreach (var path in state.FolderAgents.Keys.Where(p => FolderHistory.SamePath(p, folder)).ToList())
        {
            state.FolderAgents.Remove(path);
        }
        state.FolderAgents[folder] = agent.Kind;
    }
}
