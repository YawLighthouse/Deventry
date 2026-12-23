using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;

namespace Deventry.Agents.Codex;

/// <summary>
/// How Codex updates (DESIGN.md §12, "Each agent's updates"), by how it was installed: its own installer's copy with
/// <c>codex update</c>, Homebrew's with <c>brew upgrade</c>, and npm's with a command to run, since Deventry starts the
/// program inside npm's package, which <c>codex update</c> may not know as npm's. GitHub names the latest stable release.
/// </summary>
public static class CodexUpdates
{
    public const string NpmCommand = "npm install -g @openai/codex@latest";

    public static AgentProgram Program { get; } = new("Codex", (feed, token) => feed.GitHubVersionAsync("openai/codex", "rust-v", token),
        output => CodexLocator.TryParseVersion(output, out var version) ? version : null, PlanFor);

    /// <summary>What <c>codex update</c> runs with: its installer's prompts take their defaults, as Install Codex's do.</summary>
    public static IReadOnlyDictionary<string, string?> Variables { get; } = new Dictionary<string, string?> { ["CODEX_NON_INTERACTIVE"] = "1" };

    public static AgentUpdatePlan PlanFor(string program, string? resolved, IFileProbe probe)
    {
        if (PackageManagers.FindHomebrewPackage(resolved, program) is { } package)
        {
            return PackageManagers.HomebrewPlan(package, probe);
        }
        if (PackageManagers.IsIn(program, resolved, "/node_modules/"))
        {
            return new AgentUpdatePlan(AgentUpdateKind.Manual, "npm (global)", ManualCommand: NpmCommand);
        }
        if (PackageManagers.IsIn(program, resolved, "/Programs/OpenAI/Codex/")
            || PackageManagers.IsIn(program, resolved, "/.codex/packages/standalone/")
            || PackageManagers.IsIn(program, resolved, "/.local/bin/"))
        {
            return new AgentUpdatePlan(AgentUpdateKind.SelfUpdate, "Codex's installer", new ProcessStartSpec(program, ["update"]));
        }
        return new AgentUpdatePlan(AgentUpdateKind.None, "Unknown", Note: "Update Codex the way you installed it.");
    }
}
