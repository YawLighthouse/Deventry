using CommunityToolkit.Mvvm.ComponentModel;
using Deventry.App.Services;

namespace Deventry.App.ViewModels;

/// <summary>
/// The start screen (DESIGN.md §11, "The start screen"): shown in place of the tabs while no agent is ready. The user
/// chooses an agent from the list, which says where each stands, and its panel, its App half's
/// (<see cref="AgentSetupViewModel"/>), installs it and signs it in. Once one is ready, Deventry opens. Dispose it with the
/// screen: its agents' panels go with it.
/// </summary>
public sealed partial class StartViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices _services;
    private readonly Func<AgentSetupViewModel, Task> _open;
    private bool _opening;

    /// <param name="agents">Every agent's panel, in the order the App lists them, each already asked where it stands.</param>
    /// <param name="open">Opens Deventry once <paramref name="agents"/> has one ready.</param>
    public StartViewModel(AppServices services, IReadOnlyList<AgentSetupViewModel> agents, Func<AgentSetupViewModel, Task> open)
    {
        _services = services;
        _open = open;
        Agents = agents;
        Demo = new Demo.DemoStarter(services);
        Selected = Closest(agents);
        foreach (var agent in agents)
        {
            agent.BecameReady += OnBecameReady;
        }
    }

    public IReadOnlyList<AgentSetupViewModel> Agents { get; }

    /// <summary>The agent whose panel shows: at first the one closest to ready, the first in the list among equals.</summary>
    [ObservableProperty]
    public partial AgentSetupViewModel Selected { get; set; }

    /// <summary>
    /// The agent closest to ready, for the one the screen chooses first: signed out before needing an update, before not
    /// installed, and the first in the list (Claude Code) among equals.
    /// </summary>
    public static AgentSetupViewModel Closest(IReadOnlyList<AgentSetupViewModel> agents) =>
        agents.OrderByDescending(a => a.Closeness).First();

    /// <summary><b>Try the demo</b>, for someone without any of the agents (DESIGN.md §11, "Demo mode").</summary>
    public Demo.DemoStarter Demo { get; }

    /// <summary>The Claude and Codex styles' rounder shapes (DESIGN.md §3, "Visual style").</summary>
    public bool IsRoundedStyle => Themes.AppColors.HasRoundedShapes(_services.Settings.Appearance.Style);

    /// <summary>An agent became ready as the user set it up: Deventry opens on it, once.</summary>
    private void OnBecameReady(AgentSetupViewModel agent)
    {
        if (_opening)
        {
            return;
        }
        _opening = true;
        _ = _open(agent);
    }

    public void Dispose()
    {
        foreach (var agent in Agents)
        {
            agent.BecameReady -= OnBecameReady;
            agent.Dispose();
        }
    }
}
