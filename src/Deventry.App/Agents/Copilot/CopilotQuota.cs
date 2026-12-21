using System.Globalization;
using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Usage;

namespace Deventry.App.Agents.Copilot;

/// <summary>
/// GitHub Copilot's premium requests this month, from its quota (<c>account.getQuota</c>'s
/// <c>quotaSnapshots.premium_interactions</c>): a monthly reading (DESIGN.md §18, "Agents side by side", step 7), which its
/// card in the header shows as its bar and its alerts follow.
/// </summary>
public static class CopilotQuota
{
    public const string Label = "Premium requests";

    /// <summary>The reading; null for an unlimited allowance, or a quota that doesn't say its premium requests.</summary>
    public static UsageSnapshot? From(JsonObject quota, DateTimeOffset now)
    {
        if (quota.GetObject("quotaSnapshots")?.GetObject("premium_interactions") is not { } premium || premium.GetBool("isUnlimitedEntitlement") == true)
        {
            return null;
        }
        var percent = premium.GetDouble("entitlementRequests") is { } entitlement and > 0 && premium.GetDouble("usedRequests") is { } used
            ? used / entitlement * 100
            : premium.GetDouble("remainingPercentage") is { } remaining ? 100 - remaining : (double?)null;
        if (percent is not { } value)
        {
            return null;
        }
        DateTimeOffset? resets = DateTimeOffset.TryParse(premium.GetString("resetDate"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;
        return new UsageSnapshot([new LimitReading(LimitKind.Monthly, Label, Math.Clamp(value, 0, 100), resets, null, true)], now, UsageSource.GetUsage);
    }
}
