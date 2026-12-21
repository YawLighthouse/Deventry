using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace Deventry.App.Views;

public partial class AgentDetailsView : UserControl
{
    public AgentDetailsView() => InitializeComponent();

    /// <summary>
    /// An action leaves the details: their popup closes, as a menu's does, once its command has run. A button raises Click
    /// before it runs its command, and closing the popup then takes the details' DataContext, and the command, with it.
    /// </summary>
    private void OnActionClicked(object? sender, RoutedEventArgs e)
    {
        if (this.FindLogicalAncestorOfType<Popup>() is { } popup)
        {
            Dispatcher.UIThread.Post(popup.Close);
        }
    }
}
