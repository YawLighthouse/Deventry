using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Deventry.App.ViewModels;

namespace Deventry.App.Views;

public partial class HistoryView : UserControl
{
    /// <summary>Narrower than this, History has the list alone, and a click on a session opens it.</summary>
    public const double DetailsMinWidth = 820;

    private HistoryViewModel? _history;
    private bool _narrow;

    public HistoryView()
    {
        InitializeComponent();
        // Before the search box takes them: ↑ and ↓ choose a session, Enter opens it (DESIGN.md §9, "History").
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        SearchBox.Focus();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _history?.PropertyChanged -= OnHistoryChanged;
        _history = DataContext as HistoryViewModel;
        _history?.PropertyChanged += OnHistoryChanged;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty && Bounds.Width > 0 && Bounds.Width < DetailsMinWidth != _narrow)
        {
            _narrow = !_narrow;
            DetailsPane.IsVisible = !_narrow;
            Body.ColumnDefinitions[0].Width = _narrow ? GridLength.Star : new GridLength(440);
        }
    }

    /// <summary>The selected session stays in view as ↑ and ↓ move through a list longer than the window.</summary>
    private void OnHistoryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HistoryViewModel.SelectedEntry) && _history?.SelectedEntry is { } entry)
        {
            var rows = _history.Rows;
            for (var at = 0; at < rows.Count; at++)
            {
                if (ReferenceEquals(rows[at], entry))
                {
                    HistoryRows.ScrollIntoView(at);
                    break;
                }
            }
        }
    }

    /// <summary>A project picked from "+N more": the list closes once the pick has gone through.</summary>
    private void OnMoreProjectPicked(object? sender, RoutedEventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => MoreProjectsButton.Flyout?.Hide());

    /// <summary>A click selects a session, its details beside the list; with the list alone, it opens it.</summary>
    private void OnRowClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: HistoryEntry entry } && _history is { } history)
        {
            if (_narrow)
            {
                history.OpenCommand.Execute(entry);
            }
            else
            {
                history.SelectCommand.Execute(entry);
            }
        }
    }

    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: HistoryEntry entry } && _history is { } history && !_narrow)
        {
            history.OpenCommand.Execute(entry);
            e.Handled = true;
        }
    }

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (_history is not { } history || !FromList(e.Source))
        {
            return;
        }
        switch (e.Key)
        {
            case Key.Up or Key.Down:
                history.MoveSelection(e.Key == Key.Up ? -1 : 1);
                e.Handled = true;
                break;
            case Key.Enter when history.OpenSelectedCommand.CanExecute(null):
                history.OpenSelectedCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Enter when e.Source == SearchBox && history.SearchRepliesCommand.CanExecute(null):
                // Nothing listed to open: Enter looks through the replies too.
                history.SearchRepliesCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    /// <summary>The search box, or a session's row: where ↑, ↓ and Enter move through the list.</summary>
    private bool FromList(object? source) =>
        source == SearchBox || source is Button button && button.Classes.Contains("historyrow");

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && _history is { } history)
        {
            if (history.IsAskingToDelete)
            {
                history.CancelDeleteCommand.Execute(null);
            }
            else
            {
                history.CloseCommand.Execute(null);
            }
            e.Handled = true;
        }
    }
}
