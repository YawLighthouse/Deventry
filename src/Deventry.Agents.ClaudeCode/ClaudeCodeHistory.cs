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
}
