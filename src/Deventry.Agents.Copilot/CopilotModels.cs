using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Copilot;

/// <summary>Copilot's models as Deventry lists them: from a session's <c>models</c>, or its headless endpoint's <c>models.list</c>.</summary>
internal static class CopilotModels
{
    /// <summary>
    /// What Copilot's own picker calls it: <c>auto</c> is the entry that chooses a model for each prompt, and Copilot Fusion is
    /// the same entry on the accounts that have it.
    /// </summary>
    public const string AutoName = "Auto (Fusion)";

    public const string AutoDescription = "Copilot chooses a model for each turn.";

    /// <summary>Auto (Fusion)'s effort is its tier (<c>--fusion-tier</c>), so its button and menus say so.</summary>
    public const string TierLabel = "Tier";

    /// <summary>The tiers <c>--fusion-tier</c> takes, lowest first. Copilot doesn't list them: not in <c>models.list</c>, nor as a session's config option.</summary>
    public static IReadOnlyList<string> FusionTiers { get; } = ["standard", "high", "max"];

    /// <summary>The model that chooses others: Copilot calls it <c>auto</c>, and <c>fusion</c> in some of its lists.</summary>
    public static bool IsFusion(string? id) => id is "auto" or "fusion";

    public static string DisplayName(string id, string? name) => IsFusion(id) ? AutoName : name ?? id;

    /// <summary>A reasoning level a model can be set to: Copilot lists <c>none</c> among them, which is its absence.</summary>
    public static bool IsReasoningLevel(string? level) =>
        !string.IsNullOrWhiteSpace(level) && !level.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// ACP's <c>availableModels</c>, each model once: Copilot CLI lists <c>auto</c> twice, so the first is kept.
    /// <paramref name="defaultModel"/> is the one a new session starts on. Auto (Fusion) has no tiers here: a running session
    /// can't change its tier, so the effort menu has none to offer.
    /// </summary>
    public static IReadOnlyList<ModelInfo> FromSession(JsonObject? models, string? defaultModel) =>
        [.. (models?.GetArray("availableModels")?.OfType<JsonObject>() ?? [])
            .Select(model =>
            {
                var id = model.GetString("modelId") ?? model.GetString("id") ?? "";
                var description = id == "auto" ? AutoDescription : model.GetString("description");
                return new ModelInfo(id, null, DisplayName(id, model.GetString("name")), description, false, [])
                {
                    IsDefault = id == defaultModel,
                    EffortLabel = IsFusion(id) ? TierLabel : null,
                };
            })
            .Where(model => model.Value.Length > 0)
            .DistinctBy(model => model.Value, StringComparer.Ordinal)];

    /// <summary>The headless endpoint's <c>models.list</c>, without the models the account's policy turns off.</summary>
    public static IReadOnlyList<ModelInfo> FromList(JsonArray models) =>
        [.. models.OfType<JsonObject>()
            .Where(m => m.GetString("id") is { Length: > 0 } && m.GetObject("policy")?.GetString("state") != "disabled")
            .Select(m =>
            {
                var id = m.GetString("id")!;
                var fusion = IsFusion(id);
                string[] efforts = fusion ? [.. FusionTiers] : [.. m.GetStringList("supportedReasoningEfforts").Where(IsReasoningLevel)];
                var description = id == "auto" ? AutoDescription : m.GetString("description");
                return new ModelInfo(id, null, DisplayName(id, m.GetString("name")), description, efforts.Length > 0, efforts)
                {
                    DefaultEffort = !fusion && m.GetString("defaultReasoningEffort") is { } level && IsReasoningLevel(level) ? level : null,
                    EffortLabel = fusion ? TierLabel : null,
                };
            })
            .DistinctBy(m => m.Value, StringComparer.Ordinal)];

    /// <summary>
    /// What Settings keeps when Copilot offers its models again. The account's list (<see cref="FromList"/>) has every
    /// model's efforts but not which one a new session starts on, and a session's has the reverse, with efforts only for the
    /// model it's on: each keeps what the other said and doesn't repeat.
    /// </summary>
    public static IReadOnlyList<ModelInfo> Merge(IReadOnlyList<ModelInfo> known, IReadOnlyList<ModelInfo> offered)
    {
        var knownDefault = known.FirstOrDefault(m => m.IsDefault)?.Value;
        var offersDefault = offered.Any(m => m.IsDefault);
        return [.. offered.Select(model =>
        {
            var before = known.FirstOrDefault(m => m.Value == model.Value);
            if (before is null)
            {
                return model;
            }
            var keepsEfforts = model.SupportedEffortLevels.Count == 0 && before.SupportedEffortLevels.Count > 0;
            return model with
            {
                SupportsEffort = keepsEfforts || model.SupportsEffort,
                SupportedEffortLevels = keepsEfforts ? before.SupportedEffortLevels : model.SupportedEffortLevels,
                DefaultEffort = model.DefaultEffort ?? before.DefaultEffort,
                IsDefault = model.IsDefault || !offersDefault && model.Value == knownDefault,
            };
        })];
    }
}