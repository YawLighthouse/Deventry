using Deventry.Core.Agents;
using Deventry.Core.ProjectTools;

namespace Deventry.Agents.Copilot;

/// <summary>
/// GitHub Copilot CLI's updates (DESIGN.md §12), by how it was installed, which its program's path says:
/// <list type="bullet">
/// <item>WinGet (<c>%LOCALAPPDATA%\GitHubCopilotCLI</c>): <c>winget upgrade --id GitHub.Copilot</c>, which can't replace a
/// running <c>copilot.exe</c>, so it waits for the tabs to stop, and WinGet says what's newest;</item>
/// <item>Homebrew: <c>brew upgrade --cask copilot-cli</c>, and Homebrew says what's newest;</item>
/// <item>npm, and its install script (<c>~/.local/bin</c>): the command to run, which Deventry shows rather than runs.</item>
/// </list>
/// Never <c>copilot update</c>: it downloads the new version beside the program, and a <c>copilot</c> started without
/// auto-updates, as Deventry starts it, ignores what it downloaded and runs the version built in. Where no package manager
/// says, npm's release feed names the newest version.
/// </summary>
public sealed class CopilotUpdater(string copilotPath, AgentContext context, ToolOS? os = null)
    : AgentUpdater(copilotPath, context, new Dictionary<string, string?> { [CopilotArguments.NoAutoUpdate] = "false" })
{
    public const string WinGetPackage = "GitHub.Copilot";

    public const string NpmPackage = "@github/copilot";

    public const string NpmCommand = "npm install -g @github/copilot";

    public const string ScriptCommand = "curl -fsSL https://gh.io/copilot-install | bash";

    public const string Changelog = "https://github.com/github/copilot-cli/releases";

    private readonly ToolOS _os = os ?? ToolOSExtensions.Current;

    protected override string Name => "GitHub Copilot CLI";

    public override string? ChangelogUrl => Changelog;

    protected override Task<Version?> LatestOnFeedAsync(CancellationToken cancellationToken) =>
        AgentReleaseFeed.NpmVersionAsync(Context, NpmPackage, "latest", cancellationToken);

    protected override AgentUpdateRoute Route(string? resolvedPath)
    {
        if (_os == ToolOS.Windows && (IsIn(ProgramPath, "GitHubCopilotCLI") || IsIn(ProgramPath, "Microsoft", "WinGet")))
        {
            return PackageManagers.FindWinGet(Probe) is { } winget
                ? new AgentUpdateRoute(new AgentUpdatePlan("WinGet", PackageManagers.WinGetUpgrade(winget, WinGetPackage)) { NeedsAgentStopped = true })
                {
                    Check = PackageManagers.WinGetList(winget, WinGetPackage),
                    ReadCheck = (output, installed) => PackageManagers.ParseWinGetList(output, WinGetPackage, installed),
                }
                : new AgentUpdateRoute(new AgentUpdatePlan("WinGet", ManualCommand: $"winget upgrade --id {WinGetPackage}"));
        }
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
        if (_os != ToolOS.Windows && IsIn(ProgramPath, ".local", "bin"))
        {
            return new AgentUpdateRoute(new AgentUpdatePlan("Install script", ManualCommand: ScriptCommand));
        }
        return new AgentUpdateRoute(new AgentUpdatePlan(AgentUpdatePlan.UnknownMethod, Note: "Update GitHub Copilot CLI the way you installed it."));
    }
}
