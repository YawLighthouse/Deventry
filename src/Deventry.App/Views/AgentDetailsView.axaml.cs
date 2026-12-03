using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Deventry.App.Views;

public partial class AgentDetailsView : UserControl
{
    public AgentDetailsView() => InitializeComponent();

    /// <summary>An action leaves the details: their popup closes, as a menu's does.</summary>
    private void OnActionClicked(object? sender, RoutedEventArgs e) =>
        this.FindLogicalAncestorOfType<Popup>()?.Close();
}
