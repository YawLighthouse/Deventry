using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Usage;

namespace Deventry.App.ViewModels;

/// <summary>
/// The header's last line when the stack can't hold every agent in use (DESIGN.md §6, "The header's agents"):
/// <b>+N more</b>, which lists them all, each opening its details there.
/// </summary>
public sealed partial class MoreAgentsViewModel(IReadOnlyList<AgentHeaderViewModel> folded, IReadOnlyList<AgentHeaderViewModel> shown) : ViewModelBase
{
    /// <summary>The agents in use that the stack has no line for, in the App's order.</summary>
    public IReadOnlyList<AgentHeaderViewModel> Folded { get; } = folded;

    /// <summary>Those it has a line for.</summary>
    public IReadOnlyList<AgentHeaderViewModel> Shown { get; } = shown;

    public string Text => $"+{Folded.Count} more";

    public string ShortText => $"+{Folded.Count}";

    public string Tooltip => $"{string.Join(", ", Folded.Select(a => a.Name))}. Click for every agent.";

    /// <summary>The agent whose details the list shows in its place; null shows the list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListShown))]
    public partial AgentHeaderViewModel? Opened { get; private set; }

    public bool IsListShown => Opened is null;

    [RelayCommand]
    private void Open(AgentHeaderViewModel agent)
    {
        Opened?.OnDetailsClosed();
        agent.OnDetailsOpened();
        Opened = agent;
    }

    /// <summary><b>‹ Every agent</b>: back to the list.</summary>
    [RelayCommand]
    private void Back()
    {
        Opened?.OnDetailsClosed();
        Opened = null;
    }

    /// <summary>The list closed: next time it opens at the list.</summary>
    public void OnClosed() => Back();
}

/// <summary>
/// The header's right end (DESIGN.md §6, "The header's agents"): the agents in use, those signed in or with a tab open,
/// in the App's order. One is a card with its name, plan and usage; more are a stack of lines, two to a column and two
/// columns at most. Past four, the stack keeps the selected tab's agent, then those that need the user, then those with
/// tabs open, and folds the rest into its last line, <b>+N more</b>. A narrow window folds the lines before the meters at
/// the left give way (<see cref="MainWindowViewModel.IsHeaderNarrow"/>, then <see cref="MainWindowViewModel.IsHeaderNarrower"/>).
/// Dispose it with the window.
/// </summary>
public sealed partial class HeaderAgentsViewModel : ViewModelBase, IDisposable
{
    /// <summary>The most lines the stack shows: two columns of two.</summary>
    public const int MaxLines = 4;

    private readonly AppServices _services;
    private readonly IReadOnlyList<AgentHeaderViewModel> _all;
    private readonly UiTicker _ticker;
    private readonly UsageTracker? _tracker;

    /// <param name="all">Every agent's, in the App's order (<see cref="Agents.IAgentUi.CreateHeaderAgent"/>).</param>
    public HeaderAgentsViewModel(AppServices services, IReadOnlyList<AgentHeaderViewModel> all)
    {
        _services = services;
        _all = all;
        foreach (var agent in all)
        {
            agent.Changed += Arrange;
        }
        _tracker = services.Usage;
        if (_tracker is not null)
        {
            _tracker.Updated += OnUsage;
            _tracker.AgentUpdated += OnAgentUsage;
        }
        // Resets count down and numbers grow old: once a minute.
        _ticker = new UiTicker(services.Time, services.Dispatcher, TimeSpan.FromMinutes(1), RefreshAll);
        _ticker.Run(true);
        Arrange();
    }

    public IReadOnlyList<AgentHeaderViewModel> All => _all;

    /// <summary><paramref name="agent"/>'s, for its line of the header's left side (<see cref="Agents.IAgentUi.HeaderUsage"/>).</summary>
    public AgentHeaderViewModel For(IAgentType agent) => _all.FirstOrDefault(a => a.Agent.Kind == agent.Kind) ?? _all[0];

    /// <summary>The agents in use, in the App's order.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AgentHeaderViewModel> InUse { get; private set; } = [];

    /// <summary>One agent in use: its card. Null while there are more, or none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSolo), nameof(IsStack))]
    public partial AgentHeaderViewModel? Solo { get; private set; }

    /// <summary>The stack's lines, in the App's order: each an <see cref="AgentHeaderViewModel"/>, then <see cref="MoreAgentsViewModel"/> last.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStack))]
    public partial IReadOnlyList<ViewModelBase> Lines { get; private set; } = [];

    /// <summary>The stack's last line, when it can't hold every agent; null when it can.</summary>
    [ObservableProperty]
    public partial MoreAgentsViewModel? More { get; private set; }

    public bool IsSolo => Solo is not null;

    /// <summary>The window is narrow: each agent folds to its dot, icon and tighter limit.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFull))]
    public partial bool IsCompact { get; set; }

    /// <summary>Narrower still: each agent is its dot and icon.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFull))]
    public partial bool IsIconsOnly { get; set; }

    /// <summary>Room for each agent's line in full.</summary>
    public bool IsFull => !IsCompact && !IsIconsOnly;

    public bool IsStack => Solo is null && Lines.Count > 0;

    /// <summary>The selected tab's agent changed: its line is marked, and it keeps one.</summary>
    public void ShowSelected(IAgentType agent)
    {
        foreach (var each in _all)
        {
            each.IsSelected = each.Agent.Kind == agent.Kind;
        }
        Arrange();
    }

    /// <summary>
    /// The order the stack keeps agents in when it can't hold them all: the selected tab's agent, then those that need the
    /// user, then those with tabs open, then the App's order.
    /// </summary>
    public static IEnumerable<AgentHeaderViewModel> ByPriority(IReadOnlyList<AgentHeaderViewModel> agents) =>
        agents.Select((agent, index) => (agent, index))
            .OrderByDescending(e => e.agent.IsSelected)
            .ThenByDescending(e => e.agent.NeedsUser)
            .ThenByDescending(e => e.agent.HasTabs)
            .ThenBy(e => e.index)
            .Select(e => e.agent);

    private void Arrange()
    {
        var inUse = _all.Where(a => a.IsInUse).ToList();
        if (inUse.Count == 0)
        {
            // Opened on an agent before it said it's signed in: the selected tab's, or the first.
            inUse = [_all.FirstOrDefault(a => a.IsSelected) ?? _all[0]];
        }
        foreach (var agent in inUse)
        {
            // Its provider's status is read once it's in use (DESIGN.md §18, "Service status").
            _services.StatusOf(agent.Agent).Start();
        }
        if (!InUse.SequenceEqual(inUse))
        {
            InUse = inUse;
        }
        if (inUse.Count == 1)
        {
            SetLayout(inUse[0], [], null);
            return;
        }
        if (inUse.Count <= MaxLines)
        {
            SetLayout(null, [.. inUse], null);
            return;
        }
        var kept = ByPriority(inUse).Take(MaxLines - 1).ToHashSet();
        var shown = inUse.Where(kept.Contains).ToList();
        var folded = inUse.Where(a => !kept.Contains(a)).ToList();
        var more = More is { } current && current.Folded.SequenceEqual(folded) ? current : new MoreAgentsViewModel(folded, shown);
        SetLayout(null, [.. shown, more], more);
    }

    private void SetLayout(AgentHeaderViewModel? solo, IReadOnlyList<ViewModelBase> lines, MoreAgentsViewModel? more)
    {
        if (Solo != solo)
        {
            Solo = solo;
        }
        if (!Lines.SequenceEqual(lines))
        {
            Lines = lines;
        }
        if (More != more)
        {
            More = more;
        }
    }

    private void OnUsage(UsageSnapshot snapshot) => RefreshAll();

    private void OnAgentUsage(IAgentType agent, UsageSnapshot snapshot) => _all.FirstOrDefault(a => a.Agent.Kind == agent.Kind)?.Refresh();

    /// <summary>Every agent's line again: a minute passed, the tabs changed, or the plan's usage arrived.</summary>
    public void RefreshAll()
    {
        foreach (var agent in _all)
        {
            agent.Refresh();
        }
    }

    public void Dispose()
    {
        _ticker.Dispose();
        if (_tracker is not null)
        {
            _tracker.Updated -= OnUsage;
            _tracker.AgentUpdated -= OnAgentUsage;
        }
        foreach (var agent in _all)
        {
            agent.Changed -= Arrange;
            agent.Dispose();
        }
    }
}
