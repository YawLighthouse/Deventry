using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Agents.Codex;

/// <summary>Codex's half in the App (DESIGN.md §13, "Agents as plugins"; §18, "Codex, a second agent").</summary>
public sealed class CodexUi : IAgentUi
{
    public IAgentType Type => CodexAgent.Instance;

    /// <summary>Its account, as its last session said, with its settings where it signs in and out.</summary>
    public ViewModelBase? HeaderAccount(MainWindowViewModel window) => window.CodexAccount;

    public Task StartAsync(TabViewModel tab) => tab.StartCodexAsync();
}
