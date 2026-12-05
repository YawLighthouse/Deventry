using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Json;
using Deventry.Core.Protocol;

namespace Deventry.Core.History;

/// <summary>
/// How an agent writes its replies in its transcript, for <see cref="ReplySearch"/>: which lines may be one, cheaply,
/// before they're parsed, and the reply's text in one that is. Subagents' replies aren't the agent's.
/// </summary>
public sealed record ReplyFormat(Func<string, bool> MightBeReply, Func<JsonObject, IEnumerable<string>> Texts);

/// <summary>
/// History's <b>Search replies too</b> (DESIGN.md §9, "History"): looks through the text of the agent's replies in one
/// transcript, on demand. Replies aren't kept in History's cache, which only holds prompts, so this reads the file;
/// it skips lines cheaply before parsing them, as the index does.
/// </summary>
public static class ReplySearch
{
    /// <summary>About how much of the reply a snippet shows on each side of the match.</summary>
    public const int SnippetContext = 60;

    private const string AssistantType = "\"type\":\"assistant\"";
    private const string TextBlock = "\"type\":\"text\"";
    private const string SidechainFlag = "\"isSidechain\":true";

    /// <summary>Claude Code's transcripts: <c>assistant</c> lines' text blocks, not a subagent's (<c>isSidechain</c>).</summary>
    public static ReplyFormat ClaudeCode { get; } = new(
        line => line.Contains(AssistantType, StringComparison.Ordinal) && line.Contains(TextBlock, StringComparison.Ordinal)
            && !line.Contains(SidechainFlag, StringComparison.Ordinal),
        ClaudeReplyTexts);

    /// <summary>
    /// Whether every word of <paramref name="words"/> that isn't in <paramref name="knownText"/> (the title, prompts and
    /// folder search already looked through) is in one of the agent's replies, ignoring case. Returns a snippet of the
    /// first reply that has one of them, or null when some word is in neither. Subagents' replies don't count.
    /// </summary>
    /// <param name="format">How the agent writes its transcript; Claude Code's when null.</param>
    public static string? Find(string transcriptPath, IReadOnlyList<string> words, string knownText, CancellationToken cancellationToken = default,
        ReplyFormat? format = null)
    {
        format ??= ClaudeCode;
        var missing = words.Where(w => !knownText.Contains(w, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (missing.Count == 0)
        {
            return null;
        }
        string? snippet = null;
        try
        {
            using var stream = new FileStream(transcriptPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!format.MightBeReply(line)
                    // Every missing word is in the line somewhere, or it can't be in its text.
                    || !missing.Any(w => line.Contains(w, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                foreach (var text in ReplyTexts(line, format))
                {
                    for (var i = missing.Count - 1; i >= 0; i--)
                    {
                        var at = text.IndexOf(missing[i], StringComparison.OrdinalIgnoreCase);
                        if (at < 0)
                        {
                            continue;
                        }
                        snippet ??= Snippet(text, at, missing[i].Length);
                        missing.RemoveAt(i);
                    }
                    if (missing.Count == 0)
                    {
                        return snippet;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Gone or locked: not a match this time.
        }
        return null;
    }

    /// <summary>How much of a transcript's end <see cref="Last"/> reads first, growing four times over until it finds a reply.</summary>
    internal const int TailWindow = 256 * 1024;

    /// <summary>About how much of the last reply <see cref="Last"/> keeps.</summary>
    public const int LastReplyLength = 2_000;

    /// <summary>
    /// The agent's last reply in a transcript, for the session's details in History (DESIGN.md §9, "History"): read from
    /// the file's end, so a long session's isn't read whole. Its text blocks are joined, and a long one is cut short with
    /// …. Null when there's none, or the file can't be read. Subagents' replies don't count.
    /// </summary>
    /// <param name="format">How the agent writes its transcript; Claude Code's when null.</param>
    public static string? Last(string transcriptPath, ReplyFormat? format = null, CancellationToken cancellationToken = default)
    {
        format ??= ClaudeCode;
        try
        {
            using var stream = new FileStream(transcriptPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = stream.Length;
            for (var window = (long)TailWindow; ; window *= 4)
            {
                var start = Math.Max(0, length - window);
                stream.Position = start;
                using var reader = new StreamReader(stream, leaveOpen: true);
                if (start > 0)
                {
                    // The window starts part-way through a line.
                    reader.ReadLine();
                }
                string? last = null;
                while (reader.ReadLine() is { } line)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (format.MightBeReply(line) && string.Join("\n\n", ReplyTexts(line, format)) is { Length: > 0 } text)
                    {
                        last = text;
                    }
                }
                if (last is not null || start == 0)
                {
                    return last is null ? null : Shorten(last.Trim());
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        static string Shorten(string text)
        {
            if (text.Length <= LastReplyLength)
            {
                return text;
            }
            var end = char.IsLowSurrogate(text[LastReplyLength]) ? LastReplyLength - 1 : LastReplyLength;
            return text[..end].TrimEnd() + "…";
        }
    }

    private static IEnumerable<string> ReplyTexts(string line, ReplyFormat format)
    {
        JsonObject? entry;
        try
        {
            entry = JsonTree.ParseObject(line);
        }
        catch (JsonException)
        {
            return [];
        }
        return entry is null ? [] : format.Texts(entry);
    }

    private static IEnumerable<string> ClaudeReplyTexts(JsonObject entry)
    {
        if (entry.GetString("type") != "assistant" || entry.GetBool("isSidechain") == true
            || entry.GetObject("message")?.GetArray("content") is not { } content)
        {
            yield break;
        }
        foreach (var block in content.OfType<JsonObject>())
        {
            if (block.GetString("type") == "text" && block.GetString("text") is { Length: > 0 } text)
            {
                yield return text;
            }
        }
    }

    /// <summary>The match with some text either side, on one line, with … where it was cut.</summary>
    internal static string Snippet(string text, int at, int length)
    {
        var start = Math.Max(0, at - SnippetContext);
        var end = Math.Min(text.Length, at + length + SnippetContext);
        // Don't split a surrogate pair at either end.
        if (start > 0 && char.IsLowSurrogate(text[start]))
        {
            start--;
        }
        if (end < text.Length && char.IsLowSurrogate(text[end]))
        {
            end++;
        }
        var middle = string.Join(' ', text[start..end].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return $"{(start > 0 ? "…" : "")}{middle}{(end < text.Length ? "…" : "")}";
    }
}
