using System.Text.RegularExpressions;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;

namespace Deventry.Agents.ClaudeCode;

/// <summary>
/// How to update this Claude Code installation (DESIGN.md §12, the install method table): the command Deventry runs for
/// <b>Update now</b>, or the one it shows the user, as Core's <see cref="AgentUpdatePlan"/>.
/// </summary>
public static class ClaudeUpdatePlan
{
    public const string WinGetPackage = "Anthropic.ClaudeCode";

    public const string DefaultCask = "claude-code";

    /// <summary>Claude Code's package on npm, whose release tags say what an install that updates itself would install.</summary>
    public const string NpmPackage = "@anthropic-ai/claude-code";

    /// <summary>
    /// The npm tag for the install's release channel (<c>claude doctor</c>'s <c>Auto-update channel:</c>): <c>stable</c> or
    /// <c>latest</c>, which is also what an unknown channel gets.
    /// </summary>
    public static string ReleaseTag(ClaudeDoctorReport? report) =>
        string.Equals(report?.Channel, "stable", StringComparison.OrdinalIgnoreCase) ? "stable" : "latest";

    /// <summary>
    /// Picks the plan from <c>claude doctor</c>'s report. <paramref name="resolvedClaudePath"/> is the real file behind
    /// the <c>claude</c> launcher, which shows the Homebrew cask (<c>…/Caskroom/claude-code@latest/…</c>).
    /// </summary>
    public static AgentUpdatePlan For(ClaudeDoctorReport? report, string claudePath, string? resolvedClaudePath, IFileProbe probe)
    {
        if (report is { UpdatesBlocked: true })
        {
            return new AgentUpdatePlan(AgentUpdateKind.None, MethodName(report), Note: "Updates are turned off on this machine (DISABLE_UPDATES).");
        }
        switch (report?.InstallType)
        {
            case ClaudeInstallType.Development:
                return new AgentUpdatePlan(AgentUpdateKind.None, "A development build", Note: "Development builds don't update.");
            case ClaudeInstallType.PackageManager:
                return ForPackageManager(report, claudePath, resolvedClaudePath, probe);
            default:
                // Native and npm installs, and anything doctor couldn't tell: claude update works out its own install.
                return new AgentUpdatePlan(
                    AgentUpdateKind.SelfUpdate,
                    report is null ? "Unknown" : MethodName(report),
                    new ProcessStartSpec(claudePath, ["update"]));
        }
    }

    private static AgentUpdatePlan ForPackageManager(ClaudeDoctorReport report, string claudePath, string? resolvedClaudePath, IFileProbe probe)
    {
        switch (report.PackageManager)
        {
            case "homebrew":
                var package = PackageManagers.FindHomebrewPackage(report.InstallPath, resolvedClaudePath, claudePath)
                    ?? new HomebrewPackage("", DefaultCask, IsCask: true);
                return PackageManagers.HomebrewPlan(package, probe);
            case "winget":
                return PackageManagers.WinGetPlan(WinGetPackage, probe);
            case "deb":
                return new AgentUpdatePlan(AgentUpdateKind.Manual, "apt", ManualCommand: "sudo apt update && sudo apt upgrade claude-code");
            case "rpm":
                return new AgentUpdatePlan(AgentUpdateKind.Manual, "dnf", ManualCommand: "sudo dnf upgrade claude-code");
            case "apk":
                return new AgentUpdatePlan(AgentUpdateKind.Manual, "apk", ManualCommand: "apk update && apk upgrade claude-code");
            default:
                var name = report.PackageManager is { Length: > 0 } pm && pm != "unknown" ? pm : "a package manager";
                return new AgentUpdatePlan(AgentUpdateKind.None, name, Note: $"Update Claude Code with {name}, the way you installed it.");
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
        _ => report.InstallTypeText ?? "Unknown",
    };
}

/// <summary>Reads the result of <c>claude update</c>.</summary>
public static partial class ClaudeUpdateOutput
{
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
