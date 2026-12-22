using Deventry.Core.Agents;
using Deventry.Core.Processes;

namespace Deventry.Agents.Codex;

/// <summary>
/// How Codex updates (DESIGN.md §12, "Each agent's updates"), by how it was installed: its own installer's copy with
/// <c>codex update</c>, Homebrew's with <c>brew upgrade</c>, and npm's with a command to run, since Deventry starts the
/// program inside npm's package, which <c>codex update</c> may not know as npm's. What's out is npm's <c>latest</c>.
/// </summary>
public static class CodexUpdates
{
    public const string NpmPackage = "@openai/codex";

    public const string NpmCommand = "npm install -g @openai/codex@latest";

    public static AgentProgram Program { get; } = new("Codex", NpmPackage,
        output => CodexLocator.TryParseVersion(output, out var version) ? version : null, PlanFor);

    /// <summary>What <c>codex update</c> runs with: its installer's prompts take their defaults, as Install Codex's do.</summary>
    public static IReadOnlyDictionary<string, string?> Variables { get; } = new Dictionary<string, string?> { ["CODEX_NON_INTERACTIVE"] = "1" };

    public static AgentUpdatePlan PlanFor(string program, string? resolved, string? brew)
    {
        var path = (resolved ?? program).Replace('\\', '/');
        if (path.Contains("/node_modules/", StringComparison.OrdinalIgnoreCase))
        {
            return new AgentUpdatePlan(AgentUpdateKind.Manual, "npm (global)", ManualCommand: NpmCommand);
        }
        if (HomebrewPaths.PackageOf(resolved ?? program) is { } package)
        {
            return brew is null
                ? new AgentUpdatePlan(AgentUpdateKind.Manual, $"Homebrew ({package})", ManualCommand: $"brew upgrade {package}")
                : new AgentUpdatePlan(AgentUpdateKind.Homebrew, $"Homebrew ({package})",
                    new ProcessStartSpec(brew, ["upgrade", package]),
                    Check: new ProcessStartSpec(brew, ["outdated", "--greedy", "--json=v2", package]));
        }
        return new AgentUpdatePlan(AgentUpdateKind.SelfUpdate, "Codex's installer", new ProcessStartSpec(program, ["update"]));
    }
}
