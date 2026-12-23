using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Claude;
using Deventry.Core.Json;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;

namespace Deventry.Core.Agents;

/// <summary>
/// An agent whose program says its version with <c>--version</c>, publishes its releases on npm, and updates itself with a
/// command of its own (DESIGN.md §12, "Each agent's updates"): Codex and GitHub Copilot CLI. What differs between them is
/// the agent's: how it reads its version, its package, and the plan for how its program was installed.
/// </summary>
/// <param name="Name">The agent's name, for messages: "Codex".</param>
/// <param name="NpmPackage">Its package on npm, whose <c>latest</c> tag says what's out.</param>
/// <param name="ParseVersion">Its version from what <c>--version</c> printed; null when it can't be read.</param>
/// <param name="PlanFor">
/// How the program at the given path updates, given the file behind it when it's a link (a Homebrew cask's), and where
/// <c>brew</c> is when there is one.
/// </param>
public sealed record AgentProgram(
    string Name,
    string NpmPackage,
    Func<string, Version?> ParseVersion,
    Func<string, string?, string?, AgentUpdatePlan> PlanFor);

/// <summary>
/// Checks for and installs the updates of an <see cref="AgentProgram"/>: <c>--version</c> for what's installed, the
/// package manager's or npm's newest for what's out, and the plan's command (DESIGN.md §12). Every command goes through
/// <see cref="IProcessLauncher"/>, in a folder of Deventry's, with the cleaned environment (DESIGN.md §13).
/// </summary>
/// <param name="environmentOverrides">Applied on top of the cleaned environment of every command, as the agent's tabs have.</param>
/// <param name="releases">Where it learns what's out. Null: it isn't asked.</param>
public sealed class AgentProgramUpdater(
    AgentProgram agent,
    string program,
    string workingDirectory,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    UserEnvironment? userEnvironment = null,
    IReadOnlyDictionary<string, string?>? environmentOverrides = null,
    NpmReleases? releases = null) : IAgentUpdater
{
    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan UpdateTimeout = TimeSpan.FromMinutes(15);

    public async Task<AgentUpdateCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        var installed = await GetInstalledVersionAsync(cancellationToken).ConfigureAwait(false);
        var error = installed is null ? $"Couldn't read the version from '{program} --version'." : null;
        var plan = agent.PlanFor(program, ResolveLink(program), FindBrew());
        Version? available = null;
        if (plan.Check is { } check)
        {
            try
            {
                var result = await RunAsync(check, CheckTimeout, cancellationToken).ConfigureAwait(false);
                available = BrewOutdated.Parse(result.StandardOutput, check.Arguments[^1]);
            }
            catch (Exception ex) when (IsRunFailure(ex))
            {
                // The package manager's check is a bonus; the installed version is still worth reporting.
            }
        }
        else if (plan.Kind is not AgentUpdateKind.None && releases is not null)
        {
            available = await releases.GetAsync(agent.NpmPackage, "latest", cancellationToken).ConfigureAwait(false);
        }
        if (available is not null && installed is not null && available <= installed)
        {
            available = null;
        }
        return new AgentUpdateCheck(installed, plan, available, timeProvider.GetUtcNow(), error);
    }

    public async Task<AgentUpdateResult> UpdateAsync(AgentUpdatePlan plan, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        if (plan.Command is not { } command)
        {
            return new AgentUpdateResult(false, null, plan.Note ?? (plan.ManualCommand is { } manual ? $"Run this to update {agent.Name}: {manual}" : "Deventry can't run this update."));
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
            var lines = (result.StandardError + "\n" + result.StandardOutput).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return new AgentUpdateResult(false, version, $"'{plan.CommandText}' failed (exit code {result.ExitCode}). {string.Join(" ", lines.TakeLast(3))}".Trim());
        }
        return new AgentUpdateResult(true, version, version is null ? "The update finished." : $"{agent.Name} {version} is installed.");
    }

    private async Task<Version?> GetInstalledVersionAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunAsync(new ProcessStartSpec(program, ["--version"]), VersionTimeout, cancellationToken).ConfigureAwait(false);
            return agent.ParseVersion(result.StandardOutput + "\n" + result.StandardError);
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

    private string? FindBrew()
    {
        var probe = userEnvironment?.Probe ?? Diffs.FileProbe.Instance;
        return probe.FindOnPath("brew")
            ?? new[] { "/opt/homebrew/bin/brew", "/usr/local/bin/brew", "/home/linuxbrew/.linuxbrew/bin/brew" }.FirstOrDefault(probe.FileExists);
    }

    private static bool IsRunFailure(Exception ex) =>
        ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException;

    /// <summary>The file a linked launcher points at, such as a Homebrew cask's.</summary>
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
}

/// <summary>Reads <c>brew outdated --greedy --json=v2 &lt;name&gt;</c>: the newer version of a formula or cask, or null when it's up to date.</summary>
public static class BrewOutdated
{
    /// <summary>
    /// For example <c>{"formulae":[],"casks":[{"name":"codex","installed_versions":["0.170.0"],"current_version":"0.179.0"}]}</c>.
    /// </summary>
    public static Version? Parse(string json, string name)
    {
        try
        {
            if (JsonTree.ParseObject(json) is not { } outdated)
            {
                return null;
            }
            foreach (var entry in (outdated.GetArray("casks") ?? []).Concat(outdated.GetArray("formulae") ?? []).OfType<JsonObject>())
            {
                if (entry.GetString("name") == name && entry.GetString("current_version") is { } text && TryParse(text) is { } version)
                {
                    return version;
                }
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    /// <summary>A Homebrew version, which may carry a revision (<c>0.179.0_1</c>) or a build (<c>2.1.290,abc</c>).</summary>
    private static Version? TryParse(string text) =>
        Version.TryParse(text.Split('_', ',')[0], out var version) ? version : null;
}

/// <summary>Where Homebrew keeps what it installs, read from a program's path.</summary>
public static class HomebrewPaths
{
    /// <summary>The formula or cask a path is in (<c>…/Caskroom/codex/0.179.0/codex</c>, <c>…/Cellar/codex/…</c>), or null.</summary>
    public static string? PackageOf(string? path)
    {
        if (path is null)
        {
            return null;
        }
        var parts = path.Replace('\\', '/').Split('/');
        var at = Array.FindIndex(parts, p => p is "Caskroom" or "Cellar");
        return at >= 0 && at + 1 < parts.Length ? parts[at + 1] : null;
    }
}
