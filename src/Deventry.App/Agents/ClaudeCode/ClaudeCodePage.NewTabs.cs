using Deventry.Core.Sessions;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// Settings → Agents → Claude Code → New Claude Code tabs (DESIGN.md §14): the model, effort and permission mode a new
/// Claude Code tab starts with, which its Tab settings… can change. The model and effort are every agent's
/// (<see cref="AgentSettingsPage"/>), from what Claude Code offered in its last <c>initialize</c> reply on this machine,
/// with a built-in list only until a session has started; the mode says what Claude Code's own default is.
/// </summary>
public sealed partial class ClaudeCodePage
{
    private static readonly IReadOnlyList<string> BuiltInEffortLevels = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>Used until a session has told Deventry which models the installed Claude Code offers.</summary>
    protected override IReadOnlyList<ModelInfo> BuiltInModels { get; } =
    [
        new("opus", null, "Opus", null, true, BuiltInEffortLevels),
        new("sonnet", null, "Sonnet", null, true, BuiltInEffortLevels),
        new("haiku", null, "Haiku", null, true, BuiltInEffortLevels),
        new("fable", null, "Fable", null, true, BuiltInEffortLevels),
    ];

    /// <summary>"Claude Code's default", as the Settings page always said it.</summary>
    protected override string ModelsName => Agent.Name;

    /// <summary>
    /// "Claude Code's default" names the mode it comes to from the user's and managed settings, usually Auto (DESIGN.md
    /// §7, "Starting mode"). A project's settings can still change it for its tabs.
    /// </summary>
    public override IReadOnlyList<Choice> ModeChoices => field ??=
    [
        new(null, $"Claude Code's default ({PermissionModeInfo.Label(Services.ReadStartingPermissionMode(null).Expected)})"),
        .. PermissionModeInfo.Choices.Select(m => new Choice(m.Value, m.Label) { Description = m.Description }),
    ];

    public override Choice DefaultMode
    {
        get => ModeChoices.FirstOrDefault(c => c.Value == AgentSettings.NewTabs.Mode) ?? ModeChoices[0];
        set => Set(value?.Value, v => AgentSettings.NewTabs.Mode = v);
    }
}
