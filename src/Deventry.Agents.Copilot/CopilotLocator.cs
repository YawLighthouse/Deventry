using System.Text.RegularExpressions;
using Deventry.Core.Claude;
using Deventry.Core.Processes;

namespace Deventry.Agents.Copilot;

public sealed record CopilotInstall(string Path, Version Version);

public enum CopilotInstallProblem
{
    NotFound,
    VersionUnreadable,
}

/// <summary>What looking for <c>copilot</c> found: one it can use, or why not.</summary>
public sealed record CopilotLocateResult(CopilotInstall? Install, CopilotInstallProblem? Problem, string? Detail, string? FoundPath = null)
{
    public bool IsUsable => Install is not null && Problem is null;
}

/// <summary>
/// Finds the GitHub Copilot CLI that Settings → Agents → GitHub Copilot names, or on the user's <c>PATH</c> and where its
/// installers put it, and reads its version.
/// </summary>
public sealed partial class CopilotLocator(IProcessLauncher launcher, TimeProvider timeProvider, UserEnvironment? environment = null)
{
    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Copilot's own folder: <c>COPILOT_HOME</c>, or <c>.copilot</c> in the user's profile.</summary>
    public static string HomeFor(string? copilotHomeVariable, string userProfile) =>
        copilotHomeVariable is { Length: > 0 } home ? home : Path.Combine(userProfile, ".copilot");

    public async Task<CopilotLocateResult> LocateAsync(string? configuredPath, CancellationToken cancellationToken = default)
    {
        var userEnvironment = environment is null ? null : await environment.GetAsync(cancellationToken).ConfigureAwait(false);
        var searchPath = userEnvironment?.GetValueOrDefault("PATH") ?? Environment.GetEnvironmentVariable("PATH");
        var path = string.IsNullOrWhiteSpace(configuredPath) ? FindOnPath(searchPath) : configuredPath;
        if (path is null)
        {
            return new CopilotLocateResult(null, CopilotInstallProblem.NotFound, "GitHub Copilot CLI wasn't found on PATH.");
        }
        if (!File.Exists(path))
        {
            return new CopilotLocateResult(null, CopilotInstallProblem.NotFound, $"'{path}' doesn't exist.", path);
        }
        ProcessResult result;
        try
        {
            var spec = new ProcessStartSpec(path, ["--version"])
            {
                Environment = ClaudeEnvironment.From(userEnvironment, new Dictionary<string, string?> { [CopilotArguments.NoAutoUpdate] = "false" }),
            };
            result = await ProcessRunner.RunAsync(launcher, spec, VersionTimeout, timeProvider, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new CopilotLocateResult(null, CopilotInstallProblem.VersionUnreadable, $"Running '{path} --version' failed: {ex.Message}", path);
        }
        var output = result.StandardOutput + "\n" + result.StandardError;
        if (ParseVersion(output) is not { } version)
        {
            return new CopilotLocateResult(null, CopilotInstallProblem.VersionUnreadable,
                output.Trim() is { Length: > 0 } printed ? $"Couldn't read the version from '{printed}'." : $"'{path} --version' printed no version.", path);
        }
        return new CopilotLocateResult(new CopilotInstall(path, version), null, null, path);
    }

    private static string? FindOnPath(string? searchPath)
    {
        var executable = OperatingSystem.IsWindows() ? "copilot.exe" : "copilot";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] known = OperatingSystem.IsWindows()
            ? [Path.Combine(local, "GitHubCopilotCLI", executable), Path.Combine(home, ".local", "bin", executable)]
            : [Path.Combine(home, ".local", "bin", executable), "/opt/homebrew/bin/copilot", "/usr/local/bin/copilot", "/usr/bin/copilot"];
        foreach (var candidate in OnPath(searchPath, executable).Concat(known))
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    private static IEnumerable<string> OnPath(string? searchPath, string name)
    {
        foreach (var directory in (searchPath ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate;
            try
            {
                candidate = Path.Combine(directory.Trim().Trim('"'), name);
            }
            catch (ArgumentException)
            {
                continue;
            }
            yield return candidate;
        }
    }

    /// <summary>Reads a version like <c>GitHub Copilot CLI 1.0.128.</c>; null when there's none.</summary>
    public static Version? ParseVersion(string output) =>
        VersionPattern().Match(output) is { Success: true } match && Version.TryParse(match.Value, out var version) ? version : null;

    [GeneratedRegex(@"\d+\.\d+\.\d+")]
    private static partial Regex VersionPattern();
}
