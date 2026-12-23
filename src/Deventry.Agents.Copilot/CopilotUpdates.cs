using Deventry.Core.Agents;
using Deventry.Core.Processes;

namespace Deventry.Agents.Copilot;

/// <summary>
/// How GitHub Copilot CLI updates (DESIGN.md §12, "Each agent's updates"): <c>copilot update</c>, however it was installed.
/// It puts the new version in Copilot's package cache (<c>%LOCALAPPDATA%\copilot\pkg</c> on Windows), which the program
/// then runs, <c>COPILOT_AUTO_UPDATE=false</c> or not (seen with 1.0.128 from npm, 2026-12-21). What's out is npm's
/// <c>latest</c>.
/// </summary>
public static class CopilotUpdates
{
    public const string NpmPackage = "@github/copilot";

    public static AgentProgram Program { get; } = new("GitHub Copilot CLI", NpmPackage, CopilotLocator.ParseVersion, PlanFor);

    /// <summary>What every <c>copilot</c> Deventry starts has: no update of its own, which this one does instead.</summary>
    public static IReadOnlyDictionary<string, string?> Variables { get; } = new Dictionary<string, string?> { [CopilotArguments.NoAutoUpdate] = "false" };

    public static AgentUpdatePlan PlanFor(string program, string? resolved, string? brew) =>
        new(AgentUpdateKind.SelfUpdate, MethodOf((resolved ?? program).Replace('\\', '/')), new ProcessStartSpec(program, ["update"]));

    private static string MethodOf(string path) =>
        path.Contains("/node_modules/", StringComparison.OrdinalIgnoreCase) ? "npm (global)"
        : HomebrewPaths.PackageOf(path) is { } package ? $"Homebrew ({package})"
        : path.Contains("/WinGet/", StringComparison.OrdinalIgnoreCase) ? "WinGet"
        : "Its installer";
}
