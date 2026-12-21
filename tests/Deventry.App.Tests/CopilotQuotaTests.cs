using System.Text.Json.Nodes;
using Deventry.Agents.Copilot;
using Deventry.App.Agents.Copilot;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Usage;

namespace Deventry.App.Tests;

/// <summary>
/// GitHub Copilot's premium requests this month (DESIGN.md §18, "Agents side by side", step 7): read from its quota as a
/// monthly limit, its card's bar in the header, the Tokens window's tile, and its alerts.
/// </summary>
public sealed class CopilotQuotaTests
{
    private static JsonObject Quota(string premium) => JsonNode.Parse($$$"""{"quotaSnapshots":{"chat":{"isUnlimitedEntitlement":true},"premium_interactions":{{{premium}}}}}""")!.AsObject();

    [Fact]
    public void The_premium_requests_used_are_a_monthly_reading_with_its_reset()
    {
        var now = DateTimeOffset.Parse("2026-12-05T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var reading = CopilotQuota.From(Quota("""{"isUnlimitedEntitlement":false,"entitlementRequests":300,"usedRequests":120,"remainingPercentage":60,"overage":0,"resetDate":"2027-01-01T00:00:00Z"}"""), now)!;

        var month = Assert.Single(reading.Limits);
        Assert.Equal((LimitKind.Monthly, "Premium requests", 40d), (month.Kind, month.Label, month.Percent));
        Assert.Equal(DateTimeOffset.Parse("2027-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture), month.ResetsAt);
        Assert.Same(month, reading.Main);
    }

    [Fact]
    public void An_unlimited_allowance_or_no_premium_requests_is_no_reading_and_the_percentage_left_stands_in_for_the_counts()
    {
        var now = DateTimeOffset.UnixEpoch;
        Assert.Null(CopilotQuota.From(Quota("""{"isUnlimitedEntitlement":true,"entitlementRequests":-1,"usedRequests":12}"""), now));
        Assert.Null(CopilotQuota.From(JsonNode.Parse("""{"quotaSnapshots":{}}""")!.AsObject(), now));
        Assert.Equal(75, CopilotQuota.From(Quota("""{"remainingPercentage":25}"""), now)!.Monthly!.Percent);
        // Past the allowance, with overage: the bar is full
        Assert.Equal(100, CopilotQuota.From(Quota("""{"entitlementRequests":300,"usedRequests":330,"overage":30}"""), now)!.Monthly!.Percent);
    }

    [Fact]
    public async Task Copilots_card_shows_its_premium_requests_and_the_tokens_window_its_tile()
    {
        await using var h = new TabTestHarness();
        var tracker = new Services.UsageTracker(h.Services, new UsageStore(Path.Combine(h.Root, "usage.db"), h.Time));
        h.Services.UseUsageTracker(tracker);
        var main = new MainWindowViewModel(h.Services);
        main.UseShell(h.Shell);
        using var card = new CopilotHeaderViewModel(main);
        Assert.False(card.HasLimits);
        Assert.Equal("Copilot hasn't said its premium requests this month.", card.NoLimitsText);

        var reading = CopilotQuota.From(Quota("""{"entitlementRequests":300,"usedRequests":240,"resetDate":"2027-01-01T00:00:00Z"}"""), h.Time.GetUtcNow())!;
        InlineDispatcher.Run(() => tracker.OnAgentLimits(CopilotAgent.Instance, reading));

        Assert.True(card.HasLimits);
        Assert.Equal(80, card.BarPercent);
        Assert.Equal("Premium requests", Assert.Single(card.Limits).Label);
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab to start");
        await InlineDispatcher.RunAsync(() =>
        {
            tab.Tokens.Refresh();
            return tab.Tokens.Loaded;
        });
        var tile = tab.Tokens.Tiles.Single(t => t.Label == "Premium requests");
        Assert.Equal(("80%", "used this month"), (tile.Value, tile.Detail));
    }
}
