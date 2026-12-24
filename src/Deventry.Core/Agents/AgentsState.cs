using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;

namespace Deventry.Core.Agents;

/// <summary>
/// What Deventry keeps between runs for each agent (<c>agents.&lt;kind&gt;</c> in <c>state.json</c>; DESIGN.md §13, "Agents
/// as plugins"), as <see cref="AgentsSettings"/> keeps their settings: as JSON, handed to each agent as its own type, so a
/// kind this Deventry doesn't know keeps what's there.
/// </summary>
public sealed class AgentsState : IJsonOnSerializing
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, AgentState> _agents = new(StringComparer.Ordinal);

    /// <summary>Each agent's state, by its kind, as it's saved: <see cref="Get{T}"/> reads it.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Saved { get; set; }

    /// <summary>
    /// The state of the agent of <paramref name="kind"/>, as its own type: the same object every time. Asked for as a plainer
    /// type first, as the update service asks every agent's for <see cref="AgentState"/>, it's read again as the agent's own
    /// with what was changed meanwhile.
    /// </summary>
    public T Get<T>(string kind) where T : AgentState, new()
    {
        lock (_lock)
        {
            if (_agents.TryGetValue(kind, out var known) && known is T typed)
            {
                return typed;
            }
            T read;
            try
            {
                read = Source(kind, known) is { } source ? source.Deserialize<T>(JsonFileStore<AppState>.Options) ?? new T() : new T();
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                read = new T();
            }
            _agents[kind] = read;
            return read;
        }
    }

    /// <summary>What's saved for <paramref name="kind"/>, with what <paramref name="known"/>, a plainer view of it, holds over it.</summary>
    private JsonNode? Source(string kind, AgentState? known)
    {
        var saved = Saved?.TryGetValue(kind, out var element) == true ? JsonNode.Parse(element.GetRawText()) : null;
        if (known is null)
        {
            return saved;
        }
        var merged = saved as JsonObject ?? new JsonObject();
        if (JsonSerializer.SerializeToNode(known, known.GetType(), JsonFileStore<AppState>.Options) is JsonObject changed)
        {
            foreach (var (name, value) in changed)
            {
                merged[name] = value?.DeepClone();
            }
        }
        return merged;
    }

    void IJsonOnSerializing.OnSerializing()
    {
        lock (_lock)
        {
            if (_agents.Count == 0)
            {
                return;
            }
            Saved ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var (kind, state) in _agents)
            {
                Saved[kind] = JsonSerializer.SerializeToElement(state, state.GetType(), JsonFileStore<AppState>.Options);
            }
        }
    }
}

/// <summary>What Deventry keeps for one agent (<see cref="AgentsState"/>): what every agent has, an agent's own after it.</summary>
public class AgentState
{
    /// <summary>The models it last offered on this machine (<see cref="IAgentModelCatalog"/>).</summary>
    public List<ModelInfo> KnownModels { get; set; } = [];

    /// <summary>
    /// <b>Update on next launch</b>: run its update at the next start, before any of its tabs starts, because the update
    /// can't replace the program while a tab runs it (DESIGN.md §12).
    /// </summary>
    public bool UpdateOnNextLaunch { get; set; }

    /// <summary>The version whose update badge the user dismissed: hidden until a newer one (DESIGN.md §12).</summary>
    public string? DismissedUpdate { get; set; }

    /// <summary>The version the last "update ready" notification was for: once per version (DESIGN.md §10).</summary>
    public string? NotifiedUpdate { get; set; }
}
