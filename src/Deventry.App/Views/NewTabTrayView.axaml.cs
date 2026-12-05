using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Deventry.App.ViewModels;

namespace Deventry.App.Views;

/// <summary>
/// A group's tray of agents (DESIGN.md §4, "Opening a tab"), which <see cref="ShellView"/> shows in a flyout while the
/// pointer rests on the group's <b>+</b>. A click opens that agent's tab; a right-click on one with accounts lists them.
/// </summary>
public partial class NewTabTrayView : UserControl
{
    private readonly ShellViewModel _shell;
    private readonly Control _plus;
    private readonly Action _done;

    public NewTabTrayView()
    {
        InitializeComponent();
        _shell = null!;
        _plus = this;
        _done = () => { };
    }

    /// <param name="plus">The group's <b>+</b>, which an agent's accounts open on once the tray has closed.</param>
    /// <param name="done">Closes the flyout.</param>
    public NewTabTrayView(ShellViewModel shell, IReadOnlyList<NewTabTrayItem> items, Control plus, Action done)
    {
        InitializeComponent();
        _shell = shell;
        _plus = plus;
        _done = done;
        Agents.ItemsSource = items;
    }

    private void OnAgentClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: NewTabTrayItem item })
        {
            _done();
            _shell.OpenTrayAgentCommand.Execute(item);
        }
    }

    /// <summary>
    /// For an agent with accounts: Default and each account, the folder's ticked, each opening a tab under it. It opens on
    /// the group's <b>+</b>, as the tray closes when the pointer leaves it for the menu.
    /// </summary>
    private void OnAgentContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: NewTabTrayItem { HasAccounts: true } item })
        {
            return;
        }
        _done();
        var menu = new ContextMenu();
        menu.Classes.Add("sectioned");
        menu.Items.Add(new MenuItem { Header = $"New {item.Agent.Name} tab under", Classes = { "menusection" }, IsEnabled = false });
        foreach (var account in item.Accounts)
        {
            var entry = new MenuItem
            {
                Header = account.Name,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = account.IsChecked,
                Icon = account.Brush is { } brush ? new Rectangle { Width = 9, Height = 9, RadiusX = 2, RadiusY = 2, Fill = brush } : null,
            };
            entry.Click += (_, _) => _ = _shell.OpenTrayAgentUnderAsync(item, account.Id);
            menu.Items.Add(entry);
        }
        menu.Placement = PlacementMode.RightEdgeAlignedTop;
        menu.Open(_plus);
        e.Handled = true;
    }
}
