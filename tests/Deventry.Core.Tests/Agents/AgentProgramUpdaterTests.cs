using System.Globalization;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Agents;

/// <summary>Codex's and GitHub Copilot CLI's updates (DESIGN.md §12, "Each agent's updates"): their plans, checking, updating.</summary>
public class AgentProgramUpdaterTests
{
    private const string CodexTags = "https://registry.npmjs.org/-/package/@openai/codex/dist-tags";
    private const string CopilotTags = "https://registry.npmjs.org/-/package/@github/copilot/dist-tags";

    // ---- How each was installed ----------------------------------------------------------------------------------------

    [Fact]
    public void Codex_from_its_installer_updates_itself()
    {
        var plan = CodexUpdates.PlanFor("/home/me/.local/bin/codex", null, new Probe());

        Assert.Equal((AgentUpdateKind.SelfUpdate, "Codex's installer"), (plan.Kind, plan.Method));
        Assert.Equal(["update"], plan.Command!.Arguments);
        Assert.Equal("codex update", plan.CommandText);
    }

    [Fact]
    public void Codex_from_npm_shows_the_command_to_run()
    {
        // Deventry starts the program inside npm's package, which codex update may not know as npm's.
        var plan = CodexUpdates.PlanFor(@"C:\Users\me\AppData\Roaming\npm\node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc\bin\codex.exe", null, new Probe());

        Assert.Equal((AgentUpdateKind.Manual, "npm (global)", "npm install -g @openai/codex@latest"), (plan.Kind, plan.Method, plan.CommandText));
        Assert.False(plan.CanRun);
    }

    [Theory]
    [InlineData("/usr/local/bin/codex", "/usr/local/lib/node_modules/@openai/codex/bin/codex.js", AgentUpdateKind.Manual)]
    [InlineData("/usr/bin/codex", "/home/me/.codex/packages/standalone/0.170.0/codex", AgentUpdateKind.SelfUpdate)]
    public void A_link_can_identify_the_installer(string path, string? resolved, AgentUpdateKind kind)
    {
        var plan = CodexUpdates.PlanFor(path, resolved, new Probe());

        Assert.Equal(kind, plan.Kind);
        Assert.Equal(kind == AgentUpdateKind.SelfUpdate, plan.CanRun);
    }

    /// <summary>A folder of the user's own, a <c>CODEX_HOME</c> somewhere else, or a Linux package's: the program works out its own install.</summary>
    [Theory]
    [InlineData("/usr/bin/{0}")]
    [InlineData("/opt/tools/{0}")]
    [InlineData("/srv/agents/packages/standalone/releases/1.0.0/{0}")]
    [InlineData(@"D:\Tools\{0}.exe")]
    public void A_program_from_anywhere_else_is_asked_to_update_itself(string path)
    {
        foreach (var plan in new[] { CodexUpdates.PlanFor(string.Format(CultureInfo.InvariantCulture, path, "codex"), null, new Probe("brew", "winget.exe")),
            CopilotUpdates.PlanFor(string.Format(CultureInfo.InvariantCulture, path, "copilot"), null, new Probe("brew", "winget.exe")) })
        {
            Assert.Equal((AgentUpdateKind.SelfUpdate, "Unknown"), (plan.Kind, plan.Method));
            Assert.Equal(["update"], plan.Command!.Arguments);
            Assert.False(plan.NeedsAgentStopped);
        }
    }

    [Theory]
    [InlineData("/opt/homebrew/Caskroom/codex/0.170.0/codex-aarch64-apple-darwin", "--cask")]
    [InlineData("/home/linuxbrew/.linuxbrew/Cellar/codex/0.170.0/bin/codex", "--formula")]
    public void Codex_from_Homebrew_upgrades_with_brew(string resolved, string type)
    {
        var plan = CodexUpdates.PlanFor("/opt/homebrew/bin/codex", resolved, new Probe("brew"));
        var withoutBrew = CodexUpdates.PlanFor("/opt/homebrew/bin/codex", resolved, new Probe());

        Assert.Equal(AgentUpdateKind.Homebrew, plan.Kind);
        Assert.Equal(["upgrade", type, "codex"], plan.Command!.Arguments);
        Assert.Equal(type, plan.Check!.Arguments[1]);
        Assert.Equal((AgentUpdateKind.Manual, "brew upgrade codex"), (withoutBrew.Kind, withoutBrew.CommandText));
    }

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Roaming\npm\node_modules\@github\copilot\copilot.exe", AgentUpdateKind.SelfUpdate, "npm (global)")]
    [InlineData("/opt/homebrew/Caskroom/copilot-cli/1.0.128/copilot", AgentUpdateKind.Homebrew, "Homebrew (copilot-cli)")]
    [InlineData(@"C:\Users\me\AppData\Local\Microsoft\WinGet\Packages\GitHub.Copilot_x\copilot.exe", AgentUpdateKind.WinGet, "WinGet")]
    [InlineData(@"C:\Program Files\WinGet\Links\copilot.exe", AgentUpdateKind.WinGet, "WinGet")]
    [InlineData("/home/me/.local/bin/copilot", AgentUpdateKind.SelfUpdate, "Its installer")]
    public void Copilot_updates_through_its_package_manager_or_itself(string path, AgentUpdateKind kind, string method)
    {
        var plan = CopilotUpdates.PlanFor(path, null, new Probe("brew", "winget.exe"));

        Assert.Equal((kind, method), (plan.Kind, plan.Method));
        Assert.Equal(kind == AgentUpdateKind.SelfUpdate ? "update" : "upgrade", plan.Command!.Arguments[0]);
        Assert.Equal(kind == AgentUpdateKind.WinGet, plan.NeedsAgentStopped);
    }

    [Theory]
    [InlineData("""{"formulae":[{"name":"codex","installed_versions":["0.170.0"],"current_version":"0.179.0_1"}],"casks":[]}""", "0.179.0")]
    [InlineData("""{"formulae":[],"casks":[{"name":"codex","installed_versions":["0.170.0"],"current_version":"0.179.0"}]}""", "0.179.0")]
    [InlineData("""{"formulae":[],"casks":[]}""", null)]
    [InlineData("""{"formulae":[],"casks":[{"name":"claude-code","current_version":"2.1.354"}]}""", null)]
    [InlineData("not json", null)]
    public void Reads_what_Homebrew_has(string json, string? expected)
    {
        Assert.Equal(expected is null ? null : Version.Parse(expected), PackageManagers.ParseBrewOutdated(json, "codex"));
    }

    // ---- Checking and updating -----------------------------------------------------------------------------------------

    [Fact]
    public async Task Codex_hears_of_npms_newest_and_updates_itself()
    {
        using var temp = new TempFolder();
        var updated = false;
        var launcher = new FakeProcessLauncher
        {
            Respond = spec => spec.Arguments switch
            {
                ["--version"] => new ProcessResult(0, updated ? "codex-cli 0.179.0" : "codex-cli 0.170.0", ""),
                ["update"] => Update(),
                _ => new ProcessResult(1, "", "unexpected"),
            },
        };
        var npm = new FakeHttpHandler().OnJson(CodexTags, """{"latest":"0.179.0"}""");
        using var http = new HttpClient(npm);
        var updater = new AgentProgramUpdater(CodexUpdates.Program, "/home/me/.local/bin/codex", temp.Path, launcher, new FakeTimeProvider(),
            environmentOverrides: CodexUpdates.Variables, releases: new AgentReleaseFeed(http, "Deventry", new FakeTimeProvider()));
        var lines = new List<string>();

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);
        var result = await updater.UpdateAsync(check.Plan, line => { lock (lines) { lines.Add(line); } }, TestContext.Current.CancellationToken);

        Assert.Null(check.Error);
        Assert.Equal((new Version(0, 170, 0), new Version(0, 179, 0)), (check.InstalledVersion, check.AvailableVersion));
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(new Version(0, 179, 0), result.Version);
        Assert.Equal("Codex 0.179.0 is installed.", result.Message);
        Assert.Contains("Updated Codex to 0.179.0", lines);
        // Its installer's prompts take their defaults, as Install Codex's do; every command runs in Deventry's own folder.
        Assert.All(launcher.Started, s => Assert.Equal("1", s.Environment!["CODEX_NON_INTERACTIVE"]));
        Assert.All(launcher.Started, s => Assert.Equal(temp.Path, s.WorkingDirectory));

        ProcessResult Update()
        {
            updated = true;
            return new ProcessResult(0, "Updated Codex to 0.179.0", "");
        }
    }

    [Fact]
    public async Task A_copy_from_somewhere_else_says_a_newer_version_is_out_and_why_it_couldnt_install_it()
    {
        using var temp = new TempFolder();
        var launcher = new FakeProcessLauncher
        {
            Respond = spec => spec.Arguments switch
            {
                ["--version"] => new ProcessResult(0, "codex-cli 0.170.0", ""),
                // What codex update says of an install it doesn't know, which it leaves alone.
                ["update"] => new ProcessResult(1, "", "Error: Could not detect the Codex installation method. Please update manually: https://developers.openai.com/codex/cli/"),
                _ => new ProcessResult(1, "", "unexpected"),
            },
        };
        using var http = new HttpClient(new FakeHttpHandler().OnJson(CodexTags, """{"latest":"0.179.0"}"""));
        var updater = new AgentProgramUpdater(CodexUpdates.Program, "/home/me/tools/codex", temp.Path, launcher, new FakeTimeProvider(),
            releases: new AgentReleaseFeed(http, "Deventry", new FakeTimeProvider()));

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        var result = await updater.UpdateAsync(check.Plan, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(new Version(0, 179, 0), check.AvailableVersion);
        Assert.False(result.Succeeded);
        Assert.Contains("Please update manually", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Copilot_reads_its_version_and_says_why_an_update_failed()
    {
        using var temp = new TempFolder();
        var launcher = new FakeProcessLauncher
        {
            Respond = spec => spec.Arguments switch
            {
                // Its version can come on its error output.
                ["--version"] => new ProcessResult(0, "", "GitHub Copilot CLI 1.0.128.\nRun 'copilot update' to check for updates."),
                ["update"] => new ProcessResult(1, "Checking for updates...", "Error: couldn't reach GitHub"),
                _ => new ProcessResult(1, "", "unexpected"),
            },
        };
        var npm = new FakeHttpHandler().OnJson(CopilotTags, """{"latest":"1.0.129","prerelease":"1.0.130-2"}""");
        using var http = new HttpClient(npm);
        var updater = new AgentProgramUpdater(CopilotUpdates.Program, "/home/me/.local/bin/copilot", temp.Path, launcher, new FakeTimeProvider(),
            environmentOverrides: CopilotUpdates.Variables, releases: new AgentReleaseFeed(http, "Deventry", new FakeTimeProvider()));

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);
        var result = await updater.UpdateAsync(check.Plan, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((new Version(1, 0, 128), new Version(1, 0, 129)), (check.InstalledVersion, check.AvailableVersion));
        Assert.False(result.Succeeded);
        Assert.Contains("couldn't reach GitHub", result.Message);
        // No update of its own: this one is Deventry's, and the version is what Deventry's tabs run.
        Assert.All(launcher.Started, s => Assert.Equal("false", s.Environment!["COPILOT_AUTO_UPDATE"]));
    }

    [Fact]
    public async Task Homebrews_newest_is_asked_of_Homebrew_not_npm()
    {
        using var temp = new TempFolder();
        var launcher = new FakeProcessLauncher
        {
            Respond = spec => spec.Arguments switch
            {
                ["--version"] => new ProcessResult(0, "codex-cli 0.170.0", ""),
                ["outdated", ..] => new ProcessResult(0, """{"formulae":[],"casks":[{"name":"codex","current_version":"0.175.0"}]}""", ""),
                _ => new ProcessResult(1, "", "unexpected"),
            },
        };
        var npm = new FakeHttpHandler().OnJson(CodexTags, """{"latest":"0.179.0"}""");
        using var http = new HttpClient(npm);
        var program = CodexUpdates.Program with
        {
            PlanFor = (path, _, _) => CodexUpdates.PlanFor(path, "/opt/homebrew/Caskroom/codex/0.170.0/codex", new Probe("brew")),
        };
        var updater = new AgentProgramUpdater(program, "/opt/homebrew/bin/codex", temp.Path, launcher, new FakeTimeProvider(),
            releases: new AgentReleaseFeed(http, "Deventry", new FakeTimeProvider()));

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new Version(0, 175, 0), check.AvailableVersion);
        Assert.Empty(npm.Requests);
    }

    [Fact]
    public async Task A_version_it_cant_read_is_reported_beside_whats_out()
    {
        using var temp = new TempFolder();
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(1, "", "Failed to load 0.170.0") };
        var npm = new FakeHttpHandler().OnJson(CodexTags, """{"latest":"0.179.0"}""");
        using var http = new HttpClient(npm);
        var updater = new AgentProgramUpdater(CodexUpdates.Program, "/home/me/.local/bin/codex", temp.Path, launcher, new FakeTimeProvider(),
            releases: new AgentReleaseFeed(http, "Deventry", new FakeTimeProvider()));

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Null(check.InstalledVersion);
        Assert.NotNull(check.Error);
        Assert.Equal(new Version(0, 179, 0), check.LatestVersion);
        Assert.Null(check.AvailableVersion);
    }

    private sealed class Probe(params string[] programs) : IFileProbe
    {
        public bool FileExists(string path) => false;

        public string? FindOnPath(string fileName) => programs.Contains(fileName) ? fileName : null;

        public string ExpandEnvironmentVariables(string path) => path;
    }
}
