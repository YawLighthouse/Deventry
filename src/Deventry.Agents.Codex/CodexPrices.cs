using Deventry.Core.Agents;

namespace Deventry.Agents.Codex;

/// <summary>
/// Codex's models at OpenAI's API list prices (DESIGN.md §6, "Each agent's usage"), from
/// https://developers.openai.com/api/docs/pricing as it read on 2026-12-03, Standard tier, under 272K tokens of context.
/// A Codex turn on a ChatGPT plan is in the plan, not billed by the token; its estimate says what the same tokens would
/// cost through the API, as Claude Code's estimates do for a Claude plan. OpenAI has one price for cached input and none
/// for writing to the cache.
/// </summary>
public sealed class CodexPrices : IAgentPricing
{
    public static CodexPrices Instance { get; } = new();

    private CodexPrices()
    {
    }

    /// <summary>US dollars per million tokens: input, cached input, output.</summary>
    private static readonly Dictionary<string, (double Input, double Cached, double Output)> Prices = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gpt-5.6-sol"] = (5.00, 0.50, 30.00),
        ["gpt-5.6-terra"] = (2.00, 0.20, 12.00),
        ["gpt-5.6-luna"] = (0.20, 0.02, 1.20),
        ["gpt-5.5"] = (5.00, 1.00, 30.00),
        ["gpt-5.4"] = (2.50, 0.25, 15.00),
        ["gpt-5.4-mini"] = (0.75, 0.075, 4.50),
        ["gpt-5.4-nano"] = (0.20, 0.02, 1.25),
        ["gpt-5.3-codex"] = (1.75, 0.175, 14.00),
        ["gpt-5.2"] = (1.75, 0.175, 14.00),
        ["gpt-5.1"] = (1.25, 0.125, 10.00),
        ["gpt-5"] = (1.25, 0.125, 10.00),
        ["gpt-5-mini"] = (0.25, 0.025, 2.00),
        ["gpt-5-nano"] = (0.05, 0.005, 0.40),
    };

    public string Source => "OpenAI's API prices of 2026-12-03";

    /// <summary>
    /// The model's price, by its id as Codex names it. A Codex variant the page doesn't list (<c>gpt-5.5-codex</c>) takes
    /// its base model's, as <c>gpt-5-codex</c> was priced as <c>gpt-5</c>; any other model gets none.
    /// </summary>
    public ModelPrice? For(string? model)
    {
        if (model is null)
        {
            return null;
        }
        var id = model.Trim();
        if (!Prices.TryGetValue(id, out var price) && !(id.EndsWith("-codex", StringComparison.OrdinalIgnoreCase) && Prices.TryGetValue(id[..^"-codex".Length], out price)))
        {
            return null;
        }
        return new ModelPrice(price.Input, price.Cached, price.Input, price.Input, price.Output);
    }
}
