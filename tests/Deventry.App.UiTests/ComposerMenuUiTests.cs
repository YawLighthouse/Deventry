using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Deventry.Agents.Copilot;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.Views;
using Path = Avalonia.Controls.Shapes.Path;

namespace Deventry.App.UiTests;

/// <summary>
/// The composer bar's menus (DESIGN.md §5, "Model &amp; effort"; §7): picking an item closes the menu and does what it
/// says. Items are picked the way a click picks them, through the button's own click, not by running its command.
/// </summary>
public class ComposerMenuUiTests
{
    [AvaloniaFact]
    public async Task The_Auto_menu_offers_the_same_tiers_as_Settings_and_changes_the_running_tab()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        await h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance);
        var tab = h.Shell.SelectedTab!;
        var window = UiText.Show(new ShellView { DataContext = h.Shell });
        await UiText.SettleUntilAsync(window, () => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab");

        var (flyout, item) = await OpenAndFindAsync(window, "Tier", b => b.Content as string == "Max");
        var buttons = ((Control)flyout.Content!).GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible);
        Assert.Equal(["The default tier", "Standard", "High", "Max"], buttons.Select(b => b.Content as string));
        Pick(item);
        await UiText.SettleUntilAsync(window, () => tab.Status == TabStatus.Idle && tab.Effort == "max" && tab.IsSettled, "the new tier");
        Assert.False(flyout.IsOpen);
        Assert.Equal(ScriptedTransport.CopilotSession, h.CopilotFactory.Launches[1].Start.Resume);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "Max ▾");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Autopilot_names_Copilot_before_and_after_confirmation()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        h.Services.Settings.Agents.Copilot().NewTabs.Mode = CopilotModes.Plan;
        await h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance);
        var tab = h.Shell.SelectedTab!;
        var window = UiText.Show(new ShellView { DataContext = h.Shell });
        await UiText.SettleUntilAsync(window, () => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab");
        var (_, item) = await OpenAndFindAsync(window, "Permission mode for this session",
            b => b.DataContext is Core.Agents.AgentMode { Value: CopilotModes.Autopilot });
        Pick(item);
        UiText.Settle(window);

        var visible = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible);
        Assert.Contains(visible, t => t.Text == "Enable Autopilot?");
        Assert.Contains(visible, t => t.Text == tab.BypassMessage && t.Text.Contains("Copilot will run commands", StringComparison.Ordinal));
        Assert.DoesNotContain("Claude", tab.BypassMessage, StringComparison.Ordinal);
        Assert.Equal("Plan", tab.PermissionModeName);
        Pick(window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == "Enable Autopilot"));
        await UiText.SettleUntilAsync(window, () => visible.Any(t => t.Text != null && t.Text.StartsWith("Autopilot: Copilot won't ask", StringComparison.Ordinal)), "the Autopilot warning");
        var request = h.Transport.Sent.Last(m => m["method"]?.GetValue<string>() == "session/set_mode");
        Assert.Equal(CopilotModes.Autopilot, request["params"]!["modeId"]!.GetValue<string>());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Picking_an_effort_level_changes_the_effort()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var tab = await h.OpenTabAsync();
        var window = UiText.Show(new ShellView { DataContext = h.Shell });

        var (flyout, item) = await OpenAndFindAsync(window, "Effort", b => b.Content as string == "High");
        Pick(item);
        await UiText.SettleUntilAsync(window, () => tab.Effort == "high", "the effort to change");

        Assert.False(flyout.IsOpen);
        Assert.Contains("apply_flag_settings", h.Transport.SentControlSubtypes);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Picking_a_model_asks_to_switch()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var tab = await h.OpenTabAsync();
        var window = UiText.Show(new ShellView { DataContext = h.Shell });

        var (flyout, item) = await OpenAndFindAsync(window, "Model", b => b.DataContext is Core.Sessions.ModelInfo { Value: "haiku" });
        Pick(item);
        UiText.Settle(window);

        Assert.False(flyout.IsOpen);
        Assert.Equal("haiku", tab.ModelSwitch.Value?.Value);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Picking_a_permission_mode_switches_to_it()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var tab = await h.OpenTabAsync();
        var window = UiText.Show(new ShellView { DataContext = h.Shell });

        var (flyout, item) = await OpenAndFindAsync(window, "Permission mode for this session",
            b => b.DataContext is Core.Agents.AgentMode { Label: "Plan" });
        Pick(item);
        await UiText.SettleUntilAsync(window, () => tab.PermissionMode == "plan", "the mode to change");

        Assert.False(flyout.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Picking_a_suffix_adds_its_chip_and_checks_it_and_picking_it_again_takes_it_off()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var tab = await h.OpenTabAsync();
        var window = UiText.Show(new ShellView { DataContext = h.Shell });
        var suffix = tab.AvailableSuffixes[0];

        var (flyout, item) = await OpenAndFindAsync(window, tab.Tips.Suffixes, b => b.CommandParameter == suffix);
        Assert.False(Check(item).IsVisible);
        Pick(item);
        UiText.Settle(window);

        Assert.False(flyout.IsOpen);
        Assert.Contains(tab.Chips, c => c.Suffix == suffix);

        (flyout, item) = await OpenAndFindAsync(window, tab.Tips.Suffixes, b => b.CommandParameter == suffix);
        Assert.True(Check(item).IsVisible);
        var other = ((Control)flyout.Content!).GetVisualDescendants().OfType<Button>().Single(b => b.CommandParameter == tab.AvailableSuffixes[1]);
        Assert.False(Check(other).IsVisible);
        Pick(item);
        UiText.Settle(window);

        Assert.False(flyout.IsOpen);
        Assert.Empty(tab.Chips);
        window.Close();

        static Path Check(Button row) => row.GetVisualDescendants().OfType<Path>().Single();
    }

    /// <summary>Opens the composer bar's menu with the given tooltip and finds one of its items.</summary>
    private static async Task<(Flyout Flyout, Button Item)> OpenAndFindAsync(Window window, string tip, Func<Button, bool> match)
    {
        var opener = window.GetVisualDescendants().OfType<Button>().Single(b => ToolTip.GetTip(b) as string == tip && b.Flyout is not null);
        var flyout = Assert.IsType<Flyout>(opener.Flyout);
        flyout.ShowAt(opener);
        var content = Assert.IsAssignableFrom<Control>(flyout.Content);
        Button? item = null;
        await UiText.SettleUntilAsync(window, () => (item = content.GetVisualDescendants().OfType<Button>().FirstOrDefault(match)) is not null, $"the {tip} menu");
        return (flyout, item!);
    }

    /// <summary>Enter on a button runs its click: the Click handlers, then its command, as a mouse click does.</summary>
    private static void Pick(Button item) =>
        item.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = item });
}
