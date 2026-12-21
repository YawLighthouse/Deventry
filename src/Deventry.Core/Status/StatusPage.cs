namespace Deventry.Core.Status;

/// <summary>A part of a provider that Deventry relies on, as its status page lists it, matched by the component's name.</summary>
/// <param name="Name">The name Deventry shows for it: "Claude API".</param>
/// <param name="Matches">Whether a component's name, trimmed, is this part.</param>
public sealed record WatchedComponent(string Name, Func<string, bool> Matches)
{
    /// <summary>A part whose component has exactly this name, ignoring case.</summary>
    public static WatchedComponent Named(string name) => new(name, n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// An agent's provider's public status page (DESIGN.md §18, "Service status"): where people read it, the Atlassian
/// Statuspage v2 summary Deventry reads, and the parts of it Deventry watches. Each agent's type names its own
/// (<see cref="Agents.IAgentType.StatusPage"/>).
/// </summary>
/// <param name="Provider">Who has the problems, in <i>Claude is having problems</i>: "Claude", "GitHub Copilot".</param>
/// <param name="PageUrl">The page itself, for people.</param>
/// <param name="SummaryUrl">Its v2 summary; null when it has none Deventry can rely on, so the status is always unknown.</param>
/// <param name="Watched">The parts Deventry relies on, in the order it shows them.</param>
public sealed record StatusPage(string Provider, string PageUrl, string? SummaryUrl, IReadOnlyList<WatchedComponent> Watched)
{
    /// <summary>The page's host, for messages: status.claude.com.</summary>
    public string Host => new Uri(PageUrl).Host;

    /// <summary>Which watched part a component is, by its name, tolerantly; null for anything else.</summary>
    public WatchedComponent? Match(string componentName)
    {
        var name = componentName.Trim();
        return Watched.FirstOrDefault(w => w.Matches(name));
    }
}
