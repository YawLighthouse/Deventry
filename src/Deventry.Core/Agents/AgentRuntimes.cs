using Deventry.Core.Claude;

namespace Deventry.Core.Agents;

/// <summary>
/// Every agent on this machine (DESIGN.md §13, "Agents as plugins"): one runtime per agent the App lists, made from the same
/// <see cref="AgentContext"/>, in the App's order. Every agent's session variables are removed from what any of them starts
/// with from then on (<see cref="ClaudeEnvironment.AlsoRemove"/>).
/// </summary>
public sealed class AgentRuntimes
{
    private readonly IReadOnlyList<IAgentRuntime> _all;

    public AgentRuntimes(IEnumerable<IAgentType> types, AgentContext context)
    {
        var listed = types.ToList();
        foreach (var type in listed)
        {
            ClaudeEnvironment.AlsoRemove(type.SessionVariables);
        }
        _all = [.. listed.Select(type => type.CreateRuntime(context))];
    }

    public IReadOnlyList<IAgentRuntime> All => _all;

    /// <summary><paramref name="agent"/> on this machine.</summary>
    public IAgentRuntime For(IAgentType agent) =>
        _all.FirstOrDefault(r => r.Type.Kind == agent.Kind) ?? throw new ArgumentException($"No agent of the kind '{agent.Kind}' is listed.", nameof(agent));
}
