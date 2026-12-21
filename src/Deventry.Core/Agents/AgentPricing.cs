using Deventry.Core.Sessions;

namespace Deventry.Core.Agents;

/// <summary>
/// What a model's tokens cost at its maker's list price, in US dollars per million tokens of each kind (DESIGN.md §6,
/// "Each agent's usage"). A maker that has one price for a cache write gives it for both lifetimes.
/// </summary>
public sealed record ModelPrice(double Input, double CacheRead, double CacheWrite5m, double CacheWrite1h, double Output)
{
    /// <summary>
    /// What <paramref name="counts"/> cost at these prices: an estimate, never a bill. Its cache writes are taken as the
    /// 5-minute kind, the only one the counts tell apart from none.
    /// </summary>
    public double Cost(UsageCounts counts) =>
        ((counts.Input * Input) + (counts.CacheRead * CacheRead) + (counts.CacheWrite * CacheWrite5m) + (counts.Output * Output)) / 1_000_000;
}

/// <summary>
/// An agent's prices (<see cref="IAgentType.Pricing"/>; DESIGN.md §6, "Each agent's usage"): its maker's list price for
/// each model it runs, which prices its turns' tokens in the same unit as every other agent's, dollars, for the Usage
/// window and the token breakdown. An agent without one, GitHub Copilot, bills its own way, and its turns go unpriced.
/// </summary>
public interface IAgentPricing
{
    /// <summary>Whose prices, and as of when, as the Usage window says them: "OpenAI's API prices of 2026-12-03".</summary>
    string Source { get; }

    /// <summary>The model's list price; null for one that isn't on the price list, which gets no estimate rather than a wrong one.</summary>
    ModelPrice? For(string? model);
}
