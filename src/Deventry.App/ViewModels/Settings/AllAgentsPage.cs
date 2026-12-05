using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Settings;

namespace Deventry.App.ViewModels.Settings;

/// <summary>All agents' Subagents choices, and the tab's own in Tab settings… (DESIGN.md §5, "Subagents").</summary>
public sealed record SubagentUseChoice(SubagentUse Use)
{
    public static string Label(SubagentUse use) => use switch
    {
        SubagentUse.Discourage => "Discourage them",
        SubagentUse.DontAllow => "Don't allow them",
        _ => "The agent decides",
    };

    public override string ToString() => Label(Use);
}

/// <summary>
/// Settings → Agents → All agents (DESIGN.md §18, "Codex, a second agent"): what applies to every agent's tabs alike:
/// whether they use subagents, offering another agent at a usage limit, and asking about a folder's own configuration
/// (DESIGN.md §7, "Folder trust"); then what each agent can do (DESIGN.md §18, "Agents side by side"). Each agent has a page of its own after it (<see cref="ClaudeCodePage"/>, <see cref="CodexPage"/>).
/// </summary>
public sealed partial class AllAgentsPage : SettingsPage
{
    public AllAgentsPage(SettingsContext context) : base(context, SettingsCategory.AllAgents)
    {
        Section("subagents", "Subagents",
        [
            Setting("agents.subagents", "Subagents", s => s.Agents.Subagents, (s, v) => s.Agents.Subagents = v,
                "Whether the agent hands parts of its work to subagents.",
                "Discourage asks it to do the work itself, unless you ask for a subagent. Don't allow tells it it can't, and Deventry turns down any subagent it starts anyway, in tabs already open too.",
                ["agents", "task tool", "spawn agent"], TabOverrideKeys.Subagents),
        ], description: "Each tab can change this for itself, from Tab settings… in its menu.");
        Section("otherAgent", "At a usage limit",
        [
            Setting("agents.offerOtherAgentAtLimit", "Offer to continue in the other agent", s => s.Agents.OfferOtherAgentAtLimit,
                (s, v) => s.Agents.OfferOtherAgentAtLimit = v,
                "A tab stopped at its plan's limit offers a tab of the other agent, which carries the work on.",
                "Its first message, a draft for you to send, says what you asked, the to-do list, the files changed so far and the last reply.",
                ["limit", "continue", "hand off", "claude code", "codex"]),
        ]);
        Section("folderTrust", "A folder's own configuration",
        [
            Setting("agents.askBeforeUsingFolderSettings", "Ask before using a new folder's own configuration", s => s.Agents.AskBeforeUsingFolderSettings,
                (s, v) => s.Agents.AskBeforeUsingFolderSettings = v,
                "Before a tab first starts in a folder you haven't trusted, see what its agents would run.",
                "Lists the hooks, commands and MCP servers the folder's configuration would make each agent run. A tab never shows an agent's own question about a folder. A trusted folder asks again when it gets something new.",
                ["folder trust", "hooks", "mcp servers", "security"]),
            Info("agents.trustedFolders", "Trusted folders", "Tabs start in these, and in the folders inside them, without asking. Remove one to be asked again.",
                keywords: ["folder trust", "trusted", "forget"]),
        ]);
        TrustedFolders = [.. (Services.State.TrustedFolders ?? []).Order(StringComparer.OrdinalIgnoreCase)];
        Features = [.. AgentFeatureList.All.Select(e => new AgentFeatureRow(e, AgentsService.AllTypes, Services.Platform.OpenUrlAsync))];
        // Its rows describe the agents rather than set anything, so search finds the section, not a feature's name before
        // the settings it shares words with ("branch", "worktree").
        Section(FeaturesKey, "What each agent can do", [],
            "What a tab offers depends on its agent. Besides what every agent's tab has, here's what each one has.");
    }

    /// <summary><b>Ask before using a new folder's own configuration</b> (DESIGN.md §7, "Folder trust").</summary>
    public bool AskBeforeUsingFolderSettings
    {
        get => Settings.Agents.AskBeforeUsingFolderSettings;
        set => Set(value, v => Settings.Agents.AskBeforeUsingFolderSettings = v);
    }

    /// <summary><b>Trusted folders</b>: those the trust card, or a folder that was open before it, trusted.</summary>
    public ObservableCollection<string> TrustedFolders { get; }

    /// <summary>A folder's <b>Remove</b>: its next tab asks again, for every agent.</summary>
    [RelayCommand]
    private void ForgetTrustedFolder(string? folder)
    {
        if (folder is not null && TrustedFolders.Remove(folder))
        {
            Services.ForgetTrustedFolder(folder);
        }
    }

    /// <summary>The section a tab's menu and Tab settings link to.</summary>
    public const string FeaturesKey = "agentFeatures";

    /// <summary><b>What each agent can do</b>: a row per feature, each agent's mark in it.</summary>
    public IReadOnlyList<AgentFeatureRow> Features { get; }

    public override string IconKey => "IconToolAgent";

    public override string Description => "What applies to every agent's tabs.";

    public IReadOnlyList<SubagentUseChoice> SubagentChoices { get; } =
        [new(SubagentUse.ClaudeDecides), new(SubagentUse.Discourage), new(SubagentUse.DontAllow)];

    /// <summary>
    /// <b>Subagents</b> (DESIGN.md §5, "Subagents"): whether the agent may hand work to them. Applies at once, in tabs
    /// already open too; each tab can override it in Tab settings….
    /// </summary>
    public SubagentUseChoice Subagents
    {
        get => SubagentChoices.FirstOrDefault(c => c.Use == Settings.Agents.Subagents) ?? SubagentChoices[0];
        set => Set(value?.Use ?? SubagentUse.ClaudeDecides, v => Settings.Agents.Subagents = v);
    }

    /// <summary><b>Offer to continue in the other agent</b> (DESIGN.md §18, "Continuing in the other agent").</summary>
    public bool OfferOtherAgentAtLimit
    {
        get => Settings.Agents.OfferOtherAgentAtLimit;
        set => Set(value, v => Settings.Agents.OfferOtherAgentAtLimit = v);
    }
}

/// <summary>
/// A row of All agents' <b>What each agent can do</b> (DESIGN.md §18, "Agents side by side", I): a feature, whether each
/// agent has it, and its page in the guide.
/// </summary>
public sealed partial class AgentFeatureRow(AgentFeatureList.Entry entry, IReadOnlyList<IAgentType> agents, Func<string, Task> openUrl)
{
    /// <summary>"Go back to an earlier message, branch and open a copy".</summary>
    public string Name => entry.Name;

    public string GuideUrl => entry.Url;

    /// <summary>Each agent in the App's order, with its icon, so a row reads without a header.</summary>
    public IReadOnlyList<AgentFeatureCell> Cells { get; } = [.. agents.Select(a => new AgentFeatureCell(a, a.Features.HasFlag(entry.Feature)))];

    [RelayCommand]
    private Task OpenGuideAsync() => openUrl(entry.Url);
}

/// <summary>One agent's mark in a row: its icon, then ✓ or —, with its name and the answer as the tip.</summary>
public sealed record AgentFeatureCell(IAgentType Agent, bool Has)
{
    public string IconKey => Agent.IconKey;

    public string Mark => Has ? "✓" : "—";

    public string Tip => Has ? $"{Agent.Name} can" : $"{Agent.Name} can't";
}
