using Deventry.Agents.Copilot;
using Deventry.App.Agents.Copilot;

namespace Deventry.App.ViewModels;

/// <summary>
/// GitHub Copilot in the header's agents (DESIGN.md §6, "The header's agents"): the GitHub login and host Copilot says
/// it's signed in to, and its premium requests this month as its bar, read from its quota while it's signed in (DESIGN.md
/// §18, "Agents side by side", step 7). Without them its line names the login, and its details say where its usage is. It
/// signs in, from its details, with its panel from the start screen.
/// </summary>
public sealed class CopilotHeaderViewModel : AgentHeaderViewModel
{
    /// <summary>Where a GitHub account sees its Copilot plan and usage.</summary>
    public const string UsageUrl = "https://github.com/settings/copilot";

    /// <summary>How often the quota is read again: Copilot doesn't say it as its turns go.</summary>
    internal static readonly TimeSpan QuotaInterval = TimeSpan.FromMinutes(5);

    private readonly UiTicker _quotaTicker;
    private bool _quotaRead;

    public CopilotHeaderViewModel(MainWindowViewModel window) : base(window, CopilotAgent.Instance)
    {
        _quotaTicker = new UiTicker(Services.Time, Services.Dispatcher, QuotaInterval, () => _ = ReadQuotaAsync());
        Runtime.Changed += OnCopilotChanged;
        OnCopilotChanged();
    }

    /// <summary>Signed in, its quota is read now and every few minutes; signed out, not.</summary>
    private void OnCopilotChanged()
    {
        var signedIn = Copilot.SignedIn == true;
        _quotaTicker.Run(signedIn);
        if (signedIn && !_quotaRead)
        {
            _quotaRead = true;
            _ = ReadQuotaAsync();
        }
        _quotaRead &= signedIn;
    }

    /// <summary>The premium requests used this month, as Copilot's quota says them, for the header and its alerts.</summary>
    internal async Task ReadQuotaAsync()
    {
        if (await Copilot.CheckQuotaAsync(Services.Paths.DataDirectory) is { } quota && CopilotQuota.From(quota, Services.Time.GetUtcNow()) is { } reading)
        {
            Services.Usage?.OnAgentLimits(CopilotAgent.Instance, reading);
        }
    }

    public override void Dispose()
    {
        Runtime.Changed -= OnCopilotChanged;
        _quotaTicker.Dispose();
        base.Dispose();
    }

    private CopilotRuntime Copilot => (CopilotRuntime)Runtime;

    public override bool? SignedIn => Copilot.Install is null ? null : Copilot.SignedIn;

    /// <summary>The GitHub login it's signed in as.</summary>
    public override string? AccountName => Copilot.Account?.Email;

    /// <summary>Copilot has no plan to say: its host stands in for it, <i>github.com</i>.</summary>
    public override string? PlanText => Copilot.Account?.Organization ?? (SignedIn == true ? "github.com" : null);

    public override string NoLimitsText => "Copilot hasn't said its premium requests this month.";

    public override AgentHeaderAction? LimitsLink => new("Copilot on GitHub ›", OpenUsageCommand);

    public override IReadOnlyList<AgentHeaderAction> Actions =>
    [
        .. UsageWindowAction is { } usage ? [usage] : Array.Empty<AgentHeaderAction>(),
        .. Window.Shell is { } shell ? [new AgentHeaderAction("Settings", shell.OpenSettingCommand, $"{SettingsCategory.Copilot}#accounts")] : Array.Empty<AgentHeaderAction>(),
    ];

    private CommunityToolkit.Mvvm.Input.IAsyncRelayCommand OpenUsageCommand =>
        _openUsage ??= new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(() => Services.Platform.OpenUrlAsync(UsageUrl));

    private CommunityToolkit.Mvvm.Input.IAsyncRelayCommand? _openUsage;
}
