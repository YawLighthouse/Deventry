using Deventry.Core.Processes;

namespace Deventry.Core.Agents;

/// <summary>What Deventry does about an agent's updates (DESIGN.md §12, "Each agent's updates"): Settings' <b>Updates</b>.</summary>
public enum AgentUpdateMode
{
    /// <summary>Checks at launch and every few hours, and the sidebar's badge offers what's out. The default.</summary>
    Tell,

    /// <summary>Checks as <see cref="Tell"/> does, and installs what's out once nothing would stop it.</summary>
    Install,

    /// <summary>Doesn't check; <b>Check now</b> still does.</summary>
    Off,
}

/// <summary>How an agent's installation updates, which says what Deventry runs (DESIGN.md §12, the install method table).</summary>
public enum AgentUpdateKind
{
    /// <summary>Updates are turned off, or Deventry doesn't know how this installation updates.</summary>
    None,

    /// <summary>The agent's own command, which works out its install: <c>claude update</c>, <c>codex update</c>, <c>copilot update</c>.</summary>
    SelfUpdate,

    /// <summary><c>brew upgrade</c> its formula or cask.</summary>
    Homebrew,

    /// <summary><c>winget upgrade</c> its package. Windows locks a running program, so it fails while the agent runs.</summary>
    WinGet,

    /// <summary>apt, dnf and apk need admin rights: Deventry shows the command and doesn't run it.</summary>
    Manual,
}

/// <summary>
/// How to update this installation of an agent: the command <b>Update now</b> runs, or the one the user is shown.
/// </summary>
/// <param name="Method">The install method in words, for Settings and the update card: "Native installer", "Homebrew".</param>
/// <param name="Command">What <b>Update now</b> runs, or null when Deventry doesn't run anything.</param>
/// <param name="ManualCommand">A command to show instead, for installs that need admin rights.</param>
/// <param name="Check">
/// Asks the package manager whether a newer version is available (Homebrew and WinGet). An install the agent updates
/// itself is checked against its release feed instead (<see cref="AgentReleaseFeed"/>).
/// </param>
/// <param name="Note">Why there's no update action, when there isn't one.</param>
public sealed record AgentUpdatePlan(
    AgentUpdateKind Kind,
    string Method,
    ProcessStartSpec? Command = null,
    string? ManualCommand = null,
    ProcessStartSpec? Check = null,
    string? Note = null)
{
    public bool CanRun => Command is not null;

    /// <summary>
    /// Windows locks a running program, so a WinGet upgrade fails while any of the agent's processes runs; Deventry then
    /// offers <b>Update on next launch</b> (DESIGN.md §12).
    /// </summary>
    public bool NeedsAgentStopped => Kind == AgentUpdateKind.WinGet;

    /// <summary>The command as the user would type it.</summary>
    public string? CommandText => ManualCommand ?? (Command is { } command ? string.Join(' ', [Path.GetFileNameWithoutExtension(command.FileName), .. command.Arguments]) : null);
}

/// <summary>A problem the agent's own diagnosis found, with the fix it suggests: <c>claude doctor</c>'s warnings.</summary>
public sealed record AgentUpdateWarning(string Issue, string? Fix);

/// <summary>What a check found (DESIGN.md §12, "Detecting an update").</summary>
/// <param name="InstalledVersion">From the agent's <c>--version</c>: what its new tabs will run.</param>
/// <param name="LatestVersion">
/// The version the package manager or release feed reports, even when current. Null if it couldn't say.
/// </param>
/// <param name="Error">Why the check failed, when it did.</param>
public sealed record AgentUpdateCheck(
    Version? InstalledVersion,
    AgentUpdatePlan Plan,
    Version? LatestVersion,
    DateTimeOffset CheckedAt,
    string? Error = null)
{
    public bool KnowsLatest => LatestVersion is not null;

    public Version? AvailableVersion =>
        Error is null && LatestVersion is { } latest && InstalledVersion is { } installed && latest > installed ? latest : null;

    /// <summary>
    /// The check couldn't tell whether a newer version is out, as with no network: a version it couldn't read, or a problem
    /// on the way. The update can still be tried, which finds out for itself.
    /// </summary>
    public bool CouldNotTell =>
        AvailableVersion is null && !(LatestVersion is { } latest && InstalledVersion is { } installed && latest <= installed);

    /// <summary>Whether it updates itself, in its own words, when it says: "enabled", "disabled (config)".</summary>
    public string? AutoUpdates { get; init; }

    /// <summary>It said its own updates are off, so it won't install a new version by itself.</summary>
    public bool AutoUpdatesOff { get; init; }

    /// <summary>Its release channel, when it says: <c>latest</c>, <c>stable</c>.</summary>
    public string? Channel { get; init; }

    /// <summary>Its last update attempt, when it says: <c>success → 2.1.284 (2026-09-28)</c>.</summary>
    public string? LastAttempt { get; init; }

    /// <summary>What its own diagnosis found (<see cref="WarningsFrom"/>), with the fixes it suggests.</summary>
    public IReadOnlyList<AgentUpdateWarning> Warnings { get; init; } = [];

    /// <summary>The command that found <see cref="Warnings"/>, as Settings names it: <c>claude doctor</c>.</summary>
    public string? WarningsFrom { get; init; }
}

/// <summary>How <b>Update now</b> went.</summary>
/// <param name="Version">The version installed afterwards, from the agent's <c>--version</c>.</param>
public sealed record AgentUpdateResult(bool Succeeded, Version? Version, string Message);

/// <summary>
/// Checking for and installing an agent's updates (DESIGN.md §12, "Each agent's updates"), which its runtime makes for its
/// program (<see cref="IAgentRuntime.UpdaterFor"/>). Every command goes through <see cref="IProcessLauncher"/>.
/// </summary>
public interface IAgentUpdater
{
    Task<AgentUpdateCheck> CheckAsync(CancellationToken cancellationToken = default);

    /// <param name="onOutput">Each line the command prints, for the progress card. Called on a background thread.</param>
    Task<AgentUpdateResult> UpdateAsync(AgentUpdatePlan plan, Action<string>? onOutput = null, CancellationToken cancellationToken = default);
}
