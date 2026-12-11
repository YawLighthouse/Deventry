using System.Text.Json.Nodes;
using Deventry.Agents.Copilot;
using Deventry.App.Conversation;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;

namespace Deventry.App.Tests;

/// <summary>
/// A tab that runs GitHub Copilot CLI (DESIGN.md §18, "GitHub Copilot CLI, a third agent"), on the harness's scripted ACP:
/// started, as any plugin agent's is, through the contracts alone (DESIGN.md §13, "Agents as plugins").
/// </summary>
public sealed class CopilotTabTests
{
    private static async Task<TabViewModel> OpenCopilotTabAsync(TabTestHarness h)
    {
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab to start");
        return tab;
    }

    [Fact]
    public async Task A_copilot_tab_starts_copilot_and_its_turn_shows_like_any_other()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenCopilotTabAsync(h);

        Assert.Equal(("Copilot", "IconAgentCopilot"), (tab.AgentShortName, tab.ReplyIconKey));
        var launch = Assert.Single(h.CopilotFactory.Launches);
        Assert.Equal(h.WorkFolder, launch.Start.WorkingDirectory);
        Assert.Empty(h.Factory.Launches);
        Assert.Equal(ScriptedTransport.CopilotSession, tab.State.SessionId);

        tab.ComposerText = "hello";
        await tab.SendCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => h.Transport.SentRpcMethods.Contains("session/prompt"), "the prompt to go to Copilot");
        h.Transport.EmitCopilotTurn("pong");

        await TabTestHarness.Eventually(() => tab.Items.OfType<TurnSummaryItem>().Any(), "the turn to end");
        Assert.Equal("pong", tab.Items.OfType<AssistantTextItem>().Last().Text);
        Assert.Equal(TabStatus.Idle, tab.Status);
    }

    [Fact]
    public async Task A_restored_copilot_tab_whose_session_is_gone_says_so_and_waits_for_a_new_one()
    {
        await using var h = new TabTestHarness();
        // ACP's "resource not found", as Copilot answers a session it no longer has.
        h.Transport.RpcAnswers["session/load"] = _ => ScriptedTransport.RpcError("Session not found", -32002);
        h.Services.State.Tabs = [new TabState { Folder = h.WorkFolder, SessionId = "gone", Agent = CopilotAgent.KindName }];
        h.Shell.Restore(null);
        var tab = h.Shell.AllTabs.Single();

        await TabTestHarness.Eventually(() => tab.IsSessionMissing, "the tab to say its session is gone");

        Assert.Equal(TabStatus.Error, tab.Status);
        Assert.Equal("Its earlier conversation is gone", tab.ErrorMessage);
        Assert.False(tab.CanRestart);
        await InlineDispatcher.RunAsync(() => tab.StartNewSessionCommand.ExecuteAsync(null));
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle, "a new session to start");
        Assert.Null(h.CopilotFactory.Launches[^1].Start.Resume);
    }

    [Fact]
    public async Task A_copilot_tab_that_needs_a_sign_in_says_where_and_starts_once_restarted()
    {
        await using var h = new TabTestHarness();
        var signedIn = h.Transport.RpcAnswers["session/new"];
        h.Transport.RpcAnswers["session/new"] = _ => ScriptedTransport.RpcError("Authentication required", -32000);
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;

        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Error, "the start to fail");

        Assert.Equal($"{CopilotAgent.Instance.Name} isn't signed in", tab.ErrorMessage);
        Assert.Contains(tab.Items.OfType<NoteItem>(), n => n.Text.StartsWith($"{CopilotAgent.Instance.Name} needs you to sign in", StringComparison.Ordinal));
        Assert.True(tab.CanRestart);
        h.Transport.RpcAnswers["session/new"] = signedIn;
        await InlineDispatcher.RunAsync(() => tab.RestartCommand.ExecuteAsync(null));
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle, "the start once signed in");
    }

    [Fact]
    public async Task A_copilot_tab_shows_no_prompt_cache_countdown_which_follows_anthropics_lifetimes()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenCopilotTabAsync(h);

        tab.ComposerText = "hello";
        await tab.SendCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => h.Transport.SentRpcMethods.Contains("session/prompt"), "the prompt to go to Copilot");
        h.Transport.EmitCopilotTurn("pong");
        await TabTestHarness.Eventually(() => tab.Items.OfType<TurnSummaryItem>().Any() && tab.IsSettled, "the turn to end");

        Assert.False(tab.IsPromptCacheShown);
        Assert.Null(tab.PromptCacheLifetime);
    }

    [Fact]
    public async Task Renaming_a_copilot_tab_keeps_the_name_in_deventry_without_a_turn()
    {
        await using var h = new TabTestHarness();
        h.Transport.RpcAnswers["session/new"] = _ => new JsonObject
        {
            ["sessionId"] = ScriptedTransport.CopilotSession,
            ["models"] = new JsonObject { ["currentModelId"] = "auto" },
            // Copilot's own /rename, which goes as a prompt.
            ["commands"] = new JsonArray(new JsonObject { ["name"] = "rename" }),
        };
        var tab = await OpenCopilotTabAsync(h);

        tab.StartRenameCommand.Execute(null);
        tab.RenameText = "Release notes";
        await tab.CommitRenameCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => tab.IsSettled, "the rename");

        Assert.Equal("Release notes", tab.DisplayName);
        Assert.DoesNotContain("session/prompt", h.Transport.SentRpcMethods);
        Assert.Empty(tab.Items.OfType<UserMessageItem>());
        Assert.Equal(TabStatus.Idle, tab.Status);
    }

    [Fact]
    public async Task A_copilot_tab_cant_be_a_thread_go_back_or_sync_and_keeps_its_session_on_this_machine()
    {
        await using var h = new TabTestHarness();
        h.Services.Settings.Sessions.SyncNewTabs = true;
        var tab = await OpenCopilotTabAsync(h);

        Assert.False(tab.CanMakeThread);
        Assert.False(tab.OffersSessionLibrary);
        Assert.False(tab.SyncToLibrary);
        tab.SetSyncToLibrary(true);
        Assert.False(tab.SyncToLibrary);
    }

    private static void OfferModels(TabTestHarness h)
    {
        h.Services.State.Agents.Get<AgentState>(CopilotAgent.KindName).KnownModels =
        [
            new ModelInfo("auto", "auto", "Auto (Fusion)", null, true, ["standard", "high", "max"]) { EffortLabel = "Tier" },
            new ModelInfo("sonnet", "sonnet", "Sonnet", null, true, ["low", "medium"]),
        ];
    }

    [Fact]
    public async Task A_new_copilot_tab_starts_at_the_effort_settings_say_only_when_its_model_offers_it()
    {
        await using var h = new TabTestHarness();
        OfferModels(h);
        var newTabs = h.Services.Settings.Agents.Copilot().NewTabs;
        (newTabs.Model, newTabs.Effort) = ("auto", "high");
        var tier = await OpenCopilotTabAsync(h);

        Assert.Equal(("auto", "high", "Tier"), (h.CopilotFactory.Launches[0].Start.Model, h.CopilotFactory.Launches[0].Start.Effort, tier.EffortKindName));
        Assert.Equal("High", tier.EffortLevelName);

        // Sonnet has no "high": the tab starts at its own effort rather than one Copilot would refuse.
        newTabs.Model = "sonnet";
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        await TabTestHarness.Eventually(() => h.CopilotFactory.Launches.Count == 2, "the second tab to start");
        Assert.Equal(("sonnet", null), (h.CopilotFactory.Launches[1].Start.Model, h.CopilotFactory.Launches[1].Start.Effort));
    }

    [Fact]
    public async Task A_copilot_session_picked_up_where_it_was_left_goes_on_without_settings_effort()
    {
        await using var h = new TabTestHarness();
        OfferModels(h);
        var newTabs = h.Services.Settings.Agents.Copilot().NewTabs;
        (newTabs.Model, newTabs.Effort) = ("auto", "high");
        Directory.CreateDirectory(h.WorkFolder);
        h.Services.State.Tabs = [new TabState { Folder = h.WorkFolder, SessionId = "earlier", Agent = CopilotAgent.KindName }];
        h.Shell.Restore(null);

        await TabTestHarness.Eventually(() => h.CopilotFactory.Launches.Count == 1, "the restored tab to start");

        Assert.Equal(("earlier", null), (h.CopilotFactory.Launches[0].Start.Resume, h.CopilotFactory.Launches[0].Start.Effort));
    }

    [Fact]
    public async Task A_copilot_tab_without_subagents_starts_copilot_without_their_tools()
    {
        await using var h = new TabTestHarness();
        h.Services.Settings.Agents.Subagents = SubagentUse.DontAllow;

        await OpenCopilotTabAsync(h);

        Assert.True(Assert.Single(h.CopilotFactory.Launches).NoSubagents);
    }

    [Fact]
    public async Task A_restored_copilot_tab_loads_its_session_and_shows_its_earlier_conversation()
    {
        await using var h = new TabTestHarness();
        h.Transport.RpcAnswers["session/load"] = p =>
        {
            // ACP replays the conversation before it answers.
            h.Transport.EmitCopilotUpdate(new JsonObject { ["sessionUpdate"] = "user_message_chunk", ["content"] = new JsonObject { ["type"] = "text", ["text"] = "Fix the build" } }, "earlier");
            h.Transport.EmitCopilotUpdate(new JsonObject { ["sessionUpdate"] = "agent_message_chunk", ["content"] = new JsonObject { ["type"] = "text", ["text"] = "Fixed it." } }, "earlier");
            return new JsonObject { ["sessionId"] = "earlier", ["models"] = new JsonObject { ["currentModelId"] = "auto" } };
        };
        Directory.CreateDirectory(h.WorkFolder);
        h.Services.State.Tabs = [new TabState { Folder = h.WorkFolder, SessionId = "earlier", Agent = CopilotAgent.KindName }];
        h.Shell.Restore(null);
        var tab = h.Shell.AllTabs.Single();

        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.Items.OfType<AssistantTextItem>().Any(), "the earlier conversation to show");

        Assert.Equal("earlier", Assert.Single(h.CopilotFactory.Launches).Start.Resume);
        Assert.Equal("Fix the build", tab.Items.OfType<UserMessageItem>().Single().Text);
        Assert.Equal("Fixed it.", tab.Items.OfType<AssistantTextItem>().Single().Text);
        Assert.Contains(h.Transport.SentRpcMethods, m => m == "session/load");
    }

    /// <summary>
    /// Copilot bills premium requests, not tokens (DESIGN.md §18, "Agents side by side"): its Tokens window counts tokens
    /// alone and says so, with no cost anywhere.
    /// </summary>
    [Fact]
    public async Task A_copilot_tabs_tokens_window_counts_tokens_alone_and_says_it_bills_premium_requests()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenCopilotTabAsync(h);

        var tokens = tab.Tokens;

        Assert.False(tokens.ShowsCosts);
        Assert.Equal("GitHub Copilot bills premium requests, not tokens: these are its tokens alone, with no cost.", tokens.NoCostNote);
        Assert.DoesNotContain("$", tokens.InfoText, StringComparison.Ordinal);
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: Deventry.Agents.ClaudeCode.ClaudeCodeAgent.Instance));
        var claude = h.Shell.SelectedTab!;
        Assert.True(claude.Tokens.ShowsCosts);
        Assert.Null(claude.Tokens.NoCostNote);
    }
}
