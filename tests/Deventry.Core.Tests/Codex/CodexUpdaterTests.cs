using Deventry.Agents.Codex;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;
using Deventry.Core.ProjectTools;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Codex;

/// <summary>Codex's updates, by how it was installed (DESIGN.md §12): what Update now runs, and where the newest version comes from.</summary>
public sealed class CodexUpdaterTests : IDisposable
{
    private const string LatestRelease = "https://api.github.com/repos/openai/codex/releases/latest";
    private readonly FakeHttpHandler _feed = new();
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Its_own_install_runs_the_installer_again_once_the_feed_has_a_newer_version()
    {
        var launcher = Answering(version: "codex-cli 0.179.0");
        _feed.OnJson(LatestRelease, """{"tag_name":"rust-v0.180.0","draft":false,"prerelease":false,"assets":[]}""");
        var updater = new CodexUpdater(@"C:\Users\me\AppData\Local\Programs\OpenAI\Codex\bin\codex.exe", Context(launcher), os: ToolOS.Windows)
        {
            Files = new Probe(),
        };

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Null(check.Error);
        Assert.Equal((new Version(0, 179, 0), new Version(0, 180, 0)), (check.InstalledVersion, check.AvailableVersion));
        Assert.Equal("Codex's installer", check.Plan.Method);
        Assert.True(check.Plan.CanRun);
        Assert.False(check.Plan.NeedsAgentStopped);
        var request = Assert.Single(_feed.Requests);
        Assert.Equal(LatestRelease, request.RequestUri!.AbsoluteUri);
        Assert.Equal("Deventry/1.0.0", request.Headers.UserAgent.ToString());
        Assert.Equal("application/vnd.github+json", Assert.Single(request.Headers.Accept).MediaType);
        Assert.Equal("2022-11-28", Assert.Single(request.Headers.GetValues("X-GitHub-Api-Version")));
        Assert.All(launcher.Started, s => Assert.Equal("1", s.Environment!["CODEX_NON_INTERACTIVE"]));
    }

    [Fact]
    public async Task Up_to_date_offers_no_update()
    {
        _feed.OnJson(LatestRelease, """{"tag_name":"rust-v0.180.0"}""");
        var updater = new CodexUpdater("/home/me/.local/bin/codex", Context(Answering(version: "codex-cli 0.180.0")), os: ToolOS.Linux)
        {
            Files = new Probe(),
        };

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.True(check.KnowsLatest);
        Assert.Null(check.AvailableVersion);
    }

    [Theory]
    [InlineData("""{"tag_name":"rust-v0.180.0","draft":true}""")]
    [InlineData("""{"tag_name":"rust-v0.180.0","prerelease":true}""")]
    [InlineData("""{"tag_name":"rust-v0.180.0-alpha.1"}""")]
    [InlineData("""{"tag_name":"rust-v0.180"}""")]
    [InlineData("""{"tag_name":"rust-v0.180.0.1"}""")]
    [InlineData("""{"tag_name":"rust-v+0.180.0"}""")]
    [InlineData("""{"tag_name":"other-v0.180.0"}""")]
    [InlineData("""{"tag_name":180}""")]
    [InlineData("""{"name":"0.180.0"}""")]
    [InlineData("not json")]
    [InlineData(null)]
    public async Task Without_a_stable_GitHub_release_the_newest_version_is_unknown(string? json)
    {
        if (json is not null)
        {
            _feed.OnJson(LatestRelease, json);
        }
        var updater = new CodexUpdater("/home/me/.local/bin/codex", Context(Answering("codex-cli 0.179.0")), os: ToolOS.Linux);

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.False(check.KnowsLatest);
        Assert.Null(check.AvailableVersion);
        Assert.Equal(LatestRelease, Assert.Single(_feed.Requests).RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Homebrew_says_whats_newest_and_upgrades_the_cask()
    {
        var launcher = Answering(version: "codex-cli 0.179.0", other: spec => spec.Arguments is ["outdated", ..]
            ? new ProcessResult(1, """{"formulae":[],"casks":[{"name":"codex","current_version":"0.180.0"}]}""", "")
            : null);
        var updater = new CodexUpdater("/opt/homebrew/Caskroom/codex/0.179.0/codex", Context(launcher), os: ToolOS.MacOS)
        {
            Files = new Probe("/opt/homebrew/bin/brew"),
        };

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new Version(0, 180, 0), check.AvailableVersion);
        Assert.Equal("Homebrew (codex)", check.Plan.Method);
        Assert.Equal(["upgrade", "--cask", "codex"], check.Plan.Command!.Arguments);
        Assert.Equal("/opt/homebrew/bin/brew", check.Plan.Command.FileName);
        Assert.Empty(_feed.Requests);
    }

    [Theory]
    [InlineData("""{"formulae":[],"casks":[]}""", true)]
    [InlineData("""{"casks":[{"name":"codex"}]}""", false)]
    [InlineData("Error: no formula found", false)]
    public async Task Only_a_valid_empty_Homebrew_answer_means_Codex_is_current(string output, bool current)
    {
        var launcher = Answering("codex-cli 0.179.0", spec => spec.Arguments is ["outdated", ..]
            ? new ProcessResult(current ? 0 : 1, output, "")
            : null);
        var updater = new CodexUpdater("/opt/homebrew/Caskroom/codex/0.179.0/codex", Context(launcher), os: ToolOS.MacOS)
        {
            Files = new Probe("/opt/homebrew/bin/brew"),
        };

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(current, check.KnowsLatest);
        Assert.Null(check.AvailableVersion);
    }

    [Fact]
    public async Task An_npm_install_checks_GitHub_but_shows_the_npm_command_to_run()
    {
        _feed.OnJson(LatestRelease, """{"tag_name":"rust-v0.180.0"}""");
        var updater = new CodexUpdater("/usr/lib/node_modules/@openai/codex/bin/codex.js", Context(Answering(version: "codex-cli 0.179.0")), os: ToolOS.Linux)
        {
            Files = new Probe(),
        };

        var check = await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.False(check.Plan.CanRun);
        Assert.Equal(CodexUpdater.NpmCommand, check.Plan.ManualCommand);
        Assert.Equal(new Version(0, 180, 0), check.AvailableVersion);
        Assert.Single(_feed.Requests);
    }

    [Fact]
    public async Task Update_runs_the_plans_command_and_reads_the_new_version()
    {
        var updated = false;
        var launcher = Answering(version: () => updated ? "codex-cli 0.180.0" : "codex-cli 0.179.0", other: spec =>
        {
            if (spec.Arguments is ["upgrade", ..])
            {
                updated = true;
                return new ProcessResult(0, "==> Upgrading codex", "");
            }
            return null;
        });
        var updater = new CodexUpdater("/opt/homebrew/Caskroom/codex/0.179.0/codex", Context(launcher), os: ToolOS.MacOS) { Files = new Probe("/opt/homebrew/bin/brew") };
        var plan = new AgentUpdatePlan("Homebrew (codex)", new ProcessStartSpec("/opt/homebrew/bin/brew", ["upgrade", "--cask", "codex"]));
        var lines = new List<string>();

        var result = await updater.UpdateAsync(plan, line => { lock (lines) { lines.Add(line); } }, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(new Version(0, 180, 0), result.Version);
        Assert.Equal("Codex 0.180.0 is installed.", result.Message);
        Assert.Contains("==> Upgrading codex", lines);
    }

    private static FakeProcessLauncher Answering(string version, Func<ProcessStartSpec, ProcessResult?>? other = null) => Answering(() => version, other);

    private static FakeProcessLauncher Answering(Func<string> version, Func<ProcessStartSpec, ProcessResult?>? other = null) => new()
    {
        Respond = spec => spec.Arguments is ["--version"] ? new ProcessResult(0, version(), "") : other?.Invoke(spec) ?? new ProcessResult(1, "", "unexpected"),
    };

    private AgentContext Context(IProcessLauncher launcher) => new()
    {
        Launcher = launcher,
        Http = new HttpClient(_feed),
        UserAgent = "Deventry/1.0.0",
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

        public string ExpandEnvironmentVariables(string path) => path;
    }
}