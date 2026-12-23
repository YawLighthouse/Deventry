using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Status;

namespace Deventry.Agents.Copilot;

/// <summary>
/// GitHub Copilot CLI, Deventry's third agent (DESIGN.md §18, "GitHub Copilot CLI, a third agent"), driven through its
/// Agent Client Protocol endpoint (<c>copilot --acp --stdio</c>). It has none of what only Claude Code has, and can't be a
/// thread or carry a session on as a copy: ACP has no client tools and no fork.
/// </summary>
public sealed class CopilotAgent : IAgentType
{
    public static CopilotAgent Instance { get; } = new();

    private CopilotAgent()
    {
    }

    /// <summary>Copilot's kind: what a tab's state, a folder and the usage history keep for it.</summary>
    public const string KindName = "copilot";

    public string Kind => KindName;

    public string Name => "GitHub Copilot";

    public string ShortName => "Copilot";

    public string Maker => "GitHub";

    /// <summary>
    /// GitHub's status page (DESIGN.md §18, "Service status"), an Atlassian Statuspage: its Copilot component, and the AI
    /// model providers Copilot's turns go to.
    /// </summary>
    public StatusPage StatusPage { get; } = new("GitHub Copilot", "https://www.githubstatus.com", "https://www.githubstatus.com/api/v2/summary.json",
    [
        WatchedComponent.Named("Copilot"),
        new("Copilot's model providers", name => name.Equals("Copilot AI Model Providers", StringComparison.OrdinalIgnoreCase)),
    ]);

    /// <summary>GitHub Copilot CLI's releases, each with what it changed (DESIGN.md §12).</summary>
    public string? ChangelogUrl => "https://github.com/github/copilot-cli/releases";

    public AgentFeatures Features => AgentFeatures.None;

    /// <summary>Copilot's plans bill premium requests, not tokens: it has no <see cref="IAgentType.Pricing"/>.</summary>
    public string? BillsBy => "premium requests";

    /// <summary>Its hooks and MCP servers in the folder's repository (<see cref="CopilotFolderConfiguration"/>).</summary>
    public IReadOnlyList<ProjectSetting> FolderConfiguration(string folder) => CopilotFolderConfiguration.WhatRuns(folder);

    public string IconKey => "IconAgentCopilot";

    public string ReplyIconKey => IconKey;

    /// <summary>A Copilot tab's modes, ACP's session modes in Copilot CLI's words.</summary>
    public AgentModes Modes { get; } = new(
        [
            new(CopilotModes.Agent, "Agent", "Ask before changing files or running commands"),
            new(CopilotModes.Plan, "Plan", "Plan, and ask its questions, before changing anything"),
            new(CopilotModes.Autopilot, "Autopilot", "Do anything without asking, and keep going until the task is done")
            {
                IsBypass = true,
                BypassDetail = "Copilot will keep going until the task is done.",
            },
        ],
        Normalize: CopilotModes.Normalize);

    /// <summary>Copilot CLI's tool that starts a subagent (DESIGN.md §18, "Subagents").</summary>
    public string SubagentTool => "task";

    /// <summary>None: ACP gives Copilot no tools of Deventry's, so its tabs can't be threads.</summary>
    public string ThreadTool => "";

    /// <summary>Copilot CLI's, which it sets for the commands it runs. Tracked in compat/copilot-surface.yaml.</summary>
    public IReadOnlyList<string> SessionVariables { get; } =
    [
        "COPILOT_AGENT_SESSION_ID",
        "COPILOT_PROJECT_DIR",
        "COPILOT_SESSION_CWD",
    ];

    public AgentSettings SettingsIn(AgentsSettings settings) => settings.Copilot();

    public IAgentRuntime CreateRuntime(AgentContext context) => new CopilotRuntime(context);
}
