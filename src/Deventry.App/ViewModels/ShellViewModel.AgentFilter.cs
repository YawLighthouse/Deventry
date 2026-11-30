using Deventry.App.Services;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

public sealed record SessionAgentFilter(IAgentType? Agent)
{
    public static IReadOnlyList<SessionAgentFilter> Choices { get; } =
        [new(Agent: null), .. AgentsService.AllTypes.Select(a => new SessionAgentFilter(a))];

    public static SessionAgentFilter For(string? kind) => Choices.FirstOrDefault(c => c.Agent?.Kind == kind) ?? Choices[0];

    public bool Includes(string? kind) => Agent is null || Agent.Kind == (kind ?? AgentKinds.ClaudeCode);

    public override string ToString() => Agent?.Name ?? "All agents";
}

public sealed partial class ShellViewModel
{
    private readonly Dictionary<string, string> _lastTabByAgent = [];
    private SessionAgentFilter _agentFilter;

    public SessionAgentFilter AgentFilter
    {
        get => _agentFilter;
        set
        {
            if (value is null || !SetProperty(ref _agentFilter, value))
            {
                return;
            }
            _services.State.SidebarAgent = value.Agent?.Kind;
            foreach (var group in Groups)
            {
                group.FilterTabs(value);
            }
            ApplyClaudeProjects();
            _panes.RemoveAll(t => !InAgentFilter(t));
            if (Selected is null || !InAgentFilter(Selected))
            {
                var previous = value.Agent is { } agent ? _lastTabByAgent.GetValueOrDefault(agent.Kind) : null;
                Selected = VisibleTabs.FirstOrDefault(t => t.Id == previous) ?? _panes.FirstOrDefault()
                    ?? VisibleTabs.FirstOrDefault() ?? OpenTabs.FirstOrDefault(InAgentFilter);
            }
            UpdatePanes();
            History?.AgentFilterChanged();
            Picker?.Refresh();
            NewSubThreadInWorktreeCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(SelectedAgent));
            OnPropertyChanged(nameof(ProjectTab));
            _services.SaveState();
        }
    }

    internal IEnumerable<TabViewModel> VisibleTabs => Groups.SelectMany(g => g.SidebarTabs);

    private TabViewModel? SessionOf(IShellTab? tab) => tab is LogTabViewModel log ? TabOf(log) : tab as TabViewModel;

    private bool InAgentFilter(IShellTab tab) => SessionOf(tab) is not { } session || AgentFilter.Includes(session.Agent.Kind);
}
