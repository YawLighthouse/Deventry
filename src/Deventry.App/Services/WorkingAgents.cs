using Deventry.Core.Agents;

namespace Deventry.App.Services;

/// <summary>
/// Who has the work, in the words that speak for every tab at once (DESIGN.md §18, "Words"): keeping the computer awake,
/// shutting it down once the work is done, the games' calls. <i>Claude</i> while the tabs are all Claude Code's, or there
/// are none; another agent by its name while they're all its; <i>the agents</i> while they're of more than one.
/// </summary>
/// <param name="Name">"Claude", "Codex" or "the agents", as the middle of a sentence has it.</param>
/// <param name="Plural">More than one agent: "the agents are done".</param>
public sealed record WorkingAgents(string Name, bool Plural)
{
    /// <summary>Claude Code's, as before any other agent's tab is open.</summary>
    public static WorkingAgents Default { get; } = new(AgentsService.Default.ShortName, false);

    /// <summary>Who the tabs' agents are, as these words call them.</summary>
    public static WorkingAgents Of(IEnumerable<IAgentType> agents) =>
        agents.Select(a => a.ShortName).Distinct(StringComparer.Ordinal).ToList() switch
        {
            [] => Default,
            [var one] => new(one, false),
            _ => new("the agents", true),
        };

    /// <summary>"Claude" or "The agents", at a sentence's start.</summary>
    public string Capitalized => Capitalize(Name);

    /// <summary><paramref name="text"/> at a sentence's start: "the agents are done" as "The agents are done".</summary>
    public static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>"Claude is done", "the agents are done".</summary>
    public string IsDone => $"{Name} {(Plural ? "are" : "is")} done";

    /// <summary>"Claude has", "the agents have".</summary>
    public string Has => $"{Name} {(Plural ? "have" : "has")}";

    /// <summary>"Claude needs", "the agents need".</summary>
    public string Needs => $"{Name} {(Plural ? "need" : "needs")}";
}
