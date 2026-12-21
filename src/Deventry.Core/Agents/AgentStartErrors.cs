namespace Deventry.Core.Agents;

/// <summary>
/// A tab's session couldn't start because its agent wants the user to sign in (DESIGN.md §13, "Agents as plugins"):
/// the tab says so and waits, whichever the agent. An agent's own sign-in error derives from it.
/// </summary>
public class AgentSignInRequiredException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The session a tab resumes is gone from its agent, cleaned up or deleted (DESIGN.md §9, "Old sessions"): the tab waits
/// for <b>Start a new session</b> rather than starting one without saying so, whichever the agent.
/// </summary>
public class AgentSessionMissingException(string sessionId, string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>The session that's gone.</summary>
    public string SessionId { get; } = sessionId;
}
