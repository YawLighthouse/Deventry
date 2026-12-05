using CommunityToolkit.Mvvm.ComponentModel;
using Deventry.App.Services;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

/// <summary>
/// The tab's agent (DESIGN.md §13, "Agents as plugins"): Claude Code unless the tab was opened on another, and what it
/// offers, which the tab asks rather than which agent it is.
/// </summary>
public partial class TabViewModel
{
    /// <summary>The agent the tab runs. A tab keeps its agent.</summary>
    public IAgentType Agent => AgentsService.Find(State.Agent);

    /// <summary>What the tab's words call its agent: "Claude", "Codex".</summary>
    public string AgentShortName => Agent.ShortName;

    /// <summary>The agent's icon, by its key in App.axaml (DESIGN.md §18, "Its icon").</summary>
    public string AgentIconKey => Agent.IconKey;

    /// <summary>The icon on the agent's replies: Claude's own card icon, or the agent's.</summary>
    public string ReplyIconKey => Agent.ReplyIconKey;

    /// <summary>The row shows the agent's icon: while tabs of more than one agent are open, which the shell says.</summary>
    [ObservableProperty]
    public partial bool ShowsAgentIcon { get; set; }

    /// <summary>The Claude app reaches the tab's session: Claude Code's alone (DESIGN.md §18, "Remote Control").</summary>
    public bool OffersRemoteControl => Offers(AgentFeatures.RemoteControl);

    /// <summary>Ultracode, in the effort menu: Claude Code's alone.</summary>
    public bool OffersUltracode => Offers(AgentFeatures.Ultracode);

    /// <summary>What only some agents have, which this tab offers.</summary>
    public bool Offers(AgentFeatures feature) => Agent.Features.HasFlag(feature);
}
