using Deventry.Core.Agents;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Agents;

/// <summary>The newest version of an agent's CLI from its release feed (DESIGN.md §12, "Detecting an update").</summary>
public sealed class AgentReleaseFeedTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("latest", "2.1.356")]
    [InlineData("stable", "2.1.352")]
    [InlineData("next", null)]
    public void Reads_a_channels_version(string tag, string? expected)
    {
        var json = """{"stable":"2.1.352","latest":"2.1.356","beta":5}""";

        Assert.Equal(expected is null ? null : Version.Parse(expected), AgentReleaseFeed.ParseDistTag(json, tag));
    }

    [Theory]
    [InlineData("""{"latest":5}""")]
    [InlineData("""{"latest":"soon"}""")]
    [InlineData("""{"latest":"2.1.356-beta.1"}""")]
    [InlineData("""{"latest":"expected 2.1.356"}""")]
    [InlineData("[]")]
    [InlineData("not json")]
    public void An_answer_without_a_version_names_none(string json)
    {
        Assert.Null(AgentReleaseFeed.ParseDistTag(json, "latest"));
    }

    [Theory]
    [InlineData("codex-cli 0.172.0", "0.172.0")]
    [InlineData("1.0.130-4", "1.0.130")]
    [InlineData("GitHub Copilot CLI 1.0.130.\nRun 'copilot update' to check for updates.", "1.0.130")]
    [InlineData("2.1.290 (Claude Code)", "2.1.290")]
    public void Reads_the_version_a_program_prints(string text, string expected)
    {
        Assert.True(AgentReleaseFeed.TryParseVersion(text, out var version));
        Assert.Equal(Version.Parse(expected), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no version here")]
    public void Text_without_a_version_has_none(string? text)
    {
        Assert.False(AgentReleaseFeed.TryParseVersion(text, out _));
    }

    [Fact]
    public async Task Asks_npm_for_the_packages_channel()
    {
        var http = new FakeHttpHandler().OnJson("https://registry.npmjs.org/-/package/@anthropic-ai/claude-code/dist-tags", """{"stable":"2.1.352","latest":"2.1.356"}""");

        var version = await AgentReleaseFeed.NpmVersionAsync(Context(http), "@anthropic-ai/claude-code", "stable", TestContext.Current.CancellationToken);

        Assert.Equal(new Version(2, 1, 352), version);
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task A_registry_that_cant_be_reached_names_none()
    {
        var http = new FakeHttpHandler().On("https://registry.npmjs.org/-/package/@github/copilot/dist-tags", _ => throw new HttpRequestException("offline"));

        Assert.Null(await AgentReleaseFeed.NpmVersionAsync(Context(http), "@github/copilot", "latest", TestContext.Current.CancellationToken));
        Assert.Null(await AgentReleaseFeed.NpmVersionAsync(Context(new FakeHttpHandler()), "@github/copilot", "latest", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_demo_and_a_context_without_a_client_ask_nothing()
    {
        var http = new FakeHttpHandler();

        foreach (var context in new[] { Context(http) with { IsDemo = true }, Context(http) with { Http = null } })
        {
            Assert.Null(await AgentReleaseFeed.NpmVersionAsync(context, "@github/copilot", "latest", TestContext.Current.CancellationToken));
            Assert.Null(await AgentReleaseFeed.GitHubVersionAsync(context, "openai/codex", "rust-v", TestContext.Current.CancellationToken));
        }
        Assert.Empty(http.Requests);
    }

    private AgentContext Context(HttpMessageHandler http) => new()
    {
        Launcher = new FakeProcessLauncher(),
        Time = TimeProvider.System,
        Loggers = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
        Paths = new AppPaths(_temp.Path, _temp.Path),
        Settings = () => new AgentsSettings(),
        State = () => new AgentsState(),
        SaveState = () => { },
        Post = action => action(),
        Http = new HttpClient(http),
    };
}