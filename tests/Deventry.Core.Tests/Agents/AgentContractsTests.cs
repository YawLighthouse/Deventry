using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Agents;

/// <summary>The contracts every agent goes through (DESIGN.md §13, "Agents as plugins").</summary>
public class AgentContractsTests
{
    [Fact]
    public void An_agents_settings_are_its_own_type_kept_under_its_kind_and_another_kinds_stay_as_they_were()
    {
        var json = """
            {"agents":{"subagents":"dontAllow","claude-code":{"path":"/bin/claude","newTabs":{"model":"opus"},"promptSuggestions":true},
            "some-later-agent":{"path":"/bin/later","its":"own"}}}
            """;
        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonFileStore<AppSettings>.Options)!;

        var claude = settings.Agents.ClaudeCode();
        Assert.Equal(("/bin/claude", "opus", true, SubagentUse.DontAllow), (claude.Path, claude.NewTabs.Model, claude.PromptSuggestions, settings.Agents.Subagents));
        Assert.Same(claude, settings.Agents.ClaudeCode());
        claude.NewTabs.Effort = "high";
        settings.Agents.Codex().Path = "/bin/codex";

        var saved = JsonSerializer.SerializeToNode(settings, JsonFileStore<AppSettings>.Options)!["agents"]!;
        Assert.Equal("high", saved["claude-code"]!["newTabs"]!["effort"]!.GetValue<string>());
        Assert.Equal("/bin/codex", saved["codex"]!["path"]!.GetValue<string>());
        Assert.Equal("own", saved["some-later-agent"]!["its"]!.GetValue<string>());
    }

    [Fact]
    public void Settings_an_agent_cant_read_start_at_their_defaults()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("""{"agents":{"claude-code":{"path":42}}}""", JsonFileStore<AppSettings>.Options)!;

        Assert.Null(settings.Agents.ClaudeCode().Path);
        Assert.Equal(AgentUpdateMode.Tell, settings.Agents.ClaudeCode().Updates);
    }

    [Fact]
    public void An_agents_state_keeps_the_models_it_offered_under_its_kind()
    {
        var state = new AppState();
        state.Agents.Get<AgentState>(CodexAgent.KindName).KnownModels = [new ModelInfo("gpt", "gpt", "GPT", null, true, ["low"])];

        var read = JsonSerializer.Deserialize<AppState>(JsonSerializer.Serialize(state, JsonFileStore<AppState>.Options), JsonFileStore<AppState>.Options)!;

        Assert.Equal("gpt", Assert.Single(read.Agents.Get<AgentState>(CodexAgent.KindName).KnownModels).Value);
        Assert.Empty(read.Agents.Get<AgentState>(AgentKinds.ClaudeCode).KnownModels);
    }

    [Theory]
    [InlineData(null, "Manual", false)]
    [InlineData("dontAsk", "Don't ask", false)]
    [InlineData("bypassPermissions", "Bypass permissions", true)]
    [InlineData("acceptEdits", "Accept edits", false)]
    public void Claude_Codes_modes_say_their_names_and_which_one_asks_nothing(string? mode, string label, bool bypass)
    {
        var modes = ClaudeCodeAgent.Instance.Modes;

        Assert.Equal((label, bypass), (modes.Label(mode), modes.IsBypass(mode)));
        Assert.Equal("acceptEdits", modes.AcceptEdits);
    }

    [Theory]
    [InlineData(null, "Auto")]
    [InlineData("bypassPermissions", "Full access")]
    [InlineData(CodexModes.ReadOnly, "Read only")]
    public void Codex_takes_another_agents_mode_as_its_nearest(string? mode, string label)
    {
        var modes = CodexAgent.Instance.Modes;

        Assert.Equal(label, modes.Label(mode));
        Assert.Null(modes.AcceptEdits);
        Assert.Equal(mode == "bypassPermissions", modes.IsBypass(mode));
    }

    [Fact]
    public void A_launch_comes_to_Claude_Codes_options_over_its_own_with_its_gates_as_hooks()
    {
        var own = new ClaudeLaunchOptions { WorkingDirectory = "/ignored", ReplayUserMessages = true, AppendSystemPrompt = "Its own." };
        var launch = new AgentLaunch
        {
            WorkingDirectory = "/work",
            Resume = "session",
            Fork = true,
            ResumeAt = "uuid",
            Model = "opus",
            Mode = "plan",
            ExtraFolders = ["/extra"],
            Environment = new Dictionary<string, string?> { ["A"] = "1" },
            Gates =
            [
                new ToolGate(ToolGateKind.FileChange, (_, _) => Task.FromResult(GateDecision.Allow)),
                new ToolGate(ToolGateKind.Command, (_, _) => Task.FromResult(GateDecision.Allow), TimeSpan.FromSeconds(45)),
                new ToolGate(ToolGateKind.Subagent, (_, _) => Task.FromResult(GateDecision.Deny("No."))),
                new ToolGate(ToolGateKind.ThreadMessage, (_, _) => Task.FromResult(GateDecision.Allow)),
            ],
            Extensions = [own],
        }.WithInstructions("Deventry's notes.");

        var options = ClaudeCodeSessionStarter.Options(launch);

        Assert.Equal(("/work", "session", true, "uuid", "opus", "plan"), (options.WorkingDirectory, options.Resume, options.ForkSession, options.ResumeSessionAt, options.Model, options.PermissionMode));
        Assert.True(options.ReplayUserMessages);
        Assert.Equal("Its own.\n\nDeventry's notes.", options.AppendSystemPrompt);
        Assert.Equal(["/extra"], options.AddDirectories);
        Assert.Equal("1", options.EnvironmentOverrides["A"]);
        Assert.Equal(
            [("Edit|Write|MultiEdit|NotebookEdit", null), ("Bash", TimeSpan.FromSeconds(45)), ("Agent|Task", null), ("SendMessage", (TimeSpan?)null)],
            options.Hooks.Select(h => (h.Matcher, h.Timeout)));
        Assert.All(options.Hooks, h => Assert.Equal("PreToolUse", h.Event));
    }

    [Fact]
    public async Task A_gate_reads_the_file_a_tool_changes_and_its_answer_goes_back_as_the_hooks()
    {
        PendingToolCall? held = null;
        var launch = new AgentLaunch
        {
            WorkingDirectory = "/work",
            Gates = [new ToolGate(ToolGateKind.FileChange, (call, _) => { held = call; return Task.FromResult(GateDecision.Deny("Checked out elsewhere.")); })],
        };
        var hook = Assert.Single(ClaudeCodeSessionStarter.Options(launch).Hooks);
        var request = JsonNode.Parse("""
            {"input":{"hook_event_name":"PreToolUse","tool_name":"Edit","tool_input":{"file_path":"/work/a.cs"},"tool_use_id":"toolu_1","agent_id":"sub"}}
            """)!.AsObject();

        var answer = await hook.Callback(HookInput.Parse(request), TestContext.Current.CancellationToken);

        Assert.Equal(("Edit", "toolu_1", true), (held!.ToolName, held.ToolUseId, held.FromSubagent));
        Assert.Equal(["/work/a.cs"], held.Files);
        Assert.Equal("deny", answer.GetObject("hookSpecificOutput")?.GetString("permissionDecision"));
        Assert.Equal("Checked out elsewhere.", answer.GetObject("hookSpecificOutput")?.GetString("permissionDecisionReason"));
    }

    [Fact]
    public void Codex_holds_only_file_changes_and_offers_Deventrys_thread_tool()
    {
        IGatesToolCalls gates = new FakeGates(kind => kind == ToolGateKind.FileChange);

        Assert.True(gates.Gates(ToolGateKind.FileChange));
        Assert.False(gates.Gates(ToolGateKind.Subagent));
        Assert.Equal(Core.Threads.ThreadMessages.ToolName, CodexTools.SendMessage);
        Assert.Equal(Core.Threads.ThreadMessages.ToolParameters().ToJsonString(), CodexTools.All()[0]!["inputSchema"]!.ToJsonString());
    }

    [Fact]
    public void Every_listed_agents_session_variables_are_left_out_of_what_any_agent_starts_with()
    {
        using var temp = new TempFolder();
        _ = new AgentRuntimes([ClaudeCodeAgent.Instance, CodexAgent.Instance], new AgentContext
        {
            Launcher = new FakeProcessLauncher(),
            Time = TimeProvider.System,
            Loggers = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
            Paths = new AppPaths(temp.Path, temp.Path),
            Settings = () => new AgentsSettings(),
            State = () => new AgentsState(),
            SaveState = () => { },
            Post = action => action(),
        });

        // As if Deventry had been started from inside a Codex session, then from inside a Claude Code one.
        var environment = ClaudeEnvironment.From(new Dictionary<string, string>
        {
            ["CODEX_THREAD_ID"] = "thread",
            ["CLAUDECODE"] = "1",
            ["CODEX_HOME"] = "/home/codex",
        });

        Assert.Equal(["CODEX_HOME"], environment.Keys);
    }

    [Theory]
    [InlineData(TurnOutcome.Completed, "done", false)]
    [InlineData(TurnOutcome.Stopped, null, true)]
    [InlineData(TurnOutcome.Failed, "It broke.", true)]
    public void A_turns_end_made_from_an_agents_words_reads_as_it_ended(TurnOutcome outcome, string? result, bool error)
    {
        var ended = AgentEvents.TurnEnded(outcome, "done", "It broke.", "s1", ModelUsageTotals.Empty);

        Assert.Equal((outcome, result, error, "s1"), (ended.Result.Outcome, ended.Result.Result, ended.Result.IsError, ended.Result.SessionId));
    }

    [Fact]
    public void A_tool_call_and_its_result_are_made_as_the_conversation_reads_them()
    {
        var input = new JsonObject { ["path"] = "/work/a.cs" };
        var use = AgentEvents.ToolUse("call-1", "Read file", new ToolCall(ToolKind.Read, "Read file") { Path = "/work/a.cs" }, input, "model", parent: "task-1");
        var result = AgentEvents.ToolResult("call-1", "the file", failed: false, parent: "task-1");

        var block = Assert.IsType<ToolUseBlock>(Assert.Single(use.Message.Content));
        Assert.Equal(("call-1", "Read file", ToolKind.Read, "task-1"), (block.Id, block.Name, block.Call!.Kind, use.Message.ParentToolUseId));
        var answer = Assert.IsType<ToolResultBlock>(Assert.Single(result.Message.Content));
        Assert.Equal(("call-1", "the file", false), (answer.ToolUseId, answer.Text, answer.IsError));
    }

    private sealed class FakeGates(Func<ToolGateKind, bool> gates) : IGatesToolCalls
    {
        public bool Gates(ToolGateKind kind) => gates(kind);
    }
}
