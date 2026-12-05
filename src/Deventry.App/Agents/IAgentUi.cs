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
    /// The agent in the header's right end (DESIGN.md §6, "The header's agents"): its line in the stack, its card when it's
    /// the only one, and its details. Made once the tabs are up, and disposed with the window.
    /// </summary>
    AgentHeaderViewModel CreateHeaderAgent(MainWindowViewModel window);

    /// <summary>
    /// The header's left side while one of its tabs is selected (DESIGN.md §6, "The header's agents"): the window's
    /// <see cref="UsageViewModel"/> for the shared meters, its <see cref="AccountSpendViewModel"/> for an account's spend,
    /// or its <see cref="AgentHeaderViewModel"/> for a line of what it has; null leaves the header saying Deventry.
    /// </summary>
    ViewModelBase? HeaderUsage(MainWindowViewModel window, TabViewModel? tab);

    /// <summary>
    /// Asks the agent whether it's signed in, in the background once the tabs are up, so the header knows whether it's in
    /// use. An agent the launch asked already does nothing.
    /// </summary>
    Task CheckSignInAsync(Services.AppServices services);

    /// <summary>
    /// Its part of <b>Try the demo</b> (DESIGN.md §11, "Demo mode"), whose tabs run <paramref name="app"/>, Deventry
    /// standing in for the agent: its folder, past sessions and tabs, with or without a stand-in. Null for the agent the
    /// demo is built around (Claude Code), and for one with nothing in it, whose path the demo points where there's none.
    /// </summary>
    AgentDemoChoice? Demo(string app) => null;

    /// <summary>
    /// Its panel on the start screen (DESIGN.md §11, "The start screen"): finding it, installing or updating it, and signing
    /// it in, until it's ready. Made as Deventry starts, and disposed with the screen.
    /// </summary>
    AgentSetupViewModel CreateSetup(MainWindowViewModel window);

    /// <summary>The view that draws <see cref="CreateSetup"/>'s panel (<see cref="AgentSetupTemplate"/>).</summary>
    Avalonia.Controls.Control CreateSetupView();

    // ---- Its part of a tab's start, which is one for every agent (TabViewModel.Start.cs) --------------------------------

    /// <summary>
    /// What the agent asks before a tab of it starts, once its earlier conversation is read or brought here, such as Claude
    /// Code's folder trust and account. False keeps the tab from starting now: it starts once that's answered.
    /// </summary>
    Task<bool> PrepareStartAsync(TabViewModel tab, AgentStart start) => Task.FromResult(true);

    /// <summary>The launch every tab says (<see cref="AgentLaunch"/>), with what only the agent sets or reads.</summary>
    Task<AgentLaunch> ExtendLaunchAsync(TabViewModel tab, AgentLaunch launch, AgentStart start) => Task.FromResult(launch);

    /// <summary>What the agent does once the tab's session started, before the tab says it's ready: <paramref name="launch"/> is what it started with.</summary>
    Task StartedAsync(TabViewModel tab, IAgentSession session, AgentLaunch launch, AgentStart start) => Task.CompletedTask;

    /// <summary>A start that failed in a way only the agent can say why: true once the tab says so.</summary>
    bool ExplainStartFailure(TabViewModel tab, Exception exception) => false;

    /// <summary>The limits the agent reported itself (<see cref="Core.Sessions.AgentLimitsReported"/>), as the header shows them; null when it can't read them.</summary>
    Usage.UsageSnapshot? ReadLimits(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now);

    /// <summary>
    /// A limit the report says the agent has reached, as a rate limit event's info, which stops the turn and waits for its
    /// reset (DESIGN.md §6); null when none is.
    /// </summary>
    System.Text.Json.Nodes.JsonObject? LimitReached(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now);
}
