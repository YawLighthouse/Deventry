using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;

namespace Deventry.Agents.ClaudeCode;

/// <summary>
/// Claude Code's updates (DESIGN.md §12), as every agent's are (<see cref="IAgentUpdates"/>): runs <c>claude --version</c>
/// and <c>claude doctor</c>, asks Homebrew or WinGet about newer versions, or npm's release feed for an install that
/// updates itself, and runs the update command for the install method. Every process goes through
/// <see cref="IProcessLauncher"/>.
/// </summary>
/// <param name="workingDirectory">
/// Where the commands run. <c>claude doctor</c> reads the settings files of its working folder, so this is a neutral
/// folder of Deventry's rather than whatever folder Deventry was started from.
/// </param>
/// <param name="environmentOverrides">Applied on top of the cleaned environment (DESIGN.md §13) of every command.</param>
/// <param name="userEnvironment">
/// The user environment every command starts from, Homebrew and WinGet too (DESIGN.md §13). Null: Deventry's own.
/// </param>
/// <param name="latestOnChannel">
/// The newest version on a release channel (<c>latest</c> or <c>stable</c>, as <c>claude doctor</c> names it), from npm's
/// feed (<see cref="AgentReleaseFeed"/>); null when it can't say. Without it, an install that updates itself never knows
/// what's newest, and <b>Update now</b> isn't offered.
/// </param>
public sealed class ClaudeUpdater(
    string claudePath,
    string workingDirectory,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    IFileProbe? probe = null,
    IReadOnlyDictionary<string, string?>? environmentOverrides = null,
    UserEnvironment? userEnvironment = null,
    Func<string, CancellationToken, Task<Version?>>? latestOnChannel = null)
    : IAgentUpdates
{
    /// <summary>Claude Code's package on npm, whose release feed names the newest version on each channel.</summary>
    public const string NpmPackage = "@anthropic-ai/claude-code";

    /// <summary>The changelog <b>What's new</b> opens (DESIGN.md §16, "What's watched").</summary>
    public const string Changelog = "https://github.com/anthropics/claude-code/blob/main/CHANGELOG.md";

    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DoctorTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan UpdateTimeout = TimeSpan.FromMinutes(15);

    private readonly IFileProbe _probe = probe ?? FileProbe.Instance;

    public string? ChangelogUrl => Changelog;

    /// <summary>The <c>claude doctor</c> report the last check read, or null if it couldn't be read.</summary>
    public ClaudeDoctorReport? LastDoctor { get; private set; }

    /// <summary>The plan the last check chose, as Claude Code's own (its kind and check).</summary>
    public ClaudeUpdatePlan? LastPlan { get; private set; }

    public async Task<AgentUpdateCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        var installed = await GetInstalledVersionAsync(cancellationToken).ConfigureAwait(false);
        ClaudeDoctorReport? doctor = null;
        string? error = installed is null ? $"Couldn't read the version from '{claudePath} --version'." : null;
        try
        {
            var result = await RunAsync(new ProcessStartSpec(claudePath, ["doctor"]), DoctorTimeout, cancellationToken).ConfigureAwait(false);
            doctor = ClaudeDoctor.Parse(result.StandardOutput);
        }
        catch (Exception ex) when (IsRunFailure(ex))
        {
            error ??= $"Couldn't run 'claude doctor': {ex.Message}";
        }

        var plan = ClaudeUpdatePlan.For(doctor, claudePath, ResolveLink(claudePath), _probe);
        Version? latest = null;
        if (plan.Check is { } check)
        {
            try
            {
                var result = await RunAsync(check, CheckTimeout, cancellationToken).ConfigureAwait(false);
                latest = plan.Kind switch
                {
                    ClaudeUpdateKind.Homebrew => ClaudeUpdateOutput.ParseBrewOutdated(result.StandardOutput, check.Arguments[^1], installed),
                    ClaudeUpdateKind.WinGet => ClaudeUpdateOutput.ParseWinGetList(result.StandardOutput, installed),
                    _ => null,
                };
            }
            catch (Exception ex) when (IsRunFailure(ex))
            {
                // Package manager checks are a bonus; the installed version is still worth reporting.
            }
        }
        else if (plan.ReadsLatestFromFeed && latestOnChannel is not null)
        {
            latest = await latestOnChannel(Channel(doctor), cancellationToken).ConfigureAwait(false);
        }
        LastDoctor = doctor;
        LastPlan = plan;
        return new AgentUpdateCheck(installed, plan.ToAgentPlan(), latest, timeProvider.GetUtcNow(), error)
        {
            Details = Details(doctor),
            Warnings = doctor?.Warnings.Select(w => new AgentUpdateWarning(w.Issue, w.Fix)).ToList() ?? [],
        };
    }

    /// <summary>The release channel <c>claude doctor</c> says this install follows, as npm's feed tags it: <c>latest</c> unless it says <c>stable</c>.</summary>
    public static string Channel(ClaudeDoctorReport? doctor) =>
        string.Equals(doctor?.Channel?.Trim(), "stable", StringComparison.OrdinalIgnoreCase) ? "stable" : "latest";

    /// <summary>What <c>claude doctor</c> says about updating, under the version in Settings.</summary>
    private static IReadOnlyList<string> Details(ClaudeDoctorReport? doctor)
    {
        if (doctor is null)
        {
            return [];
        }
        var details = new List<string>
        {
            doctor.Channel is { } channel
                ? $"Auto-updates: {doctor.AutoUpdates ?? "unknown"} · channel: {channel}"
                : $"Auto-updates: {doctor.AutoUpdates ?? "unknown"}",
        };
        if (doctor.LastUpdateAttempt is { } attempt)
        {
            details.Add($"Last update attempt: {attempt}");
        }
        return details;
    }

    public async Task<AgentUpdateResult> UpdateAsync(AgentUpdatePlan plan, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        if (plan.Command is not { } command)
        {
            return new AgentUpdateResult(false, null, plan.Note ?? "Deventry can't run this update.");
        }
        ProcessResult result;
        try
        {
            result = await RunAsync(command, UpdateTimeout, cancellationToken, onOutput).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRunFailure(ex))
        {
            return new AgentUpdateResult(false, null, $"Couldn't run '{plan.CommandText}': {ex.Message}");
        }
        var version = await GetInstalledVersionAsync(cancellationToken).ConfigureAwait(false)
            ?? ClaudeUpdateOutput.ParseClaudeUpdate(result.StandardOutput);
        if (result.ExitCode != 0)
        {
            var detail = LastLines(result.StandardError) ?? LastLines(result.StandardOutput) ?? "";
            return new AgentUpdateResult(false, version, $"'{plan.CommandText}' failed (exit code {result.ExitCode}). {detail}".Trim());
        }
        return new AgentUpdateResult(true, version, version is null ? "The update finished." : $"Claude Code {version} is installed.");
    }

    private async Task<Version?> GetInstalledVersionAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunAsync(new ProcessStartSpec(claudePath, ["--version"]), VersionTimeout, cancellationToken).ConfigureAwait(false);
            return ClaudeLocator.TryParseVersion(result.StandardOutput, out var version) ? version : null;
        }
        catch (Exception ex) when (IsRunFailure(ex))
        {
            return null;
        }
    }

    private async Task<ProcessResult> RunAsync(ProcessStartSpec spec, TimeSpan timeout, CancellationToken cancellationToken, Action<string>? onLine = null)
    {
        Directory.CreateDirectory(workingDirectory);
        var baseEnvironment = userEnvironment is null ? null : await userEnvironment.GetAsync(cancellationToken).ConfigureAwait(false);
        var ready = spec with { WorkingDirectory = workingDirectory, Environment = ClaudeEnvironment.From(baseEnvironment, environmentOverrides) };
        return await ProcessRunner.RunAsync(launcher, ready, timeout, timeProvider, cancellationToken, onLine).ConfigureAwait(false);
    }

    private static bool IsRunFailure(Exception ex) =>
        ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException;

    /// <summary>The file a symlinked launcher points at, such as a Homebrew Caskroom path.</summary>
    private static string? ResolveLink(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? LastLines(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length == 0 ? null : string.Join(" ", lines.TakeLast(3));
    }
}
