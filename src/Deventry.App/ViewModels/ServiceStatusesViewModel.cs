using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.App.Services;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

/// <summary>
/// Every agent's provider's service status in the main window (DESIGN.md §18, "Service status"): each one's dot, which
/// its line in the header's agents shows (<see cref="For"/>), and the banner across the top, about the first provider in
/// the App's order of the agents that has an incident or maintenance the user hasn't dismissed.
/// </summary>
public sealed partial class ServiceStatusesViewModel : ObservableObject, IDisposable
{
    private readonly IReadOnlyList<ServiceStatusViewModel> _all;

    public ServiceStatusesViewModel(AppServices services)
    {
        _all = [.. services.ServiceStatuses.Select(status => new ServiceStatusViewModel(services, status))];
        foreach (var status in _all)
        {
            status.Changed += Refresh;
        }
    }

    public IReadOnlyList<ServiceStatusViewModel> All => _all;

    /// <summary><paramref name="agent"/>'s provider's status, for its line in the header.</summary>
    public ServiceStatusViewModel For(IAgentType agent) =>
        _all[Math.Max(0, AgentsService.AllTypes.ToList().FindIndex(a => a.Kind == agent.Kind))];

    /// <summary>The default agent's, Claude's: what the header showed before agents, and still the tests' first look.</summary>
    public ServiceStatusViewModel Default => _all[0];

    /// <summary>Whose banner shows: the first provider with one to show; null with none.</summary>
    public ServiceStatusViewModel? Banner => _all.FirstOrDefault(s => s.ShowBanner);

    public bool ShowBanner => Banner is not null;

    public bool IsInfoBanner => Banner?.IsInfoBanner ?? false;

    public string BannerTitle => Banner?.BannerTitle ?? "";

    public string BannerText => Banner?.BannerText ?? "";

    [RelayCommand]
    private Task OpenBannerLinkAsync() => Banner?.OpenBannerLinkCommand.ExecuteAsync(null) ?? Task.CompletedTask;

    [RelayCommand]
    private void DismissBanner() => Banner?.DismissBannerCommand.Execute(null);

    private void Refresh() => OnPropertyChanged(string.Empty);

    public void Dispose()
    {
        foreach (var status in _all)
        {
            status.Changed -= Refresh;
            status.Dispose();
        }
    }
}
