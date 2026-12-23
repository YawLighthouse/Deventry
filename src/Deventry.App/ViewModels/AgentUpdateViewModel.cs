using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.App.Services;
using Deventry.Core;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

/// <summary>
/// One agent's updates as Deventry shows them, alike for every agent (DESIGN.md §12, "Applying it"): the sidebar's
/// "Codex 0.170.0 is ready" badge and its flyout, the notification once per version, and the version and update rows at
/// the top of the agent's Settings page. <b>Update now</b> shows only when a newer version is known to be out.
/// </summary>
public sealed partial class AgentUpdateViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices _services;
    private readonly AgentUpdateService _updates;
    private readonly Func<IReadOnlyCollection<Version>> _runningVersions;
    private readonly StringBuilder _output = new();

    /// <param name="runningVersions">The version each running tab of the agent uses.</param>
    public AgentUpdateViewModel(AppServices services, AgentUpdateService updates, Func<IReadOnlyCollection<Version>> runningVersions)
    {
        _services = services;
        _updates = updates;
        _runningVersions = runningVersions;
        _updates.Changed += Refresh;
        Refresh();
    }

    public IAgentType Agent => _updates.Agent;

    /// <summary>The service it shows, for tests.</summary>
    internal AgentUpdateService Service => _updates;

    /// <summary>The version the badge announces, or null when there's nothing to announce.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge), nameof(BadgeText), nameof(Title))]
    public partial Version? ReadyVersion { get; private set; }

    /// <summary>True when the ready version is already installed (it updated itself); false when it still needs installing.</summary>
    [ObservableProperty]
    public partial bool IsReadyInstalled { get; private set; }

    public bool HasBadge => ReadyVersion is { } ready && !(Dismissed >= ready);

    private AgentState State => _services.State.Agents.Get<AgentState>(Agent.Kind);

    /// <summary>Saved on this machine, so a dismissed badge and a sent notification stay that way after a restart.</summary>
    private Version? Dismissed => Version.TryParse(State.DismissedUpdate, out var version) ? version : null;

    private Version? Notified => Version.TryParse(State.NotifiedUpdate, out var version) ? version : null;

    public string BadgeText => $"{Agent.Name} {ReadyVersion} is ready";

    public string Title => ReadyVersion is null ? Agent.Name : BadgeText;

    /// <summary>The badge's accessible name: which agent's update it is.</summary>
    public string BadgeName => $"{Agent.Name} update";

    [ObservableProperty]
    public partial string DetailText { get; private set; } = "";

    [ObservableProperty]
    public partial AgentUpdatePlan? Plan { get; private set; }

    /// <summary>Deventry can check for this agent's updates: it's found, and its install says how.</summary>
    [ObservableProperty]
    public partial bool IsAvailable { get; private set; }

    /// <summary><b>Update now</b>: a newer version is out, and Deventry can run the command that installs it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateNowCommand))]
    public partial bool CanUpdateNow { get; private set; }

    /// <summary>An update that can't replace the program while a tab runs it: it waits for the next launch.</summary>
    [ObservableProperty]
    public partial bool CanUpdateOnNextLaunch { get; private set; }

    [ObservableProperty]
    public partial bool IsUpdateScheduled { get; private set; }

    /// <summary>A newer version is out, and this is the command to run by hand (npm, apt, a package manager Deventry couldn't find).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasManualCommand))]
    public partial string? ManualCommand { get; private set; }

    public bool HasManualCommand => ManualCommand is not null;

    /// <summary>Why there's no update action, when there isn't one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string? Note { get; private set; }

    public bool HasNote => Note is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateNowCommand), nameof(CheckNowCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>What the update command printed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutput))]
    public partial string Output { get; private set; } = "";

    public bool HasOutput => Output.Length > 0;

    /// <summary>How the last update went.</summary>
    [ObservableProperty]
    public partial string? ResultText { get; private set; }

    /// <summary><b>What's new in Codex</b>: its changelog, when it has one.</summary>
    public string ChangelogText => $"What's new in {Agent.Name}";

    public bool HasChangelog => _updates.ChangelogUrl is not null;

    // ---- For the agent's page in Settings -------------------------------------------------------------------------------

    [ObservableProperty]
    public partial string VersionText { get; private set; } = "";

    /// <summary>Lines the agent adds about its installation, such as Claude Code's auto-updates and channel.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetails))]
    public partial IReadOnlyList<string> Details { get; private set; } = [];

    public bool HasDetails => Details.Count > 0;

    [ObservableProperty]
    public partial string CheckStatusText { get; private set; } = "";

    /// <summary>Problems the agent's own diagnosis found, with its fixes (DESIGN.md §12: show the fix npm installs suggest).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarnings))]
    public partial IReadOnlyList<AgentUpdateWarning> Warnings { get; private set; } = [];

    public bool HasWarnings => Warnings.Count > 0;

    /// <summary>Over the warnings, as the agent's diagnosis found them: "Claude Code reports:".</summary>
    public string WarningsTitle => $"{Agent.Name} reports:";

    /// <summary>Works out what to announce and offer. Also called when tabs start or stop.</summary>
    public void Refresh()
    {
        var check = _updates.LatestCheck;
        var installed = _updates.InstalledVersion;
        var plan = check?.Plan;
        var running = _runningVersions();
        var oldest = running.Count > 0 ? running.Min() : null;
        // Update now said this version is the newest it can get: nothing to offer until the next check.
        var upToDate = installed is not null && _updates.UpToDateVersion == installed;
        var available = upToDate ? null : check?.AvailableVersion is { } newer && newer > installed ? newer : null;
        var name = Agent.Name;

        if (available is not null)
        {
            ReadyVersion = available;
            IsReadyInstalled = false;
            DetailText = (plan is { KnowsMethod: false }
                    ? $"{name} {available} is out. You have {installed}."
                    : $"{name} {available} is available from {plan?.Method ?? "your package manager"}. You have {installed}.")
                + (Agent.LastTestedVersion is { } tested && installed < tested ? $" Deventry was last tested with {tested}." : "");
        }
        else if (oldest is not null && installed > oldest)
        {
            ReadyVersion = installed;
            IsReadyInstalled = true;
            DetailText = $"{name} {installed} is installed. New tabs use it; open tabs keep running {oldest} until you close them. "
                + "To move a tab to the new version, close it and open a new one, or reopen its session from History. Pinned tabs pick it up the next time Deventry starts.";
        }
        else
        {
            ReadyVersion = null;
            IsReadyInstalled = false;
            DetailText = installed is null ? $"{name} isn't found yet." : $"{name} {installed} is installed.";
        }

        var tabRunning = running.Count > 0;
        var canRun = plan is { CanRun: true } && available is not null;
        Plan = plan;
        IsAvailable = _updates.IsAvailable;
        IsBusy = _updates.IsLookingAgain || _updates.IsChecking || _updates.IsUpdating;
        CanUpdateNow = canRun && !(plan!.NeedsAgentStopped && tabRunning);
        CanUpdateOnNextLaunch = canRun && plan!.NeedsAgentStopped && tabRunning;
        IsUpdateScheduled = _updates.IsUpdateScheduled;
        ManualCommand = available is not null && plan is { CanRun: false, ManualCommand: { } manual } ? manual : null;
        Note = CanUpdateOnNextLaunch
            ? $"{plan!.Method} can't replace {name} while a tab is running it. Update on next launch updates it the next time Deventry starts, before any of its tabs starts."
            : plan is { CanRun: false, ManualCommand: null } && (plan.KnowsMethod || available is not null) ? plan.Note
            : null;

        VersionText = installed is null ? $"{name} isn't found yet."
            : plan is null ? $"{name} {installed}"
            : $"{name} {installed}, installed with: {plan.Method}";
        // DESIGN.md §16, "Tested versions": a quiet note either way, nothing more. Only the minimum version is required.
        if (installed is not null && Agent.LastTestedVersion is { } lastTested)
        {
            if (installed > lastTested)
            {
                VersionText += $". Newer than the last tested version ({lastTested})";
            }
            else if (installed < lastTested)
            {
                VersionText += $". Older than the last tested version ({lastTested})" + (available is not null ? "; updating is recommended" : "");
            }
        }
        Details = check?.Details ?? [];
        Warnings = check?.Warnings ?? [];
        CheckStatusText = _updates.IsLookingAgain || _updates.IsChecking ? "Checking…"
            : _updates.IsUpdating ? "Updating…"
            : _updates.LookupError is { } problem ? problem
            : !_updates.IsAvailable ? (installed is null ? $"{name} isn't found yet." : $"Deventry can't check for updates to this {name}.")
            : check is null ? (_updates.ChecksAutomatically ? "Not checked yet." : "Automatic checks are off.")
            : check.Error is { } error ? $"The last check had a problem: {error}"
            : ReadyVersion is { } ready ? $"{ready} is ready. Checked {Ago(check.CheckedAt)}."
            : check.KnowsLatest || upToDate ? $"Up to date. Checked {Ago(check.CheckedAt)}."
            : $"Couldn't find out whether a newer version is out. Checked {Ago(check.CheckedAt)}.";
        if (_updates.LastResult is { } result && ResultText is null)
        {
            ResultText = result.Message;
        }
        OnPropertyChanged(nameof(HasBadge));
        OnPropertyChanged(nameof(HasChangelog));
        if (ReadyVersion is { } readyVersion && !(Notified >= readyVersion) && !(Dismissed >= readyVersion))
        {
            // Once per version, and one for each agent (DESIGN.md §10).
            State.NotifiedUpdate = readyVersion.ToString();
            _services.SaveState();
            _services.Notifications.Notify(NotificationKind.UpdateReady, BadgeText,
                IsReadyInstalled ? "New tabs use it. Open tabs keep their version until you close them."
                : CanUpdateNow || CanUpdateOnNextLaunch ? $"Update it from Deventry: {Plan?.Method ?? "your package manager"} has it."
                : "Click to see how to update it.",
                key: Agent.Kind);
        }
    }

    /// <summary>Asks the sidebar to open the badge's flyout, for a clicked notification.</summary>
    public event Action<AgentUpdateViewModel>? OpenRequested;

    public void RequestOpen() => OpenRequested?.Invoke(this);

    [RelayCommand(CanExecute = nameof(CanRunUpdate))]
    private async Task UpdateNowAsync()
    {
        _output.Clear();
        Output = "";
        ResultText = null;
        var result = await _updates.UpdateNowAsync(line =>
        {
            _output.AppendLine(line);
            Output = _output.ToString();
        });
        ResultText = !result.Succeeded ? result.Message
            : _updates.UpToDateVersion is { } upToDate ? $"{Agent.Name} {upToDate} is up to date."
            : $"{result.Message} New tabs use it.";
        if (!result.Succeeded && CanUpdateNow && Plan is { NeedsAgentStopped: true })
        {
            // An update that can't replace a running program fails while one runs; offer the next launch instead.
            CanUpdateOnNextLaunch = true;
        }
    }

    private bool CanRunUpdate() => CanUpdateNow && !IsBusy;

    [RelayCommand]
    private void UpdateOnNextLaunch() => _updates.ScheduleUpdateOnNextLaunch();

    [RelayCommand]
    private void CancelUpdateOnNextLaunch() => _updates.ScheduleUpdateOnNextLaunch(false);

    /// <summary><b>Check now</b>: looks for the agent again, with the path Settings names, then asks whether a newer version is out.</summary>
    [RelayCommand(CanExecute = nameof(CanCheck))]
    private Task CheckNowAsync()
    {
        ResultText = null;
        Output = "";
        return _updates.LocateAndCheckAsync();
    }

    private bool CanCheck() => !IsBusy;

    [RelayCommand]
    private Task OpenChangelogAsync() => _updates.ChangelogUrl is { } url ? _services.Platform.OpenUrlAsync(url) : Task.CompletedTask;

    [RelayCommand]
    private Task CopyManualCommandAsync() => ManualCommand is { } command ? _services.Platform.SetClipboardTextAsync(command) : Task.CompletedTask;

    /// <summary>Hides the badge until a newer version comes along.</summary>
    [RelayCommand]
    private void Dismiss()
    {
        State.DismissedUpdate = ReadyVersion?.ToString();
        _services.SaveState();
        OnPropertyChanged(nameof(HasBadge));
    }

    private string Ago(DateTimeOffset time)
    {
        var elapsed = _services.Time.GetUtcNow() - time;
        return elapsed < TimeSpan.FromMinutes(1) ? "just now"
            : elapsed < TimeSpan.FromHours(1) ? $"{(int)elapsed.TotalMinutes} min ago"
            : Formats.When(time, _services.Time);
    }

    public void Dispose() => _updates.Changed -= Refresh;
}
