using Deventry.Agents.Codex;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Agents.Codex;

/// <summary>Codex's half in the App (DESIGN.md §13, "Agents as plugins"; §18, "Codex, a second agent").</summary>
public sealed class CodexUi : IAgentUi
{
    public IAgentType Type => CodexAgent.Instance;

    /// <summary>Its account, as its last session said, with its settings where it signs in and out.</summary>
    public ViewModelBase? HeaderAccount(MainWindowViewModel window) => window.CodexAccount;

    /// <summary>Its folder, which History reads its sessions from: <c>CODEX_HOME</c>, or <c>.codex</c> in the user's profile.</summary>
    public void Prepare(Services.AppServices services) =>
        services.Agents.Codex().Home = CodexLocator.HomeFor(Environment.GetEnvironmentVariable("CODEX_HOME"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    public AgentSetupViewModel CreateSetup(MainWindowViewModel window) => new CodexSetupViewModel(window.Services);

    public Avalonia.Controls.Control CreateSetupView() => new Views.CodexSetupView();

    public Task StartAsync(TabViewModel tab) => tab.StartCodexAsync();

    /// <summary>Codex's windows, from <c>account/rateLimits/updated</c> (DESIGN.md §18, "The usage header").</summary>
    public Usage.UsageSnapshot? ReadLimits(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => CodexUsage.From(raw, now);

    public System.Text.Json.Nodes.JsonObject? LimitReached(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => CodexUsage.Rejection(raw, now);
}
