using Deventry.Core.Claude;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;

namespace Deventry.Core.Agents;

/// <summary>
/// How an installation updates, as an agent's updater chose it from where its program is (<see cref="AgentUpdater.Route"/>):
/// the plan Settings shows, and where the newest version comes from.
/// </summary>
/// <param name="Plan">What <b>Update now</b> runs, or the command shown, or why there's neither.</param>
public sealed record AgentUpdateRoute(AgentUpdatePlan Plan)
{
    /// <summary>Asks the package manager whether a newer version is out (Homebrew, WinGet); null for none.</summary>
    public ProcessStartSpec? Check { get; init; }

    /// <summary>Reads the output given the installed version: the latest version, or null if the answer isn't understood.</summary>
    public Func<string, Version?, Version?>? ReadCheck { get; init; }
}

/// <summary>
/// The usual way an agent's updates go (DESIGN.md §12), for an agent whose program says its version with <c>--version</c>:
/// the agent says how its installation updates (<see cref="Route"/>), and this reads the installed version, asks the package
/// manager or the release feed for the newest, and runs the update. Every process goes through the launcher, in a neutral
/// folder, with the user's environment (DESIGN.md §13).
/// </summary>
/// <param name="programPath">The agent's program, as Deventry found it.</param>
/// <param name="variables">What every command has in its environment besides the user's, such as one that keeps an installer's prompts quiet.</param>
public abstract class AgentUpdater(string programPath, AgentContext context, IReadOnlyDictionary<string, string?>? variables = null) : IAgentUpdates
{
    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan UpdateTimeout = TimeSpan.FromMinutes(15);

    /// <summary>The agent's name, for what Settings says: "Codex 0.179.0 is installed."</summary>
    protected abstract string Name { get; }

    public abstract string? ChangelogUrl { get; }

    /// <summary>The program's path.</summary>
    protected string ProgramPath => programPath;

    /// <summary>Deventry's services, as the agent's runtime was given them.</summary>
    protected AgentContext Context => context;

    /// <summary>Finds files and programs: as the user's environment does, unless a test gives its own.</summary>
    public IFileProbe? Files { get; init; }

    /// <summary>Finds files and programs as the user's environment does.</summary>
    protected IFileProbe Probe => Files ?? context.Environment?.Probe ?? FileProbe.Instance;

    /// <summary>How this installation updates, from where its program is and the file it links to (<paramref name="resolvedPath"/>).</summary>
    protected abstract AgentUpdateRoute Route(string? resolvedPath);

    /// <summary><paramref name="path"/> has the folders <paramref name="folders"/>, one inside the next, whichever separator it uses.</summary>
    protected static bool IsIn(string? path, params string[] folders) =>
        path is not null && path.Replace('\\', '/').Contains("/" + string.Join('/', folders) + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>The agent's public release feed, for installations without a package manager check.</summary>
    protected abstract Task<Version?> LatestOnFeedAsync(CancellationToken cancellationToken);

    /// <summary>How it updates, as the last check found; null before one.</summary>
    public AgentUpdateRoute? LastRoute { get; private set; }

    public async Task<AgentUpdateCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        var installed = await GetInstalledVersionAsync(cancellationToken).ConfigureAwait(false);
        var error = installed is null ? $"Couldn't read the version from '{programPath} --version'." : null;
        var route = Route(ResolveLink(programPath));
        Version? latest = null;
        if (route.Check is { } check)
        {
            try
            {
                var result = await RunAsync(check, CheckTimeout, cancellationToken).ConfigureAwait(false);
                // brew outdated can fail when something is outdated, and winget list when nothing is. Read the answer.
                latest = route.ReadCheck?.Invoke(result.StandardOutput, installed);
            }
            catch (Exception ex) when (IsRunFailure(ex))
            {
                // A package manager's answer is a bonus: the installed version is still worth reporting.
            }
        }
        else
        {
            latest = await LatestOnFeedAsync(cancellationToken).ConfigureAwait(false);
        }
        LastRoute = route;
        return new AgentUpdateCheck(installed, route.Plan, latest, context.Time.GetUtcNow(), error);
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
        var version = await GetInstalledVersionAsync(cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var detail = LastLines(result.StandardError) ?? LastLines(result.StandardOutput) ?? "";
            return new AgentUpdateResult(false, version, $"'{plan.CommandText}' failed (exit code {result.ExitCode}). {detail}".Trim());
        }
        return new AgentUpdateResult(true, version, version is null ? "The update finished." : $"{Name} {version} is installed.");
    }

    private async Task<Version?> GetInstalledVersionAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunAsync(new ProcessStartSpec(programPath, ["--version"]), VersionTimeout, cancellationToken).ConfigureAwait(false);
            return AgentReleaseFeed.TryParseVersion(result.StandardOutput + "\n" + result.StandardError, out var version) ? version : null;
        }
        catch (Exception ex) when (IsRunFailure(ex))
        {
            return null;
        }
    }

    private async Task<ProcessResult> RunAsync(ProcessStartSpec spec, TimeSpan timeout, CancellationToken cancellationToken, Action<string>? onLine = null)
    {
        var folder = context.Paths.UtilityDirectory;
        Directory.CreateDirectory(folder);
        var baseEnvironment = context.Environment is null ? null : await context.Environment.GetAsync(cancellationToken).ConfigureAwait(false);
        var ready = spec with { WorkingDirectory = folder, Environment = ClaudeEnvironment.From(baseEnvironment, variables) };
        return await ProcessRunner.RunAsync(context.Launcher, ready, timeout, context.Time, cancellationToken, onLine).ConfigureAwait(false);
    }

    private static bool IsRunFailure(Exception ex) =>
        ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException;

    /// <summary>The file a linked program points at, such as a Homebrew Caskroom path.</summary>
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
