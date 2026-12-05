using Deventry.Core.Agents;
using Deventry.Core.History;

namespace Deventry.Agents.ClaudeCode;

/// <summary>
/// Claude Code's past sessions (DESIGN.md §9, "History"): the transcripts in its projects folder, through History's index
/// of them, which the App keeps once it knows the folder (<paramref name="index"/>).
/// </summary>
public sealed class ClaudeCodeHistory(Func<HistoryIndex?> index) : IAgentHistory
{
    public async Task<IReadOnlyList<SessionSummary>> ScanAsync(Action<SessionSummary>? found = null, CancellationToken cancellationToken = default) =>
        index() is { } history ? await history.ScanAsync(found, cancellationToken).ConfigureAwait(false) : [];

    public async Task<IReadOnlyDictionary<string, SessionSummary?>> SummarizeAsync(IReadOnlyList<string> files, CancellationToken cancellationToken = default) =>
        index() is { } history
            ? await history.SummarizeAsync(files, cancellationToken).ConfigureAwait(false)
            : files.Distinct(StringComparer.Ordinal).ToDictionary(f => f, HistoryIndex.ReadSummary, StringComparer.Ordinal);

    public ReplyFormat Replies => ReplySearch.ClaudeCode;

    /// <summary>The transcript, <c>&lt;id&gt;.jsonl</c> in a project's folder, and the folder beside it of its subagents and tools' results.</summary>
    public IReadOnlyList<string> SessionFiles(string transcript)
    {
        if (index() is not { } history || !AgentFolders.IsDirectlyIn(transcript, history.ProjectsDirectory, depth: 2)
            || !transcript.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }
        var beside = transcript[..^".jsonl".Length];
        return Directory.Exists(beside) ? [transcript, beside] : [transcript];
    }
}
