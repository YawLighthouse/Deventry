namespace Deventry.Core.Agents;

/// <summary>
/// A mode an agent works in, as its tab's mode picker offers it (DESIGN.md §7): its value in the agent's own words, and
/// how Deventry names and describes it.
/// </summary>
public sealed record AgentMode(string Value, string Label, string Description)
{
    /// <summary>It does anything without asking: the tab takes a warning style, and choosing it asks first.</summary>
    public bool IsBypass { get; init; }

    /// <summary>The action and any extra warning when confirming a mode that skips permission prompts.</summary>
    public string ConfirmationAction { get; init; } = $"Enable {Label}";

    public string? BypassDetail { get; init; }

    /// <summary>How to switch to this mode if the agent refuses a live change.</summary>
    public string? RefusalHint { get; init; }

    /// <summary>Claude Code's Auto mode, which a safety check reviews: offered only while the model and settings allow it.</summary>
    public bool IsAuto { get; init; }
}

/// <summary>
/// The modes an agent offers (<see cref="IAgentType.Modes"/>), in its own words: what the mode picker lists, what each
/// is called, and which one a permission card's <b>accept edits</b> switches to.
/// </summary>
/// <param name="Choices">What the picker lists, in its order.</param>
/// <param name="AcceptEdits">The mode a permission card's <b>accept edits</b> switches to; null when the agent has none.</param>
/// <param name="OtherLabels">Names for modes the agent can be in that the picker doesn't offer, such as Claude Code's <c>dontAsk</c>.</param>
/// <param name="Normalize">
/// A mode as the agent takes it, from a value chosen for it or for another agent; null keeps a mode as it is, and keeps no
/// mode as none.
/// </param>
public sealed record AgentModes(
    IReadOnlyList<AgentMode> Choices,
    string? AcceptEdits = null,
    IReadOnlyDictionary<string, string>? OtherLabels = null,
    Func<string?, string?>? Normalize = null)
{
    /// <summary><paramref name="mode"/> as the agent takes it.</summary>
    public string? NormalizeMode(string? mode) => Normalize is { } normalize ? normalize(mode) : mode;

    /// <summary>The choice for <paramref name="mode"/>, once normalized; null for one the picker doesn't offer.</summary>
    public AgentMode? Find(string? mode) => NormalizeMode(mode) is { } value ? Choices.FirstOrDefault(c => c.Value == value) : null;

    /// <summary>What Deventry calls <paramref name="mode"/>: its choice's label, another name the agent gave it, or the mode itself.</summary>
    public string Label(string? mode) =>
        Find(mode)?.Label
        ?? (mode is not null && OtherLabels?.GetValueOrDefault(mode) is { } other ? other : null)
        ?? (mode is null && OtherLabels?.GetValueOrDefault("") is { } unset ? unset : null)
        ?? mode ?? "";

    /// <summary><paramref name="mode"/> does anything without asking.</summary>
    public bool IsBypass(string? mode) => Find(mode)?.IsBypass == true;
}
