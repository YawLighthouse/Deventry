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
    public async Task Cancelling_or_refusing_Autopilot_leaves_the_tab_in_Plan_without_Claude_advice()
    {
        await using var h = new TabTestHarness();
        h.Services.Settings.Agents.Copilot().NewTabs.Mode = CopilotModes.Plan;
        var tab = await OpenCopilotTabAsync(h);
        var mode = tab.PermissionModeChoices.Single(c => c.IsBypass);
        var requests = h.Transport.Sent.Count;

        await InlineDispatcher.RunAsync(() => tab.ChooseModeCommand.ExecuteAsync(mode));
        Assert.Equal(CopilotModes.Autopilot, tab.BypassConfirmation.Value!.Value);
        InlineDispatcher.Run(tab.BypassConfirmation.Cancel);
        Assert.False(tab.BypassConfirmation.IsOpen);
        Assert.Equal(requests, h.Transport.Sent.Count);
        Assert.Equal(CopilotModes.Plan, tab.PermissionMode);

        h.Transport.RpcAnswers["session/set_mode"] = _ => ScriptedTransport.RpcError("Policy refused");
        await InlineDispatcher.RunAsync(() => tab.ChooseModeCommand.ExecuteAsync(mode));
        await InlineDispatcher.RunAsync(() => tab.BypassConfirmation.ConfirmCommand.ExecuteAsync(null));
        var error = Assert.Single(tab.Items.OfType<NoteItem>(), n => n.IsError);
        Assert.Contains("Copilot to Autopilot", error.Text, StringComparison.Ordinal);
        Assert.Contains("Policy refused", error.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Claude", error.Text, StringComparison.Ordinal);
        Assert.Equal(CopilotModes.Plan, tab.PermissionMode);
        Assert.False(tab.IsBypassMode);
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
            new ModelInfo("auto", "auto", "Auto (Fusion)", null, true, ["standard", "high", "max"]) { EffortLabel = "Tier", EffortAtLaunch = true },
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
    public async Task Changing_a_tier_resumes_the_same_conversation_and_mode_and_does_not_claim_to_reset_it()
    {
        await using var h = new TabTestHarness();
        OfferModels(h);
        var defaults = h.Services.Settings.Agents.Copilot().NewTabs;
        (defaults.Model, defaults.Effort) = ("auto", "max");
        var tab = await OpenCopilotTabAsync(h);
        await InlineDispatcher.RunAsync(() => tab.ChooseModeCommand.ExecuteAsync(tab.PermissionModeChoices.Single(c => c.Value == CopilotModes.Plan)));
        defaults.Model = "sonnet";
        tab.ComposerText = "draft";
        Assert.Equal("Max", tab.EffortLevelName);

        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync("high"));

        Assert.Equal(2, h.CopilotFactory.Launches.Count);
        var start = h.CopilotFactory.Launches[1].Start;
        Assert.Equal((ScriptedTransport.CopilotSession, "auto", "high", CopilotModes.Plan), (start.Resume, start.Model, start.Effort, start.Mode));
        Assert.Contains("session/load", h.Transport.SentRpcMethods);
        Assert.DoesNotContain("session/set_config_option", h.Transport.SentRpcMethods);
        Assert.Equal(("High", "Plan", "draft"), (tab.EffortLevelName, tab.PermissionModeName, tab.ComposerText));
        Assert.Equal(("sonnet", "max"), (defaults.Model, defaults.Effort));
        Assert.Contains(tab.Items.OfType<NoteItem>(), n => n.IsInfo && n.Text.Contains("High tier", StringComparison.Ordinal));

        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync("high"));
        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync(null));
        Assert.Equal(2, h.CopilotFactory.Launches.Count);
        Assert.Equal(("high", "high"), (tab.Effort, tab.State.Overrides.Effort));
        Assert.Contains(tab.Items.OfType<NoteItem>(), n => n.IsWarning && n.Text.Contains("start a new tab", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_tier_change_waits_for_queued_turns_and_resumes_once_at_the_last_choice()
    {
        await using var h = new TabTestHarness(s => s.General.MessagesWhileWorking = WhileWorking.Queue);
        var tab = await OpenCopilotTabAsync(h);
        tab.ComposerText = "first";
        await InlineDispatcher.RunAsync(() => tab.SendCommand.ExecuteAsync(null));
        await TabTestHarness.Eventually(() => tab.IsWorking && h.Transport.SentRpcMethods.Contains("session/prompt"), "the first prompt");
        var load = h.Transport.RpcAnswers["session/load"];
        h.Transport.RpcAnswers["session/load"] = request =>
        {
            // The existing cards must not be duplicated by ACP replay on the new connection.
            h.Transport.EmitCopilotUpdate(new JsonObject { ["sessionUpdate"] = "agent_message_chunk", ["content"] = new JsonObject { ["type"] = "text", ["text"] = "one" } });
            return load(request);
        };
        tab.ComposerText = "second";
        await InlineDispatcher.RunAsync(() => tab.SendCommand.ExecuteAsync(null));
        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync("standard"));
        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync(null));
        Assert.Null(tab.State.Overrides.Effort);
        Assert.Null(tab.State.Overrides.Model);
        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync("high"));
        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync("max"));
        Assert.Null(tab.Effort);
        Assert.Single(h.CopilotFactory.Launches);

        h.Transport.EmitCopilotTurn("one");
        await TabTestHarness.Eventually(() => h.Transport.SentRpcMethods.Count(m => m == "session/prompt") == 2 && tab.IsInTurn, "the queued prompt");
        Assert.Single(h.CopilotFactory.Launches);
        h.Transport.EmitCopilotTurn("two");
        await TabTestHarness.Eventually(() => tab.Effort == "max" && tab.Status == TabStatus.Idle && tab.IsSettled, "the deferred tier change");
        Assert.Equal(2, h.CopilotFactory.Launches.Count);
        Assert.Equal("max", h.CopilotFactory.Launches[1].Start.Effort);
        Assert.Equal(["one", "two"], tab.Items.OfType<AssistantTextItem>().Select(i => i.Text));
        Assert.DoesNotContain("session/cancel", h.Transport.SentRpcMethods);
    }

    [Fact]
    public async Task Tab_settings_can_change_a_tier_and_keep_the_selection_on_a_refused_reset()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenCopilotTabAsync(h);
        var settings = new TabSettingsViewModel(h.Services, tab, () => { });
        InlineDispatcher.Run(() => settings.SelectedEffort = settings.EffortChoices.Single(c => c.Value == "standard"));
        await settings.Applying;
        Assert.Equal("standard", h.CopilotFactory.Launches[1].Start.Effort);
        Assert.Equal("Standard", tab.EffortLevelName);
        Assert.Equal("auto", settings.SelectedModel.Value);

        InlineDispatcher.Run(() => settings.SelectedEffort = settings.EffortChoices[0]);
        await settings.Applying;
        Assert.Equal("standard", settings.SelectedEffort.Value);
        InlineDispatcher.Run(settings.UseAllDefaults);
        await settings.Applying;
        Assert.Equal("standard", settings.SelectedEffort.Value);
        Assert.Equal("standard", tab.State.Overrides.Effort);
        Assert.Equal(2, h.CopilotFactory.Launches.Count);
        Assert.DoesNotContain(tab.Items.OfType<NoteItem>(), n => n.IsError);
    }

    [Fact]
    public async Task A_refused_tier_resume_does_not_start_a_new_session_or_report_success()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenCopilotTabAsync(h);
        h.Transport.RpcAnswers["session/load"] = _ => ScriptedTransport.RpcError("Tier not available");
        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync("max"));

        Assert.Equal(TabStatus.Error, tab.Status);
        Assert.Contains("Tier not available", tab.ErrorMessage, StringComparison.Ordinal);
        Assert.Null(tab.Effort);
        Assert.Null(tab.State.Overrides.Effort);
        Assert.Single(h.Transport.SentRpcMethods, m => m == "session/new");
        Assert.DoesNotContain(tab.Items.OfType<NoteItem>(), n => n.IsInfo && n.Text.Contains("Max tier", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_tier_restart_cannot_silently_leave_Plan_when_Copilot_no_longer_offers_it()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenCopilotTabAsync(h);
        await InlineDispatcher.RunAsync(() => tab.ChooseModeCommand.ExecuteAsync(tab.PermissionModeChoices.Single(c => c.Value == CopilotModes.Plan)));
        h.Transport.RpcAnswers["session/load"] = _ => new JsonObject
        {
            ["sessionId"] = ScriptedTransport.CopilotSession,
            ["modes"] = new JsonObject { ["currentModeId"] = CopilotModes.Autopilot },
        };

        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync("high"));

        Assert.Equal(TabStatus.Error, tab.Status);
        Assert.Contains("Plan", tab.ErrorMessage, StringComparison.Ordinal);
        Assert.Null(tab.State.Overrides.Effort);
        Assert.False(tab.IsBypassMode);
    }

    [Fact]
    public async Task An_unloaded_tab_keeps_its_tier_until_the_next_start()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenCopilotTabAsync(h);
        await InlineDispatcher.RunAsync(() => tab.UnloadAsync(TimeSpan.Zero));
        Assert.Equal(TabStatus.NotStarted, tab.Status);
        Assert.Equal(["standard", "high", "max"], tab.EffortLevels.Select(c => c.Value));
        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync("high"));
        Assert.Single(h.CopilotFactory.Launches);
        await InlineDispatcher.RunAsync(tab.EnsureStartedAsync);
        Assert.Equal("high", h.CopilotFactory.Launches[1].Start.Effort);
    }

    [Fact]
    public async Task A_reasoning_effort_named_high_is_not_an_Auto_tier()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenCopilotTabAsync(h);
        h.Transport.RpcAnswers["session/set_config_option"] = p => p["value"]!.GetValue<string>() == "auto"
            ? JsonNode.Parse("""{"configOptions":[{"id":"model","currentValue":"auto"}]}""")!.AsObject()
            : JsonNode.Parse("""{"configOptions":[{"id":"model","currentValue":"fake-model"},{"id":"reasoning_effort","currentValue":"high","options":[{"value":"high"}]}]}""")!.AsObject();
        InlineDispatcher.Run(() => tab.ChooseModelCommand.Execute(tab.Models.Single(m => m.Value == "fake-model")));
        await InlineDispatcher.RunAsync(() => tab.ModelSwitch.ConfirmCommand.ExecuteAsync(null));
        Assert.Equal(("Effort", "high"), (tab.EffortKindName, tab.Effort));
        InlineDispatcher.Run(() => tab.ChooseModelCommand.Execute(tab.Models.Single(m => m.Value == "auto")));
        await InlineDispatcher.RunAsync(() => tab.ModelSwitch.ConfirmCommand.ExecuteAsync(null));
        Assert.Equal("Default tier", tab.EffortLevelName);
        Assert.Null(tab.State.Overrides.Effort);
        Assert.Single(h.CopilotFactory.Launches);
    }

    [Fact]
    public async Task Choosing_the_default_tier_a_tab_is_already_on_says_nothing()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenCopilotTabAsync(h);
        Assert.Null(tab.Effort);

        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync(null));

        Assert.DoesNotContain(tab.Items.OfType<NoteItem>(), n => n.IsWarning || n.IsError);
        Assert.Single(h.CopilotFactory.Launches);
    }

    [Fact]
    public async Task Switching_from_Auto_warns_that_a_tier_is_lost_only_when_one_is_set()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenCopilotTabAsync(h);
        var other = tab.Models.Single(m => m.Value == "fake-model");

        InlineDispatcher.Run(() => tab.ChooseModelCommand.Execute(other));
        Assert.True(tab.ModelSwitch.IsOpen);
        Assert.DoesNotContain("carry over", tab.ModelSwitchMessage, StringComparison.Ordinal);
        InlineDispatcher.Run(tab.ModelSwitch.Cancel);

        await InlineDispatcher.RunAsync(() => tab.ChooseEffortCommand.ExecuteAsync("high"));
        Assert.Equal("high", tab.Effort);
        InlineDispatcher.Run(() => tab.ChooseModelCommand.Execute(other));
        Assert.Contains("Your current tier doesn't carry over", tab.ModelSwitchMessage, StringComparison.Ordinal);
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
