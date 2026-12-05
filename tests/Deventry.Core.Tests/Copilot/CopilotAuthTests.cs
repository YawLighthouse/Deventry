using Deventry.Agents.Copilot;
using Deventry.Core.Processes;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Copilot;

/// <summary>GitHub Copilot CLI's own sign-in (DESIGN.md §18, "GitHub Copilot CLI, a third agent"). After pull request #152's tests.</summary>
public sealed class CopilotAuthTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_web_sign_in_never_says_its_address(int exitCode, bool signedIn)
    {
        var launcher = new FakeProcessLauncher
        {
            Respond = _ => new ProcessResult(exitCode, "Open https://example.invalid/authorize?state=private\n", ""),
        };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider(), () => null);

        var result = await auth.SignInAsync(TestContext.Current.CancellationToken);

        Assert.Equal(signedIn, result.Succeeded);
        Assert.DoesNotContain("private", result.Text, StringComparison.Ordinal);
        var start = Assert.Single(launcher.Started);
        Assert.Equal(["login", "--web-flow"], start.Arguments);
        Assert.Equal("false", start.Environment!["COPILOT_AUTO_UPDATE"]);
        Assert.False(start.Environment.ContainsKey("COPILOT_GH_HOST"));
    }

    [Fact]
    public async Task An_enterprise_sign_in_names_its_host_to_copilot()
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(0, "", "") };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider(), () => "example.ghe.com");

        await auth.SignInAsync(TestContext.Current.CancellationToken);

        var start = Assert.Single(launcher.Started);
        Assert.Equal(["login", "--web-flow", "--host", "https://example.ghe.com"], start.Arguments);
        Assert.Equal("https://example.ghe.com", start.Environment!["COPILOT_GH_HOST"]);
    }

    [Fact]
    public async Task The_account_is_read_from_the_headless_endpoint_with_its_messages_framed()
    {
        var launcher = new FakeProcessLauncher
        {
            Respond = _ => new ProcessResult(0, """{"id":1,"result":{"isAuthenticated":true,"login":"octocat","host":"https://github.com","authType":"user"}}""", ""),
        };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider(), () => null);

        var status = await auth.GetAccountAsync("project", includeModels: false, TestContext.Current.CancellationToken);

        Assert.Equal((true, "octocat", "https://github.com", "user"), (status.SignedIn, status.Login, status.Host, status.AuthType));
        Assert.Equal(("octocat", "https://github.com"), (status.Account!.Email, status.Account.Organization));
        var start = Assert.Single(launcher.Started);
        Assert.Equal(["--headless", "--stdio", "--no-auto-update"], start.Arguments);
        Assert.True(start.ContentLengthFraming);
        Assert.Contains("auth.getStatus", Assert.Single(launcher.Processes[0].Input), StringComparison.Ordinal);
    }

    /// <summary>The month's premium requests (DESIGN.md §18, "Agents side by side", step 7), as Copilot's SDK asks for them.</summary>
    [Fact]
    public async Task The_quota_is_read_from_the_headless_endpoint()
    {
        var launcher = new FakeProcessLauncher
        {
            Respond = _ => new ProcessResult(0, """{"id":1,"result":{"quotaSnapshots":{"premium_interactions":{"entitlementRequests":300,"usedRequests":120}}}}""", ""),
        };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider(), () => null);

        var quota = await auth.GetQuotaAsync("project", TestContext.Current.CancellationToken);

        Assert.Equal(120, quota?["quotaSnapshots"]?["premium_interactions"]?["usedRequests"]?.GetValue<int>());
        Assert.Contains("account.getQuota", Assert.Single(launcher.Processes[0].Input), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_copilot_without_the_quota_request_has_no_quota()
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(0, """{"id":1,"error":{"code":-32601,"message":"Method not found"}}""", "") };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider(), () => null);

        Assert.Null(await auth.GetQuotaAsync("project", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Signed_out_has_no_account()
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(0, """{"id":1,"result":{"isAuthenticated":false}}""", "") };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider(), () => null);

        var status = await auth.GetAccountAsync("project", includeModels: true, TestContext.Current.CancellationToken);

        Assert.False(status.SignedIn);
        Assert.Null(status.Account);
        Assert.Single(launcher.Processes[0].Input);
    }

    [Theory]
    [InlineData("example.ghe.com", "https://example.ghe.com")]
    [InlineData(" https://Example.ghe.com/ ", "https://example.ghe.com")]
    [InlineData("http://example.ghe.com", null)]
    [InlineData("https://example.ghe.com/org", null)]
    [InlineData("localhost", null)]
    [InlineData("", null)]
    public void An_enterprise_host_is_its_https_origin_or_nothing(string host, string? expected) =>
        Assert.Equal(expected, CopilotHost.Normalize(host));
}
