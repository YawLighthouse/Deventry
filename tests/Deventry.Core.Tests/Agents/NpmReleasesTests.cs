using System.Net;
using Deventry.Core.Agents;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Agents;

/// <summary>An agent's newest release from npm's release tags (DESIGN.md §12, "Detecting an update").</summary>
public class NpmReleasesTests
{
    private const string ClaudeCodeTags = "https://registry.npmjs.org/-/package/@anthropic-ai/claude-code/dist-tags";

    [Theory]
    [InlineData("latest", "2.1.354")]
    [InlineData("stable", "2.1.352")]
    [InlineData("beta", null)]
    public void Reads_a_tags_version(string tag, string? expected)
    {
        const string json = """{"stable":"2.1.352","latest":"2.1.354","next":"2.1.354"}""";

        Assert.Equal(expected is null ? null : Version.Parse(expected), AgentReleaseFeed.ParseDistTag(json, tag));
    }

    [Theory]
    [InlineData("""{"latest":"1.0.130-2"}""")]
    [InlineData("""{"latest":7}""")]
    [InlineData("""["2.1.354"]""")]
    [InlineData("not json")]
    public void A_pre_release_or_an_answer_it_cant_read_names_nothing(string json)
    {
        Assert.Null(AgentReleaseFeed.ParseDistTag(json, "latest"));
    }

    [Fact]
    public async Task Asks_the_registry_for_the_packages_tags()
    {
        var handler = new FakeHttpHandler().OnJson(ClaudeCodeTags, """{"stable":"2.1.352","latest":"2.1.354"}""");
        using var http = new HttpClient(handler);
        var releases = new AgentReleaseFeed(http, "Deventry/1.3.0", new FakeTimeProvider());

        var version = await releases.NpmVersionAsync("@anthropic-ai/claude-code", "latest", TestContext.Current.CancellationToken);

        Assert.Equal(new Version(2, 1, 354), version);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("Deventry/1.3.0", request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task A_registry_that_fails_or_cant_be_reached_names_nothing()
    {
        var missing = new FakeHttpHandler().On(ClaudeCodeTags, _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var failing = new HttpClient(missing);
        using var offline = new HttpClient(new OfflineHandler());

        Assert.Null(await new AgentReleaseFeed(failing, "Deventry", new FakeTimeProvider()).NpmVersionAsync("@anthropic-ai/claude-code", "latest", TestContext.Current.CancellationToken));
        Assert.Null(await new AgentReleaseFeed(offline, "Deventry", new FakeTimeProvider()).NpmVersionAsync("@anthropic-ai/claude-code", "latest", TestContext.Current.CancellationToken));
    }

    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("No such host is known.");
    }
}
