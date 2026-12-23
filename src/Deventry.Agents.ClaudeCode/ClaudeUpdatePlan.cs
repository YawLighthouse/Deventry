using System.Text.RegularExpressions;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;

namespace Deventry.Agents.ClaudeCode;

public enum ClaudeUpdateKind
{
    /// <summary>Updates are turned off, or Deventry doesn't know how this installation updates.</summary>
    None,
    /// <summary>Native and npm installs: <c>claude update</c>. They also update themselves in the background.</summary>
    SelfUpdate,
    /// <summary><c>brew upgrade claude-code</c> (or <c>claude-code@latest</c>).</summary>
    Homebrew,
    /// <summary><c>winget upgrade Anthropic.ClaudeCode</c>. Fails while any <c>claude</c> is running.</summary>
    WinGet,
    /// <summary>apt, dnf and apk need admin rights: show the command, don't run it.</summary>
    Manual,
}

/// <summary>
/// How to update this Claude Code installation (DESIGN.md §12, the install method table): the command Deventry runs for
/// <b>Update now</b>, or the one it shows the user.
/// </summary>
/// <param name="Method">The install method in words, for Settings and the update dialog.</param>
/// <param name="Command">What <b>Update now</b> runs, or null when Deventry doesn't run anything.</param>
/// <param name="ManualCommand">A command to show instead, for installs that need admin rights.</param>
/// <param name="Check">
/// Asks the package manager whether a newer version is available (Homebrew and WinGet only; native installs update
/// themselves, and <c>claude doctor</c> reports the result).
/// </param>
/// <param name="Note">Why there's no update action, when there isn't one.</param>
public sealed partial record ClaudeUpdatePlan(
    ClaudeUpdateKind Kind,
    string Method,
    ProcessStartSpec? Command = null,
    string? ManualCommand = null,
    ProcessStartSpec? Check = null,
    string? Note = null)
{
    public const string WinGetPackage = "Anthropic.ClaudeCode";

    public const string DefaultCask = "claude-code";

    public bool CanRun => Command is not null;

    /// <summary>
    /// Windows locks a running executable, so a WinGet upgrade fails while any <c>claude</c> is running; Deventry then
    /// offers <b>Update on next launch</b> (DESIGN.md §12).
    /// </summary>
    public bool NeedsClaudeStopped => Kind == ClaudeUpdateKind.WinGet;

    /// <summary>The command as the user would type it.</summary>
    public string? CommandText => ManualCommand ?? (Command is { } command ? string.Join(' ', [Path.GetFileNameWithoutExtension(command.FileName), .. command.Arguments]) : null);

    /// <summary>The plan as every agent's update has one (DESIGN.md §12).</summary>
    public AgentUpdatePlan ToAgentPlan() => new(Method, Command, ManualCommand, Note) { NeedsAgentStopped = NeedsClaudeStopped };

    /// <summary>
    /// The newest version can come from npm's release feed: an install that updates itself (native, npm), or one whose
    /// command is shown (apt, dnf, apk), which ask no package manager Deventry can run.
    /// </summary>
    public bool ReadsLatestFromFeed => Kind is ClaudeUpdateKind.SelfUpdate || (Kind is ClaudeUpdateKind.Manual && Check is null);

    /// <summary>
    /// Picks the plan from <c>claude doctor</c>'s report. <paramref name="resolvedClaudePath"/> is the real file behind
    /// the <c>claude</c> launcher, which shows the Homebrew cask (<c>…/Caskroom/claude-code@latest/…</c>).
    /// </summary>
    public static ClaudeUpdatePlan For(ClaudeDoctorReport? report, string claudePath, string? resolvedClaudePath, IFileProbe probe)
    {
        if (report is { UpdatesBlocked: true })
        {
            return new ClaudeUpdatePlan(ClaudeUpdateKind.None, MethodName(report), Note: "Updates are turned off on this machine (DISABLE_UPDATES).");
        }
        switch (report?.InstallType)
        {
            case ClaudeInstallType.Development:
                return new ClaudeUpdatePlan(ClaudeUpdateKind.None, "A development build", Note: "Development builds don't update.");
            case ClaudeInstallType.PackageManager:
                return ForPackageManager(report, claudePath, resolvedClaudePath, probe);
            default:
                // Native and npm installs, and anything doctor couldn't tell: claude update works out its own install.
                return new ClaudeUpdatePlan(
                    ClaudeUpdateKind.SelfUpdate,
                    report is null ? AgentUpdatePlan.UnknownMethod : MethodName(report),
                    new ProcessStartSpec(claudePath, ["update"]));
        }
    }

    private static ClaudeUpdatePlan ForPackageManager(ClaudeDoctorReport report, string claudePath, string? resolvedClaudePath, IFileProbe probe)
    {
        switch (report.PackageManager)
        {
            case "homebrew":
                {
                    var package = PackageManagers.FindHomebrewPackage(report.InstallPath, resolvedClaudePath, claudePath);
                    var cask = package?.Name ?? DefaultCask;
                    var brew = PackageManagers.FindBrew(package?.Prefix, probe);
                    var method = $"Homebrew ({cask})";
                    return brew is null
                        ? new ClaudeUpdatePlan(ClaudeUpdateKind.Manual, method, ManualCommand: $"brew upgrade {cask}")
                        : new ClaudeUpdatePlan(
                            ClaudeUpdateKind.Homebrew,
                            method,
                            new ProcessStartSpec(brew, ["upgrade", cask]),
                            Check: new ProcessStartSpec(brew, ["outdated", "--cask", "--greedy", "--json=v2", cask]));
                }
            case "winget":
                {
                    var winget = PackageManagers.FindWinGet(probe);
                    return winget is null
                        ? new ClaudeUpdatePlan(ClaudeUpdateKind.Manual, "WinGet", ManualCommand: $"winget upgrade {WinGetPackage}")
                        : new ClaudeUpdatePlan(
                            ClaudeUpdateKind.WinGet,
                            "WinGet",
                            PackageManagers.WinGetUpgrade(winget, WinGetPackage),
                            Check: PackageManagers.WinGetList(winget, WinGetPackage));
                }
            case "deb":
                return new ClaudeUpdatePlan(ClaudeUpdateKind.Manual, "apt", ManualCommand: "sudo apt update && sudo apt upgrade claude-code");
            case "rpm":
                return new ClaudeUpdatePlan(ClaudeUpdateKind.Manual, "dnf", ManualCommand: "sudo dnf upgrade claude-code");
            case "apk":
                return new ClaudeUpdatePlan(ClaudeUpdateKind.Manual, "apk", ManualCommand: "apk update && apk upgrade claude-code");
            default:
                var name = report.PackageManager is { Length: > 0 } pm && pm != "unknown" ? pm : "a package manager";
                return new ClaudeUpdatePlan(ClaudeUpdateKind.None, name, Note: $"Update Claude Code with {name}, the way you installed it.");
        }
    }

    /// <summary>The install method in words, such as "Native installer" or "npm (global)".</summary>
    public static string MethodName(ClaudeDoctorReport report) => report.InstallType switch
    {
        ClaudeInstallType.Native => "Native installer",
        ClaudeInstallType.NpmGlobal => "npm (global)",
        ClaudeInstallType.NpmLocal => "npm (local)",
        ClaudeInstallType.PackageManager => report.PackageManager switch
        {
            "homebrew" => "Homebrew",
            "winget" => "WinGet",
            "deb" => "apt",
            "rpm" => "dnf",
            { Length: > 0 } other => other,
            _ => "A package manager",
        },
        ClaudeInstallType.Development => "A development build",
        _ => report.InstallTypeText ?? AgentUpdatePlan.UnknownMethod,
    };
}

/// <summary>Reads what package managers and <c>claude update</c> print.</summary>
public static partial class ClaudeUpdateOutput
{
    /// <summary>
    /// The newer version in <c>brew outdated --cask --json=v2 &lt;cask&gt;</c>, or <paramref name="current"/> when the cask is up to date.
    /// For example <c>{"formulae":[],"casks":[{"name":"claude-code","current_version":"2.1.290",…}]}</c>.
    /// </summary>
    public static Version? ParseBrewOutdated(string json, string cask, Version? current = null) => PackageManagers.ParseBrewOutdated(json, cask, current);

    /// <summary>
    /// The available version in <c>winget list --id Anthropic.ClaudeCode --upgrade-available</c>: the table row for the
    /// package has its installed version, then the available one. Returns <paramref name="current"/> when there's no upgrade.
    /// </summary>
    public static Version? ParseWinGetList(string output, Version? current = null) => PackageManagers.ParseWinGetList(output, ClaudeUpdatePlan.WinGetPackage, current);

    /// <summary>
    /// The version <c>claude update</c> left installed: "Successfully updated from 2.1.284 to version 2.1.290", or
    /// "Claude Code is up to date (2.1.290)". Null when neither line is there.
    /// </summary>
    public static Version? ParseClaudeUpdate(string output)
    {
        var match = UpdatedLine().Match(output);
        if (!match.Success)
        {
            match = UpToDateLine().Match(output);
        }
        return match.Success && ClaudeLocator.TryParseVersion(match.Groups[1].Value, out var version) ? version : null;
    }

    [GeneratedRegex(@"Successfully updated from \S+ to version (\S+)")]
    private static partial Regex UpdatedLine();

    [GeneratedRegex(@"is up to date \(([^)]+)\)")]
    private static partial Regex UpToDateLine();
}
