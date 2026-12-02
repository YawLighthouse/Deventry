using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Copilot;

/// <summary>Copilot's models as Deventry lists them: from a session's <c>models</c>, or its headless endpoint's <c>models.list</c>.</summary>
internal static class CopilotModels
{
    public const string AutoName = "Auto";

    public const string AutoDescription = "Copilot chooses a model for each turn.";

    public static string DisplayName(string id, string? name) => id is "auto" or "fusion" ? AutoName : name ?? id;

    /// <summary>A reasoning level a model can be set to: Copilot lists <c>none</c> among them, which is its absence.</summary>
    public static bool IsReasoningLevel(string? level) =>
        !string.IsNullOrWhiteSpace(level) && !level.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// ACP's <c>availableModels</c>, each model once: Copilot CLI lists <c>auto</c> twice, so the first is kept.
    /// <paramref name="defaultModel"/> is the one a new session starts on.
    /// </summary>
    public static IReadOnlyList<ModelInfo> FromSession(JsonObject? models, string? defaultModel) =>
        [.. (models?.GetArray("availableModels")?.OfType<JsonObject>() ?? [])
            .Select(model =>
            {
                var id = model.GetString("modelId") ?? model.GetString("id") ?? "";
                var description = id == "auto" ? AutoDescription : model.GetString("description");
                return new ModelInfo(id, null, DisplayName(id, model.GetString("name")), description, false, []) { IsDefault = id == defaultModel };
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
                var efforts = m.GetStringList("supportedReasoningEfforts").Where(IsReasoningLevel).ToArray();
                var description = id == "auto" ? AutoDescription : m.GetString("description");
                return new ModelInfo(id, null, DisplayName(id, m.GetString("name")), description, efforts.Length > 0, efforts)
                {
                    DefaultEffort = m.GetString("defaultReasoningEffort") is { } level && IsReasoningLevel(level) ? level : null,
                };
            })
            .DistinctBy(m => m.Value, StringComparer.Ordinal)];
}
