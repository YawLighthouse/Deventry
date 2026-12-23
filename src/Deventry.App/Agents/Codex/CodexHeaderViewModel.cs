using Deventry.Agents.Codex;
using Deventry.Core.Sessions;

namespace Deventry.App.ViewModels;

/// <summary>
/// Codex in the header's agents (DESIGN.md §6, "The header's agents"): its email and plan, as the last Codex session that
/// started said them (<c>account/read</c>), whether it's signed in, as <c>codex login status</c> or a session said, and
/// its windows as its sessions report them. It signs in, from its details, with its panel from the start screen.
/// </summary>
public sealed class CodexHeaderViewModel(MainWindowViewModel window) : AgentHeaderViewModel(window, CodexAgent.Instance)
{
    private CodexRuntime Codex => (CodexRuntime)Runtime;

    private AccountInfo? Account => Codex.Account;

    private bool IsApiKey => string.Equals(Account?.TokenSource, "apiKey", StringComparison.OrdinalIgnoreCase);

    public override bool? SignedIn => Codex.Install is null ? null : Codex.SignedIn;

    public override string? AccountName => Account?.Email ?? (IsApiKey ? "API key" : null);

    public override string? PlanText => PlanName(Account?.SubscriptionType);

    public override string NoLimitsText => "Codex says its limits as its tabs work: none has yet.";

    public override IReadOnlyList<AgentHeaderAction> Actions =>
    [
        .. UsageWindowAction is { } usage ? [usage] : Array.Empty<AgentHeaderAction>(),
        .. Window.Shell is { } shell ? [new AgentHeaderAction("Settings", shell.OpenSettingCommand, $"{SettingsCategory.Codex}#accounts")] : Array.Empty<AgentHeaderAction>(),
    ];

    /// <summary>"Pro plan" for <c>pro</c>, as Codex names its plans; null for none.</summary>
    internal static string? PlanName(string? planType) => planType switch
    {
        null or "" or "unknown" => null,
        _ => $"{char.ToUpperInvariant(planType[0])}{planType[1..]} plan",
    };
}
