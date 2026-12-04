using System.Text.Json.Nodes;
using Deventry.Agents.Copilot;
using Deventry.App.Conversation;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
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
}
