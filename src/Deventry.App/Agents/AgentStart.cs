namespace Deventry.App.Agents;

/// <summary>
/// One start of a tab's session (DESIGN.md §13, "Agents as plugins"): what it resumes and how, which the tab works out
/// and each agent's half in the App reads (<see cref="IAgentUi"/>).
/// </summary>
public sealed class AgentStart
{
    /// <summary>
    /// What the session resumes: its id, or for an agent whose transcript Deventry reads, the library session's local working
    /// copy when it has one; null for a new session.
    /// </summary>
    public string? Resume { get; init; }

    /// <summary>It carries the session on as a copy, from its end or the point a rewind or branch goes back to.</summary>
    public bool Fork { get; init; }
}
