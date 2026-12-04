using Deventry.Agents.Copilot;

namespace Deventry.App.ViewModels;

/// <summary>
/// GitHub Copilot in the header's agents (DESIGN.md §6, "The header's agents"): the GitHub login and host Copilot says
/// it's signed in to. It reports no plan limits over ACP, so its line names the login, and its details say where its usage
/// is. It signs in, from its details, with its panel from the start screen.
/// </summary>
public sealed class CopilotHeaderViewModel(MainWindowViewModel window) : AgentHeaderViewModel(window, CopilotAgent.Instance)
{
    /// <summary>Where a GitHub account sees its Copilot plan and usage.</summary>
    public const string UsageUrl = "https://github.com/settings/copilot";

    private CopilotRuntime Copilot => (CopilotRuntime)Runtime;

    public override bool? SignedIn => Copilot.Install is null ? null : Copilot.SignedIn;

    /// <summary>The GitHub login it's signed in as.</summary>
    public override string? AccountName => Copilot.Account?.Email;

    /// <summary>Copilot has no plan to say: its host stands in for it, <i>github.com</i>.</summary>
    public override string? PlanText => Copilot.Account?.Organization ?? (SignedIn == true ? "github.com" : null);

    public override string NoLimitsText => "Copilot doesn't report its plan's limits to Deventry.";

    public override AgentHeaderAction? LimitsLink => new("Copilot on GitHub ›", OpenUsageCommand);

    public override IReadOnlyList<AgentHeaderAction> Actions =>
    [
        .. UsageWindowAction is { } usage ? [usage] : Array.Empty<AgentHeaderAction>(),
        .. Window.Shell is { } shell ? [new AgentHeaderAction("Settings", shell.OpenSettingCommand, $"{SettingsCategory.Copilot}#account")] : Array.Empty<AgentHeaderAction>(),
    ];

    private CommunityToolkit.Mvvm.Input.IAsyncRelayCommand OpenUsageCommand =>
        _openUsage ??= new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(() => Services.Platform.OpenUrlAsync(UsageUrl));

    private CommunityToolkit.Mvvm.Input.IAsyncRelayCommand? _openUsage;
}
