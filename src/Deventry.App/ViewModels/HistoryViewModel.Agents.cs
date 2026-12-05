using CommunityToolkit.Mvvm.ComponentModel;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

/// <summary>
/// An agent in History's <b>Agent</b> list (DESIGN.md §9, "History"), or <b>All agents</b>: picking one lists only its
/// sessions, with how many of them the search matches in the project chosen.
/// </summary>
public sealed partial class HistoryAgent(IAgentType? agent) : ViewModelBase
{
    /// <summary>The agent, or null for every agent's sessions.</summary>
    public IAgentType? Agent { get; } = agent;

    public string Name => Agent?.Name ?? "All agents";

    /// <summary>Its icon's key, or the grid of every agent's for <b>All agents</b>.</summary>
    public string IconKey => Agent?.IconKey ?? "IconAgentsAll";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial int Count { get; set; }

    public string AccessibleName => HistoryViewModel.ChipName(Name, Count);

    public override string ToString() => Name;
}

public sealed partial class HistoryViewModel
{
    /// <summary><b>All agents</b>, which History opens on, however it's opened.</summary>
    private HistoryAgent AllAgents { get; } = new(null);

    /// <summary><b>All agents</b>, then each agent whose sessions History reads, in the App's order.</summary>
    public IReadOnlyList<HistoryAgent> AgentChoices { get; }

    /// <summary>The agent whose sessions are listed, or <b>All agents</b>.</summary>
    [ObservableProperty]
    public partial HistoryAgent SelectedAgent { get; set; }

    partial void OnSelectedAgentChanged(HistoryAgent value)
    {
        if (_agentsReady)
        {
            // Straight away, with any search still waiting for typing to pause.
            SearchWait.Cancel();
            Filtering = FilterAsync();
        }
    }

    private bool _agentsReady;

    /// <summary>
    /// The list shows once there are two agents' sessions to choose between, and stays while one is chosen: someone with
    /// one agent sees History as it was.
    /// </summary>
    [ObservableProperty]
    public partial bool ShowsAgentChoice { get; private set; }

    /// <summary>The sessions the search matches in the project chosen, by agent, for the list's counts.</summary>
    private void ShowAgents(Dictionary<string, int> counts, int inProject, int agentsWithSessions)
    {
        _agentsReady = true;
        foreach (var choice in AgentChoices)
        {
            choice.Count = choice.Agent is { } agent ? counts.GetValueOrDefault(agent.Kind) : inProject;
        }
        ShowsAgentChoice = agentsWithSessions > 1 || SelectedAgent.Agent is not null;
    }
}
