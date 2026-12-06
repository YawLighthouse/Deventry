using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.Views;

namespace Deventry.App.UiTests;

/// <summary>History's list (DESIGN.md §9, "History").</summary>
public class HistoryUiTests
{
    [AvaloniaFact]
    public async Task A_long_history_builds_only_the_rows_on_screen()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        for (var i = 0; i < 300; i++)
        {
            var id = string.Create(CultureInfo.InvariantCulture, $"s{i:000}");
            h.WriteTranscript(id, new JsonObject
            {
                ["type"] = "user",
                ["sessionId"] = id,
                ["cwd"] = h.WorkFolder,
                ["timestamp"] = DateTimeOffset.Parse("2026-09-01T00:00:00Z", CultureInfo.InvariantCulture).AddMinutes(i).ToString("O"),
                ["message"] = new JsonObject { ["role"] = "user", ["content"] = $"Prompt number {i}" },
            }.ToJsonString());
        }
        var window = UiText.Show(new ShellView { DataContext = h.Shell }, 1100, 800);
        h.Shell.OpenHistoryCommand.Execute(null);
        var history = h.Shell.History!;
        await UiText.SettleUntilAsync(window, () => !history.IsLoading, "History to load");
        UiText.Settle(window);

        var list = window.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "HistoryRows");
        Assert.Equal(301, history.Rows.Count);
        var built = list.GetRealizedContainers().Count();
        Assert.InRange(built, 2, 60);
        var titles = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        // Newest first, under the folder's heading.
        Assert.Contains("work", titles);
        Assert.Contains("Prompt number 299", titles);
    }

    [AvaloniaFact]
    public async Task Refreshing_or_searching_replies_leaves_the_list_where_it_is()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        h.WriteTranscript("s1", new JsonObject
        {
            ["type"] = "user",
            ["sessionId"] = "s1",
            ["cwd"] = h.WorkFolder,
            ["timestamp"] = "2026-09-01T00:00:00Z",
            ["message"] = new JsonObject { ["role"] = "user", ["content"] = "Fix the build" },
        }.ToJsonString());
        var window = UiText.Show(new ShellView { DataContext = h.Shell }, 1100, 800);
        h.Shell.OpenHistoryCommand.Execute(null);
        var history = h.Shell.History!;
        await UiText.SettleUntilAsync(window, () => !history.IsLoading, "History to load");
        UiText.Settle(window);
        var list = window.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "HistoryRows");
        double Top() => list.TranslatePoint(default, window)!.Value.Y;
        var top = Top();

        // A refresh under way. Set rather than started: reading one session can end before a started refresh is looked at.
        var loading = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Reading your sessions…");
        history.IsLoading = true;
        UiText.Settle(window);
        // The list stays; nothing appears above it to push it down.
        Assert.False(loading.IsVisible);
        Assert.Equal(top, Top());
        history.IsLoading = false;
        // Nor once a refresh has read them again.
        await history.RefreshCommand.ExecuteAsync(null);
        UiText.Settle(window);
        Assert.Equal(top, Top());

        // A search of the replies under way, set for the same reason, with its line beside its button.
        history.Search = "nothing-matches-this";
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Search the replies too");
        history.IsSearchingReplies = true;
        history.ReplySearchText = "Searching the replies in 1 session…";
        UiText.Settle(window);
        // Disabled rather than hidden.
        Assert.True(button.IsVisible);
        Assert.False(button.IsEffectivelyEnabled);
        Assert.Equal(top, Top());
        history.IsSearchingReplies = false;
        // Nor once a search has said what it found.
        await history.SearchRepliesCommand.ExecuteAsync(null);
        UiText.Settle(window);
        Assert.Equal("The replies in the other sessions don't mention that either.", history.ReplySearchText);
        Assert.Equal(top, Top());
    }

    [AvaloniaFact]
    public async Task A_click_outside_closes_it_without_opening_anything()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        h.WriteTranscript("s1", new JsonObject
        {
            ["type"] = "user",
            ["sessionId"] = "s1",
            ["cwd"] = h.WorkFolder,
            ["timestamp"] = "2026-09-01T00:00:00Z",
            ["message"] = new JsonObject { ["role"] = "user", ["content"] = "Fix the build" },
        }.ToJsonString());
        var window = UiText.Show(new ShellView { DataContext = h.Shell }, 1100, 800);
        var tabs = h.Shell.AllTabs.Count();
        h.Shell.OpenHistoryCommand.Execute(null);
        await UiText.SettleUntilAsync(window, () => !h.Shell.History!.IsLoading, "History to load");
        UiText.Settle(window);

        // Inside it, even off its controls, it stays.
        var view = window.GetVisualDescendants().OfType<HistoryView>().Single();
        var title = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "History");
        Click(window, title.TranslatePoint(new Point(title.Bounds.Width + 40, title.Bounds.Height / 2), window)!.Value);
        Assert.True(h.Shell.IsHistoryOpen);

        // History is 1040 wide at most, centred in the 1100 window: the right edge is outside it.
        Click(window, new Point(1080, 400));
        Assert.False(h.Shell.IsHistoryOpen);
        Assert.Equal(tabs, h.Shell.AllTabs.Count());
    }

    [AvaloniaFact]
    public async Task A_project_chip_narrows_the_list_and_more_offers_the_rest()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var parent = Path.GetDirectoryName(h.WorkFolder)!;
        for (var i = 1; i <= 7; i++)
        {
            h.WriteTranscript($"s{i}", new JsonObject
            {
                ["type"] = "user",
                ["sessionId"] = $"s{i}",
                ["cwd"] = Path.Combine(parent, $"project{i}"),
                ["timestamp"] = DateTimeOffset.Parse("2026-09-01T12:00:00Z", CultureInfo.InvariantCulture).AddHours(-i).ToString("O"),
                ["message"] = new JsonObject { ["role"] = "user", ["content"] = $"Prompt in project {i}" },
            }.ToJsonString());
        }
        var window = UiText.Show(new ShellView { DataContext = h.Shell }, 1100, 800);
        h.Shell.OpenHistoryCommand.Execute(null);
        var history = h.Shell.History!;
        await UiText.SettleUntilAsync(window, () => !history.IsLoading, "History to load");
        UiText.Settle(window);
        var view = window.GetVisualDescendants().OfType<HistoryView>().Single();

        // All, then five projects, then the rest.
        var chips = view.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "ProjectChips");
        Assert.Equal(["project1", "project2", "project3", "project4", "project5"],
            chips.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("chipname")).Select(t => t.Text));
        var more = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MoreProjectsButton");
        Assert.True(more.IsEffectivelyVisible);

        var second = chips.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is HistoryProject { Label: "project2" });
        Pick(second);
        await UiText.SettleUntilAsync(window, () => history.Rows.Count == 2 && !history.IsFilterPending, "the project's sessions");
        UiText.Settle(window);
        Assert.Contains("selected", second.Classes);
        Assert.Equal(["Prompt in project 2"], ShownTitles(view));

        // A project from "+2 more" takes the last chip's place, and the list closes.
        var flyout = Assert.IsType<Flyout>(more.Flyout);
        flyout.ShowAt(more);
        var content = Assert.IsAssignableFrom<Control>(flyout.Content);
        Button? seventh = null;
        await UiText.SettleUntilAsync(window,
            () => (seventh = content.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext is HistoryProject { Label: "project7" })) is not null, "the other projects");
        Pick(seventh!);
        await UiText.SettleUntilAsync(window, () => !flyout.IsOpen && history.SelectedProject?.Label == "project7" && !history.IsFilterPending, "the pick");
        UiText.Settle(window);
        Assert.Equal(["project1", "project2", "project3", "project4", "project7"],
            chips.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("chipname")).Select(t => t.Text));
        Assert.Equal(["Prompt in project 7"], ShownTitles(view));

        // The list's rows, not the selected session's details beside them.
        static IEnumerable<string?> ShownTitles(HistoryView view) =>
            view.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "HistoryRows").GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible && t.Text?.StartsWith("Prompt in", StringComparison.Ordinal) == true).Select(t => t.Text);
    }

    /// <summary>Enter on a button runs its click: the Click handlers, then its command, as a mouse click does.</summary>
    private static void Pick(Button item) =>
        item.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = item });

    private static void Click(Window window, Point point)
    {
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        UiText.Settle(window);
    }
}
