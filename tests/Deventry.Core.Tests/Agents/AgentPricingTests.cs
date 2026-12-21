using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.Core.Sessions;

namespace Deventry.Core.Tests.Agents;

/// <summary>
/// Each agent's prices (DESIGN.md §6, "Each agent's usage"): Claude Code's at Anthropic's list prices, Codex's at OpenAI's
/// API prices, and none for GitHub Copilot, which bills premium requests.
/// </summary>
public class AgentPricingTests
{
    [Fact]
    public void Claude_codes_prices_are_fresh_inputs_with_the_weights_every_claude_model_shares()
    {
        var price = ClaudeCodeAgent.Instance.Pricing!.For("claude-opus-5-5[1m]")!;

        Assert.Equal((4.0, 0.4, 5.0, 8.0, 20.0), (price.Input, price.CacheRead, price.CacheWrite5m, price.CacheWrite1h, price.Output));
        Assert.Null(ClaudeCodeAgent.Instance.Pricing.For("gpt-5.5"));
    }

    [Theory]
    [InlineData("gpt-5.5", 5.00, 1.00, 30.00)]
    [InlineData("GPT-5.4-mini", 0.75, 0.075, 4.50)]
    [InlineData("gpt-5.3-codex", 1.75, 0.175, 14.00)]
    // A Codex variant the price list doesn't name takes its base model's.
    [InlineData("gpt-5.5-codex", 5.00, 1.00, 30.00)]
    public void Codexs_models_are_at_openais_api_prices(string model, double input, double cached, double output)
    {
        var price = CodexAgent.Instance.Pricing!.For(model)!;

        Assert.Equal((input, cached, output), (price.Input, price.CacheRead, price.Output));
        // OpenAI doesn't charge to write the cache: it's input.
        Assert.Equal((input, input), (price.CacheWrite5m, price.CacheWrite1h));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("gpt-6.1-sol")]
    [InlineData("o-codex")]
    public void A_model_off_the_list_gets_no_price_rather_than_a_wrong_one(string? model) =>
        Assert.Null(CodexAgent.Instance.Pricing!.For(model));

    [Fact]
    public void A_price_costs_each_kind_of_token_per_million()
    {
        var price = CodexAgent.Instance.Pricing!.For("gpt-5.5")!;

        // 400 fresh, 800 read from the cache, 40 out.
        Assert.Equal(0.004, price.Cost(new UsageCounts(400, 40, 0, 800, 0)), 9);
    }

    [Fact]
    public void Copilot_bills_premium_requests_so_it_has_no_prices() =>
        Assert.Null(((Core.Agents.IAgentType)CopilotAgent.Instance).Pricing);
}
