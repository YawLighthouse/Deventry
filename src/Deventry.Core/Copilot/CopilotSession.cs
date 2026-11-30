using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Concurrent;
using System.Threading.Channels;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Transcripts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.Core.Copilot;

/// <summary>One Copilot CLI ACP process and conversation.</summary>
public sealed class CopilotSession : IAgentSession
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(90);

    private readonly IClaudeTransport _transport;
    private readonly TimeProvider _time;
    private readonly CopilotRpc _rpc;
    private readonly ILogger _logger;
    private readonly Channel<SessionEvent> _events = Channel.CreateUnbounded<SessionEvent>(new UnboundedChannelOptions { SingleWriter = false, SingleReader = false });
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Task _readLoop;
    private readonly ConcurrentDictionary<string, ElicitationRequest> _elicitationRequests = new(StringComparer.Ordinal);
    private volatile SessionState _state = SessionState.Starting;
    private string? _workingDirectory;
    private string? _mode;
    private string? _model;
    private string? _effort;
    private readonly HashSet<string> _configOptionIds = new(StringComparer.Ordinal);
    private ContextUsage _context = new(0, 0, 0, 0, false, []);
    private string _reply = "";
    private volatile string? _loadingSession;
    private readonly ConcurrentQueue<JsonObject> _replay = new();
    private IReadOnlyList<TranscriptItem> _history = [];
    private int _unknownMessageCount;
    private int _protocolErrorCount;

    public CopilotSession(IClaudeTransport transport, TimeProvider timeProvider, ILogger<CopilotSession>? logger = null)
    {
        _transport = transport;
        _time = timeProvider;
        _logger = logger ?? NullLogger<CopilotSession>.Instance;
        _rpc = new CopilotRpc(transport.SendAsync, timeProvider);
        _readLoop = Task.Run(ReadLoopAsync);
    }

    public IAgentType Agent => CopilotAgent.Instance;

    public ChannelReader<SessionEvent> Events => _events.Reader;

    public bool ShowsElicitations { get; set; }

    public SessionState State => _state;

    public TimeProvider Time => _time;

    public InitializeResult? Initialization { get; private set; }

    public string? SessionId { get; private set; }

    public IReadOnlyList<TranscriptItem> TakeHistory() => Interlocked.Exchange(ref _history, []);

    public string? Model => _model;

    public string? Effort => _effort;

    public IReadOnlyList<string> AvailableModes { get; private set; } = [];

    public string? PermissionMode => _mode;

    public string? Version { get; private set; }

    public StartupFailure? StartupFailure => null;

    public int? ProcessId => _transport.ProcessId;

    public int UnknownMessageCount => _unknownMessageCount;

    public int ProtocolErrorCount => _protocolErrorCount;

    public Task Completion => _readLoop;

    public async Task StartAsync(CopilotStartOptions options, CancellationToken cancellationToken = default)
    {
        _workingDirectory = options.WorkingDirectory;
        _mode = CopilotModes.Normalize(options.Mode);
        _model = options.Model;
        _effort = options.Effort;

        var initialized = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = 1,
            ["clientInfo"] = new JsonObject { ["name"] = "deventry", ["title"] = "Deventry", ["version"] = options.ClientVersion },
            ["clientCapabilities"] = new JsonObject
            {
                ["elicitation"] = new JsonObject { ["form"] = new JsonObject() },
                ["_meta"] = new JsonObject
                {
                    ["github.com/copilot"] = new JsonObject
                    {
                        ["events"] = new JsonArray("assistant.turn_start", "assistant.idle", "session.idle", "session.usage_checkpoint"),
                    },
                },
            },
        }, StartTimeout, cancellationToken).ConfigureAwait(false);
        Version = initialized.GetObject("agentInfo")?.GetString("version");
        await _rpc.NotifyAsync("initialized", null, cancellationToken).ConfigureAwait(false);

        var parameters = new JsonObject
        {
            ["cwd"] = options.WorkingDirectory,
            ["mcpServers"] = options.McpServers?.DeepClone() ?? new JsonArray(),
        };
        JsonObject started;
        try
        {
            if (options.Resume is { Length: > 0 } resume)
            {
                if (initialized.GetObject("agentCapabilities")?.GetBool("loadSession") != true)
                {
                    throw new NotSupportedException("This version of Copilot CLI doesn't support loading earlier conversations.");
                }
                parameters["sessionId"] = resume;
                _loadingSession = resume;
                try
                {
                    started = await RequestAsync("session/load", parameters, StartTimeout, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    _loadingSession = null;
                }
            }
            else
            {
                started = await RequestAsync("session/new", parameters, StartTimeout, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (CopilotRequestException ex) when (ex.Message.Contains("authentication required", StringComparison.OrdinalIgnoreCase))
        {
            throw new CopilotAuthenticationRequiredException(ex);
        }

        SessionId = started.GetString("sessionId") ?? options.Resume;
        if (SessionId is null)
        {
            throw new InvalidDataException("GitHub Copilot's ACP response didn't include a session id.");
        }
        _mode = started.GetObject("modes")?.GetString("currentModeId") ?? _mode;
        _model = started.GetObject("models")?.GetString("currentModelId") ?? _model;
        if (options.Resume is not null)
        {
            _history = CopilotReplay.Read(_replay, _model);
        }
        AvailableModes = started.GetObject("modes")?.GetArray("availableModes")?.OfType<JsonObject>()
            .Select(mode => mode.GetString("id"))
            .OfType<string>()
            .ToArray() ?? (_mode is { } currentMode ? [currentMode] : []);
        foreach (var option in started.GetArray("configOptions")?.OfType<JsonObject>() ?? [])
        {
            if (option.GetString("id") is { Length: > 0 } id)
            {
                _configOptionIds.Add(id);
            }
        }
        Initialization = new InitializeResult(
            ModelsFrom(started.GetObject("models")),
            CommandsFrom(started.GetArray("commands")),
            new AccountInfo(null, null, null, null, null),
            _mode,
            started);

        if (options.Model is { Length: > 0 } model && model != _model)
        {
            await SetConfigOptionAsync("model", model, cancellationToken).ConfigureAwait(false);
        }
        if (options.Effort is { Length: > 0 } effort
            && (_configOptionIds.Contains("reasoning_effort") || _configOptionIds.Contains("effort")))
        {
            await SetEffortAsync(effort, cancellationToken).ConfigureAwait(false);
        }
        if (options.Mode is { Length: > 0 } mode && CopilotModes.Normalize(mode) != _mode && AvailableModes.Contains(CopilotModes.Normalize(mode), StringComparer.Ordinal))
        {
            await SetPermissionModeAsync(mode, cancellationToken).ConfigureAwait(false);
        }
        TrySetState(SessionState.Starting, SessionState.Idle);
    }

    public ValueTask SendUserMessageAsync(string text, IReadOnlyList<MessageImage> images, string? suffix, MessageStamp? stamp, CancellationToken cancellationToken = default)
    {
        if (SessionId is null)
        {
            return ValueTask.FromException(new InvalidOperationException("The Copilot session hasn't started."));
        }
        var whole = suffix is { Length: > 0 } ? $"{text}\n\n{suffix}" : text;
        var prompt = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = whole } };
        foreach (var image in images)
        {
            prompt.Add(new JsonObject
            {
                ["type"] = "image",
                ["data"] = Convert.ToBase64String(image.Data),
                ["mimeType"] = image.MediaType,
            });
        }

        if (!TrySetState(SessionState.Idle, SessionState.Working))
        {
            throw new InvalidOperationException($"Can't send a prompt while the Copilot session is {_state}.");
        }
        _reply = "";
        var raw = new JsonObject
        {
            ["type"] = "user",
            ["uuid"] = stamp?.Uuid,
            ["message"] = new JsonObject { ["content"] = whole },
        };
        Publish(new PromptReplayed(new UserMessage([new TextBlock(whole, new JsonObject { ["type"] = "text", ["text"] = whole })], null, null, raw)));
        _ = RunPromptAsync(prompt);
        return ValueTask.CompletedTask;
    }

    public Task InterruptAsync(CancellationToken cancellationToken = default) =>
        _rpc.NotifyAsync("session/cancel", new JsonObject { ["sessionId"] = SessionId }, cancellationToken).AsTask();

    public Task<InterruptReceipt> InterruptAsync(bool cancelQueued, CancellationToken cancellationToken = default) =>
        InterruptWithReceiptAsync(cancellationToken);

    private async Task<InterruptReceipt> InterruptWithReceiptAsync(CancellationToken cancellationToken)
    {
        await InterruptAsync(cancellationToken).ConfigureAwait(false);
        return new InterruptReceipt([], []);
    }

    public Task<bool> CancelQueuedMessageAsync(string messageId, CancellationToken cancellationToken = default) => Task.FromResult(false);

    public async Task SetModelAsync(string? model, CancellationToken cancellationToken = default)
    {
        var selected = model ?? "auto";
        await SetConfigOptionAsync("model", selected, cancellationToken).ConfigureAwait(false);
        _model = selected;
    }

    public async Task SetEffortAsync(string? level, CancellationToken cancellationToken = default)
    {
        var configId = _configOptionIds.Contains("reasoning_effort") ? "reasoning_effort"
            : _configOptionIds.Contains("effort") ? "effort"
            : throw new NotSupportedException("Copilot ACP doesn't advertise a reasoning-effort option.");
        await SetConfigOptionAsync(configId, level ?? "", cancellationToken).ConfigureAwait(false);
        _effort = level;
    }

    public async Task<string> SetPermissionModeAsync(string mode, CancellationToken cancellationToken = default)
    {
        var normalized = CopilotModes.Normalize(mode);
        if (!AvailableModes.Contains(normalized, StringComparer.Ordinal))
        {
            throw new NotSupportedException($"Copilot CLI doesn't advertise the '{CopilotModes.Label(normalized)}' mode.");
        }
        await RequestAsync("session/set_mode", new JsonObject { ["sessionId"] = SessionId, ["modeId"] = normalized }, RequestTimeout, cancellationToken)
            .ConfigureAwait(false);
        _mode = normalized;
        return normalized;
    }

    public async Task RenameSessionAsync(string title, CancellationToken cancellationToken = default)
    {
        if (Initialization?.Commands.Any(command => command.Name.Equals("rename", StringComparison.OrdinalIgnoreCase)) != true)
        {
            throw new NotSupportedException("Copilot ACP doesn't advertise the /rename command.");
        }
        await SendUserMessageAsync($"/rename {title}", [], null, null, cancellationToken).ConfigureAwait(false);
    }

    public Task<ContextUsage> GetContextUsageAsync(CancellationToken cancellationToken = default) => Task.FromResult(_context);

    public Task StopTaskAsync(string taskId, CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException("Copilot ACP doesn't advertise stopping individual tasks."));

    public async Task StopAsync(TimeSpan grace)
    {
        _transport.CloseInput();
        try
        {
            await _transport.Completion.WaitAsync(grace, _time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("GitHub Copilot didn't exit within {Grace}; ending it.", grace);
            _transport.Terminate();
        }
        try
        {
            await _readLoop.WaitAsync(grace, _time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await _lifetime.CancelAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_transport.Completion.IsCompleted)
        {
            await StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        await _lifetime.CancelAsync().ConfigureAwait(false);
        await _transport.DisposeAsync().ConfigureAwait(false);
        _lifetime.Dispose();
    }

    private async Task RunPromptAsync(JsonArray prompt)
    {
        try
        {
            var result = await RequestAsync("session/prompt", new JsonObject
            {
                ["sessionId"] = SessionId,
                ["prompt"] = prompt,
            }, TimeSpan.FromMinutes(30), _lifetime.Token).ConfigureAwait(false);
            var raw = result.DeepClone().AsObject();
            var stopReason = result.GetString("stopReason") ?? "end_turn";
            var usage = result.GetObject("usage");
            var assistantRaw = new JsonObject { ["type"] = "assistant", ["message"] = new JsonObject { ["content"] = _reply } };
            var content = _reply.Length == 0 ? [] : new ContentBlock[] { new TextBlock(_reply, new JsonObject { ["type"] = "text", ["text"] = _reply }) };
            Publish(new AssistantMessageReceived(new AssistantMessage(null, _model, content, null, null, assistantRaw)));
            var counts = usage is null ? ModelUsageTotals.Empty : new ModelUsageTotals(new Dictionary<string, UsageCounts>
            {
                [_model ?? "auto"] = new(
                    usage["inputTokens"].AsWholeNumber() ?? 0,
                    usage["outputTokens"].AsWholeNumber() ?? 0,
                    usage["cachedWriteTokens"].AsWholeNumber() ?? 0,
                    usage["cachedReadTokens"].AsWholeNumber() ?? 0,
                    0),
            });
            Publish(new TurnCompleted(new ResultMessage(stopReason, stopReason is "error" or "refusal", _reply, stopReason, SessionId, null, usage, null, raw), counts)
            {
                Calls = TurnCallLog.Empty,
            });
            TrySetState(SessionState.Working, SessionState.Idle);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Publish(new ProtocolError("", ex.Message));
            TrySetState(SessionState.Working, SessionState.Idle);
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            await foreach (var line in _transport.Output.ReadAllAsync(_lifetime.Token).ConfigureAwait(false))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }
                try
                {
                    if (JsonNode.Parse(line) is not JsonObject message)
                    {
                        throw new JsonException("Not a JSON object.");
                    }
                    Handle(message);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Interlocked.Increment(ref _protocolErrorCount);
                    _logger.LogWarning(ex, "Skipped a line from GitHub Copilot.");
                    Publish(new ProtocolError(line, ex.Message));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        var exit = await _transport.Completion.ConfigureAwait(false);
        _rpc.FailAll(new ClaudeSessionExitedException(exit));
        foreach (var request in _elicitationRequests.Values)
        {
            request.Cancel();
        }
        _elicitationRequests.Clear();
        lock (_events)
        {
            if (_state != SessionState.Exited)
            {
                _state = SessionState.Exited;
                Publish(new StateChanged(SessionState.Exited));
            }
        }
        Publish(new SessionExited(exit));
        _events.Writer.TryComplete();
    }

    private void Handle(JsonObject message)
    {
        if (message.GetString("method") is not { } method)
        {
            _rpc.TryComplete(message);
            return;
        }
        var parameters = message.GetObject("params") ?? [];
        if (message["id"] is { } id)
        {
            HandleRequest(id, method, parameters);
            return;
        }
        if (method == "github.com/copilot/sessionEvent")
        {
            HandleSessionEvent(parameters);
            return;
        }
        if (method != "session/update" || parameters.GetString("sessionId") is not { } idForUpdate || parameters.GetObject("update") is not { } update)
        {
            return;
        }
        // ACP sends the historical chunks *before* session/load answers. They must never reach live turn handling.
        if (idForUpdate == _loadingSession)
        {
            _replay.Enqueue(update);
            return;
        }
        if (idForUpdate != SessionId)
        {
            return;
        }
        var type = update.GetString("sessionUpdate");
        switch (type)
        {
            case "agent_message_chunk":
                if (update.GetObject("content")?.GetString("text") is { Length: > 0 } text)
                {
                    _reply += text;
                    Publish(new TextDelta(text, null));
                }
                break;
            case "agent_thought_chunk":
                if (update.GetObject("content")?.GetString("text") is { Length: > 0 } thought)
                {
                    Publish(new ThinkingDelta(thought, null));
                }
                break;
            case "tool_call":
                Publish(new AssistantMessageReceived(ToolUse(update, _model)));
                break;
            case "tool_call_update":
                if (ToolResult(update) is { } result)
                {
                    Publish(new ToolResultsReceived(result));
                }
                break;
            case "usage_update":
                UpdateContext(update);
                break;
            case "current_mode_update":
                _mode = update.GetString("currentModeId") ?? _mode;
                break;
            case "config_option_update":
                if (update.GetString("configId") == "model")
                {
                    _model = update.GetString("value") ?? _model;
                }
                else if (update.GetString("configId") == "reasoning_effort")
                {
                    _effort = update.GetString("value") ?? _effort;
                }
                break;
            case "available_commands_update":
                if (Initialization is { } initialization)
                {
                    Initialization = initialization with { Commands = CommandsFrom(update.GetArray("availableCommands")) };
                }
                break;
            case "plan":
                PublishPlan(update);
                break;
            case "session_info_update":
                break;
            default:
                Interlocked.Increment(ref _unknownMessageCount);
                break;
        }
    }

    private void HandleRequest(JsonNode id, string method, JsonObject parameters)
    {
        if (method == "session/request_permission")
        {
            _ = HandlePermissionAsync(id, parameters);
            return;
        }
        if (method == "elicitation/create")
        {
            _ = HandleElicitationAsync(id, parameters);
            return;
        }
        _ = _rpc.RespondErrorAsync(id, -32601, $"Unsupported ACP client method '{method}'.", _lifetime.Token);
    }

    private void HandleSessionEvent(JsonObject parameters)
    {
        if (parameters.GetString("sessionId") != SessionId)
        {
            return;
        }
        if (parameters.GetString("agentId") is not null)
        {
            return;
        }
        switch (parameters.GetString("type"))
        {
            case "assistant.turn_start":
                Publish(new TurnStarted(InitMessage()));
                break;
            case "session.usage_checkpoint":
                if (parameters.GetObject("data") is { } usage)
                {
                    Publish(new CopilotUsageReported(usage["totalNanoAiu"].AsWholeNumber(), usage["totalPremiumRequests"].AsWholeNumber(), usage));
                }
                break;
        }
    }

    private async Task HandlePermissionAsync(JsonNode id, JsonObject parameters)
    {
        var toolCall = parameters.GetObject("toolCall") ?? [];
        var toolName = toolCall.GetString("title") ?? "tool";
        var input = toolCall.GetObject("rawInput") ?? [];
        var call = CopilotToolCalls.From(toolName, input);
        var requestId = RpcIdText(id);
        var request = new PermissionRequest(requestId, toolName, toolCall.GetString("toolCallId"), input, call, parameters.GetString("reason"));
        Publish(new PermissionRequested(request));
        try
        {
            var decision = await request.Decision.WaitAsync(_lifetime.Token).ConfigureAwait(false);
            var options = parameters.GetArray("options")?.OfType<JsonObject>().ToArray() ?? [];
            var selected = decision is AllowDecision
                ? options.FirstOrDefault(o => o.GetString("kind") == "allow_once") ?? options.FirstOrDefault(o => o.GetString("kind")?.StartsWith("allow", StringComparison.Ordinal) == true)
                : options.FirstOrDefault(o => o.GetString("kind") == "reject_once");
            if (selected is null)
            {
                await _rpc.RespondAsync(id, new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } }, _lifetime.Token).ConfigureAwait(false);
                return;
            }
            await _rpc.RespondAsync(id, new JsonObject
            {
                ["outcome"] = new JsonObject { ["outcome"] = "selected", ["optionId"] = selected.GetString("optionId") },
            }, _lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await _rpc.RespondAsync(id, new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } }, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task HandleElicitationAsync(JsonNode id, JsonObject parameters)
    {
        var requestId = RpcIdText(id);
        var elicitationPayload = new JsonObject
        {
            ["mode"] = parameters.GetString("mode"),
            ["serverName"] = "GitHub Copilot",
            ["message"] = parameters.GetString("message"),
            ["requestedSchema"] = parameters.GetObject("requestedSchema")?.DeepClone(),
            ["title"] = parameters.GetString("message"),
            ["toolCallId"] = parameters.GetString("toolCallId"),
        };
        var request = new ElicitationRequest(new ControlRequestMessage(requestId, "elicitation", elicitationPayload, elicitationPayload));
        if (!ShowsElicitations)
        {
            request.Decline();
        }
        else
        {
            _elicitationRequests[requestId] = request;
            Publish(new ElicitationRequested(request));
        }
        try
        {
            var answer = await request.Answer.WaitAsync(_lifetime.Token).ConfigureAwait(false);
            await _rpc.RespondAsync(id, answer, _lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await _rpc.RespondAsync(id, new JsonObject { ["action"] = "cancel" }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _elicitationRequests.TryRemove(requestId, out _);
        }
    }

    private static string RpcIdText(JsonNode id) =>
        id is JsonValue value && value.TryGetValue<string>(out var text) ? text : id.ToJsonString();

    internal static AssistantMessage ToolUse(JsonObject update, string? model)
    {
        var id = update.GetString("toolCallId") ?? Guid.NewGuid().ToString("N");
        var name = update.GetString("title") ?? "tool";
        var input = update.GetObject("rawInput") ?? [];
        var raw = new JsonObject { ["type"] = "tool_use", ["id"] = id, ["name"] = name, ["input"] = input.DeepClone() };
        var block = new ToolUseBlock(id, name, input, raw) { Call = CopilotToolCalls.From(name, input) };
        return new AssistantMessage(id, model, [block], null, null, new JsonObject { ["type"] = "assistant" });
    }

    internal static UserMessage? ToolResult(JsonObject update)
    {
        if (update.GetString("status") is not ("completed" or "failed") || update.GetString("toolCallId") is not { } id)
        {
            return null;
        }
        var text = string.Join("\n", update.GetArray("content")?.OfType<JsonObject>().Select(c => c.GetObject("content")?.GetString("text") ?? c.GetObject("text")?.GetString("text") ?? c.GetString("text")).OfType<string>() ?? []);
        var raw = new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = id, ["content"] = text, ["is_error"] = update.GetString("status") == "failed" };
        var block = new ToolResultBlock(id, text, update.GetString("status") == "failed", raw);
        return new UserMessage([block], null, null, new JsonObject { ["type"] = "user" });
    }

    private void PublishPlan(JsonObject update)
    {
        var steps = update.GetArray("entries")?.OfType<JsonObject>().Select(step => (JsonNode)new JsonObject
        {
            ["content"] = step.GetString("content"),
            ["activeForm"] = step.GetString("content"),
            ["status"] = step.GetString("status") switch
            {
                "in_progress" => "in_progress",
                "completed" => "completed",
                _ => "pending",
            },
        }).ToArray() ?? [];
        var id = $"plan-{Guid.NewGuid():N}";
        var raw = new JsonObject { ["type"] = "copilot_plan", ["uuid"] = id };
        var tool = new ToolUseBlock(id, "TodoWrite", new JsonObject { ["todos"] = new JsonArray(steps) }, new JsonObject { ["type"] = "tool_use", ["id"] = id })
        {
            Call = new ToolCall(ToolKind.Todo, "TodoWrite"),
        };
        Publish(new AssistantMessageReceived(new AssistantMessage(id, _model, [tool], null, null, raw)));
        Publish(new ToolResultsReceived(new UserMessage([new ToolResultBlock(id, "Updated the to-do list.", false, new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = id })], null, null, raw)));
    }

    private void UpdateContext(JsonObject update)
    {
        var used = update.GetDouble("used") is { } current ? (long)current : 0;
        var size = update.GetDouble("size") is { } maximum ? (long)maximum : 0;
        _context = new ContextUsage(used, size, size > 0 ? 100.0 * used / size : 0, null, false, (JsonObject)update.DeepClone());
    }

    private async Task SetConfigOptionAsync(string configId, string value, CancellationToken cancellationToken)
    {
        await RequestAsync("session/set_config_option", new JsonObject
        {
            ["sessionId"] = SessionId,
            ["configId"] = configId,
            ["value"] = value,
        }, RequestTimeout, cancellationToken).ConfigureAwait(false);
    }

    private Task<JsonObject> RequestAsync(string method, JsonObject? parameters, TimeSpan timeout, CancellationToken cancellationToken) =>
        _rpc.RequestAsync(method, parameters, timeout, cancellationToken);

    private SystemInitMessage InitMessage() => new(SessionId ?? "", _model, _mode, _workingDirectory, Version, [], new JsonObject
    {
        ["type"] = "system",
        ["subtype"] = "init",
        ["session_id"] = SessionId,
        ["model"] = _model,
        ["permissionMode"] = _mode,
        ["cwd"] = _workingDirectory,
        ["capabilities"] = new JsonArray(),
    });

    private static IReadOnlyList<ModelInfo> ModelsFrom(JsonObject? models)
    {
        var entries = models?.GetArray("availableModels")?.OfType<JsonObject>() ?? [];
        return entries.Select(model =>
        {
            var id = model.GetString("modelId") ?? model.GetString("id") ?? "";
            var description = id == "auto" ? CopilotModelCatalog.AutoDescription : model.GetString("description");
            return new ModelInfo(id, null, model.GetString("name") ?? id, description, false, [])
            {
                IsDefault = id == models?.GetString("currentModelId"),
                UsageDetails = model.GetObject("_meta")?.GetString("copilotUsage") is { Length: > 0 } usage ? $"Usage: {usage}" : null,
            };
        }).Where(model => model.Value.Length > 0).ToArray();
    }

    private static IReadOnlyList<SlashCommandInfo> CommandsFrom(JsonArray? commands) =>
        commands?.OfType<JsonObject>()
            .Select(command => new SlashCommandInfo(command.GetString("name") ?? "", command.GetString("description"), command.GetString("inputHint")))
            .Where(command => command.Name.Length > 0).ToArray() ?? [];

    private bool TrySetState(SessionState expected, SessionState next)
    {
        if (_state != expected)
        {
            return false;
        }
        _state = next;
        Publish(new StateChanged(next));
        return true;
    }

    private void Publish(SessionEvent sessionEvent) => _events.Writer.TryWrite(sessionEvent);
}

internal static class CopilotToolCalls
{
    public static ToolCall From(string name, JsonObject input)
    {
        var normalized = name.Replace(' ', '_').ToLowerInvariant();
        var kind = normalized switch
        {
            "read_file" or "view_file" => ToolKind.Read,
            "edit_file" or "replace_string_in_file" => ToolKind.Edit,
            "create_file" or "write_file" => ToolKind.Write,
            "apply_patch" => ToolKind.Edit,
            "run_in_terminal" or "bash" or "shell" or "powershell" => ToolKind.Command,
            "grep_search" or "search_text" => ToolKind.Search,
            "file_search" or "list_dir" => ToolKind.Find,
            _ when normalized.StartsWith("mcp_", StringComparison.Ordinal) => ToolKind.Mcp,
            _ => ToolKind.Other,
        };
        return new ToolCall(kind, name)
        {
            Path = input.GetString("filePath") ?? input.GetString("path") ?? input.GetString("file_path"),
            Command = input.GetString("command") ?? input.GetString("cmd"),
            Content = input.GetString("content") ?? input.GetString("newText"),
            OldText = input.GetString("oldText"),
            NewText = input.GetString("newText"),
            Pattern = input.GetString("query") ?? input.GetString("pattern"),
            Where = input.GetString("directory") ?? input.GetString("path"),
        };
    }

}

public sealed class CopilotAuthenticationRequiredException(Exception inner)
    : Exception("GitHub Copilot CLI needs you to sign in. Use Copilot's own login flow, then restart the tab.", inner);
