using Deventry.Core.Agents;
using Microsoft.Extensions.Logging;

namespace Deventry.App.Services;

/// <summary>
/// One agent's updates (DESIGN.md §12, "Each agent's updates"): checks at launch and every few hours, as its
/// <see cref="AgentSettings.Updates"/> says, through its <see cref="IAgentUpdater"/>; runs <b>Update now</b>, keeps <b>Update
/// on next launch</b>, and with <see cref="AgentUpdateMode.Install"/> installs what a check finds by itself. Open tabs are
/// never restarted; they keep the version they started with.
/// </summary>
public sealed class AgentUpdateService : IAsyncDisposable
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);

    private readonly AppServices _services;
    private readonly IAgentUpdater _updater;
    private readonly ILogger _logger;
    private readonly Lock _checkLock = new();
    private ITimer? _timer;
    private Task? _checking;

    /// <param name="program">The agent's program the updater checks, so a new one found elsewhere gets a service of its own.</param>
    public AgentUpdateService(AppServices services, IAgentType agent, IAgentUpdater updater, string program, Version installedVersion)
    {
        _services = services;
        Agent = agent;
        _updater = updater;
        Program = program;
        _logger = services.Loggers.CreateLogger<AgentUpdateService>();
        InstalledVersion = installedVersion;
    }

    public IAgentType Agent { get; }

    public string Program { get; }

    /// <summary>The version new tabs start with: from when it was found, then from each check. Only read on the UI thread.</summary>
    public Version InstalledVersion { get; private set; }

    /// <summary>The latest check, or null before the first one finishes.</summary>
    public AgentUpdateCheck? LatestCheck { get; private set; }

    public bool IsChecking { get; private set; }

    public bool IsUpdating { get; private set; }

    /// <summary>How the last <b>Update now</b> (or the update at launch, or one installed by itself) went.</summary>
    public AgentUpdateResult? LastResult { get; private set; }

    /// <summary>The version <b>Update now</b> last found up to date; an install that updates itself can't say so before it runs.</summary>
    public Version? UpToDateVersion { get; private set; }

    /// <summary>
    /// A version npm's release tags named that <b>Update now</b> then didn't install: its installer doesn't have it yet. It
    /// isn't offered again; a newer one is.
    /// </summary>
    public Version? NotInstallableVersion { get; private set; }

    /// <summary>A version installing by itself failed to install: not tried by itself again, though <b>Update now</b> still offers it.</summary>
    public Version? AutomaticFailedVersion { get; private set; }

    /// <summary>What Settings says to do about its updates.</summary>
    public AgentUpdateMode Mode => Agent.SettingsIn(_services.Settings.Agents).Updates;

    private AgentState State => _services.State.Agents.Get<AgentState>(Agent.Kind);

    /// <summary><b>Update on next launch</b> is waiting for the next start.</summary>
    public bool IsUpdateScheduled => State.UpdateOnNextLaunch;

    /// <summary>
    /// The version a check found that isn't installed, unless the installer turned out not to have it; null when there's
    /// none. Only read on the UI thread.
    /// </summary>
    public Version? OfferedVersion =>
        LatestCheck?.AvailableVersion is { } newer && newer > InstalledVersion && !(NotInstallableVersion >= newer) ? newer : null;

    /// <summary>The versions this agent's running tabs use, which say whether an update can run now (WinGet).</summary>
    public Func<IReadOnlyCollection<Version>> RunningVersions { get; set; } = () => [];

    /// <summary>Raised on the UI thread whenever anything above changes.</summary>
    public event Action? Changed;

    private bool _started;

    /// <summary>Starts checking at launch and every few hours, if Settings allows it.</summary>
    public void Start()
    {
        _started = true;
        OnSettingsChanged();
    }

    /// <summary>Settings changed: checks start or stop as <see cref="Mode"/> now says, once <see cref="Start"/> has.</summary>
    public void OnSettingsChanged()
    {
        if (_started && Mode != AgentUpdateMode.Off)
        {
            _timer ??= _services.Time.CreateTimer(_ => _ = CheckNowAsync(offerUpdateAgain: true), null, TimeSpan.Zero, CheckInterval);
        }
        else
        {
            _timer?.Dispose();
            _timer = null;
        }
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

    /// <summary>Checks now. A check already under way is shared rather than started twice.</summary>
    public Task CheckNowAsync(bool offerUpdateAgain = true)
    {
        lock (_checkLock)
        {
            return _checking is { IsCompleted: false } running ? running : _checking = RunCheckAsync(offerUpdateAgain);
        }
    }

    private async Task RunCheckAsync(bool offerUpdateAgain)
    {
        _services.Dispatcher.Post(() =>
        {
            IsChecking = true;
            Changed?.Invoke();
        });
        AgentUpdateCheck? check = null;
        try
        {
            check = await Task.Run(() => _updater.CheckAsync()).ConfigureAwait(false);
            if (check.Error is { } error)
            {
                _logger.LogWarning("{Agent} update check: {Error}", Agent.Name, error);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't check for {Agent} updates.", Agent.Name);
        }
        _services.Dispatcher.Post(() =>
        {
            IsChecking = false;
            if (offerUpdateAgain)
            {
                UpToDateVersion = null;
            }
            if (check is not null)
            {
                LatestCheck = check;
                if (check.InstalledVersion is { } version)
                {
                    InstalledVersion = version;
                }
            }
            Changed?.Invoke();
            // Install automatically (DESIGN.md §12): what this check found, once nothing would stop it. Not awaited: the
            // update ends with a check of its own, which would wait for this one.
            if (WillInstall && !_installing)
            {
                // Started outside the lock, which its own check takes.
                var install = InstallFoundAsync();
                lock (_checkLock)
                {
                    _automaticInstall = install;
                }
            }
        });
    }

    private bool _installing;
    private Task? _automaticInstall;

    /// <summary>An update <see cref="AgentUpdateMode.Install"/> started is running. Only read on the UI thread.</summary>
    public bool IsInstallingAutomatically => _installing;

    /// <summary>For tests: the update installing by itself, or the last one, to wait for it to finish.</summary>
    internal Task? LastAutomaticInstall
    {
        get
        {
            lock (_checkLock)
            {
                return _automaticInstall;
            }
        }
    }

    /// <summary>
    /// <see cref="AgentUpdateMode.Install"/> will install the version a check found by itself: now, or at the next launch
    /// where Windows won't replace a program a tab runs. A version that failed once isn't tried by itself again; one that
    /// needs admin rights, or that Deventry can't install, stays offered.
    /// </summary>
    public bool WillInstall =>
        Mode == AgentUpdateMode.Install && !IsUpdating && OfferedVersion is { } offered && !(AutomaticFailedVersion >= offered)
        && LatestCheck?.Plan is { CanRun: true };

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
        _installing = true;
        var before = InstalledVersion;
        try
        {
            var result = await UpdateNowAsync(automatic: true);
            if (result is { Succeeded: true, Version: { } version } && version > before)
            {
                // Said once, here, rather than as the badge's "is ready" (DESIGN.md §10).
                State.NotifiedUpdate = version.ToString();
                _services.SaveState();
                _services.Notifications.Notify(NotificationKind.UpdateReady, $"{Agent.Name} {version} is installed",
                    "New tabs use it. Open tabs keep their version until you close them.");
            }
        }
        finally
        {
            _installing = false;
        }
    }

    /// <summary>
    /// <b>Update now</b>: runs the install method's update command and reports the new version. WinGet can't replace a
    /// running program, so what the agent's App half runs in the background is stopped first (Claude Code's utility
    /// session), and restarts when next needed. The caller offers <b>Update on next launch</b> instead while a tab is running.
    /// </summary>
    /// <param name="onOutput">Each line of the command's output, on the UI thread.</param>
    public async Task<AgentUpdateResult> UpdateNowAsync(Action<string>? onOutput = null) => await UpdateNowAsync(automatic: false, onOutput);

    private async Task<AgentUpdateResult> UpdateNowAsync(bool automatic, Action<string>? onOutput = null)
    {
        if (LatestCheck is null)
        {
            await CheckNowAsync();
        }
        if (LatestCheck?.Plan is not { CanRun: true } plan)
        {
            return new AgentUpdateResult(false, null, LatestCheck?.Plan.Note ?? "Deventry can't update this installation.");
        }
        IsUpdating = true;
        Changed?.Invoke();
        var before = InstalledVersion;
        var offered = LatestCheck.AvailableVersion;
        AgentUpdateResult result;
        try
        {
            if (plan.NeedsAgentStopped)
            {
                await AgentsService.Ui(Agent).BeforeUpdateAsync(_services);
            }
            result = await Task.Run(() => _updater.UpdateAsync(plan, onOutput is null ? null : line => _services.Dispatcher.Post(() => onOutput(line))));
        }
        catch (Exception ex)
        {
            result = new AgentUpdateResult(false, null, $"The update failed: {ex.Message}");
        }
        IsUpdating = false;
        LastResult = result;
        if (result.Version is { } version)
        {
            InstalledVersion = version;
        }
        UpToDateVersion = result.Succeeded && result.Version == before ? before : null;
        if (UpToDateVersion is not null && plan.Kind == AgentUpdateKind.SelfUpdate && offered > before)
        {
            NotInstallableVersion = offered;
        }
        if (automatic && !result.Succeeded && offered is not null)
        {
            // Before the check below, which would otherwise try it again.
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

    /// <summary>The agent was found again with <paramref name="version"/> at the same program.</summary>
    public void Found(Version version)
    {
        if (version != InstalledVersion)
        {
            InstalledVersion = version;
            Changed?.Invoke();
        }
    }

    /// <summary>The update that ran at launch, so the card and Settings can report it.</summary>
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
        if (_timer is not null)
        {
            await _timer.DisposeAsync();
            _timer = null;
        }
    }
}
