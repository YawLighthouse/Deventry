using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Deventry.App.ViewModels.ToolWindows;

namespace Deventry.App.Views;

/// <summary>A group's tool window, with Rider's header over it (DESIGN.md §3, "Tool windows").</summary>
public partial class ToolPanelView : UserControl
{
    /// <summary>The session's group color as a brush, for the dot beside its name; none without one.</summary>
    public static readonly IValueConverter ColorBrush = new FuncValueConverter<Color?, IBrush?>(c => c is { } color ? new SolidColorBrush(color) : null);

    public ToolPanelView() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>())
        {
            MeasureAgainWhatChangedWhileHidden();
        }
    }

    /// <summary>
    /// Shown again: what changed size while the panel was hidden is measured before its parent lays it out. Hiding the
    /// window empties its title, and Avalonia didn't measure the title again until its grid had laid its columns out with
    /// the size it had before, nor lay them out again after: a title that changed while the panel was hidden kept the last
    /// one's width, cut off (<i>"Medi"</i>), until a resize laid the panel out anew. Measuring its parents again first
    /// gives them its new size.
    /// </summary>
    private void MeasureAgainWhatChangedWhileHidden()
    {
        foreach (var stale in this.GetVisualDescendants().OfType<Layoutable>().Where(c => !c.IsMeasureValid).ToList())
        {
            for (var parent = stale.GetVisualParent<Layoutable>(); parent is not null && !ReferenceEquals(parent, this); parent = parent.GetVisualParent<Layoutable>())
            {
                parent.InvalidateMeasure();
            }
        }
    }

    /// <summary>The <b>⋮</b>: the window's menu, under it.</summary>
    private void OnOptionsClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Control button && DataContext is ToolGroupViewModel { Showing: { } window })
        {
            ToolWindowMenu.Open(window, button, underTarget: true);
        }
    }
}
