using Deventry.Agents.Copilot;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;
using Deventry.Core.ProjectTools;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Copilot;

/// <summary>
/// GitHub Copilot CLI's updates, by how it was installed (DESIGN.md §12): what Update now runs, and where the newest
/// version comes from. Never <c>copilot update</c>, which a <c>copilot</c> started as Deventry starts it ignores.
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
        var updater = new CopilotUpdater(@"C:\Users\me\AppData\Local\GitHubCopilotCLI\copilot.exe", Context(launcher), ToolOS.Windows)
        {
            Files = new Probe(WinGetPath),
        };

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal((new Version(1, 0, 129), new Version(1, 0, 130)), (check.InstalledVersion, check.AvailableVersion));
        Assert.Equal("WinGet", check.Plan.Method);
        Assert.True(check.Plan.NeedsAgentStopped);
        Assert.Equal(WinGetPath, check.Plan.Command!.FileName);
        Assert.Equal(["upgrade", "--id", "GitHub.Copilot"], check.Plan.Command.Arguments.Take(3));
        Assert.Empty(_feed.Requests);
    }

    [Fact]
    public async Task WinGet_out_of_reach_shows_the_command_and_asks_the_feed()
    {
        _feed.OnJson(DistTags, """{"latest":"1.0.130"}""");
        var updater = new CopilotUpdater(@"C:\Users\me\AppData\Local\GitHubCopilotCLI\copilot.exe", Context(Answering("1.0.129")), ToolOS.Windows)
        {
            Files = new Probe(),
        };

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.False(check.Plan.CanRun);
        Assert.Equal("winget upgrade --id GitHub.Copilot", check.Plan.ManualCommand);
        Assert.Equal(new Version(1, 0, 130), check.AvailableVersion);
    }

    [Theory]
    [InlineData("/usr/local/lib/node_modules/@github/copilot/index.js", "npm", CopilotUpdater.NpmCommand)]
    [InlineData("/home/me/.local/bin/copilot", "Install script", CopilotUpdater.ScriptCommand)]
    public async Task Npm_and_the_install_script_show_the_command_to_run(string path, string method, string command)
    {
        _feed.OnJson(DistTags, """{"latest":"1.0.130"}""");
        var updater = new CopilotUpdater(path, Context(Answering("1.0.129")), ToolOS.Linux)
        {
            Files = new Probe(),
        };

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(method, check.Plan.Method);
        Assert.Equal(command, check.Plan.ManualCommand);
        Assert.Equal(new Version(1, 0, 130), check.AvailableVersion);
        Assert.Single(_feed.Requests);
    }

    [Fact]
    public async Task A_prerelease_newer_than_the_feeds_latest_is_up_to_date()
    {
        _feed.OnJson(DistTags, """{"latest":"1.0.129"}""");
        var updater = new CopilotUpdater("/home/me/.local/bin/copilot", Context(Answering("1.0.130-4")), ToolOS.Linux)
        {
            Files = new Probe(),
        };

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new Version(1, 0, 130), check.InstalledVersion);
        Assert.True(check.KnowsLatest);
        Assert.Null(check.AvailableVersion);
    }

    [Fact]
    public async Task Its_checks_never_turn_its_own_updates_back_on()
    {
        var launcher = Answering("1.0.129");
        var updater = new CopilotUpdater("/home/me/.local/bin/copilot", Context(launcher), ToolOS.Linux)
        {
            Files = new Probe(),
        };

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

    private AgentContext Context(IProcessLauncher launcher) => new()
    {
        Launcher = launcher,
        Http = new HttpClient(_feed),
        Time = TimeProvider.System,
        Loggers = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
        Paths = new AppPaths(_temp.Path, _temp.Path),
        Settings = () => new AgentsSettings(),
        State = () => new AgentsState(),
        SaveState = () => { },
        Post = action => action(),
    };

    private sealed class Probe(params string[] files) : IFileProbe
    {
        public bool FileExists(string path) => files.Contains(path);

        public string? FindOnPath(string fileName) => null;

        public string ExpandEnvironmentVariables(string path) => path.Replace("%LOCALAPPDATA%", @"C:\Users\me\AppData\Local", StringComparison.Ordinal);
    }
}