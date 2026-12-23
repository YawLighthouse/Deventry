using Deventry.Agents.ClaudeCode;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Agents.ClaudeCode;

/// <summary>Claude Code's half in the App (DESIGN.md §13, "Agents as plugins").</summary>
public sealed class ClaudeCodeUi : IAgentUi
{
    public IAgentType Type => ClaudeCodeAgent.Instance;

    public AgentHeaderViewModel CreateHeaderAgent(MainWindowViewModel window) => new ClaudeCodeHeaderViewModel(window);

    /// <summary>The plan's meters, or the spend of the tab's API-key or cloud account, or its local model (DESIGN.md §4, "Accounts").</summary>
    public ViewModelBase? HeaderUsage(MainWindowViewModel window, TabViewModel? tab) =>
        window.Spend is { IsShown: true } spend ? spend : window.Usage;

    /// <summary>The launch asked <c>claude auth status</c> already (DESIGN.md §11, "Detecting").</summary>
    public Task CheckSignInAsync(Services.AppServices services) => Task.CompletedTask;

    public void Prepare(Services.AppServices services)
    {
    }

    public AgentSetupViewModel CreateSetup(MainWindowViewModel window) => new ClaudeCodeSetupViewModel(window);

    public Avalonia.Controls.Control CreateSetupView() => new Views.ClaudeCodeSetupView();

    public ViewModels.Settings.AgentSettingsPage CreateSettingsPage(ViewModels.Settings.SettingsContext context, AgentUpdateViewModel? updates) =>
        new ViewModels.Settings.ClaudeCodePage(context, updates);

    public Avalonia.Controls.Control CreateSettingsPageView() => new Views.Settings.ClaudeCodePageView();

    /// <summary>Whether to carry the session on under another account, and to trust the folder's own configuration (DESIGN.md §7).</summary>
    public Task<bool> PrepareStartAsync(TabViewModel tab, AgentStart start) => tab.PrepareClaudeCodeStartAsync(start);

    /// <summary>Its starting mode, environment, account and options (<see cref="ClaudeLaunchOptions"/>).</summary>
    public Task<AgentLaunch> ExtendLaunchAsync(TabViewModel tab, AgentLaunch launch, AgentStart start) => tab.ClaudeCodeLaunchAsync(launch, start);

    public string? AccountForFolder(Services.AppServices services, string folder) => services.Accounts.ForFolder(folder);

    public IReadOnlyList<AccountMenuItem>? FolderAccountMenu(Services.AppServices services, string folder) => services.Accounts.HasAccounts
        ? AccountMenuItem.All(services.Accounts, services.Accounts.ForFolder(folder), new CommunityToolkit.Mvvm.Input.RelayCommand<string?>(id => services.Accounts.SetForFolder(folder, id)))
        : null;

    public AccountTag? FolderAccountTag(Services.AppServices services, string folder) =>
        AccountTag.For(services.Accounts.Find(services.Accounts.ForFolder(folder)), showDefault: false);

    public Task StartedAsync(TabViewModel tab, IAgentSession session, AgentLaunch launch, AgentStart start) => tab.ClaudeCodeStartedAsync(session, launch, start);

    /// <summary>A sign-in it needs: the tab waits for it, and starts once signed in (DESIGN.md §11).</summary>
    public bool ExplainStartFailure(TabViewModel tab, Exception exception) => tab.ExplainClaudeCodeStartFailure(exception);

    /// <summary>The hidden utility session, which plan usage and sign-in run in: WinGet can't replace a running <c>claude</c>.</summary>
    public Task StopBackgroundAsync(Services.AppServices services) => services.StopUtilitySessionAsync();

    /// <summary>Claude Code's plan is asked for, not reported (<see cref="AgentFeatures.PolledUsage"/>).</summary>
    public Usage.UsageSnapshot? ReadLimits(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => null;

    /// <summary>Claude Code says a limit it reached with its own <c>rate_limit_event</c>.</summary>
    public System.Text.Json.Nodes.JsonObject? LimitReached(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => null;
}
