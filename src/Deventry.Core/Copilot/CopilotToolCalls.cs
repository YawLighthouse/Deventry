using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Core.Copilot;

/// <summary>
/// Copilot CLI's ACP tool calls as Deventry's (DESIGN.md §18, "GitHub Copilot CLI, through ACP"). ACP doesn't name the
/// tool: its <c>title</c> says what the call does in words ("Viewing …\README.md"), and its <c>kind</c> is coarse (grep
/// and glob are both <c>read</c>). So a call is read by its <c>rawInput</c>'s shape first, then its kind.
/// </summary>
internal static class CopilotToolCalls
{
    /// <summary>The labels Copilot's calls are shown with, as Codex's are, since ACP gives no tool names.</summary>
    public const string ReadFile = "Read file";
    public const string CreateFile = "Create file";
    public const string EditFile = "Edit file";
    public const string DeleteFile = "Delete file";
    public const string Shell = "Shell";
    public const string ShellOutput = "Shell output";
    public const string Search = "Search";
    public const string FindFiles = "Find files";
    public const string Fetch = "Fetch";
    public const string WebSearch = "Web search";
    public const string Subagent = "Subagent";
    public const string Skill = "Skill";

    /// <summary>
    /// The label and kind of an ACP <c>ToolCall</c>: a <c>tool_call</c> update, or a permission request's
    /// <c>toolCall</c>, whose input is the change as a diff (<c>{fileName, diff}</c>) rather than the tool's own.
    /// </summary>
    public static (string Name, ToolCall Call) From(JsonObject toolCall)
    {
        var title = toolCall.GetString("title") ?? "";
        var kind = toolCall.GetString("kind");
        var input = toolCall.GetObject("rawInput") ?? [];
        var diff = toolCall.GetArray("content")?.OfType<JsonObject>().FirstOrDefault(c => c.GetString("type") == "diff");
        var path = input.GetString("path") ?? input.GetString("fileName")
            ?? toolCall.GetArray("locations")?.OfType<JsonObject>().Select(l => l.GetString("path")).FirstOrDefault(p => p is not null)
            ?? diff?.GetString("path");

        if (input.GetString("file_text") is { } content)
        {
            return (CreateFile, new ToolCall(ToolKind.Write, CreateFile) { Path = path, Content = content });
        }
        if (input.ContainsKey("old_str") || input.ContainsKey("new_str"))
        {
            return (EditFile, new ToolCall(ToolKind.Edit, EditFile) { Path = path, OldText = input.GetString("old_str") ?? "", NewText = input.GetString("new_str") ?? "" });
        }
        if (input.GetString("diff") is { } unified)
        {
            return (EditFile, new ToolCall(ToolKind.Edit, EditFile) { Path = path, Hunks = HunksOf(unified) });
        }
        if (input.ContainsKey("agent_type"))
        {
            var description = input.GetString("description") ?? input.GetString("name");
            return (Subagent, new ToolCall(ToolKind.Agent, Subagent)
            {
                SubagentType = input.GetString("agent_type"),
                Description = description,
                Prompt = input.GetString("prompt"),
            });
        }
        if (input.GetString("skill") is { } skill)
        {
            return (Skill, new ToolCall(ToolKind.Skill, Skill) { Skill = skill });
        }
        if (kind == "execute" || input.ContainsKey("command"))
        {
            return (Shell, new ToolCall(ToolKind.Command, Shell) { Command = input.GetString("command") ?? title, Description = input.GetString("description") });
        }
        if (input.ContainsKey("shellId"))
        {
            return (ShellOutput, new ToolCall(ToolKind.CommandOutput, ShellOutput));
        }
        if (input.GetString("pattern") is { } pattern)
        {
            var where = input.GetArray("paths")?.OfType<JsonValue>().Select(p => p.TryGetValue<string>(out var s) ? s : null).FirstOrDefault(p => p is not null) ?? input.GetString("path");
            return title.StartsWith("Finding files", StringComparison.Ordinal)
                ? (FindFiles, new ToolCall(ToolKind.Find, FindFiles) { Pattern = pattern, Where = where })
                : (Search, new ToolCall(ToolKind.Search, Search) { Pattern = pattern, Where = where });
        }
        if (input.GetString("url") is { } url)
        {
            return (Fetch, new ToolCall(ToolKind.WebFetch, Fetch) { Url = url });
        }
        if (kind is "fetch" or "search" && input.GetString("query") is { } query)
        {
            return (WebSearch, new ToolCall(ToolKind.WebSearch, WebSearch) { Query = query });
        }
        return kind switch
        {
            "read" when path is not null => (ReadFile, new ToolCall(ToolKind.Read, ReadFile) { Path = path, FromLine = FromLine(input) }),
            "edit" or "move" when diff is not null => (EditFile, new ToolCall(ToolKind.Edit, EditFile) { Path = path, OldText = diff.GetString("oldText") ?? "", NewText = diff.GetString("newText") ?? "" }),
            "edit" or "move" => (EditFile, new ToolCall(ToolKind.Edit, EditFile) { Path = path }),
            "delete" => (DeleteFile, new ToolCall(ToolKind.Delete, DeleteFile) { Path = path }),
            "search" => (Search, new ToolCall(ToolKind.Search, Search) { Where = path }),
            _ => (Label(title), new ToolCall(ToolKind.Other, Label(title)) { Path = path }),
        };
    }

    /// <summary>A view's first line, when it doesn't start at the top (<c>view_range: [from, to]</c>).</summary>
    private static int? FromLine(JsonObject input) =>
        input.GetArray("view_range") is [JsonValue first, ..] && first.TryGetValue<int>(out var line) && line > 1 ? line : null;

    /// <summary>A unified diff's hunks, from its first <c>@@</c>, without the file headers before them.</summary>
    internal static string? HunksOf(string diff)
    {
        if (diff.StartsWith("@@", StringComparison.Ordinal))
        {
            return diff;
        }
        var at = diff.IndexOf("\n@@", StringComparison.Ordinal);
        return at < 0 ? null : diff[(at + 1)..];
    }

    private static string Label(string title) => title.Length > 0 ? title : "Tool";
}
