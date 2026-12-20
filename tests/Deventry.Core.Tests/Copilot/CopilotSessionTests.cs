using System.Text.Json.Nodes;
using Deventry.Agents.Copilot;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Copilot;

public sealed class CopilotSessionTests
{
    private const string SessionId = "session-1";
    private readonly FakeTransport _transport = new();
    private readonly FakeTimeProvider _time = new();

    public CopilotSessionTests()
    {
        _transport.AutoRespondRpc["initialize"] = _ => new JsonObject
        {
            ["agentInfo"] = new JsonObject { ["name"] = "GitHub Copilot", ["version"] = "1.0.117" },
            ["agentCapabilities"] = new JsonObject(),
        };
        _transport.AutoRespondRpc["session/new"] = _ => new JsonObject
        {
            ["sessionId"] = SessionId,
            ["models"] = new JsonObject
            {
                ["currentModelId"] = "auto",
                ["availableModels"] = new JsonArray(new JsonObject { ["modelId"] = "auto", ["name"] = "Auto" },
                    new JsonObject { ["modelId"] = "second", ["_meta"] = new JsonObject { ["copilotUsage"] = "2x" } }),
            },
            ["modes"] = new JsonObject
            {
                ["currentModeId"] = CopilotModes.Agent,
                ["availableModes"] = new JsonArray(new JsonObject { ["id"] = CopilotModes.Agent }),
            },
        };
        _transport.AutoRespondRpc["session/set_config_option"] = _ => new JsonObject();
        _transport.AutoRespondRpc["session/set_mode"] = _ => new JsonObject();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task<CopilotSession> StartedAsync()
    {
        var session = new CopilotSession(_transport, _time);
        await session.StartAsync(new CopilotStartOptions { WorkingDirectory = @"C:\Demo\starfall", ClientVersion = "1.2.0" }, Token);
        return session;
    }

    [Fact]
    public async Task Starting_initializes_ACP_and_maps_a_turn_and_context_usage()
    {
        await using var session = await StartedAsync();

        var initialize = _transport.Sent.First(s => s.GetString("method") == "initialize");
        Assert.Equal(1, initialize["params"]!["protocolVersion"]!.GetValue<int>());
        Assert.Equal("deventry", initialize["params"]!["clientInfo"]!["name"]!.GetValue<string>());
        Assert.Contains(_transport.Sent, s => s.GetString("method") == "initialized" && s["id"] is null);
        var start = _transport.Sent.First(s => s.GetString("method") == "session/new")["params"]!.AsObject();
        Assert.Equal(@"C:\Demo\starfall", start.GetString("cwd"));
        Assert.Empty(start.GetArray("mcpServers")!);
        Assert.Equal(SessionId, session.SessionId);
        Assert.Equal("1.0.117", session.Version);
        Assert.Equal("GitHub Copilot", session.Agent.Name);
        Assert.Equal("auto", session.Initialization!.Models[0].Value);

        await session.SendUserMessageAsync("hello", [], null, new MessageStamp("prompt-1", true), Token);
        var prompt = await _transport.WaitForSentAsync(s => s.GetString("method") == "session/prompt");
        Assert.Equal(SessionId, prompt["params"]!["sessionId"]!.GetValue<string>());
        Assert.Equal("hello", prompt["params"]!["prompt"]![0]!["text"]!.GetValue<string>());

        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "github.com/copilot/sessionEvent",
            ["params"] = new JsonObject
            {
                ["sessionId"] = SessionId,
                ["type"] = "assistant.turn_start",
                ["data"] = new JsonObject(),
            },
        });
        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "session/update",
            ["params"] = new JsonObject
            {
                ["sessionId"] = SessionId,
                ["update"] = new JsonObject
                {
                    ["sessionUpdate"] = "agent_message_chunk",
                    ["content"] = new JsonObject { ["type"] = "text", ["text"] = "pong" },
                },
            },
        });
        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "session/update",
            ["params"] = new JsonObject
            {
                ["sessionId"] = SessionId,
                ["update"] = new JsonObject { ["sessionUpdate"] = "usage_update", ["used"] = 1200, ["size"] = 258400 },
            },
        });
        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = prompt["id"]!.DeepClone(),
            ["result"] = new JsonObject
            {
                ["stopReason"] = "end_turn",
                ["usage"] = new JsonObject
                {
                    ["inputTokens"] = 1000,
                    ["outputTokens"] = 20,
                    ["cachedReadTokens"] = 400,
                    ["cachedWriteTokens"] = 0,
                    ["totalTokens"] = 1020,
                },
            },
        });

        var seen = new List<SessionEvent>();
        await foreach (var item in session.Events.ReadAllAsync(Token))
        {
            seen.Add(item);
            if (item is TurnCompleted)
            {
                break;
            }
        }
        Assert.Contains(seen, item => item is TurnStarted);
        Assert.Single(seen.OfType<TurnStarted>());
        Assert.Equal("prompt-1", Assert.IsType<PromptReplayed>(seen.Single(item => item is PromptReplayed)).Message.Uuid);
        Assert.Equal("pong", string.Concat(seen.OfType<TextDelta>().Select(delta => delta.Text)));
        Assert.Equal("pong", Assert.IsType<TextBlock>(Assert.Single(Assert.IsType<AssistantMessageReceived>(seen.Single(item => item is AssistantMessageReceived)).Message.Content)).Text);
        Assert.Equal((1000, 20, 400), (
            Assert.IsType<TurnCompleted>(seen.Single(item => item is TurnCompleted)).Usage.Models["auto"].Input,
            Assert.IsType<TurnCompleted>(seen.Single(item => item is TurnCompleted)).Usage.Models["auto"].Output,
            Assert.IsType<TurnCompleted>(seen.Single(item => item is TurnCompleted)).Usage.Models["auto"].CacheRead));
        var context = await session.GetContextUsageAsync(Token);
        Assert.Equal(1200, context.TotalTokens);
        Assert.Equal(258400, context.MaxTokens);
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("fusion")]
    public async Task A_launch_tier_survives_ACP_config_updates_and_is_never_a_reasoning_effort(string id)
    {
        var config = new JsonArray(new JsonObject { ["id"] = "model", ["currentValue"] = id });
        _transport.AutoRespondRpc["session/new"] = _ => new JsonObject
        {
            ["sessionId"] = SessionId,
            ["models"] = new JsonObject
            {
                ["currentModelId"] = id,
                ["availableModels"] = new JsonArray(new JsonObject { ["modelId"] = id }),
            },
            ["configOptions"] = config.DeepClone(),
        };
        await using var session = new CopilotSession(_transport, _time);
        await session.StartAsync(new CopilotStartOptions { WorkingDirectory = ".", Model = id, Effort = "high" }, Token);
        var model = Assert.Single(session.Initialization!.Models);
        Assert.True(model.EffortAtLaunch);
        Assert.Equal(["standard", "high", "max"], model.SupportedEffortLevels);

        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "session/update",
            ["params"] = new JsonObject
            {
                ["sessionId"] = SessionId,
                ["update"] = new JsonObject { ["sessionUpdate"] = "config_option_update", ["configOptions"] = config },
            },
        });
        // The response follows the update on the same reader.
        await session.SetPermissionModeAsync(CopilotModes.Agent, Token);
        Assert.Equal("high", session.Effort);
        Assert.Equal(["standard", "high", "max"], session.Initialization.Models.Single().SupportedEffortLevels);
        await Assert.ThrowsAsync<NotSupportedException>(() => session.SetEffortAsync(null, Token));
        Assert.DoesNotContain(_transport.Sent, message => message.GetString("method") == "session/set_config_option");
    }

    [Fact]
    public async Task Starting_sets_reasoning_effort_only_when_ACP_advertises_the_option()
    {
        _transport.AutoRespondRpc["session/new"] = _ => new JsonObject
        {
            ["sessionId"] = SessionId,
            ["models"] = new JsonObject { ["currentModelId"] = "sonnet" },
            ["configOptions"] = new JsonArray(new JsonObject { ["id"] = "reasoning_effort" }),
        };
        var session = new CopilotSession(_transport, _time);
        await session.StartAsync(new CopilotStartOptions
        {
            WorkingDirectory = @"C:\Demo\starfall",
            ClientVersion = "1.2.0",
            Effort = "high",
        }, Token);
        await using (session)
        {
            var change = Assert.Single(_transport.Sent, message => message.GetString("method") == "session/set_config_option");
            Assert.Equal("reasoning_effort", change["params"]!["configId"]!.GetValue<string>());
            Assert.Equal("high", change["params"]!["value"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task A_session_copilot_no_longer_has_is_missing_rather_than_a_failure()
    {
        _transport.AutoRespondRpc["initialize"] = _ => new JsonObject { ["agentCapabilities"] = new JsonObject { ["loadSession"] = true } };
        var session = new CopilotSession(_transport, _time);
        await using (session)
        {
            var starting = session.StartAsync(new CopilotStartOptions { WorkingDirectory = @"C:\Demo\starfall", Resume = "gone", ClientVersion = "1.2.0" }, Token);
            var load = await _transport.WaitForSentAsync(message => message.GetString("method") == "session/load");
            // ACP's "resource not found".
            _transport.EmitJson(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = load["id"]!.DeepClone(), ["error"] = new JsonObject { ["code"] = -32002, ["message"] = "Session not found" } });

            var missing = await Assert.ThrowsAsync<AgentSessionMissingException>(() => starting);
            Assert.Equal("gone", missing.SessionId);
        }
    }

    [Fact]
    public async Task A_session_whose_folder_copilot_no_longer_keeps_is_missing_before_copilot_starts()
    {
        var root = Directory.CreateTempSubdirectory("deventry-copilot-home").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "session-state", "still-here"));
            var starter = new CopilotSessionStarter(new NeverStarted(), () => null, root, () => root);

            var missing = await Assert.ThrowsAsync<AgentSessionMissingException>(() =>
                starter.StartAsync(new AgentLaunch { WorkingDirectory = root, Resume = "gone" }, Token));

            Assert.Equal("gone", missing.SessionId);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A factory the test expects never to be asked: the start ends before Copilot would run.</summary>
    private sealed class NeverStarted : ICopilotSessionFactory
    {
        public Task<CopilotSession> StartAsync(CopilotLaunchOptions options, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Copilot shouldn't have started.");
    }

    [Fact]
    public async Task Rename_never_goes_as_a_prompt_which_would_be_a_turn()
    {
        _transport.AutoRespondRpc["session/new"] = _ => new JsonObject
        {
            ["sessionId"] = SessionId,
            ["models"] = new JsonObject { ["currentModelId"] = "auto" },
            ["commands"] = new JsonArray(new JsonObject { ["name"] = "rename" }),
        };
        _transport.AutoRespondRpc["session/prompt"] = _ => new JsonObject { ["stopReason"] = "end_turn" };
        var session = new CopilotSession(_transport, _time);
        await session.StartAsync(new CopilotStartOptions { WorkingDirectory = @"C:\Demo\starfall", ClientVersion = "1.2.0" }, Token);
        await using (session)
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => session.RenameSessionAsync("project notes", Token));

            Assert.Equal(SessionState.Idle, session.State);
            Assert.DoesNotContain(_transport.Sent, message => message.GetString("method") == "session/prompt");
        }
    }

    [Fact]
    public async Task Permission_requests_wait_for_the_users_choice_and_reply_with_the_matching_ACP_option()
    {
        await using var session = await StartedAsync();
        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = "permission-1",
            ["method"] = "session/request_permission",
            ["params"] = new JsonObject
            {
                ["sessionId"] = SessionId,
                ["toolCall"] = new JsonObject
                {
                    ["toolCallId"] = "call-1",
                    ["title"] = "Edit file",
                    ["rawInput"] = new JsonObject { ["fileName"] = @"C:\Demo\starfall\README.md", ["diff"] = "@@ -1 +1 @@\n-# Starfall\n+# Starfall, edited\n" },
                },
                ["options"] = new JsonArray(
                    new JsonObject { ["optionId"] = "approve", ["kind"] = "allow_once", ["name"] = "Allow once" },
                    new JsonObject { ["optionId"] = "reject", ["kind"] = "reject_once", ["name"] = "Reject" }),
            },
        });

        PermissionRequest? request = null;
        await foreach (var item in session.Events.ReadAllAsync(Token))
        {
            if (item is PermissionRequested permission)
            {
                request = permission.Request;
                break;
            }
        }
        Assert.NotNull(request);
        Assert.Equal((ToolKind.Edit, @"C:\Demo\starfall\README.md"), (request.Call.Kind, request.Call.Path));
        request.Allow();

        var response = await _transport.WaitForSentAsync(s =>
            s["id"] is JsonValue value && value.TryGetValue<string>(out var id) && id == "permission-1");
        Assert.Equal("selected", response["result"]!["outcome"]!["outcome"]!.GetValue<string>());
        Assert.Equal("approve", response["result"]!["outcome"]!["optionId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Stopping_a_turn_cancels_its_waiting_permission_and_ends_the_turn_as_stopped_with_the_session_idle()
    {
        await using var session = await StartedAsync();
        await session.SendUserMessageAsync("edit the readme", [], null, new MessageStamp("prompt-1", true), Token);
        var prompt = await _transport.WaitForSentAsync(s => s.GetString("method") == "session/prompt");
        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = "permission-1",
            ["method"] = "session/request_permission",
            ["params"] = new JsonObject
            {
                ["sessionId"] = SessionId,
                ["toolCall"] = new JsonObject { ["toolCallId"] = "call-1", ["title"] = "Edit file" },
                ["options"] = new JsonArray(new JsonObject { ["optionId"] = "approve", ["kind"] = "allow_once", ["name"] = "Allow once" }),
            },
        });
        await foreach (var item in session.Events.ReadAllAsync(Token))
        {
            if (item is PermissionRequested)
            {
                break;
            }
        }

        await session.InterruptAsync(Token);

        await _transport.WaitForSentAsync(s => s.GetString("method") == "session/cancel");
        var response = await _transport.WaitForSentAsync(s =>
            s["id"] is JsonValue value && value.TryGetValue<string>(out var id) && id == "permission-1");
        Assert.Equal("cancelled", response["result"]!["outcome"]!["outcome"]!.GetValue<string>());
        _transport.EmitJson(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = prompt["id"]!.DeepClone(), ["result"] = new JsonObject { ["stopReason"] = "cancelled" } });
        var seen = new List<SessionEvent>();
        TurnCompleted? completed = null;
        await foreach (var item in session.Events.ReadAllAsync(Token))
        {
            seen.Add(item);
            if (item is TurnCompleted turn)
            {
                completed = turn;
                Assert.Equal(SessionState.Idle, session.State);
                break;
            }
        }

        Assert.Equal("permission-1", Assert.Single(seen.OfType<PermissionCancelled>()).RequestId);
        Assert.NotNull(completed);
        Assert.Equal(("error_during_execution", true, "aborted_streaming"),
            (completed.Result.Subtype, completed.Result.IsError, completed.Result.TerminalReason));
    }

    [Fact]
    public async Task A_subagents_work_goes_in_its_group_and_not_in_the_reply()
    {
        await using var session = await StartedAsync();
        await session.SendUserMessageAsync("look around", [], null, new MessageStamp("prompt-1", true), Token);
        var prompt = await _transport.WaitForSentAsync(s => s.GetString("method") == "session/prompt");

        Event(new JsonObject { ["type"] = "assistant.turn_start", ["data"] = new JsonObject() });
        Update(new JsonObject { ["sessionUpdate"] = "usage_update", ["used"] = 1200, ["size"] = 258400 });
        Update(new JsonObject
        {
            ["sessionUpdate"] = "tool_call", ["toolCallId"] = "task-1", ["title"] = "Exploring", ["kind"] = "other",
            ["rawInput"] = new JsonObject { ["description"] = "Look around", ["prompt"] = "Find the tests", ["agent_type"] = "explore", ["name"] = "scout" },
        });
        Event(new JsonObject { ["type"] = "subagent.started", ["agentId"] = "agent-1", ["data"] = new JsonObject { ["toolCallId"] = "task-1", ["executionMode"] = "sync" } });
        Update(Tagged(new JsonObject { ["sessionUpdate"] = "agent_message_chunk", ["content"] = new JsonObject { ["type"] = "text", ["text"] = "Reading it" } }));
        // The subagent's context, which arrives as the session's.
        Update(new JsonObject { ["sessionUpdate"] = "usage_update", ["used"] = 99999, ["size"] = 258400 });
        Update(Tagged(new JsonObject
        {
            ["sessionUpdate"] = "tool_call", ["toolCallId"] = "view-1", ["title"] = "Viewing README.md", ["kind"] = "read",
            ["rawInput"] = new JsonObject { ["path"] = @"C:\Demo\starfall\README.md" },
        }));
        Update(Tagged(new JsonObject { ["sessionUpdate"] = "tool_call_update", ["toolCallId"] = "view-1", ["status"] = "completed" }));
        Event(new JsonObject { ["type"] = "subagent.completed", ["data"] = new JsonObject { ["toolCallId"] = "task-1" } });
        Update(new JsonObject { ["sessionUpdate"] = "tool_call_update", ["toolCallId"] = "task-1", ["status"] = "completed" });
        Update(new JsonObject { ["sessionUpdate"] = "agent_message_chunk", ["content"] = new JsonObject { ["type"] = "text", ["text"] = "All done" } });
        _transport.EmitJson(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = prompt["id"]!.DeepClone(), ["result"] = new JsonObject { ["stopReason"] = "end_turn" } });

        var seen = new List<SessionEvent>();
        await foreach (var item in session.Events.ReadAllAsync(Token))
        {
            seen.Add(item);
            if (item is TurnCompleted)
            {
                break;
            }
        }
        var messages = seen.OfType<AssistantMessageReceived>().Select(m => m.Message).ToList();
        var delta = Assert.Single(seen.OfType<TextDelta>(), d => d.ParentToolUseId is not null);
        Assert.Equal(("Reading it", "task-1"), (delta.Text, delta.ParentToolUseId));
        Assert.Equal("task-1", Assert.Single(messages, m => m.Content is [ToolUseBlock { Id: "view-1" }]).ParentToolUseId);
        Assert.Equal("task-1", Assert.Single(messages, m => m.Content is [TextBlock { Text: "Reading it" }]).ParentToolUseId);
        Assert.Null(Assert.Single(messages, m => m.Content is [TextBlock { Text: "All done" }]).ParentToolUseId);
        Assert.Equal(1200, (await session.GetContextUsageAsync(Token)).TotalTokens);

        static JsonObject Tagged(JsonObject update)
        {
            update["_meta"] = new JsonObject { ["github.com/copilot"] = new JsonObject { ["agentId"] = "agent-1" } };
            return update;
        }

        void Update(JsonObject update) => _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["method"] = "session/update", ["params"] = new JsonObject { ["sessionId"] = SessionId, ["update"] = update },
        });

        void Event(JsonObject sessionEvent)
        {
            sessionEvent["sessionId"] = SessionId;
            _transport.EmitJson(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "github.com/copilot/sessionEvent", ["params"] = sessionEvent });
        }
    }

    [Fact]
    public async Task A_loaded_sessions_conversation_is_handed_back_as_its_events_and_never_as_a_live_turn()
    {
        _transport.AutoRespondRpc["initialize"] = _ => new JsonObject { ["agentCapabilities"] = new JsonObject { ["loadSession"] = true } };
        _transport.AutoRespondRpc["session/load"] = _ =>
        {
            // ACP replays the conversation before it answers.
            Replay(new JsonObject { ["sessionUpdate"] = "user_message_chunk", ["messageId"] = "m1", ["content"] = new JsonObject { ["type"] = "text", ["text"] = "Fix the build" } });
            Replay(new JsonObject { ["sessionUpdate"] = "agent_message_chunk", ["messageId"] = "m2", ["content"] = new JsonObject { ["type"] = "text", ["text"] = "On it" } });
            Replay(new JsonObject { ["sessionUpdate"] = "agent_message_chunk", ["messageId"] = "m2", ["content"] = new JsonObject { ["type"] = "text", ["text"] = ", done." } });
            Replay(new JsonObject
            {
                ["sessionUpdate"] = "tool_call", ["toolCallId"] = "view-1", ["title"] = "Viewing README.md", ["kind"] = "read",
                ["rawInput"] = new JsonObject { ["path"] = @"C:\Demo\starfall\README.md" },
            });
            Replay(new JsonObject { ["sessionUpdate"] = "tool_call_update", ["toolCallId"] = "view-1", ["status"] = "completed", ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "# Starfall" }) });
            return new JsonObject { ["models"] = new JsonObject { ["currentModelId"] = "auto" } };
        };
        await using var session = new CopilotSession(_transport, _time);

        await session.StartAsync(new CopilotStartOptions { WorkingDirectory = @"C:\Demo\starfall", Resume = "earlier" }, Token);
        var turns = (await session.ReadTurnsAsync(Token)).Select(t => t.Event).ToList();

        Assert.Equal("earlier", session.SessionId);
        Assert.Equal("Fix the build", Assert.IsType<PromptReplayed>(turns[0]).Message.PromptText);
        Assert.Equal("On it, done.", Assert.IsType<TextBlock>(Assert.Single(Assert.IsType<AssistantMessageReceived>(turns[1]).Message.Content)).Text);
        Assert.Equal(ToolKind.Read, Assert.IsType<ToolUseBlock>(Assert.Single(Assert.IsType<AssistantMessageReceived>(turns[2]).Message.Content)).Call!.Kind);
        Assert.Equal("# Starfall", Assert.IsType<ToolResultBlock>(Assert.Single(Assert.IsType<ToolResultsReceived>(turns[3]).Message.Content)).Text);
        Assert.Equal(4, turns.Count);
        var live = new List<SessionEvent>();
        while (session.Events.TryRead(out var item))
        {
            live.Add(item);
        }
        Assert.DoesNotContain(live, e => e is TextDelta or AssistantMessageReceived or PromptReplayed);

        void Replay(JsonObject update) => _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["method"] = "session/update", ["params"] = new JsonObject { ["sessionId"] = "earlier", ["update"] = update },
        });
    }

    [Fact]
    public async Task A_launch_comes_to_Copilot_with_its_notes_in_a_folder_of_its_own_and_without_subagents_when_they_mayn_t_be_used()
    {
        using var data = new TempFolder("copilot-starter");
        var factory = new CapturingFactory(_transport, _time);
        var starter = new CopilotSessionStarter(factory, () => "example.ghe.com", data.Path, () => null);

        await using var session = await starter.StartAsync(new Core.Agents.AgentLaunch
        {
            WorkingDirectory = @"C:\Demo\starfall",
            Model = "second",
            Mode = "bypassPermissions",
            Subagents = Core.Settings.SubagentUse.DontAllow,
            Environment = new Dictionary<string, string?> { ["A"] = "1" },
        }.WithInstructions("Deventry's notes."), Token);

        var options = factory.Options!;
        Assert.Equal((@"C:\Demo\starfall", "second", CopilotModes.Autopilot), (options.Start.WorkingDirectory, options.Start.Model, options.Start.Mode));
        Assert.True(options.NoSubagents);
        Assert.Equal(("https://example.ghe.com", "1"), (options.EnvironmentOverrides["COPILOT_GH_HOST"], options.EnvironmentOverrides["A"]));
        Assert.StartsWith(data.Path, options.InstructionsFolder, StringComparison.Ordinal);
        Assert.Equal("Deventry's notes.", await File.ReadAllTextAsync(Path.Combine(options.InstructionsFolder!, "AGENTS.md"), Token));

        await session.DisposeAsync();
        Assert.False(Directory.Exists(options.InstructionsFolder));
    }

    [Fact]
    public async Task A_copy_isnt_started_as_Copilot_cant_carry_a_session_on()
    {
        using var data = new TempFolder("copilot-starter");
        var starter = new CopilotSessionStarter(new CapturingFactory(_transport, _time), () => null, data.Path, () => null);

        await Assert.ThrowsAsync<NotSupportedException>(() => starter.StartAsync(new Core.Agents.AgentLaunch { WorkingDirectory = data.Path, Resume = "s1", Fork = true }, Token));
    }

    private sealed class CapturingFactory(FakeTransport transport, TimeProvider time) : ICopilotSessionFactory
    {
        public CopilotLaunchOptions? Options { get; private set; }

        public async Task<CopilotSession> StartAsync(CopilotLaunchOptions options, CancellationToken cancellationToken = default)
        {
            Options = options;
            var session = new CopilotSession(transport, time);
            await session.StartAsync(options.Start, cancellationToken);
            return session;
        }
    }
}
