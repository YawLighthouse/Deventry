using Deventry.Core.History;

namespace Deventry.Core.Agents;

/// <summary>
/// An agent's past sessions on this machine, for History and the sidebar's projects (DESIGN.md §9, "History"): its own
/// folder's, read as it keeps them, and the copies the session library keeps of them.
/// </summary>
public interface IAgentHistory
{
    /// <summary>Its sessions here, newest first, each handed to <paramref name="found"/> as it's read. Reads files.</summary>
    Task<IReadOnlyList<SessionSummary>> ScanAsync(Action<SessionSummary>? found = null, CancellationToken cancellationToken = default);

    /// <summary>The sessions the session library keeps copies of, by the files it keeps: null for one that can't be read.</summary>
    Task<IReadOnlyDictionary<string, SessionSummary?>> SummarizeAsync(IReadOnlyList<string> files, CancellationToken cancellationToken = default);

    /// <summary>How its transcripts keep its replies, for <b>Search replies too</b> (<see cref="ReplySearch"/>).</summary>
    ReplyFormat Replies { get; }

    /// <summary>
    /// The files and folders that are the session whose transcript is <paramref name="transcript"/>, for <b>Delete…</b> in
    /// History (DESIGN.md §9, "History"), which moves them to the trash. Only what's inside the agent's own folder: empty
    /// for a file that isn't one of its sessions there.
    /// </summary>
    IReadOnlyList<string> SessionFiles(string transcript);

    /// <summary>
    /// Whether another program has the session open, as the agent marks it (GitHub Copilot's lock in its folder), so
    /// <b>Delete…</b> leaves it. False for an agent that doesn't mark it.
    /// </summary>
    bool IsInUse(string transcript) => false;
}
