using Deventry.Core;
using Deventry.Core.Agents;
using Deventry.Core.Sessions;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// The Model and Effort of each agent's page in Settings → Agents (DESIGN.md §14, "New tabs"). The model is a dropdown of
/// the names the agent gave, each a choice whose label is the model's <see cref="ModelInfo.DisplayName"/> and whose setting
/// is its <see cref="ModelInfo.Value"/>; the effort is one the chosen model offers, which is its tier for a model whose
/// <see cref="ModelInfo.EffortLabel"/> says so.
/// </summary>
/// <param name="catalog">The models the agent last offered on this machine.</param>
/// <param name="agentName">As the box says it: Claude Code, Copilot, Codex.</param>
/// <param name="builtIn">The models offered until the agent has listed its own, for one that names them before it has started; null for none.</param>
public sealed class NewTabModelChoices(IAgentModelCatalog catalog, string agentName, IReadOnlyList<ModelInfo>? builtIn = null)
{
    /// <summary>What the agent offered, without Claude Code's own <c>default</c> entry.</summary>
    private IReadOnlyList<ModelInfo> Listed => [.. catalog.Known.Where(m => m.Value != "default")];

    /// <summary>What the agent offered, or the built-in list until it has.</summary>
    public IReadOnlyList<ModelInfo> Models => Listed is { Count: > 0 } listed ? listed : builtIn ?? [];

    /// <summary>
    /// The agent's own default, then the models it offered; the saved <paramref name="saved"/> model too when the agent isn't
    /// offering it (it was typed into settings.json, or the account has changed), under its id, so the dropdown shows what a
    /// new tab starts with.
    /// </summary>
    public IReadOnlyList<Choice> ModelChoices(string? saved)
    {
        var choices = new List<Choice> { new(null, $"{agentName}'s default") };
        choices.AddRange(Models.Select(m => new Choice(m.Value, m.DisplayName)));
        if (!string.IsNullOrWhiteSpace(saved) && choices.All(c => c.Value != saved))
        {
            choices.Add(new Choice(saved, saved));
        }
        return choices;
    }

    /// <summary>The model whose levels the effort is chosen from: the one chosen, else the one a new session starts on.</summary>
    private ModelInfo? EffortModel(string? modelId) =>
        modelId is null ? Models.FirstOrDefault(m => m.IsDefault) : Models.FirstOrDefault(m => m.Value == modelId);

    internal static string DefaultEffortLabel(ModelInfo? model, string fallback = "The model's default") =>
        model?.EffortLabel is { } label ? $"The default {label.ToLowerInvariant()}" : fallback;

    /// <summary>
    /// The model's default, then the levels it offers; the saved effort too when it's no longer one of them. With no model
    /// chosen and none the agent's own default (Claude Code names none), every level any model offers, in the agent's order.
    /// </summary>
    public IReadOnlyList<Choice> EffortChoices(string? modelId, string? saved)
    {
        var model = EffortModel(modelId);
        var levels = model?.SupportedEffortLevels
            ?? (modelId is null ? Models.SelectMany(m => m.SupportedEffortLevels).Distinct(StringComparer.Ordinal).ToList() : []);
        var choices = new List<Choice> { new(null, DefaultEffortLabel(model)) };
        choices.AddRange(levels.Select(level => new Choice(level, Formats.Capitalize(level))));
        if (saved is not null && choices.All(c => c.Value != saved))
        {
            choices.Add(new Choice(saved, Formats.Capitalize(saved)));
        }
        return choices;
    }

    /// <summary>
    /// What a model whose effort isn't one says, for the line under the effort: Auto (Fusion)'s is a tier. Null for every other
    /// model, and for none chosen when the agent's default isn't one.
    /// </summary>
    public string? EffortNote(string? modelId) =>
        EffortModel(modelId) is { EffortLabel: { } label } model
            ? $"For {model.DisplayName}, this sets its {label.ToLowerInvariant()}: {string.Join(", ", model.SupportedEffortLevels)}."
            : null;

    /// <summary>
    /// A line under the model when there's something to say: the agent hasn't listed its models yet, or doesn't list the
    /// saved one for this account, which a new tab starts with all the same.
    /// </summary>
    public string? ModelNote(string? modelId)
    {
        var models = Listed;
        return models.Count == 0 ? $"{agentName} lists its models once it has started a tab or signed in."
            : modelId is not null && models.All(m => m.Value != modelId) ? $"{agentName} isn't offering this model to your account right now."
            : null;
    }

    /// <summary>The effort a model keeps when it's chosen: the saved one if the model offers it, else none, which is its default.</summary>
    public string? EffortKept(string? modelId, string? saved) =>
        saved is null || EffortChoices(modelId, null).Any(c => c.Value == saved) ? saved : null;

    /// <summary>
    /// The effort a new tab of an agent that lists its models starts at: Settings' own, when the model it starts on offers it
    /// (an agent given a level its model lacks may refuse to start). The model is the one a new session starts on when none
    /// is chosen; one that isn't listed is given none, as is an unknown default.
    /// </summary>
    public static string? StartEffort(IReadOnlyList<ModelInfo> models, string? modelId, string? saved)
    {
        if (saved is null)
        {
            return null;
        }
        var model = modelId is null ? models.FirstOrDefault(m => m.IsDefault) : models.FirstOrDefault(m => m.Value == modelId || m.ResolvedModel == modelId);
        return model is not null && model.SupportedEffortLevels.Contains(saved, StringComparer.Ordinal) ? saved : null;
    }
}
