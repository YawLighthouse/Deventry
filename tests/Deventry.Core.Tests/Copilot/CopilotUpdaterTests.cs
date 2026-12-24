using Deventry.Agents.Copilot;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Copilot;

/// <summary>
/// GitHub Copilot CLI's updates, by how it was installed (DESIGN.md §12): what Update now runs, and where the newest
/// version comes from. Homebrew and WinGet update their own copies.
/// </summary>
public sealed class CopilotUpdaterTests : IDisposable
{
    private const string WinGetPath = @"C:\Users\me\AppData\Local\Microsoft\WindowsApps\winget.exe";
    private const string DistTags = "https://registry.npmjs.org/-/package/@github/copilot/dist-tags";

    private readonly FakeHttpHandler _feed = new();
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task WinGet_says_whats_newest_and_its_upgrade_waits_for_the_tabs_to_stop()
    {
        var launcher = Answering("1.0.129", spec => spec.Arguments is ["list", ..]
            ? new ProcessResult(0, "Name Id Version Available Source\nGitHub Copilot CLI GitHub.Copilot 1.0.129 1.0.130 winget", "")
            : null);
        var updater = Updater(@"C:\Users\me\AppData\Local\GitHubCopilotCLI\copilot.exe", launcher, new Probe(WinGetPath));

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal((new Version(1, 0, 129), new Version(1, 0, 130)), (check.InstalledVersion, check.AvailableVersion));
        Assert.Equal("WinGet", check.Plan.Method);
        Assert.True(check.Plan.NeedsAgentStopped);
        Assert.Equal(WinGetPath, check.Plan.Command!.FileName);
        Assert.Equal(["upgrade", "--id", "GitHub.Copilot"], check.Plan.Command.Arguments.Take(3));
        Assert.Empty(_feed.Requests);
    }

    [Theory]
    [InlineData(unchecked((int)0x8A150014), true)]
    [InlineData(1, false)]
    public async Task WinGet_says_nothing_is_newer_in_any_language(int exitCode, bool current)
    {
        var launcher = Answering("1.0.129", spec => spec.Arguments is ["list", ..]
            ? new ProcessResult(exitCode, "Es wurde kein installiertes Paket gefunden, das den Eingabekriterien entspricht.", "")
            : null);
        var updater = Updater(@"C:\Users\me\AppData\Local\GitHubCopilotCLI\copilot.exe", launcher, new Probe(WinGetPath));

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(current, check.KnowsLatest);
        Assert.Null(check.AvailableVersion);
    }

    [Fact]
    public async Task WinGet_out_of_reach_shows_the_command_and_asks_the_feed()
    {
        _feed.OnJson(DistTags, """{"latest":"1.0.130"}""");
        var updater = Updater(@"C:\Users\me\AppData\Local\GitHubCopilotCLI\copilot.exe", Answering("1.0.129"), new Probe());

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.False(check.Plan.CanRun);
        Assert.Equal("winget upgrade --id GitHub.Copilot", check.Plan.ManualCommand);
        Assert.Equal(new Version(1, 0, 130), check.AvailableVersion);
    }

    [Theory]
    [InlineData("/usr/local/lib/node_modules/@github/copilot/index.js", "npm (global)")]
    [InlineData("/home/me/.local/bin/copilot", "Its installer")]
    [InlineData("/usr/local/bin/copilot", "Its installer")]
    public async Task Npm_and_the_install_script_offer_copilot_update(string path, string method)
    {
        _feed.OnJson(DistTags, """{"latest":"1.0.130"}""");
        var updater = Updater(path, Answering("1.0.129"), new Probe());

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(method, check.Plan.Method);
        Assert.Equal(path, check.Plan.Command!.FileName);
        Assert.Equal(["update"], check.Plan.Command.Arguments);
        Assert.Equal(new Version(1, 0, 130), check.AvailableVersion);
        Assert.Single(_feed.Requests);
    }

    [Fact]
    public async Task A_prerelease_newer_than_the_feeds_latest_is_up_to_date()
    {
        _feed.OnJson(DistTags, """{"latest":"1.0.129"}""");
        var updater = Updater("/home/me/.local/bin/copilot", Answering("1.0.130-4"), new Probe());

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new Version(1, 0, 130), check.InstalledVersion);
        Assert.True(check.KnowsLatest);
        Assert.Null(check.AvailableVersion);
    }

    [Fact]
    public async Task Its_checks_never_turn_its_own_updates_back_on()
    {
        var launcher = Answering("1.0.129");
        var updater = Updater("/home/me/.local/bin/copilot", launcher, new Probe());

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.False(check.KnowsLatest);
        var version = Assert.Single(launcher.Started);
        Assert.Equal(["--version"], version.Arguments);
        Assert.Equal("false", version.Environment![CopilotArguments.NoAutoUpdate]);
    }

    private static FakeProcessLauncher Answering(string version, Func<ProcessStartSpec, ProcessResult?>? other = null) => new()
    {
        Respond = spec => spec.Arguments is ["--version"] ? new ProcessResult(0, version, "") : other?.Invoke(spec) ?? new ProcessResult(1, "", "unexpected"),
    };

    private AgentProgramUpdater Updater(string path, IProcessLauncher launcher, IFileProbe? files = null) =>
        new(CopilotUpdates.Program, path, _temp.Path, launcher, TimeProvider.System, environmentOverrides: CopilotUpdates.Variables,
            releases: new AgentReleaseFeed(new HttpClient(_feed), "Deventry/1.0.0", TimeProvider.System)) { Files = files ?? new Probe() };

    private sealed class Probe(params string[] files) : IFileProbe
    {
        public bool FileExists(string path) => files.Contains(path);

        public string? FindOnPath(string fileName) => null;

        public string ExpandEnvironmentVariables(string path) => path.Replace("%LOCALAPPDATA%", @"C:\Users\me\AppData\Local", StringComparison.Ordinal);
    }
}