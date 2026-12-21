using System.Text.Json.Nodes;
using Deventry.Agents.Copilot;
using Deventry.Core.Agents;
using Deventry.Core.Processes;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Copilot;

public sealed class CopilotModelsTests
{
    private static AgentModelCatalog CatalogOver(AgentsState state, TempFolder temp) => new(CopilotAgent.KindName, new AgentContext
    {
        Launcher = new FakeProcessLauncher(),
        Time = TimeProvider.System,
        Loggers = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
        Paths = new AppPaths(temp.Path, temp.Path),
        Settings = () => new AgentsSettings(),
        State = () => state,
        SaveState = () => { },
        Post = action => action(),
    }, CopilotModels.Merge);

    /// <summary>
    /// The account's list says every model's efforts and not which one a new session starts on, a session's the reverse: each
    /// replaced the other, so Settings lost the efforts once a tab had started.
    /// </summary>
    [Fact]
    public void A_sessions_models_keep_the_efforts_the_accounts_list_gave_and_add_the_default_model()
    {
        using var temp = new TempFolder();
        var catalog = CatalogOver(new AgentsState(), temp);

        catalog.Remember(CopilotModels.FromList(JsonNode.Parse("""
            [{"id":"auto","name":"Auto"},
             {"id":"sonnet","name":"Sonnet","supportedReasoningEfforts":["low","high"],"defaultReasoningEffort":"low"}]
            """)!.AsArray()));
        catalog.Remember(CopilotModels.FromSession(JsonNode.Parse("""{"availableModels":[{"modelId":"auto"},{"modelId":"sonnet","name":"Sonnet"}]}""")!.AsObject(), "sonnet"));

        var sonnet = catalog.Known.Single(m => m.Value == "sonnet");
        Assert.Equal(["low", "high"], sonnet.SupportedEffortLevels);
        Assert.Equal(("low", "sonnet"), (sonnet.DefaultEffort, catalog.DefaultModel));
        // Auto (Fusion) is the one model whose effort is a tier, in Copilot's own name for it: no other model says so.
        var auto = catalog.Known.Single(m => m.Value == "auto");
        Assert.Equal(["standard", "high", "max"], auto.SupportedEffortLevels);
        Assert.Equal(("Auto (Fusion)", "Tier"), (auto.DisplayName, auto.EffortLabel));
        Assert.True(auto.EffortAtLaunch);
        Assert.False(sonnet.EffortAtLaunch);
        Assert.Null(sonnet.EffortLabel);
    }

    [Theory]
    [InlineData("auto", "standard", "--fusion-tier")]
    [InlineData("fusion", "max", "--fusion-tier", "earlier")]
    [InlineData("auto", "high", "--fusion-tier", "earlier")]
    [InlineData("sonnet", "high", "--reasoning-effort")]
    [InlineData(null, "high", "--reasoning-effort")]
    public async Task A_session_starts_at_the_effort_or_tier_its_model_takes(string? model, string effort, string flag, string? resume = null)
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(1, "", "No copilot here.") };
        var factory = new CopilotSessionFactory("copilot", launcher, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

        // No real copilot answers: the start ends when the fake's process does, once its arguments are known.
        await Assert.ThrowsAnyAsync<Exception>(() => factory.StartAsync(new CopilotLaunchOptions
        {
            Start = new CopilotStartOptions { WorkingDirectory = ".", Model = model, Effort = effort, Resume = resume },
        }, TestContext.Current.CancellationToken));

        var arguments = Assert.Single(launcher.Started).Arguments;
        Assert.Equal(effort, arguments[arguments.ToList().IndexOf(flag) + 1]);
        Assert.Single(arguments, a => a is "--fusion-tier" or "--reasoning-effort");
    }
}
