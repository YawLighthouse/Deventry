using Deventry.Agents.Codex;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Agents.Codex;

/// <summary>Codex's half in the App (DESIGN.md §13, "Agents as plugins"; §18, "Codex, a second agent").</summary>
public sealed class CodexUi : IAgentUi
{
    public IAgentType Type => CodexAgent.Instance;

    public AgentHeaderViewModel CreateHeaderAgent(MainWindowViewModel window) => new CodexHeaderViewModel(window);

    /// <summary>The shared meters, over the windows Codex reported (DESIGN.md §18, "The usage header").</summary>
    public ViewModelBase? HeaderUsage(MainWindowViewModel window, TabViewModel? tab) => window.Usage;

    /// <summary><c>codex login status</c>, once Codex is found.</summary>
    public Task CheckSignInAsync(Services.AppServices services) => services.Agents.Codex().CheckSignInAsync();

    /// <summary>Its tab in tidepool, which Deventry answers as Codex (<c>StandInCodexLaunch</c>).</summary>
    public AgentDemoChoice? Demo(string app) => new(CodexDemo.Instance, app);

    /// <summary>
    /// Its folder, which History reads its sessions from: <c>CODEX_HOME</c>, the login shell's on macOS and Linux as codex
    /// gets it, or <c>.codex</c> in the user's profile.
    /// </summary>
    public void Prepare(Services.AppServices services) =>
        AgentHome.Follow(services, "CODEX_HOME", home => services.Agents.Codex().Home = CodexLocator.HomeFor(home, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));

    public AgentSetupViewModel CreateSetup(MainWindowViewModel window) => new CodexSetupViewModel(window.Services);

    public Avalonia.Controls.Control CreateSetupView() => new Views.CodexSetupView();

    /// <summary>Deventry's hook for Perforce, and the point a rewind or branch goes back to (DESIGN.md §18).</summary>
    public Task<AgentLaunch> ExtendLaunchAsync(TabViewModel tab, AgentLaunch launch, AgentStart start) => tab.CodexLaunchAsync(launch, start);

    /// <summary>Its account for the header, its session file for the library, its sandbox, and trusting the hook.</summary>
    public Task StartedAsync(TabViewModel tab, IAgentSession session, AgentLaunch launch, AgentStart start) => tab.CodexStartedAsync(session);

    /// <summary>Codex's windows, from <c>account/rateLimits/updated</c> (DESIGN.md §18, "The usage header").</summary>
    public Usage.UsageSnapshot? ReadLimits(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => CodexUsage.From(raw, now);

    public System.Text.Json.Nodes.JsonObject? LimitReached(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => CodexUsage.Rejection(raw, now);
}
