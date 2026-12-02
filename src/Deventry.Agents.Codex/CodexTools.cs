using System.Text.Json.Nodes;
using Deventry.Core.Threads;

namespace Deventry.Agents.Codex;

/// <summary>A call Codex made to one of Deventry's own tools (<c>item/tool/call</c>), which the tab answers.</summary>
/// <param name="Tool">The tool's name, such as <see cref="CodexTools.SendMessage"/>.</param>
/// <param name="ThreadId">The thread that made it: the tab's own, or one of its subagents'.</param>
public sealed record CodexToolCall(string Tool, JsonObject Arguments, string? ThreadId);

/// <summary>The answer to a <see cref="CodexToolCall"/>: what Codex reads, and whether the tool did what was asked.</summary>
public sealed record CodexToolAnswer(string Text, bool Success);

/// <summary>
/// Deventry's own tools, which every Codex thread it starts has (DESIGN.md §18, "Threads"): given as dynamic tools at
/// the thread's start, which Codex keeps with the thread and restores on resume, and answered by the tab, as Claude
/// Code's <c>SendMessage</c> is answered by Deventry's hook.
/// </summary>
public static class CodexTools
{
    /// <summary>A thread's message to one of its sub-threads.</summary>
    public const string SendMessage = ThreadMessages.ToolName;

    /// <summary>Every tool, as <c>thread/start</c>'s <c>dynamicTools</c> takes them.</summary>
    public static JsonArray All() => [SendMessageSpec()];

    private static JsonObject SendMessageSpec() => new()
    {
        ["type"] = "function",
        ["name"] = SendMessage,
        ["description"] = ThreadMessages.ToolDescription,
        ["inputSchema"] = ThreadMessages.ToolParameters(),
    };
}
