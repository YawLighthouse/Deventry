using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Deventry.App.Services;
using Deventry.App.ViewModels;

namespace Deventry.App.Agents;

/// <summary>
/// Draws an agent's panel on the start screen with the view its App half makes (<see cref="IAgentUi.CreateSetupView"/>),
/// so the screen never names an agent (DESIGN.md §13, "Agents as plugins").
/// </summary>
public sealed class AgentSetupTemplate : IDataTemplate
{
    public static AgentSetupTemplate Instance { get; } = new();

    public Control? Build(object? param) => param is AgentSetupViewModel setup ? AgentsService.Ui(setup.Agent).CreateSetupView() : null;

    public bool Match(object? data) => data is AgentSetupViewModel;
}
