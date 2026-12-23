using Deventry.Core.Processes;

namespace Deventry.Core.Agents;

/// <summary>
/// Checking for and installing an agent's updates (DESIGN.md §12; §13, "Agents as plugins"), an optional part of its
/// runtime (<see cref="IAgentRuntime.Updates"/>). Settings, the sidebar's badge and the update notification are the same
/// for every agent that has one; what's newest and how to update it are the agent's own.
/// </summary>
public interface IAgentUpdates
{
    /// <summary>What's new in each version, for <b>What's new</b>; null for an agent without a changelog.</summary>
    string? ChangelogUrl { get; }

    /// <summary>Reads the installed version and how it was installed, and what the newest version is, when anything says.</summary>
    Task<AgentUpdateCheck> CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="plan"/>'s command and says the version installed afterwards.</summary>
    /// <param name="onOutput">Each line the command prints, for the progress in Settings and the badge. On a background thread.</param>
    Task<AgentUpdateResult> UpdateAsync(AgentUpdatePlan plan, Action<string>? onOutput = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// How to update an agent's installation (DESIGN.md §12): the command <b>Update now</b> runs, or the one Deventry shows
/// for the user to run, or why there's neither.
/// </summary>
/// <param name="Method">How it was installed, in words: "Native installer", "WinGet", "Homebrew (codex)".</param>
/// <param name="Command">What <b>Update now</b> runs; null when Deventry doesn't run anything.</param>
/// <param name="ManualCommand">A command to show instead, with <b>Copy</b>: one that needs admin rights, or a package manager Deventry can't find.</param>
/// <param name="Note">Why there's no update action, when there isn't one.</param>
public sealed record AgentUpdatePlan(string Method, ProcessStartSpec? Command = null, string? ManualCommand = null, string? Note = null)
{
    /// <summary>The <see cref="Method"/> of an installation Deventry can't tell the source of.</summary>
    public const string UnknownMethod = "Unknown";

    /// <summary>
    /// The update can't replace the program while it runs (Windows locks a running executable, as WinGet finds), so the
    /// agent's processes are stopped first, and while a tab runs it Deventry offers <b>Update on next launch</b>.
    /// </summary>
    public bool NeedsAgentStopped { get; init; }

    public bool CanRun => Command is not null;

    /// <summary>Whether <see cref="Method"/> says where it was installed from, rather than <see cref="UnknownMethod"/>.</summary>
    public bool KnowsMethod => Method != UnknownMethod;

    /// <summary>The command as the user would type it.</summary>
    public string? CommandText => ManualCommand ?? (Command is { } command
        ? string.Join(' ', [System.IO.Path.GetFileNameWithoutExtension(command.FileName), .. command.Arguments])
        : null);
}

/// <summary>A problem the agent's own diagnosis found with its installation, and how to fix it.</summary>
public sealed record AgentUpdateWarning(string Issue, string? Fix);

/// <summary>What a check found (DESIGN.md §12, "Detecting an update").</summary>
/// <param name="InstalledVersion">What new tabs will run, from the program's own version.</param>
/// <param name="LatestVersion">
/// The newest version where this installation updates from, when something said: its package manager or a release feed.
/// Null when nothing could say, and then <b>Update now</b> isn't offered.
/// </param>
/// <param name="Error">Why the check failed, when it did.</param>
public sealed record AgentUpdateCheck(
    Version? InstalledVersion,
    AgentUpdatePlan Plan,
    Version? LatestVersion,
    DateTimeOffset CheckedAt,
    string? Error = null)
{
    /// <summary>Lines about the installation under its version in Settings, such as Claude Code's auto-updates and channel.</summary>
    public IReadOnlyList<string> Details { get; init; } = [];

    /// <summary>Problems the agent's own diagnosis found, with their fixes.</summary>
    public IReadOnlyList<AgentUpdateWarning> Warnings { get; init; } = [];

    /// <summary>The newest version, when a successful check confirms it's newer than the one installed.</summary>
    public Version? AvailableVersion => Error is null && LatestVersion is { } latest && InstalledVersion is { } installed && latest > installed ? latest : null;

    /// <summary>Something said what the newest version is, so "up to date" means it.</summary>
    public bool KnowsLatest => LatestVersion is not null;
}

/// <summary>How <b>Update now</b> went.</summary>
/// <param name="Version">The version installed afterwards.</param>
public sealed record AgentUpdateResult(bool Succeeded, Version? Version, string Message);
