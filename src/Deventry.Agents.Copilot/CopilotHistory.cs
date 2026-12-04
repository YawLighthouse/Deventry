using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Agents;
using Deventry.Core.Files;
using Deventry.Core.History;
using Deventry.Core.Json;
using Deventry.Core.Protocol;

namespace Deventry.Agents.Copilot;

/// <summary>
/// Copilot's past sessions for History (DESIGN.md §18, "GitHub Copilot CLI, a third agent"): a folder for each in its
/// folder's <c>session-state</c>, named by the session's id, with its events in <c>events.jsonl</c> and its name and folder
/// in <c>workspace.yaml</c>. Only summaries are read; Copilot replays a conversation itself when its session is loaded.
/// Adapted from GitHub Copilot CLI support by Nicholas Helish (pull request #152).
/// </summary>
public static class CopilotHistory
{
    /// <summary>How its events keep its replies, for <b>Search replies too</b>: <c>assistant.message</c>'s content.</summary>
    public static ReplyFormat Replies { get; } = new(
        line => line.Contains("\"assistant.message\"", StringComparison.Ordinal),
        entry => entry.GetString("type") == "assistant.message" && entry.GetObject("data")?.GetString("content") is { Length: > 0 } text ? [text] : []);

    /// <summary>Its sessions in <paramref name="home"/>, newest first.</summary>
    public static IReadOnlyList<SessionSummary> Scan(string home, CancellationToken cancellationToken = default)
    {
        var root = Path.Combine(home, "session-state");
        if (!Directory.Exists(root))
        {
            return [];
        }
        string[] folders;
        try
        {
            folders = Directory.GetDirectories(root, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
        var sessions = new List<SessionSummary>();
        foreach (var folder in folders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Read(Path.Combine(folder, "events.jsonl")) is { } summary)
            {
                sessions.Add(summary);
            }
        }
        return [.. sessions.OrderByDescending(s => s.LastActivity)];
    }

    /// <summary>A session's summary from its <c>events.jsonl</c>; null for one that can't be read, or has nothing in it.</summary>
    public static SessionSummary? Read(string eventsFile)
    {
        try
        {
            var file = new FileInfo(eventsFile);
            if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return null;
            }
            return Read(file, new FileInfo(Path.Combine(file.DirectoryName!, "workspace.yaml")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static SessionSummary? Read(FileInfo file, FileInfo workspace)
    {
        string? id = null, folder = null, branch = null, first = null;
        var prompts = new StringBuilder();
        var count = 0;
        using (var reader = new StreamReader(SharedFile.OpenRead(file.FullName)))
        {
            while (reader.ReadLine() is { } line)
            {
                if (!line.Contains("\"user.message\"", StringComparison.Ordinal) && !line.Contains("\"assistant.message\"", StringComparison.Ordinal)
                    && !line.Contains("\"session.", StringComparison.Ordinal))
                {
                    continue;
                }
                JsonObject? entry;
                try
                {
                    entry = JsonTree.ParseObject(line);
                }
                catch (JsonException)
                {
                    // Including an unfinished last line while Copilot is writing.
                    continue;
                }
                // A subagent's messages aren't the session's.
                if (entry?.GetObject("data") is not { } data || entry.GetString("agentId") is not null)
                {
                    continue;
                }
                switch (entry.GetString("type"))
                {
                    case "session.start" or "session.journal_link":
                        id ??= data.GetString("sessionId");
                        (folder, branch) = Where(data, folder, branch);
                        break;
                    case "session.resume" or "session.context_changed":
                        (folder, branch) = Where(data, folder, branch);
                        break;
                    case "user.message" when data.GetString("content") is { Length: > 0 } text:
                        first ??= HistoryIndex.Preview(text);
                        if (prompts.Length < HistoryIndex.SearchTextLength)
                        {
                            prompts.AppendLine(HistoryIndex.Preview(text, HistoryIndex.SearchPromptLength));
                        }
                        count++;
                        break;
                    case "assistant.message" when data.GetString("content") is { Length: > 0 }:
                        count++;
                        break;
                }
            }
        }
        if (id is null || id != file.Directory!.Name)
        {
            return null;
        }
        var (name, summary, workspaceFolder, workspaceBranch) = ReadWorkspace(workspace);
        folder ??= workspaceFolder;
        branch ??= workspaceBranch;
        var title = string.IsNullOrWhiteSpace(name) ? summary : name;
        if (count == 0 && title is null)
        {
            return null;
        }
        var path = folder is not null && Path.IsPathFullyQualified(folder) && folder.IndexOf('\0') < 0 ? folder : null;
        return new SessionSummary(id, file.FullName, path, title, first, count, file.LastWriteTimeUtc, branch, null,
            prompts.ToString(0, Math.Min(prompts.Length, HistoryIndex.SearchTextLength))) { Agent = CopilotAgent.KindName };
    }

    private static (string? Folder, string? Branch) Where(JsonObject data, string? folder, string? branch)
    {
        var context = data.GetObject("context") ?? data;
        return (context.GetString("cwd") ?? folder, context.GetString("branch") ?? branch);
    }

    /// <summary>The top-level fields Copilot writes in <c>workspace.yaml</c>: its name, summary, folder and branch.</summary>
    private static (string? Name, string? Summary, string? Folder, string? Branch) ReadWorkspace(FileInfo workspace)
    {
        string? name = null, summary = null, folder = null, branch = null;
        try
        {
            if (workspace.Exists && (workspace.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                using var reader = new StreamReader(SharedFile.OpenRead(workspace.FullName));
                while (reader.ReadLine() is { } line)
                {
                    if (line.StartsWith("name:", StringComparison.Ordinal))
                    {
                        name = Scalar(line[5..]);
                    }
                    else if (line.StartsWith("summary:", StringComparison.Ordinal))
                    {
                        summary = Scalar(line[8..]);
                    }
                    else if (line.StartsWith("cwd:", StringComparison.Ordinal))
                    {
                        folder = Scalar(line[4..]);
                    }
                    else if (line.StartsWith("branch:", StringComparison.Ordinal))
                    {
                        branch = Scalar(line[7..]);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Its events say the rest.
        }
        return (name, summary, folder, branch);
    }

    /// <summary>A YAML scalar as Copilot writes one: plain, or quoted. Any other form is left for the events to say.</summary>
    private static string? Scalar(string raw)
    {
        var value = raw.Trim();
        if (value is "" or "null" or "~" || value[0] is '|' or '>' or '&' or '*' or '!' or '#')
        {
            return null;
        }
        if (value[0] == '"')
        {
            try
            {
                return JsonSerializer.Deserialize<string>(value);
            }
            catch (JsonException)
            {
                return null;
            }
        }
        return value[0] == '\'' ? value.Length >= 2 && value[^1] == '\'' ? value[1..^1].Replace("''", "'", StringComparison.Ordinal) : null : value;
    }
}

/// <summary>Copilot's past sessions as History reads every agent's (<see cref="IAgentHistory"/>), from its folder.</summary>
public sealed class CopilotAgentHistory(Func<string?> home) : IAgentHistory
{
    public Task<IReadOnlyList<SessionSummary>> ScanAsync(Action<SessionSummary>? found = null, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<SessionSummary> sessions = home() is { } folder ? CopilotHistory.Scan(folder, cancellationToken) : [];
        foreach (var session in sessions)
        {
            found?.Invoke(session);
        }
        return Task.FromResult(sessions);
    }

    public Task<IReadOnlyDictionary<string, SessionSummary?>> SummarizeAsync(IReadOnlyList<string> files, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<string, SessionSummary?>>(
            files.Distinct(StringComparer.Ordinal).ToDictionary(f => f, CopilotHistory.Read, StringComparer.Ordinal));

    public ReplyFormat Replies => CopilotHistory.Replies;

    /// <summary>A copilot has it open: each process that does keeps an <c>inuse.&lt;…&gt;.lock</c> in its folder.</summary>
    public bool IsInUse(string transcript)
    {
        try
        {
            return Path.GetDirectoryName(transcript) is { } folder && Directory.Exists(folder)
                && Directory.EnumerateFiles(folder, "inuse.*.lock").Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The session's folder in <c>session-state</c>, its events and everything else Copilot keeps for it.</summary>
    public IReadOnlyList<string> SessionFiles(string transcript) =>
        home() is { } folder && AgentFolders.IsDirectlyIn(transcript, Path.Combine(folder, "session-state"), depth: 2)
        && Path.GetFileName(transcript) == "events.jsonl" ? [Path.GetDirectoryName(transcript)!] : [];
}
