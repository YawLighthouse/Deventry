using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Deventry.App.ViewModels;

namespace Deventry.App.Views;

public partial class HeaderAgentsView : UserControl
{
    public HeaderAgentsView() => InitializeComponent();

    /// <summary>An agent's details opened: its line stays lit, and they're read now.</summary>
    private void OnDetailsOpened(object? sender, EventArgs e)
    {
        if (sender is Flyout { Target.DataContext: AgentHeaderViewModel agent })
        {
            agent.IsOpen = true;
            agent.OnDetailsOpened();
        }
    }

    private void OnDetailsClosed(object? sender, EventArgs e)
    {
        if (sender is Flyout { Target.DataContext: AgentHeaderViewModel agent })
        {
            agent.IsOpen = false;
            agent.OnDetailsClosed();
        }
    }

    /// <summary>+N more's list closed: it opens at the list next time.</summary>
    private void OnMoreClosed(object? sender, EventArgs e)
    {
        if (sender is Flyout { Target.DataContext: MoreAgentsViewModel more })
        {
            more.OnClosed();
        }
    }

    /// <summary>A row of +N more's list opens its agent's details in the list's place.</summary>
    private void OnListRowClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: AgentHeaderViewModel agent } row
            && row.FindLogicalAncestorOfType<FlyoutPresenter>()?.DataContext is MoreAgentsViewModel more)
        {
            more.OpenCommand.Execute(agent);
        }
    }
}
