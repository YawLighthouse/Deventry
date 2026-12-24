using Deventry.Core.Agents;
using Microsoft.Extensions.Logging;

namespace Deventry.App.Services;

/// <summary>
/// One agent's updates (DESIGN.md §12), alike for every agent: checks at launch and every few hours, runs <b>Update now</b>,
/// and keeps <b>Update on next launch</b>. What's newest and how to update are the agent's own, from its runtime once it's
/// found (<see cref="IAgentRuntime.UpdaterFor"/>); until then, and for an agent Deventry can't update, there's nothing to check.
/// Open tabs are never restarted; they keep the version they started with. <see cref="AppServices"/> makes one for each
/// agent, which lasts as long as Deventry does.
/// </summary>
public sealed class AgentUpdateService : IAsyncDisposable
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);

    /// <summary>How soon an agent that was found before, and wasn't the last time, is looked for again.</summary>
    public static readonly TimeSpan LookAgainAfter = TimeSpan.FromMinutes(5);

    private readonly AppServices _services;
    private readonly IAgentRuntime _runtime;
    private readonly ILogger _logger;
    private readonly Lock _checkLock = new();
    private ITimer? _timer;
    private Task? _checking;
    private IAgentUpdater? _checkingWith;
    private AgentInstall? _installation;
    private string? _program;
    private bool _started;

    /// <summary>
    /// It was found earlier in this run, and not the last time: its new tabs can't start until it's found again. A program
    /// just updated can be slow to answer once, while it's scanned for viruses.
    /// </summary>
    private bool _isLost;

    public AgentUpdateService(AppServices services, IAgentRuntime runtime)
    {
        _services = services;
        _runtime = runtime;
        _logger = services.Loggers.CreateLogger<AgentUpdateService>();
        runtime.Changed += OnRuntimeChanged;
        OnRuntimeChanged();
    }

    public IAgentType Agent => _runtime.Type;

    /// <summary>The agent's own checking and updating, for the program found; null until it's found, or when Deventry can't update it.</summary>
    private IAgentUpdater? Updater { get; set; }

    /// <summary>Deventry can check for and install this agent's updates.</summary>
    public bool IsAvailable => Updater is not null;

    /// <summary>The version new tabs start with: from when it was found, then from each check. Only read on the UI thread.</summary>
    public Version? InstalledVersion { get; private set; }

    /// <summary>The latest check, or null before the first one finishes.</summary>
    public AgentUpdateCheck? LatestCheck { get; private set; }

    public bool IsChecking { get; private set; }

    public bool IsLookingAgain { get; private set; }

    public string? LookupError { get; private set; }

    public bool IsUpdating { get; private set; }

    /// <summary>How the last <b>Update now</b> (or the update at launch) went.</summary>
    public AgentUpdateResult? LastResult { get; private set; }

    /// <summary>
    /// The version <b>Update now</b> last found up to date: it said so though the check named a newer one, as when a release
    /// isn't on the install's channel yet. <b>Update now</b> stays away until the next check.
    /// </summary>
    public Version? UpToDateVersion { get; private set; }

    /// <summary>A release the agent's own installer doesn't have yet. Don't repeat the same offer.</summary>
    public Version? NotInstallableVersion { get; private set; }

    /// <summary>A failed automatic update can still be retried by hand.</summary>
    public Version? AutomaticFailedVersion { get; private set; }

    public AgentUpdateMode Mode => Agent.SettingsIn(_services.Settings.Agents).Updates;

    public Version? OfferedVersion =>
        LatestCheck?.AvailableVersion is { } newer && newer > InstalledVersion && !(NotInstallableVersion >= newer)
            && UpToDateVersion != InstalledVersion ? newer : null;

    /// <summary>
    /// An update is there to install, or may be: the last check couldn't tell, and <b>Update now</b> hasn't found out since.
    /// Only an <see cref="OfferedVersion"/> is announced, or installed automatically.
    /// </summary>
    public bool OffersUpdate => OfferedVersion is not null
        || (LatestCheck is { CouldNotTell: true } && (UpToDateVersion is null || UpToDateVersion != InstalledVersion));

    public Func<IReadOnlyCollection<Version>> RunningVersions { get; set; } = () => [];

    public bool IsInstallingAutomatically { get; private set; }

    public bool WillInstall => Mode == AgentUpdateMode.Install && !IsUpdating && OfferedVersion is { } offered
        && !(AutomaticFailedVersion >= offered) && LatestCheck?.Plan is { CanRun: true };

    internal Task? LastAutomaticInstall { get; private set; }

    private AgentState State => _services.State.Agents.Get<AgentState>(Agent.Kind);

    /// <summary><b>Update on next launch</b> is waiting for the next start.</summary>
    public bool IsUpdateScheduled => State.UpdateOnNextLaunch;

    /// <summary>Raised on the UI thread whenever anything above changes.</summary>
    public event Action? Changed;

    /// <summary>
    /// The agent was found, found again or lost: checks follow the program found now, which a check of the last one no
    /// longer says anything about.
    /// </summary>
    private void OnRuntimeChanged()
    {
        var found = _runtime.Installation.Current;
        if (found == _installation)
        {
            return;
        }
        if (found is not null && found.Path != _program)
        {
            // Another copy. The same one found again after it was lost keeps what its updates said.
            _program = found.Path;
            AutomaticFailedVersion = null;
            NotInstallableVersion = null;
            LastResult = null;
        }
        _isLost = found is null;
        _installation = found;
        Updater = found is null ? null : _services.CreateUpdater(Agent, found.Path);
        IsChecking = false;
        LookupError = null;
        UpToDateVersion = null;
        InstalledVersion = found?.Version;
        LatestCheck = null;
        if (_started)
        {
            StopTimer();
            OnSettingsChanged();
        }
        Changed?.Invoke();
    }

    /// <summary>Starts checking at launch and every few hours, if Settings allows it.</summary>
    public void Start()
    {
        _started = true;
        OnSettingsChanged();
    }

    public void OnSettingsChanged()
    {
        if (!_started)
        {
            return;
        }
        // One that's lost is looked for with Don't check too, as its new tabs can't start: looking asks nothing of the network.
        if (MustLookAgain || (Mode != AgentUpdateMode.Off && IsAvailable))
        {
            // Check now and Update now already check the program they find. Don't queue a second check at once.
            _timer ??= _services.Time.CreateTimer(_ => _services.Dispatcher.Post(CheckAutomatically), null,
                MustLookAgain ? LookAgainAfter : IsLookingAgain ? CheckInterval : TimeSpan.Zero, CheckInterval);
        }
        else
        {
            StopTimer();
        }
        Changed?.Invoke();
    }

    private void CheckAutomatically()
    {
        if (!_started)
        {
            return;
        }
        if (Mode == AgentUpdateMode.Off)
        {
            _ = MustLookAgain ? LocateAsync() : Task.CompletedTask;
        }
        else
        {
            _ = MustLookAgain ? LocateAndCheckAsync() : CheckNowAsync();
        }
    }

    private bool MustLookAgain => _isLost || LookupError is not null || _runtime.Installation.DidNotAnswer;

    private void StopTimer()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>For tests: the check under way or last run, to wait for it to finish.</summary>
    internal Task? LastCheck
    {
        get
        {
            lock (_checkLock)
            {
                return _checking;
            }
        }
    }

    /// <summary>Settings' Check now uses the path in Settings, even if the agent wasn't found at launch.</summary>
    public async Task LocateAndCheckAsync()
    {
        LastResult = null;
        await LocateAsync();
        await CheckNowAsync();
    }

    private async Task LocateAsync()
    {
        var wasLooking = MustLookAgain;
        IsLookingAgain = true;
        LookupError = null;
        LatestCheck = null;
        Changed?.Invoke();
        try
        {
            await AgentsService.LocateAsync(_services, _runtime);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't look for {Agent}.", Agent.Name);
            LookupError = $"Couldn't look for {Agent.Name}: {ex.Message}";
            StopTimer();
        }
        finally
        {
            if (MustLookAgain && !wasLooking)
            {
                // Sooner than the next check.
                StopTimer();
            }
            OnSettingsChanged();
            IsLookingAgain = false;
            Changed?.Invoke();
        }
    }

    /// <summary>Checks the program already found. Share a running check only if it's for that same program.</summary>
    public Task CheckNowAsync(bool offerUpdateAgain = true)
    {
        if (IsLookingAgain || IsUpdating || LookupError is not null || Updater is not { } updater)
        {
            return Task.CompletedTask;
        }
        lock (_checkLock)
        {
            if (ReferenceEquals(updater, _checkingWith) && _checking is { IsCompleted: false } running)
            {
                return running;
            }
            _checkingWith = updater;
            return _checking = RunCheckAsync(updater, offerUpdateAgain);
        }
    }

    private async Task RunCheckAsync(IAgentUpdater updater, bool offerUpdateAgain)
    {
        IsChecking = true;
        Changed?.Invoke();
        AgentUpdateCheck check;
        try
        {
            check = await Task.Run(() => updater.CheckAsync());
            if (check.Error is { } error)
            {
                _logger.LogWarning("{Agent} update check: {Error}", Agent.Name, error);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't check for {Agent} updates.", Agent.Name);
            check = new AgentUpdateCheck(null, new AgentUpdatePlan(AgentUpdateKind.None, "Unknown"), null, _services.Time.GetUtcNow(), ex.Message);
        }
        if (!ReferenceEquals(updater, Updater))
        {
            return;
        }
        IsChecking = false;
        if (!IsLookingAgain && LookupError is null)
        {
            if (offerUpdateAgain)
            {
                UpToDateVersion = null;
            }
            LatestCheck = check;
            if (check.InstalledVersion is { } installed)
            {
                InstalledVersion = installed;
            }
        }
        Changed?.Invoke();
        // The update does its own check at the end; don't await it from the check that started it.
        if (offerUpdateAgain && WillInstall && !IsInstallingAutomatically)
        {
            LastAutomaticInstall = InstallFoundAsync();
        }
    }

    private async Task InstallFoundAsync()
    {
        if (LatestCheck?.Plan is { NeedsAgentStopped: true } && RunningVersions().Count > 0)
        {
            if (!IsUpdateScheduled)
            {
                ScheduleUpdateOnNextLaunch();
            }
            return;
        }
        IsInstallingAutomatically = true;
        var before = InstalledVersion;
        try
        {
            var result = await UpdateNowAsync();
            if (result.Succeeded && InstalledVersion is { } version && version > before)
            {
                State.NotifiedUpdate = version.ToString();
                _services.SaveState();
                _services.Notifications.Notify(NotificationKind.UpdateReady, $"{Agent.Name} {version} is installed",
                    "New tabs use it. Open tabs keep their version until you close them.", key: Agent.Kind);
            }
        }
        finally
        {
            IsInstallingAutomatically = false;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// <b>Update now</b>: runs the install method's update command and reports the new version. An update that can't replace
    /// the running program first stops the agent's background processes (<see cref="Agents.IAgentUi.StopBackgroundAsync"/>);
    /// they start again when next needed. The caller offers <b>Update on next launch</b> instead while a tab is running.
    /// </summary>
    /// <param name="onOutput">Each line of the command's output, on the UI thread.</param>
    public async Task<AgentUpdateResult> UpdateNowAsync(Action<string>? onOutput = null)
    {
        if (Updater is not { } updater)
        {
            return new AgentUpdateResult(false, null, $"Deventry can't update {Agent.Name} here.");
        }
        if (LatestCheck is null)
        {
            await CheckNowAsync();
        }
        // Null when the check couldn't tell: the update's own command finds out.
        var offered = OfferedVersion;
        if (!ReferenceEquals(updater, Updater) || IsChecking || IsUpdating || !OffersUpdate
            || LatestCheck?.Plan is not { CanRun: true } plan || (plan.NeedsAgentStopped && RunningVersions().Count > 0))
        {
            return new AgentUpdateResult(false, null, LatestCheck?.Plan.Note ?? "Deventry can't update this installation.");
        }
        IsUpdating = true;
        Changed?.Invoke();
        var before = InstalledVersion;
        AgentUpdateResult result;
        try
        {
            if (plan.NeedsAgentStopped)
            {
                await AgentsService.Ui(Agent).StopBackgroundAsync(_services);
            }
            result = await Task.Run(() => updater.UpdateAsync(plan, onOutput is null ? null : line => _services.Dispatcher.Post(() => onOutput(line))));
        }
        catch (Exception ex)
        {
            result = new AgentUpdateResult(false, null, $"The update failed: {ex.Message}");
        }
        if (result.Succeeded)
        {
            await LocateAsync();
            if (LookupError is not null || _runtime.Installation.Current is null)
            {
                result = new AgentUpdateResult(false, null, LookupError ?? $"The update finished, but Deventry couldn't find {Agent.Name} again.");
            }
        }
        IsUpdating = false;
        LastResult = result;
        // Found again, it said its version. One that didn't answer may have when the update asked.
        var unread = _runtime.Installation.DidNotAnswer;
        if ((!result.Succeeded || unread) && result.Version is { } version)
        {
            InstalledVersion = version;
        }
        UpToDateVersion = result.Succeeded && !(unread && result.Version is null) && InstalledVersion == before ? before : null;
        if (UpToDateVersion is not null && offered is not null && plan.Kind == AgentUpdateKind.SelfUpdate)
        {
            NotInstallableVersion = offered;
        }
        if (IsInstallingAutomatically && (!result.Succeeded || UpToDateVersion is not null))
        {
            AutomaticFailedVersion = offered;
        }
        Changed?.Invoke();
        await CheckNowAsync(offerUpdateAgain: false);
        return result;
    }

    /// <summary><b>Update on next launch</b>: saved with this machine's state, and run before any of its tabs starts.</summary>
    public void ScheduleUpdateOnNextLaunch(bool scheduled = true)
    {
        State.UpdateOnNextLaunch = scheduled;
        _services.SaveState();
        Changed?.Invoke();
    }

    /// <summary>
    /// <b>Update on next launch</b>, once the agent is found at launch and before any of its tabs starts: runs the update
    /// its install method allows, and reports it with the next <see cref="Changed"/>. Nothing when none is waiting.
    /// </summary>
    /// <returns>True when an update ran, so the agent should be looked for again.</returns>
    public async Task<bool> RunLaunchUpdateAsync(Action? starting = null)
    {
        if (!TakeLaunchUpdate() || Updater is not { } updater)
        {
            return false;
        }
        starting?.Invoke();
        RecordLaunchUpdate(await UpdateOnceAsync(updater, Agent.Name));
        return true;
    }

    /// <summary>
    /// <b>Update on next launch</b> was waiting: it's taken, so it runs once, whether or not it works. False when none was.
    /// </summary>
    public bool TakeLaunchUpdate()
    {
        if (!State.UpdateOnNextLaunch)
        {
            return false;
        }
        State.UpdateOnNextLaunch = false;
        _services.SaveState();
        return true;
    }

    /// <summary>
    /// Checks how <paramref name="updater"/>'s program was installed, then runs its update command, or says how to update
    /// it when Deventry can't: for an update at launch, and for a program too old to use (DESIGN.md §12, "Minimum version").
    /// </summary>
    /// <param name="onOutput">Each line of the command's output, on the thread it's read on.</param>
    public static async Task<AgentUpdateResult> UpdateOnceAsync(IAgentUpdater? updater, string agentName, Action<string>? onOutput = null,
        bool belowMinimum = false)
    {
        if (updater is null)
        {
            return new AgentUpdateResult(false, null, $"Deventry can't update {agentName} here.");
        }
        try
        {
            var check = await Task.Run(() => updater.CheckAsync());
            if (!belowMinimum && check is { AvailableVersion: null, CouldNotTell: false, InstalledVersion: { } current })
            {
                return new AgentUpdateResult(true, current, $"{agentName} {current} is up to date.");
            }
            if (!check.Plan.CanRun)
            {
                return new AgentUpdateResult(false, check.InstalledVersion, check.Plan.ManualCommand is { } manual
                    ? $"Run this to update {agentName}: {manual}"
                    : check.Plan.Note ?? check.Error ?? "Deventry can't update this installation.");
            }
            return await Task.Run(() => updater.UpdateAsync(check.Plan, onOutput));
        }
        catch (Exception ex)
        {
            return new AgentUpdateResult(false, null, $"The update failed: {ex.Message}");
        }
    }

    /// <summary>The update that ran at launch, so the badge and Settings can report it.</summary>
    public void RecordLaunchUpdate(AgentUpdateResult result)
    {
        LastResult = result;
        if (result.Version is { } version)
        {
            InstalledVersion = version;
        }
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        _started = false;
        _runtime.Changed -= OnRuntimeChanged;
        Updater = null;
        if (_timer is not null)
        {
            await _timer.DisposeAsync();
            _timer = null;
        }
    }
}
