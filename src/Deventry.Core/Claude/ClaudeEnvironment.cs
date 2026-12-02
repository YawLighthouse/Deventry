using System.Collections;

namespace Deventry.Core.Claude;

/// <summary>
/// Builds the environment for a <c>claude</c> child process (DESIGN.md §13, "Clean environment").
/// </summary>
public static class ClaudeEnvironment
{
    /// <summary>
    /// Variables that Claude Code sets for the processes it starts, then every other agent's
    /// (<see cref="Agents.IAgentType.SessionVariables"/>, which the App adds with <see cref="AlsoRemove"/>). If Deventry was
    /// itself started from inside a Claude Code session, these are inherited and make <c>claude</c> behave as that session's
    /// child: in the milestone 1 spike it ignored the given credentials and reported "Not logged in". Every agent's are
    /// removed, so an agent Deventry starts is a session of its own whichever agent Deventry was started from (DESIGN.md
    /// §13, "Agents as plugins"). User configuration such as <c>CLAUDE_CONFIG_DIR</c>, <c>CLAUDE_CODE_USE_BEDROCK</c> or
    /// <c>CODEX_HOME</c> is deliberately on none of the lists. Tracked in compat/surface.yaml.
    /// </summary>
    public static IReadOnlySet<string> SessionVariables => _registeredVariables;

    private static volatile IReadOnlySet<string> _registeredVariables = new HashSet<string>(ClaudeCodeVariables, StringComparer.OrdinalIgnoreCase);

    private static readonly Lock VariablesLock = new();

    /// <summary>Removes another agent's session variables too, as Claude Code's are.</summary>
    public static void AlsoRemove(IEnumerable<string> variables)
    {
        lock (VariablesLock)
        {
            _registeredVariables = new HashSet<string>(_registeredVariables.Concat(variables), StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Claude Code's own, which its agent declares (<see cref="Agents.ClaudeCodeAgent.SessionVariables"/>).</summary>
    public static IReadOnlyList<string> ClaudeCodeVariables =>
    [
        "CLAUDECODE",
        "CLAUDE_CODE_ENTRYPOINT",
        "CLAUDE_CODE_CHILD_SESSION",
        "CLAUDE_CODE_SESSION_ID",
        "CLAUDE_CODE_SESSION_ATTENDED",
        "CLAUDE_CODE_MESSAGING_SOCKET",
        "CLAUDE_CODE_MESSAGING_TOKEN",
        "CLAUDE_CODE_EXECPATH",
        "CLAUDE_CODE_ENABLE_SDK_FILE_CHECKPOINTING",
        "CLAUDE_CODE_ENABLE_TASKS",
        "CLAUDE_CODE_SSE_PORT",
        "CLAUDE_PID",
        "CLAUDE_EFFORT",
        "CLAUDE_AGENT_SDK_VERSION",
        "AI_AGENT",
    ];

    /// <summary>The current process environment, cleaned, with <paramref name="overrides"/> applied.</summary>
    public static IReadOnlyDictionary<string, string> Create(IReadOnlyDictionary<string, string?>? overrides = null) =>
        Create(Environment.GetEnvironmentVariables(), overrides);

    public static IReadOnlyDictionary<string, string> Create(IDictionary source, IReadOnlyDictionary<string, string?>? overrides = null) =>
        Build(Entries(source), overrides);

    /// <summary>
    /// The environment for a <c>claude</c> started from <paramref name="baseEnvironment"/>: the user environment, which
    /// can hold the login shell's variables (DESIGN.md §13, "Login shell environment"). Null starts from this process's
    /// environment. Either way the session variables are removed and <paramref name="overrides"/> applied on top.
    /// </summary>
    public static IReadOnlyDictionary<string, string> From(IReadOnlyDictionary<string, string>? baseEnvironment, IReadOnlyDictionary<string, string?>? overrides = null) =>
        baseEnvironment is null ? Create(overrides) : Build(baseEnvironment, overrides);

    private static IReadOnlyDictionary<string, string> Build(IEnumerable<KeyValuePair<string, string>> source, IReadOnlyDictionary<string, string?>? overrides)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var result = new Dictionary<string, string>(comparer);
        foreach (var (key, value) in source)
        {
            if (!SessionVariables.Contains(key))
            {
                result[key] = value;
            }
        }
        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
            {
                if (value is null)
                {
                    result.Remove(key);
                }
                else
                {
                    result[key] = value;
                }
            }
        }
        return result;
    }

    private static IEnumerable<KeyValuePair<string, string>> Entries(IDictionary source)
    {
        foreach (DictionaryEntry entry in source)
        {
            if (entry.Key is string key && entry.Value is string value)
            {
                yield return new(key, value);
            }
        }
    }
}
