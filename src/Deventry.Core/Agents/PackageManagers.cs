using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Deventry.Core.Diffs;
using Deventry.Core.Json;
using Deventry.Core.Processes;

namespace Deventry.Core.Agents;

/// <summary>
/// Homebrew and WinGet, which install several agents' CLIs (DESIGN.md §12, the install method table): finding them, the
/// commands that upgrade a package and ask whether a newer one is out, and reading what they print.
/// </summary>
public static partial class PackageManagers
{
    /// <summary>Check both the launcher and the file it points at: either can identify the installation.</summary>
    public static bool IsIn(string program, string? resolved, string folder) =>
        program.Replace('\\', '/').Contains(folder, StringComparison.OrdinalIgnoreCase)
        || resolved?.Replace('\\', '/').Contains(folder, StringComparison.OrdinalIgnoreCase) == true;

    public static AgentUpdatePlan HomebrewPlan(HomebrewPackage package, IFileProbe probe)
    {
        var method = $"Homebrew ({package.Name})";
        return FindBrew(package.Prefix, probe) is { } brew
            ? new AgentUpdatePlan(AgentUpdateKind.Homebrew, method, BrewUpgrade(brew, package), Check: BrewOutdated(brew, package))
            : new AgentUpdatePlan(AgentUpdateKind.Manual, method, ManualCommand: $"brew upgrade {package.Name}");
    }

    public static AgentUpdatePlan WinGetPlan(string packageId, IFileProbe probe) =>
        FindWinGet(probe) is { } winget
            ? new AgentUpdatePlan(AgentUpdateKind.WinGet, "WinGet", WinGetUpgrade(winget, packageId), Check: WinGetList(winget, packageId))
            : new AgentUpdatePlan(AgentUpdateKind.Manual, "WinGet", ManualCommand: $"winget upgrade --id {packageId}");

    /// <summary>WinGet's exit code when no installed package matches, here one with an upgrade: its words follow Windows' language.</summary>
    private const int WinGetNoMatch = unchecked((int)0x8A150014);

    /// <summary>Read the reply, not whether it failed: brew can fail for an upgrade, and WinGet does for no upgrade.</summary>
    public static Version? ReadCheck(AgentUpdatePlan plan, ProcessResult result, Version? installed) => plan switch
    {
        { Kind: AgentUpdateKind.Homebrew, Check.Arguments: [.., var package] } => ParseBrewOutdated(result.StandardOutput, package, installed),
        { Kind: AgentUpdateKind.WinGet, Check.Arguments: ["list", "--id", var id, ..] } =>
            ParseWinGetList(result.StandardOutput, id, installed) ?? (result.ExitCode == WinGetNoMatch ? installed : null),
        _ => null,
    };

    /// <summary>
    /// <c>brew</c>: beside a Caskroom or Cellar the program is in (<paramref name="homebrewPrefix"/>), then on PATH, then
    /// where Homebrew installs itself.
    /// </summary>
    public static string? FindBrew(string? homebrewPrefix, IFileProbe probe)
    {
        // Homebrew only runs on macOS and Linux, so its paths always use '/'.
        if (homebrewPrefix is not null && $"{homebrewPrefix}/bin/brew" is var beside && probe.FileExists(beside))
        {
            return beside;
        }
        return probe.FindOnPath("brew")
            ?? new[] { "/opt/homebrew/bin/brew", "/usr/local/bin/brew", "/home/linuxbrew/.linuxbrew/bin/brew" }.FirstOrDefault(probe.FileExists);
    }

    /// <summary><c>winget.exe</c>: on PATH, then where Windows puts it.</summary>
    public static string? FindWinGet(IFileProbe probe) =>
        probe.FindOnPath("winget.exe") ?? KnownPath(probe, @"%LOCALAPPDATA%\Microsoft\WindowsApps\winget.exe");

    /// <summary>
    /// The Homebrew package a program is in, from its path or the file its link points at: <c>&lt;prefix&gt;/Caskroom/&lt;cask&gt;/…</c>
    /// or <c>&lt;prefix&gt;/Cellar/&lt;formula&gt;/…</c>. Null when neither is, and for what npm installed in Homebrew's Node
    /// (<c>Cellar/node/&lt;version&gt;/lib/node_modules</c>), which upgrading Node wouldn't update.
    /// </summary>
    public static HomebrewPackage? FindHomebrewPackage(params string?[] paths)
    {
        foreach (var path in paths)
        {
            if (path is not null && HomebrewPattern().Match(path) is { Success: true } match)
            {
                return new HomebrewPackage(match.Groups[1].Value, match.Groups[3].Value, IsCask: match.Groups[2].Value == "Caskroom");
            }
        }
        return null;
    }

    /// <summary>Upgrades a Homebrew package: <c>brew upgrade --cask codex</c>.</summary>
    public static ProcessStartSpec BrewUpgrade(string brew, HomebrewPackage package) =>
        new(brew, ["upgrade", package.IsCask ? "--cask" : "--formula", package.Name]);

    /// <summary>Asks Homebrew whether a newer version of a package is out, as JSON (<see cref="ParseBrewOutdated"/>).</summary>
    public static ProcessStartSpec BrewOutdated(string brew, HomebrewPackage package) =>
        new(brew, package.IsCask ? ["outdated", "--cask", "--greedy", "--json=v2", package.Name] : ["outdated", "--formula", "--json=v2", package.Name]);

    /// <summary>Upgrades a WinGet package. It fails while the program is running: Windows locks a running executable.</summary>
    public static ProcessStartSpec WinGetUpgrade(string winget, string packageId) =>
        new(winget, ["upgrade", "--id", packageId, "--exact", "--accept-source-agreements", "--accept-package-agreements"]);

    /// <summary>Asks WinGet whether a newer version of a package is out (<see cref="ParseWinGetList"/>).</summary>
    public static ProcessStartSpec WinGetList(string winget, string packageId) =>
        new(winget, ["list", "--id", packageId, "--exact", "--upgrade-available", "--accept-source-agreements"]);

    /// <summary>
    /// The newer version in <c>brew outdated --json=v2 &lt;name&gt;</c>, or <paramref name="current"/> for a valid empty
    /// answer. A missing or unreadable answer tells us nothing.
    /// For example <c>{"formulae":[],"casks":[{"name":"codex","current_version":"0.179.0",…}]}</c>.
    /// </summary>
    public static Version? ParseBrewOutdated(string json, string name, Version? current = null)
    {
        try
        {
            if (JsonTree.Parse(json) is JsonObject outdated)
            {
                if (outdated["casks"] is JsonArray { Count: 0 } && outdated["formulae"] is JsonArray { Count: 0 })
                {
                    return current;
                }
                foreach (var list in new[] { outdated["casks"], outdated["formulae"] }.OfType<JsonArray>())
                {
                    foreach (var entry in list.OfType<JsonObject>())
                    {
                        if (Text(entry["name"]) == name && AgentReleaseFeed.TryParseVersion(Text(entry["current_version"]), out var version))
                        {
                            return version;
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    /// <summary>
    /// The available version in <c>winget list --id &lt;id&gt; --upgrade-available</c>: the package's row has its installed
    /// version, then the available one. Only a recognized no-match reply means <paramref name="current"/> is up to date.
    /// </summary>
    public static Version? ParseWinGetList(string output, string packageId, Version? current = null)
    {
        foreach (var line in output.Split('\r', '\n'))
        {
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var id = Array.FindIndex(tokens, t => string.Equals(t, packageId, StringComparison.OrdinalIgnoreCase));
            if (id >= 0 && id + 2 < tokens.Length
                && AgentReleaseFeed.TryParseVersion(tokens[id + 1], out var installed)
                && AgentReleaseFeed.TryParseVersion(tokens[id + 2], out var available)
                && available > installed)
            {
                return available;
            }
        }
        return output.TrimEnd().EndsWith("No installed package found matching input criteria.", StringComparison.Ordinal) ? current : null;
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    private static string? KnownPath(IFileProbe probe, string path) =>
        probe.ExpandEnvironmentVariables(path) is var expanded && !expanded.Contains('%', StringComparison.Ordinal) && probe.FileExists(expanded) ? expanded : null;

    /// <summary>Group 1 is the Homebrew prefix, group 2 <c>Caskroom</c> or <c>Cellar</c>, group 3 the package.</summary>
    [GeneratedRegex(@"^(.*)[/\\](Caskroom|Cellar)[/\\]([^/\\]+)[/\\](?![^/\\]+[/\\]lib[/\\]node_modules[/\\])")]
    private static partial Regex HomebrewPattern();
}

/// <summary>A Homebrew package: a cask or a formula, and the prefix Homebrew is installed in.</summary>
public sealed record HomebrewPackage(string Prefix, string Name, bool IsCask);
