using Deventry.Core.Auth;
using Deventry.Core.Copilot;
using Deventry.Core.Processes;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Auth;

public sealed class CopilotAuthTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_web_login_never_returns_its_authorization_URL(int exitCode, bool signedIn)
    {
        var launcher = new FakeProcessLauncher
        {
            Respond = _ => new ProcessResult(exitCode, "Open https://example.invalid/authorize?state=private\n", ""),
        };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider());

        var result = await auth.LoginAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(signedIn, result.Succeeded);
        Assert.DoesNotContain("private", result.Text, StringComparison.Ordinal);
        var start = Assert.Single(launcher.Started);
        Assert.Equal(["login", "--web-flow"], start.Arguments);
        Assert.Equal("false", start.Environment!["COPILOT_AUTO_UPDATE"]);
        Assert.False(start.Environment.ContainsKey("COPILOT_GH_HOST"));
    }

    [Fact]
    public async Task An_enterprise_login_names_its_host_to_copilot()
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(0, "", "") };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider());

        await auth.LoginAsync("https://example.ghe.com", TestContext.Current.CancellationToken);

        var start = Assert.Single(launcher.Started);
        Assert.Equal(["login", "--web-flow", "--host", "https://example.ghe.com"], start.Arguments);
        Assert.Equal("https://example.ghe.com", start.Environment!["COPILOT_GH_HOST"]);
    }

    [Theory]
    [InlineData("example.ghe.com", "https://example.ghe.com")]
    [InlineData(" https://Example.ghe.com/ ", "https://example.ghe.com")]
    [InlineData("http://example.ghe.com", null)]
    [InlineData("https://example.ghe.com/org", null)]
    [InlineData("localhost", null)]
    [InlineData("", null)]
    public void An_enterprise_host_is_its_https_origin_or_nothing(string host, string? expected) =>
        Assert.Equal(expected, CopilotAccountTypes.NormalizeHost(host));
}
