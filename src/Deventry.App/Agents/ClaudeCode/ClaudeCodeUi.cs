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

    public Task StartAsync(TabViewModel tab) => tab.StartClaudeCodeAsync();

    /// <summary>Claude Code's plan is asked for, not reported (<see cref="AgentFeatures.PolledUsage"/>).</summary>
    public Usage.UsageSnapshot? ReadLimits(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => null;

    /// <summary>Claude Code says a limit it reached with its own <c>rate_limit_event</c>.</summary>
    public System.Text.Json.Nodes.JsonObject? LimitReached(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => null;
}
