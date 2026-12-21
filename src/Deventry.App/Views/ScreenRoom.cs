using Avalonia.Controls;

namespace Deventry.App.Views;

/// <summary>
/// Where a window opened over another of Deventry's goes: over the one in front, and no larger than most of the screen
/// that one is on, so none of it is out of sight. A 1080p laptop at 150% has only 720 pixels of height to give.
/// </summary>
internal static class ScreenRoom
{
    /// <summary>The most of its screen's working area a window takes, each way.</summary>
    public const double MostOfScreen = 0.9;

    /// <summary>Keeps <paramref name="window"/> to <see cref="MostOfScreen"/> of the screen <paramref name="owner"/> is on, before it's shown.</summary>
    public static void FitTo(Window window, Window owner)
    {
        if (owner.Screens.ScreenFromWindow(owner) is { } screen)
        {
            var area = screen.WorkingArea.ToRect(screen.Scaling);
            window.MaxWidth = Math.Max(window.MinWidth, Math.Min(window.MaxWidth, area.Width * MostOfScreen));
            window.MaxHeight = Math.Max(window.MinHeight, Math.Min(window.MaxHeight, area.Height * MostOfScreen));
        }
    }

    /// <summary>
    /// The window in front among <paramref name="owner"/> and the windows it owns, however deep, to open another over:
    /// the macOS app menu's <b>About Deventry</b> names the main window, though Settings, which it owns, may be the one in
    /// front, and a window opened over one behind it was out of sight. <paramref name="owner"/> when none of them is active.
    /// </summary>
    public static Window InFront(Window owner) =>
        owner.OwnedWindows.Select(InFront).FirstOrDefault(w => w.IsActive && w.IsVisible) ?? owner;
}
