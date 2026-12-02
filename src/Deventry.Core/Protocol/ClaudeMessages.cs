using System.Text.Json;
using System.Text.Json.Nodes;

namespace Deventry.Core.Protocol;

/// <summary>
/// A message Claude Code wrote to standard output in stream-json mode. Every message keeps its original JSON in
/// <see cref="Raw"/>, so fields Deventry doesn't model yet are still available.
/// </summary>
public abstract record ClaudeMessage(string Type, JsonObject Raw);

/// <summary><c>system/init</c>: sent at the start of each turn.</summary>
public sealed record SystemInitMessage(
    string SessionId,
    string? Model,
    string? PermissionMode,
    string? Cwd,
    string? ClaudeCodeVersion,
    IReadOnlyList<string> Capabilities,
    JsonObject Raw) : ClaudeMessage("system", Raw)
{
    /// <summary>The slash commands the session accepts, without the leading slash (DESIGN.md §5, "Composer").</summary>
    public IReadOnlyList<string> SlashCommands => Raw.GetStringList("slash_commands");

    /// <summary>The entries of <see cref="SlashCommands"/> bound to the terminal, such as <c>doctor</c>; not offered.</summary>
    public IReadOnlyList<string> TerminalSlashCommands => Raw.GetStringList("terminal_slash_commands");

    /// <summary>How many MCP servers the session has (<c>mcp_servers</c>), whether they connected or not.</summary>
    public int McpServerCount => Raw.GetArray("mcp_servers")?.Count ?? 0;

    /// <summary>
    /// Where the API key for the session's requests comes from (<c>apiKeySource</c>): <c>ANTHROPIC_API_KEY</c>,
    /// <c>apiKeyHelper</c>, <c>/login managed key</c>, or <c>none</c> for a claude.ai sign-in, a bearer token or a cloud
    /// provider. Null when Claude Code doesn't say.
    /// </summary>
    public string? ApiKeySource => Raw.GetString("apiKeySource");
}

/// <summary>
/// Any other <c>system</c> message, such as <c>status</c>, <c>task_started</c> or <c>api_retry</c>. The subtypes
/// Deventry reads have typed views (<see cref="HookRun"/> and the rest), null for every other subtype.
/// </summary>
public sealed record SystemMessage(string Subtype, JsonObject Raw) : ClaudeMessage("system", Raw)
{
    /// <summary><c>hook_started</c>, <c>hook_progress</c> or <c>hook_response</c>: a hook's run.</summary>
    public HookRunNotice? HookRun => HookRunNotice.From(this);

    /// <summary><c>api_retry</c>: a failed API request about to be tried again.</summary>
    public ApiRetryNotice? ApiRetry => ApiRetryNotice.From(this);

    /// <summary><c>compact_boundary</c>: the conversation was compacted.</summary>
    public CompactBoundaryNotice? CompactBoundary => CompactBoundaryNotice.From(this);

    /// <summary><c>status</c>: what Claude Code is busy with, such as compacting the conversation.</summary>
    public StatusNotice? Status => StatusNotice.From(this);

    /// <summary><c>informational</c>: one of Claude Code's notices, or a hook's message to the user.</summary>
    public InformationalNotice? Informational => InformationalNotice.From(this);

    /// <summary><c>permission_denied</c>: a tool call denied without asking.</summary>
    public PermissionDeniedNotice? PermissionDenied => PermissionDeniedNotice.From(this);

    /// <summary><c>elicitation_complete</c>: an MCP server's URL request is done.</summary>
    public ElicitationCompleteNotice? ElicitationComplete => ElicitationCompleteNotice.From(this);
}

public sealed record AssistantMessage(
    string? MessageId,
    string? Model,
    IReadOnlyList<ContentBlock> Content,
    string? ParentToolUseId,
    string? Error,
    JsonObject Raw) : ClaudeMessage("assistant", Raw)
{
    /// <summary>The transcript entry's id, when Claude Code gives it.</summary>
    public string? Uuid => Raw.GetString("uuid");

    /// <summary>
    /// Why this turn carries on one a restart cut off, such as <c>interrupted_turn</c>: Claude Code runs it again, or
    /// (by 2.1.300) goes on from its tool calls or the permission prompt it took over. Null for an ordinary reply.
    /// </summary>
    public string? ResumeReason => Raw.GetString("resume_reason");

    /// <summary>
    /// What the call wrote to the prompt cache at each lifetime (<c>message.usage.cache_creation</c>), when its usage
    /// says (DESIGN.md §6, "Prompt cache"). Repeated on each message of the call, like the rest of its usage.
    /// </summary>
    public PromptCacheWrites? CacheWrites => PromptCacheWrites.From(Raw.GetObject("message")?.GetObject("usage"));
}

/// <summary>
/// A <c>user</c> message from Claude Code: tool results (with structured details in <see cref="ToolUseResult"/>),
/// or local command output such as the note that follows a model change.
/// </summary>
public sealed record UserMessage(
    IReadOnlyList<ContentBlock> Content,
    JsonNode? ToolUseResult,
    string? ParentToolUseId,
    JsonObject Raw) : ClaudeMessage("user", Raw)
{
    private const string LocalCommandStart = "<local-command-stdout>";
    private const string LocalCommandEnd = "</local-command-stdout>";

    /// <summary>The transcript entry's id, when Claude Code gives it.</summary>
    public string? Uuid => Raw.GetString("uuid");

    /// <summary>A prompt the host sent, echoed back (<c>--replay-user-messages</c>), not a tool's result.</summary>
    public bool IsReplay => Raw.GetBool("isReplay") == true;

    /// <summary>Who the message is from, when Claude Code says (<c>origin</c>); null when it doesn't.</summary>
    public MessageOrigin? Origin => MessageOrigin.Read(Raw.GetObject("origin"));

    /// <summary>
    /// The text of a prompt (<see cref="IsReplay"/>): its content when that's a string, else its text blocks joined by
    /// new lines. Null when the message has no content.
    /// </summary>
    public string? PromptText => Raw.GetObject("message")?["content"] switch
    {
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        JsonArray => string.Join("\n", Content.OfType<TextBlock>().Select(b => b.Text)),
        _ => null,
    };

    /// <summary>
    /// Whether the call <paramref name="toolUseId"/> was cut off by an interrupt or a stop: Claude Code marks it in
    /// <c>tool_result_meta</c>.
    /// </summary>
    public bool WasInterrupted(string toolUseId) =>
        Raw.GetArray("tool_result_meta") is { } meta
        && meta.OfType<JsonObject>().Any(m => m.GetString("id") == toolUseId && m.GetString("non_execution_kind") == "interrupted");

    /// <summary>The text of a local command's output (for example "Set model to …"), or null.</summary>
    public string? LocalCommandOutput
    {
        get
        {
            if (Content is not [TextBlock text])
            {
                return null;
            }
            var value = text.Text.Trim();
            return value.StartsWith(LocalCommandStart, StringComparison.Ordinal) && value.EndsWith(LocalCommandEnd, StringComparison.Ordinal)
                ? value[LocalCommandStart.Length..^LocalCommandEnd.Length]
                : null;
        }
    }
}

/// <summary>A partial streaming event (requires <c>--include-partial-messages</c>).</summary>
public sealed record StreamEventMessage(JsonObject Event, string? ParentToolUseId, JsonObject Raw) : ClaudeMessage("stream_event", Raw)
{
    public string? TextDelta => Delta("text_delta", "text");

    public string? ThinkingDelta => Delta("thinking_delta", "thinking");

    private string? Delta(string deltaType, string field) =>
        Event.GetString("type") == "content_block_delta" && Event.GetObject("delta") is { } delta && delta.GetString("type") == deltaType
            ? delta.GetString(field)
            : null;
}

/// <summary>The end of a turn.</summary>
public sealed record ResultMessage(
    string Subtype,
    bool IsError,
    string? Result,
    string? TerminalReason,
    string? SessionId,
    double? TotalCostUsd,
    JsonObject? Usage,
    JsonObject? ModelUsage,
    JsonObject Raw) : ClaudeMessage("result", Raw)
{
    /// <summary>What a turn the user stopped ends with (<see cref="TerminalReason"/>), whichever its agent.</summary>
    public const string Stopped = "aborted_streaming";

    /// <summary>How the turn ended, in words every agent's turn has (DESIGN.md §13, "Agents as plugins").</summary>
    public Agents.TurnOutcome Outcome => TerminalReason == Stopped ? Agents.TurnOutcome.Stopped
        : IsError ? Agents.TurnOutcome.Failed
        : Agents.TurnOutcome.Completed;

    public double? DurationMs => Raw.GetDouble("duration_ms");

    public int? NumTurns => Raw.GetDouble("num_turns") is { } turns ? (int)turns : null;

    /// <summary>
    /// What the turn wrote to the prompt cache at each lifetime (<c>usage.cache_creation</c>; DESIGN.md §6, "Prompt
    /// cache"). Null when its usage doesn't say.
    /// </summary>
    public PromptCacheWrites? CacheWrites => PromptCacheWrites.From(Usage);
}

public sealed record RateLimitEventMessage(JsonObject Info, JsonObject Raw) : ClaudeMessage("rate_limit_event", Raw);

/// <summary>
/// <c>tool_progress</c>: a running tool call is still going. For the <c>Agent</c> tool, <see cref="ParentToolUseId"/>
/// names the subagent, and <c>subagent_retry</c> in <see cref="ClaudeMessage.Raw"/> says it's waiting out an API error.
/// </summary>
public sealed record ToolProgressMessage(
    string? ToolUseId,
    string? ToolName,
    string? ParentToolUseId,
    double? ElapsedSeconds,
    bool IsHeartbeat,
    JsonObject Raw) : ClaudeMessage("tool_progress", Raw);

public sealed record AuthStatusMessage(bool IsAuthenticating, IReadOnlyList<string> Output, string? Error, JsonObject Raw) : ClaudeMessage("auth_status", Raw);

/// <summary>A control request from Claude Code, such as <c>can_use_tool</c>.</summary>
public sealed record ControlRequestMessage(string RequestId, string Subtype, JsonObject Request, JsonObject Raw) : ClaudeMessage("control_request", Raw);

/// <summary>Claude Code's answer to a control request Deventry sent.</summary>
public sealed record ControlResponseMessage(string RequestId, bool IsSuccess, JsonObject? Response, string? Error, JsonObject Raw) : ClaudeMessage("control_response", Raw);

/// <summary>Claude Code withdrawing a control request it sent earlier.</summary>
public sealed record ControlCancelRequestMessage(string RequestId, JsonObject Raw) : ClaudeMessage("control_cancel_request", Raw);

/// <summary>The conversation was replaced without ending the session, for example by <c>/clear</c> (DESIGN.md §13).</summary>
public sealed record ConversationResetMessage(string? NewConversationId, string? Trigger, JsonObject Raw) : ClaudeMessage("conversation_reset", Raw);

/// <summary>
/// When Claude Code compacts the conversation by itself (<b>undocumented</b>): sent at the start of each turn, with the
/// context window it works to and the token count that triggers compaction (DESIGN.md §6, "Per-tab context").
/// </summary>
public sealed record AutocompactStateMessage(bool Enabled, long? EffectiveWindow, long? Threshold, JsonObject Raw) : ClaudeMessage("autocompact_state", Raw);

/// <summary>
/// <c>prompt_suggestion</c>: what Claude Code predicts the user will send next, after a turn that produced one
/// (<c>--prompt-suggestions</c>; DESIGN.md §5, "Prompt suggestions").
/// </summary>
public sealed record PromptSuggestionMessage(string Suggestion, JsonObject Raw) : ClaudeMessage("prompt_suggestion", Raw);

/// <summary>A type Deventry knows about and deliberately skips, such as <c>active_goal</c>. Not counted as unknown.</summary>
public sealed record IgnoredMessage(string MessageType, JsonObject Raw) : ClaudeMessage(MessageType, Raw);

/// <summary>A message type Deventry doesn't know yet. Skipped, and counted for diagnostics (DESIGN.md §16).</summary>
public sealed record UnknownMessage(string MessageType, JsonObject Raw) : ClaudeMessage(MessageType, Raw);
