using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Agents;

/// <summary>
/// The App's half of an agent plugin (DESIGN.md §13, "Agents as plugins"): what only its own views and view models know,
/// beside its contracts in <c>Deventry.Core.Agents</c>. Each agent's is in its folder here (<c>Agents/&lt;Agent&gt;/</c>),
/// and <c>AgentsService</c> lists them with the agents.
/// </summary>
public interface IAgentUi
{
    IAgentType Type { get; }

    /// <summary>
    /// Readies the agent's runtime as the App starts, with what only the running App knows, such as its folder from the
    /// user's environment. Tests leave it out.
    /// </summary>
    void Prepare(Services.AppServices services);

    /// <summary>
    /// The header's account while one of the agent's tabs is selected (DESIGN.md §18, "The header follows the selected
    /// tab's agent"): its view model, which the header draws by its template; null shows none.
    /// </summary>
    ViewModelBase? HeaderAccount(MainWindowViewModel window);

    /// <summary>
    /// Its panel on the start screen (DESIGN.md §11, "The start screen"): finding it, installing or updating it, and signing
    /// it in, until it's ready. Made as Deventry starts, and disposed with the screen.
    /// </summary>
    AgentSetupViewModel CreateSetup(MainWindowViewModel window);

    /// <summary>The view that draws <see cref="CreateSetup"/>'s panel (<see cref="AgentSetupTemplate"/>).</summary>
    Avalonia.Controls.Control CreateSetupView();

    /// <summary>
    /// Starts <paramref name="tab"/>'s session: what the agent asks before it starts, the launch every tab says with what
    /// only it reads, through its runtime's <see cref="Core.Agents.IAgentRuntime.Sessions"/>, then what it does once started.
    /// </summary>
    Task StartAsync(TabViewModel tab);

    /// <summary>The limits the agent reported itself (<see cref="Core.Sessions.AgentLimitsReported"/>), as the header shows them; null when it can't read them.</summary>
    Usage.UsageSnapshot? ReadLimits(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now);

    /// <summary>
    /// A limit the report says the agent has reached, as a rate limit event's info, which stops the turn and waits for its
    /// reset (DESIGN.md §6); null when none is.
    /// </summary>
    System.Text.Json.Nodes.JsonObject? LimitReached(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now);
}
