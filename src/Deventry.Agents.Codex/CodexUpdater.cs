using Deventry.Core.Agents;
using Deventry.Core.ProjectTools;

namespace Deventry.Agents.Codex;

/// <summary>
/// Codex's updates (DESIGN.md §12), by how it was installed, which its program's path says:
/// <list type="bullet">
/// <item>its own installer (<c>%LOCALAPPDATA%\Programs\OpenAI\Codex</c>, <c>~/.local/bin</c>, <c>~/.codex/packages/standalone</c>):
/// <b>Update now</b> runs the install command again, as <see cref="CodexInstaller"/> does, which swaps in the new version
/// beside the running one, so open tabs needn't stop;</item>
/// <item>Homebrew: <c>brew upgrade --cask codex</c>, and Homebrew says what's newest;</item>
/// <item>npm: the command to run, <c>npm install -g @openai/codex@latest</c>, which Deventry shows rather than runs.</item>
/// </list>
/// Where Homebrew doesn't check, the latest stable release on GitHub names the newest version.
/// </summary>
public sealed class CodexUpdater(string codexPath, AgentContext context, IReadOnlyDictionary<string, string?>? variables = null, ToolOS? os = null)
    : AgentUpdater(codexPath, context, Variables(variables))
{
    private const string Repository = "openai/codex";

    public const string NpmCommand = "npm install -g @openai/codex@latest";

    public const string Changelog = $"https://github.com/{Repository}/releases";

    private readonly ToolOS _os = os ?? ToolOSExtensions.Current;

    protected override string Name => "Codex";

    public override string? ChangelogUrl => Changelog;

    protected override Task<Version?> LatestOnFeedAsync(CancellationToken cancellationToken) =>
        AgentReleaseFeed.GitHubVersionAsync(Context, Repository, "rust-v", cancellationToken);

    protected override AgentUpdateRoute Route(string? resolvedPath)
    {
        if (PackageManagers.FindHomebrewPackage(resolvedPath, ProgramPath) is { } package)
        {
            var method = $"Homebrew ({package.Name})";
            return PackageManagers.FindBrew(package.Prefix, Probe) is { } brew
                ? new AgentUpdateRoute(new AgentUpdatePlan(method, PackageManagers.BrewUpgrade(brew, package)))
                {
                    Check = PackageManagers.BrewOutdated(brew, package),
                    ReadCheck = (output, installed) => PackageManagers.ParseBrewOutdated(output, package.Name, installed),
                }
                : new AgentUpdateRoute(new AgentUpdatePlan(method, ManualCommand: $"brew upgrade {(package.IsCask ? "--cask " : "")}{package.Name}"));
        }
        if (IsIn(resolvedPath, "node_modules") || IsIn(ProgramPath, "node_modules"))
        {
            return new AgentUpdateRoute(new AgentUpdatePlan("npm", ManualCommand: NpmCommand));
        }
        if (IsOwnInstall(ProgramPath) || IsOwnInstall(resolvedPath))
        {
            var installer = new CodexInstaller(_os, Context.Paths.UtilityDirectory, Context.Launcher, Context.Time, Probe, Context.Environment);
            return new AgentUpdateRoute(new AgentUpdatePlan("Codex's installer", installer.Command));
        }
        return new AgentUpdateRoute(new AgentUpdatePlan(AgentUpdatePlan.UnknownMethod, Note: "Update Codex the way you installed it."));
    }

    /// <summary>Where Codex's own installer puts it: its folder on Windows, <c>~/.local/bin</c> elsewhere, and the versions behind them.</summary>
    private static bool IsOwnInstall(string? path) =>
        path is not null && (IsIn(path, ".codex", "packages", "standalone") || IsIn(path, "Programs", "OpenAI", "Codex") || IsIn(path, ".local", "bin"));

    /// <summary>The installer's prompts take their defaults, as when Deventry installs Codex.</summary>
    private static Dictionary<string, string?> Variables(IReadOnlyDictionary<string, string?>? variables) =>
        new(variables ?? new Dictionary<string, string?>()) { ["CODEX_NON_INTERACTIVE"] = "1" };
}
