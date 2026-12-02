using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Agents.ClaudeCode;

/// <summary>Claude Code's half in the App (DESIGN.md §13, "Agents as plugins").</summary>
public sealed class ClaudeCodeUi : IAgentUi
{
    public IAgentType Type => ClaudeCodeAgent.Instance;

    /// <summary>Its account menu, once <c>claude auth status</c> has said who's signed in (DESIGN.md §11).</summary>
    public ViewModelBase? HeaderAccount(MainWindowViewModel window) => window.Account.Status is null ? null : window.Account;

    public Task StartAsync(TabViewModel tab) => tab.StartClaudeCodeAsync();
}
