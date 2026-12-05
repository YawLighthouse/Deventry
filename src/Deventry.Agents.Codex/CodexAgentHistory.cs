using Deventry.Core.Agents;
using Deventry.Core.History;

namespace Deventry.Agents.Codex;

/// <summary>
/// Codex's past sessions (DESIGN.md §18, "Codex, a second agent", "History"): the session files in its folder
/// (<paramref name="homes"/>), and the library's copies, which are session files too.
/// </summary>
/// <param name="homes">
/// Codex's own folder, then each account's (DESIGN.md §18, "Agents side by side", step 8), whose sessions History lists
/// together; a session opened from one goes on under its account.
/// </param>
public sealed class CodexAgentHistory(Func<IReadOnlyList<string>> homes) : IAgentHistory
{
    public Task<IReadOnlyList<SessionSummary>> ScanAsync(Action<SessionSummary>? found = null, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<SessionSummary> sessions = [.. homes().SelectMany(folder => CodexHistory.Scan(folder, cancellationToken))];
        foreach (var session in sessions)
        {
            found?.Invoke(session);
        }
        return Task.FromResult(sessions);
    }

    public Task<IReadOnlyDictionary<string, SessionSummary?>> SummarizeAsync(IReadOnlyList<string> files, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<string, SessionSummary?>>(
            files.Distinct(StringComparer.Ordinal).ToDictionary(f => f, f => CodexHistory.Read(f), StringComparer.Ordinal));

    public ReplyFormat Replies => CodexHistory.Replies;

    /// <summary>The session file, in <c>sessions/&lt;year&gt;/&lt;month&gt;/&lt;day&gt;</c>. Its name in <c>session_index.jsonl</c> stays: Codex lists nothing by it alone.</summary>
    public IReadOnlyList<string> SessionFiles(string transcript) =>
        homes().Any(folder => AgentFolders.IsDirectlyIn(transcript, Path.Combine(folder, "sessions"), depth: 4))
        && transcript.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ? [transcript] : [];
}
