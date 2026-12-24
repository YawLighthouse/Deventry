using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.App.Services;
using Deventry.Core;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

/// <summary>
/// One agent's "Claude Code 2.1.290 is ready" badge at the sidebar's foot and its card, and the update part of its page in
/// Settings → Agents (DESIGN.md §12, "Applying it", "Each agent's updates").
/// </summary>
public sealed partial class AgentUpdateViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices _services;
    private readonly AgentUpdateService _updates;
    private readonly StringBuilder _output = new();

    /// <param name="runningVersions">The version each of the agent's running tabs uses; by default, what the service was told.</param>
    public AgentUpdateViewModel(AppServices services, AgentUpdateService updates, Func<IReadOnlyCollection<Version>>? runningVersions = null)
    {
        _services = services;
        _updates = updates;
        if (runningVersions is not null)
        {
            updates.RunningVersions = runningVersions;
        }
        _updates.Changed += Refresh;
        Refresh();
    }

    public IAgentType Agent => _updates.Agent;

    /// <summary>The version the badge announces, or null when there's nothing to announce.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge), nameof(BadgeText), nameof(Title))]
    public partial Version? ReadyVersion { get; private set; }

    /// <summary>True when the ready version is already installed (it updated itself); false when it still needs installing.</summary>
    [ObservableProperty]
    public partial bool IsReadyInstalled { get; private set; }

    public bool HasBadge => _updates.Mode != AgentUpdateMode.Off && ReadyVersion is { } ready && !(Dismissed >= ready);

    private AgentState State => _services.State.Agents.Get<AgentState>(Agent.Kind);

    /// <summary>Saved on this machine, so a dismissed badge and a sent notification stay that way after a restart.</summary>
    private Version? Dismissed => Version.TryParse(State.DismissedUpdate, out var version) ? version : null;

    private Version? Notified => Version.TryParse(State.NotifiedUpdate, out var version) ? version : null;

    public string BadgeText => $"{Agent.Name} {ReadyVersion} is ready";

    public string Title => ReadyVersion is null ? Agent.Name : BadgeText;

    /// <summary>The badge's name for screen readers: "Claude Code update".</summary>
    public string BadgeName => $"{Agent.Name} update";

    /// <summary>The card's link to what each release changed: "What's new in Claude Code".</summary>
    public string ChangelogText => $"What's new in {Agent.Name}";

    public bool HasChangelog => Agent.ChangelogUrl is not null;

    [ObservableProperty]
    public partial string DetailText { get; private set; } = "";

    [ObservableProperty]
    public partial AgentUpdatePlan? Plan { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateNowCommand))]
    public partial bool CanUpdateNow { get; private set; }

    /// <summary>WinGet while a tab is running: the update waits for the next launch.</summary>
    [ObservableProperty]
    public partial bool CanUpdateOnNextLaunch { get; private set; }

    [ObservableProperty]
    public partial bool IsUpdateScheduled { get; private set; }

    /// <summary>A command to run by hand (apt, dnf, apk, npm, or a package manager Deventry couldn't find).</summary>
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

    // ---- For its page in Settings → Agents --------------------------------------------------------------------------

    [ObservableProperty]
    public partial string VersionText { get; private set; } = "";

    [ObservableProperty]
    public partial string? AutoUpdateText { get; private set; }

    [ObservableProperty]
    public partial string? LastAttemptText { get; private set; }

    [ObservableProperty]
    public partial string CheckStatusText { get; private set; } = "";

    /// <summary>Problems the agent's own diagnosis found, with its fixes (DESIGN.md §12: show the fix npm installs suggest).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarnings))]
    public partial IReadOnlyList<AgentUpdateWarning> Warnings { get; private set; } = [];

    public bool HasWarnings => Warnings.Count > 0;

    /// <summary>"claude doctor found:", over <see cref="Warnings"/>.</summary>
    [ObservableProperty]
    public partial string WarningsTitle { get; private set; } = "";

    /// <summary>Works out what to announce and offer. Also called when tabs start or stop.</summary>
    public void Refresh()
    {
        var check = _updates.LatestCheck;
        var installed = _updates.InstalledVersion;
        var plan = check?.Plan;
        var running = _updates.RunningVersions();
        var oldest = running.Count > 0 ? running.Min() : null;
        var lastTested = Agent.LastTestedVersion;
        // A release the installer turned out not to have yet isn't offered again.
        var offered = _updates.OfferedVersion;

        if (offered is { } available)
        {
            ReadyVersion = available;
            IsReadyInstalled = false;
            DetailText = (plan is { Kind: AgentUpdateKind.Homebrew or AgentUpdateKind.WinGet }
                    ? $"{Agent.Name} {available} is available from {plan.Method}. You have {installed}."
                    : $"{Agent.Name} {available} is out. You have {installed}."
                        + (check is { AutoUpdatesOff: true } ? " Its own updates are off, so it won't install it by itself." : ""))
                + (lastTested is not null && installed < lastTested ? $" Deventry was last tested with {lastTested}." : "");
        }
        else if (oldest is not null && installed > oldest)
        {
            ReadyVersion = installed;
            IsReadyInstalled = true;
            DetailText = $"{Agent.Name} {installed} is installed. New tabs use it; open tabs keep running {oldest} until you close them. "
                + "To move a tab to the new version, close it and open a new one, or reopen its session from History. Pinned tabs pick it up the next time Deventry starts.";
        }
        else
        {
            ReadyVersion = null;
            IsReadyInstalled = false;
            DetailText = installed is null ? $"{Agent.Name} isn't found yet." : $"{Agent.Name} {installed} is installed.";
        }

        var tabRunning = running.Count > 0;
        var upToDate = installed is not null && _updates.UpToDateVersion == installed && offered is null;
        Plan = plan;
        IsBusy = _updates.IsLookingAgain || _updates.IsChecking || _updates.IsUpdating;
        // Also when the check couldn't tell, as offline: only a version known to be up to date has nothing to try.
        var canOffer = !IsBusy && _updates.OffersUpdate;
        CanUpdateNow = canOffer && plan is { CanRun: true } && !(plan.NeedsAgentStopped && tabRunning);
        CanUpdateOnNextLaunch = canOffer && plan is { CanRun: true, NeedsAgentStopped: true } && tabRunning;
        IsUpdateScheduled = _updates.IsUpdateScheduled;
        ManualCommand = canOffer && plan is { Kind: AgentUpdateKind.Manual } ? plan.CommandText : null;
        Note = CanUpdateOnNextLaunch
            ? $"WinGet can't replace {Agent.Name} while a tab is running it. Update on next launch updates it the next time Deventry starts, before any tab starts."
            : plan?.Note;

        VersionText = installed is null ? $"{Agent.Name} isn't found yet."
            : plan is null ? $"{Agent.Name} {installed}" : $"{Agent.Name} {installed}, installed with: {plan.Method}";
        // DESIGN.md §16, "Tested versions": a quiet note either way, nothing more. Only the minimum version is required.
        // No version is less than any other, so one that isn't found has to be left out.
        if (lastTested is not null && installed > lastTested)
        {
            VersionText += $". Newer than the last tested version ({lastTested})";
        }
        else if (lastTested is not null && installed is not null && installed < lastTested)
        {
            VersionText += $". Older than the last tested version ({lastTested})" + (offered is not null ? "; updating is recommended" : "");
        }
        AutoUpdateText = check?.AutoUpdates is not { } autoUpdates ? null
            : check.Channel is { } channel ? $"Auto-updates: {autoUpdates} · channel: {channel}"
            : $"Auto-updates: {autoUpdates}";
        LastAttemptText = check?.LastAttempt is { } attempt ? $"Last update attempt: {attempt}" : null;
        Warnings = check?.Warnings ?? [];
        WarningsTitle = $"{check?.WarningsFrom ?? Agent.Name} found:";
        CheckStatusText = _updates.IsLookingAgain || _updates.IsChecking ? "Checking…"
            : _updates.IsUpdating ? (_updates.IsInstallingAutomatically ? "Installing the update by itself…" : "Updating…")
            : _updates.LookupError is { } problem ? problem
            : !_updates.IsAvailable ? (installed is null ? $"{Agent.Name} isn't found yet." : $"Deventry can't check for updates to this {Agent.Name}.")
            : check is null ? (_updates.Mode == AgentUpdateMode.Off ? "Automatic checks are off." : "Not checked yet.")
            : check.Error is { } error ? $"The last check had a problem: {error}"
            : ReadyVersion is { } ready ? $"{ready} is ready. Checked {Ago(check.CheckedAt)}."
            : _updates.NotInstallableVersion is { } unavailable && check.AvailableVersion == unavailable
                ? $"{Agent.Name}'s installer doesn't have {unavailable} yet. Checked {Ago(check.CheckedAt)}."
            : check.KnowsLatest || upToDate ? $"Up to date. Checked {Ago(check.CheckedAt)}."
            : $"Couldn't find out whether a newer version is out. Checked {Ago(check.CheckedAt)}.";
        if (_updates.LastResult is { } result && (ResultText is null || _updates.IsInstallingAutomatically))
        {
            ResultText = result.Message;
        }
        OnPropertyChanged(nameof(HasBadge));
        // Once per version (DESIGN.md §10). One that installs by itself says so when it's installed instead.
        if (HasBadge && ReadyVersion is { } readyVersion && !(Notified >= readyVersion)
            && !_updates.IsInstallingAutomatically && !_updates.WillInstall)
        {
            State.NotifiedUpdate = readyVersion.ToString();
            _services.SaveState();
            _services.Notifications.Notify(NotificationKind.UpdateReady, BadgeText, IsReadyInstalled
                ? "New tabs use it. Open tabs keep their version until you close them."
                : Plan is { Kind: AgentUpdateKind.Homebrew or AgentUpdateKind.WinGet } ? $"Update it from Deventry: {Plan.Method} has it."
                : Plan is { CanRun: false } ? "See how to update it in Deventry."
                : "Update it from Deventry.", key: Agent.Kind);
        }
    }

    /// <summary>Asks the sidebar to open the update card, for a clicked notification.</summary>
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
            : _updates.UpToDateVersion is { } upToDate && _updates.NotInstallableVersion > upToDate
                ? $"{Agent.Name}'s installer doesn't have {_updates.NotInstallableVersion} yet. {upToDate} is the newest it has."
            : _updates.UpToDateVersion is { } current ? $"{Agent.Name} {current} is up to date."
            : $"{result.Message} New tabs use it.";
        if (!result.Succeeded && CanUpdateNow && Plan is { NeedsAgentStopped: true })
        {
            // A WinGet upgrade fails while the agent is running; offer the next launch instead.
            CanUpdateOnNextLaunch = true;
        }
    }

    private bool CanRunUpdate() => CanUpdateNow && !IsBusy;

    [RelayCommand]
    private void UpdateOnNextLaunch() => _updates.ScheduleUpdateOnNextLaunch();

    [RelayCommand]
    private void CancelUpdateOnNextLaunch() => _updates.ScheduleUpdateOnNextLaunch(false);

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private Task CheckNowAsync()
    {
        ResultText = null;
        Output = "";
        return _updates.LocateAndCheckAsync();
    }

    private bool CanCheck() => !IsBusy;

    [RelayCommand]
    private Task OpenChangelogAsync() => Agent.ChangelogUrl is { } url ? _services.Platform.OpenUrlAsync(url) : Task.CompletedTask;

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
