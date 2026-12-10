using System.Text.Json.Nodes;
using Deventry.Agents.Copilot;
using Deventry.App.ViewModels;
using Deventry.App.ViewModels.Settings;
using Deventry.Core.Agents;
using Deventry.Core.Sessions;

namespace Deventry.App.Tests;

/// <summary>The Model dropdown and Effort of Settings → Agents → Codex and → GitHub Copilot (DESIGN.md §14, "New tabs").</summary>
public sealed class NewTabModelChoicesTests
{
    private sealed class FixedCatalog(IReadOnlyList<ModelInfo> models) : IAgentModelCatalog
    {
        public IReadOnlyList<ModelInfo> Known => models;

        public string? DefaultModel => models.FirstOrDefault(m => m.IsDefault)?.Value;

        public void Remember(IReadOnlyList<ModelInfo>? offered)
        {
        }
    }

    private static NewTabModelChoices CopilotChoices() => new(new FixedCatalog(CopilotModels.FromList(JsonNode.Parse("""
        [{"id":"auto","name":"Auto"},
         {"id":"sonnet","name":"Claude Sonnet","supportedReasoningEfforts":["low","high"],"defaultReasoningEffort":"low"}]
        """)!.AsArray())), "Copilot");

    [Fact]
    public void The_dropdown_names_models_as_the_agent_does_and_keeps_one_it_doesnt_list()
    {
        var choices = CopilotChoices();

        Assert.Equal([null, "auto", "sonnet"], choices.ModelChoices(null).Select(c => c.Value));
        Assert.Equal(["Copilot's default", "Auto (Fusion)", "Claude Sonnet"], choices.ModelChoices("auto").Select(c => c.Label));
        // A saved model the account isn't offered is listed last, under its id, so the dropdown shows what a new tab starts with.
        Assert.Equal(new Choice("claude-new", "claude-new"), choices.ModelChoices("claude-new")[^1]);
        Assert.Null(choices.ModelNote("sonnet"));
        Assert.Equal("Copilot isn't offering this model to your account right now.", choices.ModelNote("claude-new"));
    }

    [Fact]
    public void The_effort_follows_the_model_and_is_a_tier_only_for_auto_fusion()
    {
        var choices = CopilotChoices();

        Assert.Equal(["The default tier", "Standard", "High", "Max"], choices.EffortChoices("auto", null).Select(c => c.Label));
        Assert.Equal(["The model's default", "Low", "High"], choices.EffortChoices("sonnet", null).Select(c => c.Label));
        Assert.Equal("For Auto (Fusion), this sets its tier: standard, high, max.", choices.EffortNote("auto"));
        Assert.Null(choices.EffortNote("sonnet"));
        // A saved effort the new model lacks is dropped; one it has is kept.
        Assert.Equal((null, "high"), (choices.EffortKept("sonnet", "max"), choices.EffortKept("sonnet", "high")));
    }
}
