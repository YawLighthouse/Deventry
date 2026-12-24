using Deventry.Core.Agents;
using Deventry.Core.Diffs;

namespace Deventry.Core.Tests.Agents;

/// <summary>Homebrew and WinGet as several agents' updates use them (DESIGN.md §12).</summary>
public sealed class PackageManagersTests
{
    [Theory]
    [InlineData("/opt/homebrew/Caskroom/codex/0.179.0/codex", "/opt/homebrew", "codex", true)]
    [InlineData("/home/linuxbrew/.linuxbrew/Cellar/copilot-cli/1.0.129/bin/copilot", "/home/linuxbrew/.linuxbrew", "copilot-cli", false)]
    public void Finds_the_homebrew_package_a_program_is_in(string path, string prefix, string name, bool isCask)
    {
        Assert.Equal(new HomebrewPackage(prefix, name, isCask), PackageManagers.FindHomebrewPackage(null, path));
    }

    [Theory]
    [InlineData("/opt/homebrew/Cellar/node/25.2.1/lib/node_modules/@openai/codex/bin/codex.js")]
    [InlineData("/usr/local/Cellar/node@22/22.21.1/lib/node_modules/@github/copilot/index.js")]
    public void What_npm_installed_in_Homebrews_Node_isnt_the_Node_package(string path)
    {
        Assert.Null(PackageManagers.FindHomebrewPackage(path));
    }

    [Fact]
    public void A_formula_made_from_an_npm_package_is_Homebrews()
    {
        Assert.Equal(new HomebrewPackage("/opt/homebrew", "codex", IsCask: false),
            PackageManagers.FindHomebrewPackage("/opt/homebrew/Cellar/codex/0.179.0/libexec/lib/node_modules/@openai/codex/bin/codex.js"));
    }

    [Fact]
    public void A_program_outside_homebrew_is_in_no_package()
    {
        Assert.Null(PackageManagers.FindHomebrewPackage("/usr/local/bin/codex", null));
    }

    [Fact]
    public void Uses_the_brew_beside_the_package_before_the_one_on_path()
    {
        var probe = new Probe(["/opt/homebrew/bin/brew", "/usr/bin/brew"], onPath: "/usr/bin/brew");

        Assert.Equal("/opt/homebrew/bin/brew", PackageManagers.FindBrew("/opt/homebrew", probe));
        Assert.Equal("/usr/bin/brew", PackageManagers.FindBrew("/elsewhere", probe));
        Assert.Null(PackageManagers.FindBrew(null, new Probe([])));
    }

    [Fact]
    public void Upgrades_and_asks_about_a_cask_or_a_formula()
    {
        var cask = new HomebrewPackage("/opt/homebrew", "codex", IsCask: true);
        var formula = new HomebrewPackage("/opt/homebrew", "copilot-cli", IsCask: false);

        Assert.Equal(["upgrade", "--cask", "codex"], PackageManagers.BrewUpgrade("brew", cask).Arguments);
        Assert.Equal(["upgrade", "--formula", "copilot-cli"], PackageManagers.BrewUpgrade("brew", formula).Arguments);
        Assert.Equal(["outdated", "--cask", "--greedy", "--json=v2", "codex"], PackageManagers.BrewOutdated("brew", cask).Arguments);
        Assert.Equal(["outdated", "--formula", "--json=v2", "copilot-cli"], PackageManagers.BrewOutdated("brew", formula).Arguments);
    }

    [Theory]
    [InlineData("""{"formulae":[],"casks":[{"name":"codex","installed_versions":["0.179.0"],"current_version":"0.180.0"}]}""", "0.180.0")]
    [InlineData("""{"formulae":[{"name":"copilot-cli","current_version":"1.0.130"}],"casks":[]}""", null)]
    [InlineData("""{"formulae":[],"casks":[]}""", null)]
    [InlineData("", null)]
    public void Reads_a_newer_version_from_brew_outdated(string json, string? expected)
    {
        Assert.Equal(expected is null ? null : Version.Parse(expected), PackageManagers.ParseBrewOutdated(json, "codex"));
    }

    [Fact]
    public void Reads_a_newer_version_from_winget_list()
    {
        const string output = """
            Name                Id             Version Available Source
            ---------------------------------------------------------------
            GitHub Copilot CLI  GitHub.Copilot 1.0.129 1.0.130   winget
            1 upgrades available.
            """;

        Assert.Equal(new Version(1, 0, 130), PackageManagers.ParseWinGetList(output, "GitHub.Copilot"));
        var installed = new Version(1, 0, 129);
        Assert.Equal(installed, PackageManagers.ParseWinGetList("No installed package found matching input criteria.", "GitHub.Copilot", installed));
        Assert.Null(PackageManagers.ParseWinGetList("Failed when opening source", "GitHub.Copilot", installed));
    }

    [Fact]
    public void Upgrading_with_winget_names_the_package_exactly_and_accepts_its_agreements()
    {
        Assert.Equal(["upgrade", "--id", "GitHub.Copilot", "--exact", "--accept-source-agreements", "--accept-package-agreements"],
            PackageManagers.WinGetUpgrade("winget.exe", "GitHub.Copilot").Arguments);
    }

    private sealed class Probe(string[] files, string? onPath = null) : IFileProbe
    {
        public bool FileExists(string path) => files.Contains(path);

        public string? FindOnPath(string fileName) => fileName == "brew" ? onPath : null;

        public string ExpandEnvironmentVariables(string path) => path;
    }
}