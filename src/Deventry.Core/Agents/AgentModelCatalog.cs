using Deventry.Core.Sessions;

namespace Deventry.Core.Agents;

/// <summary>
/// The models an agent last offered on this machine, kept in its state (<see cref="AgentState.KnownModels"/>): the
/// catalog every agent's runtime can use. An entry named <c>default</c>, Claude Code's own default, isn't a model to pick.
/// </summary>
/// <param name="merge">
/// An agent whose lists each say part of what Settings needs (Copilot's account list has every model's efforts, a session's
/// has the default model) joins what's known with what's offered here; by default the offered list replaces it.
/// </param>
public sealed class AgentModelCatalog(
    string kind,
    AgentContext context,
    Func<IReadOnlyList<ModelInfo>, IReadOnlyList<ModelInfo>, IReadOnlyList<ModelInfo>>? merge = null) : IAgentModelCatalog
{
    private AgentState State => context.State().Get<AgentState>(kind);

    public IReadOnlyList<ModelInfo> Known => State.KnownModels;

    public string? DefaultModel => Known.FirstOrDefault(m => m.IsDefault)?.Value;

    public void Remember(IReadOnlyList<ModelInfo>? offered)
    {
        IReadOnlyList<ModelInfo> models = offered?.Where(m => m.Value != "default").ToList() ?? [];
        if (models.Count > 0 && merge is not null)
        {
            models = merge(Known, models);
        }
        if (models.Count > 0 && !models.SequenceEqual(Known, ModelInfoComparer.Instance))
        {
            State.KnownModels = [.. models];
            context.SaveState();
        }
    }
}

/// <summary>Two offered models are the same when everything a list shows of them is.</summary>
public sealed class ModelInfoComparer : IEqualityComparer<ModelInfo>
{
    public static ModelInfoComparer Instance { get; } = new();

    public bool Equals(ModelInfo? x, ModelInfo? y) =>
        ReferenceEquals(x, y) || x is not null && y is not null && x.Value == y.Value && x.DisplayName == y.DisplayName
            && x.SupportsEffort == y.SupportsEffort && x.SupportedEffortLevels.SequenceEqual(y.SupportedEffortLevels)
            && x.IsDefault == y.IsDefault && x.DefaultEffort == y.DefaultEffort && x.EffortLabel == y.EffortLabel
            && x.EffortAtLaunch == y.EffortAtLaunch;

    public int GetHashCode(ModelInfo obj) => HashCode.Combine(obj.Value, obj.DisplayName);
}
