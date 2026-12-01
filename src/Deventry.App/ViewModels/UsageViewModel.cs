using System.Collections.ObjectModel;
using Deventry.App.Controls;
using Deventry.App.Services;
using Deventry.Core.Copilot;
using Deventry.Usage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

public sealed record CopilotQuotaMeter(CopilotQuota Quota)
{
    public string Name => Quota.Name;
    public bool HasLimit => Quota.PercentUsed is not null;
    public double Percent => Quota.PercentUsed ?? 0;
    public string Value => Quota.Unlimited ? "Unlimited" : $"{Quota.PercentUsed:0}%";
    public string Detail => $"{Name}: {Value}"
        + (Quota.Used is { } used && Quota.Entitlement is { } total && !Quota.Unlimited ? $" ({used:N0} of {total:N0})" : "")
        + (Quota.ResetsAt is { } reset ? $" · resets {reset.ToLocalTime():g}" : "");
}

/// <summary>One limit meter in the header: session, weekly, or a model's weekly limit.</summary>
public sealed partial class MeterViewModel(string label, string shortLabel) : ObservableObject
{
    public string Label { get; } = label;

    /// <summary>Its name in the compact header (DESIGN.md §6, "Compact header"): S, W, or a model's first letter.</summary>
    public string ShortLabel { get; } = shortLabel;

    /// <summary>
    /// <paramref name="label"/> as short as it can be beside the <paramref name="taken"/> short names: its first letter, or
    /// as many as tell it apart (Sonnet beside the session is So).
    /// </summary>
    public static string ShortLabelOf(string label, IReadOnlyCollection<string> taken)
    {
        var text = label.Trim();
        for (var length = 1; length < text.Length; length++)
        {
            var candidate = char.ToUpperInvariant(text[0]) + text[1..length];
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
        return text;
    }

    [ObservableProperty]
    public partial double Percent { get; set; }

    [ObservableProperty]
    public partial string PercentText { get; set; } = "";

    [ObservableProperty]
    public partial string? ResetText { get; set; }

    [ObservableProperty]
    public partial string? Tooltip { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWarning), nameof(IsCritical))]
    public partial UsageLevel Level { get; set; }

    public bool IsWarning => Level == UsageLevel.Warning;

    public bool IsCritical => Level == UsageLevel.Critical;
}

/// <summary>
/// The usage header (DESIGN.md §6, "Header meters" and "Burn trendline"): the session meter with its countdown,
/// sparkline and projection, the weekly meters, and in-app usage alerts. Click to open the Usage panel. Its chevron
/// draws it taller with charts: see <c>UsageViewModel.Details.cs</c>.
/// </summary>
public sealed partial class UsageViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan SessionWindow = TimeSpan.FromHours(5);

    private readonly AppServices _services;
    private readonly UsageTracker _tracker;
    private readonly UsageAlerts _alerts;
    private readonly UsageAlerts _codexAlerts;
    // The line under the header is the shown agent's alert; the other agent's waits here until it's shown again.
    private UsageAlert? _otherAgentsAlert;
    private readonly ITimer _clock;
    private List<UsagePoint> _history = [];
    // Usage credits pay by the latest reading, whether or not their notice shows.
    private bool _creditsPaying;
    private bool _creditsNoticeDismissed;

    public UsageViewModel(AppServices services, UsageTracker tracker)
    {
        _services = services;
        _tracker = tracker;
        _alerts = new UsageAlerts(services.Time);
        _codexAlerts = new UsageAlerts(services.Time);
        _tracker.Updated += OnUpdated;
        _tracker.CodexUpdated += OnCodexUpdated;
        _tracker.CopilotUpdated += OnCopilotUpdated;
        services.CopilotUsage.Changed += OnCopilotQuotaChanged;
        _tracker.TurnRecorded += OnTurnRecorded;
        _tracker.SamplesImported += OnSamplesImported;
        _tracker.TurnsImported += OnTurnsImported;
        _services.SettingsChanged += (_, _) => Refresh();
        _services.StateChanged += OnStateChanged;
        _services.UsageHistoryCleared += OnUsageHistoryCleared;
        // The countdown and projection move on even when nothing new arrives.
        _clock = services.Time.CreateTimer(_ => services.Dispatcher.Post(() =>
        {
            Refresh();
            if (IsCopilotShown && !ShowAllAgents)
            {
                _ = services.CopilotUsage.RefreshAsync();
            }
        }), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        LoadHistory();
        Refresh();
        IsDetailed = services.State.DetailedUsageHeader;
    }

    public MeterViewModel Session { get; } = new("Session", "S");

    /// <summary>
    /// The agent whose plan the header shows: the selected tab's (DESIGN.md §18, "The usage header follows the selected
    /// tab's agent"). Claude Code until a Codex tab is selected.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AgentName), nameof(IsCopilotShown), nameof(ShowsCopilotUsage), nameof(ShowsClaudeHistory), nameof(ShowsQuotaChart), nameof(ShowDetails))]
    public partial Core.Agents.IAgentType ShownAgent { get; private set; } = Core.Agents.ClaudeCodeAgent.Instance;

    /// <summary>Tabs of more than one agent are open: the Usage panel names whose plan its session is, and gives the other's a line.</summary>
    [ObservableProperty]
    public partial bool HasSeveralAgents { get; set; }

    public string AgentName => ShownAgent.Name;

    private bool IsCodexShown => ShownAgent.Kind == Core.Agents.AgentKinds.Codex;

    public bool IsCopilotShown => ShownAgent.Kind == Core.Agents.AgentKinds.Copilot;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetails), nameof(ShowsQuotaChart), nameof(ShowsCopilotUsage), nameof(ShowsClaudeHistory))]
    public partial bool ShowAllAgents { get; set; }

    public bool ShowsQuotaChart => !ShowAllAgents && !IsCopilotShown;

    public bool ShowsCopilotUsage => !ShowAllAgents && IsCopilotShown;

    public bool ShowsClaudeHistory => !ShowAllAgents && ShownAgent.Kind == Core.Agents.AgentKinds.ClaudeCode;

    public IReadOnlyList<CopilotQuotaMeter> CopilotQuotas => [.. _services.CopilotUsage.Quotas.Select(q => new CopilotQuotaMeter(q))];

    public bool HasCopilotQuotas => _services.CopilotUsage.Quotas.Count > 0;

    public string CopilotQuotaStatus => _services.CopilotUsage.Status;

    public string CopilotAccountUsage => HasCopilotQuotas
        ? string.Join(Environment.NewLine, CopilotQuotas.Select(q => q.Detail))
        : CopilotQuotaStatus;

    private void OnCopilotQuotaChanged()
    {
        OnPropertyChanged(nameof(CopilotQuotas));
        OnPropertyChanged(nameof(HasCopilotQuotas));
        OnPropertyChanged(nameof(CopilotQuotaStatus));
        OnPropertyChanged(nameof(CopilotAccountUsage));
        Refresh();
    }

    /// <summary>Copilot's cumulative counters, without percentages or projections it doesn't report.</summary>
    public string? CopilotUsageText => _tracker.CopilotCurrent is { } usage
        ? CopilotUsageTextFor(usage)
        : null;

    /// <summary>Shows <paramref name="agent"/>'s plan: the selected tab changed to one of another agent.</summary>
    public void ShowAgent(Core.Agents.IAgentType agent)
    {
        if (agent.Kind == Core.Agents.AgentKinds.Copilot && !ShowAllAgents)
        {
            _ = _services.CopilotUsage.RefreshAsync();
        }
        if (agent.Kind == ShownAgent.Kind)
        {
            return;
        }
        ShownAgent = agent;
        OnPropertyChanged(nameof(ShowsQuotaChart));
        (Alert, _otherAgentsAlert) = (_otherAgentsAlert, Alert);
        Weekly.Clear();
        Refresh();
    }

    private static string CopilotUsageTextFor(CopilotUsageReported usage)
    {
        var counts = new List<string>(2);
        if (usage.TotalNanoAiu is { } nanoAiu)
        {
            counts.Add($"{nanoAiu.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)} nano-AIU");
        }
        if (usage.TotalPremiumRequests is { } premiumRequests)
        {
            counts.Add($"{premiumRequests.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)} premium requests");
        }
        return counts.Count == 0 ? "Copilot hasn't reported usage counters yet." : $"Last reported session usage: {string.Join(" · ", counts)}";
    }

    private void OnCopilotUpdated(CopilotUsageReported usage)
    {
        OnPropertyChanged(nameof(CopilotUsageText));
        if (IsCopilotShown)
        {
            Refresh();
        }
    }

    /// <summary>The session readings the sparkline and projection go by: the shown agent's.</summary>
    private IReadOnlyList<UsagePoint> History => IsCodexShown ? _tracker.CodexHistory : _history;

    /// <summary>The weekly limit across all models, then each model-specific weekly limit.</summary>
    public ObservableCollection<MeterViewModel> Weekly { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetails))]
    public partial bool HasData { get; set; }

    [ObservableProperty]
    public partial string? ProjectionText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProjectionWarning))]
    public partial bool HitsLimitBeforeReset { get; set; }

    public bool IsProjectionWarning => HitsLimitBeforeReset;

    /// <summary>Usage over the current session window, for the sparkline.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> SessionPoints { get; set; } = [];

    /// <summary>The dotted line that continues the current rate.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> SessionProjection { get; set; } = [];

    [ObservableProperty]
    public partial DateTimeOffset? WindowStart { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? WindowEnd { get; set; }

    public double WarnPercent => _services.Settings.Usage.WarnPercent;

    public double CriticalPercent => _services.Settings.Usage.CriticalPercent;

    /// <summary>The meters on one line, without the countdown, the trendline and the line under them (DESIGN.md §6, "Compact header").</summary>
    public bool IsCompact => _services.Settings.Usage.CompactHeader;

    /// <summary>"as of 14:02" when the values are old, for example after a restart before the first poll.</summary>
    [ObservableProperty]
    public partial string? AsOfText { get; set; }

    /// <summary>
    /// The latest usage alert, shown under the header until dismissed. A threshold alert's numbers follow the session
    /// meter until its window resets, a projection alert's the projection until it stops saying the limit will be hit,
    /// and a reset alert's the limit that reset (<see cref="UsageAlerts.Refresh"/>). The session's threshold and
    /// projection alerts go once the session is used up, and while usage credits pay they give way to their notice
    /// (<see cref="UsageAlert.GivesWayToCredits"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAlert))]
    public partial UsageAlert? Alert { get; set; }

    public bool HasAlert => Alert is not null;

    [RelayCommand]
    private void DismissAlert() => Alert = null;

    /// <summary>
    /// While usage credits pay for Claude, what the notice under the header says: which limit is used up, until when,
    /// and what's been spent (DESIGN.md §6, "Usage credits"). It goes when they stop paying, or when dismissed, until
    /// they start paying again.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUsingCredits))]
    public partial string? CreditsNotice { get; set; }

    /// <summary>Whether the notice shows: credits are paying, and it hasn't been dismissed since they started.</summary>
    public bool IsUsingCredits => CreditsNotice is not null;

    [RelayCommand]
    private void DismissCreditsNotice()
    {
        _creditsNoticeDismissed = true;
        CreditsNotice = null;
    }

    /// <summary>The notice's button: the plan's usage on claude.ai, where usage credits are turned off or capped.</summary>
    [RelayCommand]
    private Task OpenCreditsSettingsAsync() => _services.Platform.OpenUrlAsync(AccountViewModel.ClaudeUsageUrl);

    /// <summary>Set by the view: opens the Usage panel.</summary>
    public Func<Task>? ShowUsagePanel { get; set; }

    [RelayCommand]
    private Task OpenPanelAsync()
    {
        _ = _services.CopilotUsage.RefreshAsync();
        return ShowUsagePanel?.Invoke() ?? Task.CompletedTask;
    }

    [RelayCommand]
    private Task RefreshCopilotUsageAsync() => _services.CopilotUsage.RefreshAsync(force: true);

    private void OnUpdated(UsageSnapshot snapshot)
    {
        if (snapshot.Session is { } session)
        {
            _history.Add(new UsagePoint(snapshot.AsOf, session.Percent));
            var cutoff = snapshot.AsOf - SessionWindow;
            _history.RemoveAll(p => p.Time < cutoff);
        }
        Refresh();
        QueryDetailsIfDue(snapshot);
        var usage = _services.Settings.Usage;
        foreach (var alert in _alerts.Observe(snapshot, Projection(snapshot, _history), usage.WarnPercent, usage.CriticalPercent))
        {
            // The line under the header, and an OS notification when Deventry isn't in front (DESIGN.md §6, §10). Usage
            // credits have their notice there already, which says more than the session's alerts while they pay.
            if (alert.Kind != UsageAlertKind.UsingCredits && !(_creditsPaying && alert.GivesWayToCredits))
            {
                // As it is now: a warning of the limit raised as the session is used up gets no line, only its notification.
                ShowAlert(Core.Agents.ClaudeCodeAgent.Instance, UsageAlerts.Refresh(alert, snapshot, Projection(snapshot, _history), _services.Time.GetUtcNow()));
            }
            // Named while Codex is in use too (DESIGN.md §18, "A limit alert names its agent").
            var title = _tracker.CodexCurrent is null ? alert.Title : $"{Core.Agents.ClaudeCodeAgent.Instance.ShortName}: {alert.Title}";
            _services.Notifications.Notify(NotificationKind.UsageAlert, title, alert.Message, key: alert.Kind.ToString());
        }
    }

    /// <summary>A Codex tab reported Codex's plan usage: its own alerts, which name it (DESIGN.md §18, "The usage header").</summary>
    private void OnCodexUpdated(UsageSnapshot snapshot)
    {
        Refresh();
        var usage = _services.Settings.Usage;
        var codex = Core.Agents.CodexAgent.Instance;
        foreach (var alert in _codexAlerts.Observe(snapshot, Projection(snapshot, _tracker.CodexHistory), usage.WarnPercent, usage.CriticalPercent))
        {
            ShowAlert(codex, UsageAlerts.Refresh(alert, snapshot, Projection(snapshot, _tracker.CodexHistory), _services.Time.GetUtcNow()));
            _services.Notifications.Notify(NotificationKind.UsageAlert, $"{codex.ShortName}: {alert.Title}", alert.Message, key: $"{codex.Kind}:{alert.Kind}");
        }
    }

    /// <summary>The line under the header while <paramref name="agent"/>'s plan is shown; kept for when it is, otherwise.</summary>
    private void ShowAlert(Core.Agents.IAgentType agent, UsageAlert? alert)
    {
        if (agent.Kind == ShownAgent.Kind)
        {
            Alert = alert;
        }
        else
        {
            _otherAgentsAlert = alert;
        }
    }

    /// <summary>
    /// Another machine's readings arrived (DESIGN.md §6, "Sharing across machines"): the trendline, the projection and
    /// the charts take them in.
    /// </summary>
    private void OnSamplesImported()
    {
        LoadHistory();
        Refresh();
        if (IsDetailed)
        {
            QueryDetails();
        }
    }

    /// <summary>Samples from this session window, so the trendline survives a restart.</summary>
    private void LoadHistory()
    {
        var now = _services.Time.GetUtcNow();
        try
        {
            _history = BurnRate.SessionHistory(_tracker.Store.GetSamples(now - SessionWindow, now));
        }
        catch (Exception)
        {
            _history = [];
        }
    }

    private BurnProjection? Projection(UsageSnapshot snapshot, IReadOnlyList<UsagePoint>? history = null) =>
        snapshot.Session is { } session
            ? BurnRate.Project(history ?? History, session.Percent, session.ResetsAt, _services.Time.GetUtcNow(), TimeSpan.FromMinutes(_services.Settings.Usage.BurnRateWindowMinutes))
            : null;

    private void Refresh()
    {
        OnPropertyChanged(nameof(WarnPercent));
        OnPropertyChanged(nameof(CriticalPercent));
        OnPropertyChanged(nameof(IsCompact));
        if (IsCopilotShown)
        {
            HasData = true;
            ProjectionText = CopilotUsageText;
            Session.Percent = 0;
            Session.PercentText = "";
            Session.ResetText = null;
            Session.Tooltip = null;
            SessionPoints = [];
            SessionProjection = [];
            WindowStart = null;
            WindowEnd = null;
            Weekly.Clear();
            Alert = null;
            HitsLimitBeforeReset = false;
            CreditsNotice = null;
            AsOfText = null;
            return;
        }
        var snapshot = IsCodexShown ? _tracker.CodexCurrent : _tracker.Current;
        HasData = snapshot?.Session is not null || snapshot?.WeeklyAll is not null;
        var now = _services.Time.GetUtcNow();
        // Usage credits are Claude's plan's (DESIGN.md §6).
        RefreshCredits(IsCodexShown ? null : snapshot, now);
        if (snapshot is null)
        {
            return;
        }
        var usage = _services.Settings.Usage;
        AsOfText = now - snapshot.AsOf > TimeSpan.FromMinutes(10) ? $"as of {snapshot.AsOf.ToLocalTime():t}" : null;

        BurnProjection? projection = null;
        if (snapshot.Session is { } session)
        {
            Fill(Session, session, now, weekly: false);
            projection = Projection(snapshot)!;
            ProjectionText = projection.Describe();
            HitsLimitBeforeReset = projection.HitsLimitBeforeReset;
            WindowEnd = session.ResetsAt;
            WindowStart = session.ResetsAt - SessionWindow;
            SessionPoints = History.Select(p => new ChartPoint(p.Time, p.Percent)).Append(new ChartPoint(now, session.Percent)).ToArray();
            SessionProjection = ProjectionLine(projection, session.ResetsAt, now);
        }
        if (Alert is { } alert)
        {
            // The line under the header keeps saying what the meters and the projection say.
            Alert = UsageAlerts.Refresh(alert, snapshot, projection, now);
        }

        var weekly = new List<LimitReading>();
        if (snapshot.WeeklyAll is { } all)
        {
            weekly.Add(all);
        }
        if (!IsCodexShown && usage.ShowModelMeters && _tracker.ModelLimitsAvailable)
        {
            weekly.AddRange(snapshot.WeeklyModels);
        }
        // Keep meter objects stable so the header doesn't flicker.
        var labels = weekly.Select(r => WeeklyLabel(r)).ToList();
        for (var i = Weekly.Count - 1; i >= 0; i--)
        {
            if (!labels.Contains(Weekly[i].Label))
            {
                Weekly.RemoveAt(i);
            }
        }
        foreach (var reading in weekly)
        {
            var label = WeeklyLabel(reading);
            var meter = Weekly.FirstOrDefault(m => m.Label == label);
            if (meter is null)
            {
                meter = new MeterViewModel(label, MeterViewModel.ShortLabelOf(label, [Session.ShortLabel, .. Weekly.Select(m => m.ShortLabel)]));
                Weekly.Add(meter);
            }
            Fill(meter, reading, now, weekly: true);
        }

        if (IsDetailed)
        {
            RefreshDetails(snapshot, projection, now);
        }
    }

    /// <summary>
    /// The credits notice from the latest reading. It ends once the limit resets, without waiting for a reading to say so.
    /// When credits start paying, the session's alerts give way to it; once they stop, a dismissed notice can show again.
    /// </summary>
    private void RefreshCredits(UsageSnapshot? snapshot, DateTimeOffset now)
    {
        var use = CreditUse.From(snapshot, now);
        if (use is not null && !_creditsPaying && Alert is { GivesWayToCredits: true })
        {
            Alert = null;
        }
        _creditsPaying = use is not null;
        _creditsNoticeDismissed &= _creditsPaying;
        CreditsNotice = _creditsNoticeDismissed ? null : use?.Describe(_services.Time);
    }

    /// <summary>
    /// The dotted line that carries the rate on from now: to where it hits the limit, or to the reset. None when
    /// there's no rate, or the reset isn't known.
    /// </summary>
    private static IReadOnlyList<ChartPoint> ProjectionLine(BurnProjection projection, DateTimeOffset? resetsAt, DateTimeOffset now) =>
        projection is { IsIdle: false, RatePerHour: > 0 } && resetsAt is { } end
            ? [new ChartPoint(now, projection.CurrentPercent), new ChartPoint(projection.LimitAt is { } limit && limit < end ? limit : end, Math.Min(100, projection.PercentAtReset ?? 100))]
            : [];

    private void Fill(MeterViewModel meter, LimitReading reading, DateTimeOffset now, bool weekly)
    {
        var usage = _services.Settings.Usage;
        meter.Percent = Math.Clamp(reading.Percent, 0, 100);
        meter.PercentText = $"{reading.Percent:0}%";
        meter.Level = BurnRate.Level(reading.Percent, usage.WarnPercent, usage.CriticalPercent);
        if (reading.ResetsAt is { } resets)
        {
            var local = resets.ToLocalTime();
            meter.ResetText = weekly ? $"resets {local:ddd} {local:t}" : $"resets in {BurnRate.FormatCountdown(resets - now)}";
            meter.Tooltip = $"{meter.Label}: {reading.Percent:0}% used. Resets {local:dddd, MMM d} at {local:t}.";
        }
        else
        {
            meter.ResetText = null;
            meter.Tooltip = $"{meter.Label}: {reading.Percent:0}% used.";
        }
    }

    private static string WeeklyLabel(LimitReading reading) => reading.Kind == LimitKind.WeeklyAll ? "Weekly" : reading.Label;

    public void Dispose()
    {
        _tracker.Updated -= OnUpdated;
        _tracker.CodexUpdated -= OnCodexUpdated;
        _tracker.CopilotUpdated -= OnCopilotUpdated;
        _services.CopilotUsage.Changed -= OnCopilotQuotaChanged;
        _tracker.TurnRecorded -= OnTurnRecorded;
        _tracker.SamplesImported -= OnSamplesImported;
        _tracker.TurnsImported -= OnTurnsImported;
        _services.StateChanged -= OnStateChanged;
        _services.UsageHistoryCleared -= OnUsageHistoryCleared;
        // A read of the history still running is dropped.
        _detailsQueries++;
        _clock.Dispose();
    }
}
