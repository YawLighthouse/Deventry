using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Deventry.App.Services;
using Deventry.App.ViewModels.Settings;

namespace Deventry.App.Agents;

/// <summary>
/// Draws an agent's page in Settings → Agents with the view its App half makes (<see cref="IAgentUi.CreateSettingsPageView"/>),
/// so the Settings window never names an agent (DESIGN.md §13, "Agents as plugins").
/// </summary>
public sealed class AgentSettingsPageTemplate : IDataTemplate
{
    public static AgentSettingsPageTemplate Instance { get; } = new();

    public Control? Build(object? param) => param is AgentSettingsPage page ? AgentsService.Ui(page.Agent).CreateSettingsPageView() : null;

    public bool Match(object? data) => data is AgentSettingsPage;
}
