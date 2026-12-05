using Deventry.Core.Processes;
using Deventry.Platform.Notifications.Linux;
using Deventry.Platform.Notifications.Mac;
using Deventry.Platform.Notifications.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.Platform.Notifications;

/// <summary>One OS notification (DESIGN.md §10).</summary>
/// <param name="Id">
/// Identifies it: a newer notification with the same id replaces it, <see cref="INotifier.Remove"/> takes it away, and
/// clicking it reports this id.
/// </param>
public sealed record OsNotification(string Id, string Title, string Body);

/// <summary>Shows native OS notifications: Windows toasts, macOS User Notifications, freedesktop notifications on Linux.</summary>
public interface INotifier : IDisposable
{
    /// <summary>
    /// False when notifications can't be shown here, for example a macOS build that isn't running from its <c>.app</c>
    /// bundle. Showing one is then a no-op.
    /// </summary>
    bool IsAvailable { get; }

    void Show(OsNotification notification);

    /// <summary>Takes a notification away, for example once its tab has been looked at.</summary>
    void Remove(string id);

    /// <summary>Raised with the notification's id when the user clicks it. May be raised on any thread.</summary>
    event Action<string>? Activated;
}

/// <summary>Where an OS shows Deventry's own animation (DESIGN.md §10).</summary>
public enum AppIconSurface
{
    /// <summary>Nowhere: Linux, and tests.</summary>
    None,

    /// <summary>The taskbar button's overlay (Windows), a small image it shares with the count.</summary>
    Overlay,

    /// <summary>The whole Dock icon (macOS); the count is a label over it.</summary>
    Icon,
}

/// <summary>
/// The bar the system draws on the icon (DESIGN.md §10, "The system's own"). Each OS shows what it can: Windows all of
/// them, Linux's launcher only <see cref="Waiting"/>, and the Dock none.
/// </summary>
public enum AppIconBar
{
    None,

    /// <summary>Tabs work: a bar that moves without a value (Windows' green one).</summary>
    Working,

    /// <summary>A tab waits for a usage limit to reset: filled as far as the wait has gone (Windows' yellow one).</summary>
    Waiting,

    /// <summary>A tab needs input: a full bar (Windows' red one).</summary>
    NeedsInput,
}

/// <summary>
/// The Dock icon (macOS), taskbar button (Windows) or launcher entry (Linux), DESIGN.md §10: the number of tabs needing
/// input, a frame of Deventry's animation while tabs work or wait, or the system's bar, and a request for attention.
/// Call it on the UI thread.
/// </summary>
public interface IAppBadge
{
    /// <summary>Where this OS shows <see cref="ShowFrame"/>.</summary>
    AppIconSurface Surface { get; }

    /// <summary>Shows <paramref name="count"/>; 0 clears it.</summary>
    /// <param name="system">
    /// The system draws the number, not Deventry: Windows' own badge, for an installed Deventry (a build run from source
    /// has no package for Windows to badge, and keeps Deventry's). The Dock and the launcher always draw their own.
    /// </param>
    void SetCount(int count, bool system);

    /// <summary>
    /// Shows one frame of an animation, a PNG for <see cref="Surface"/>, or none: the overlay goes, or the Dock icon is
    /// Deventry's own again. On Windows a count, while there is one, stays in front of it.
    /// </summary>
    /// <param name="onDark">
    /// The frame for a dark taskbar, when it has one (Windows), which shows in place of <paramref name="png"/> while the
    /// taskbar is dark.
    /// </param>
    /// <param name="description">What it means, for screen readers (Windows).</param>
    void ShowFrame(byte[]? png, byte[]? onDark, string? description);

    /// <summary>Shows the system's bar, or takes it away.</summary>
    /// <param name="value">How full a <see cref="AppIconBar.Waiting"/> bar is, from 0 to 1.</param>
    void ShowBar(AppIconBar bar, double value);

    /// <summary>
    /// Asks for attention until Deventry comes to the front: the taskbar button flashes (Windows), the Dock icon bounces
    /// (macOS), or the launcher entry is urgent (Linux). False stops it.
    /// </summary>
    void RequestAttention(bool on);
}

/// <summary>Nothing to show on: tests, and platforms without notifications.</summary>
public sealed class NullNotifier : INotifier, IAppBadge
{
    public static NullNotifier Instance { get; } = new();

    public bool IsAvailable => false;

    public AppIconSurface Surface => AppIconSurface.None;

    public event Action<string>? Activated
    {
        add { }
        remove { }
    }

    public void Show(OsNotification notification)
    {
    }

    public void Remove(string id)
    {
    }

    public void SetCount(int count, bool system)
    {
    }

    public void ShowFrame(byte[]? png, byte[]? onDark, string? description)
    {
    }

    public void ShowBar(AppIconBar bar, double value)
    {
    }

    public void RequestAttention(bool on)
    {
    }

    public void Dispose()
    {
    }
}

public static class Notifier
{
    /// <summary>
    /// The notifier for the OS Deventry is running on. Anything that fails to set up falls back to
    /// <see cref="NullNotifier"/>: notifications are never worth failing to start over.
    /// </summary>
    /// <param name="launcher">Runs <c>notify-send</c> on Linux.</param>
    public static INotifier CreateForCurrentOS(IProcessLauncher launcher, ILoggerFactory? loggerFactory = null)
    {
        var loggers = loggerFactory ?? NullLoggerFactory.Instance;
        try
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 10240))
            {
                return new WindowsToastNotifier(loggers.CreateLogger<WindowsToastNotifier>());
            }
            if (OperatingSystem.IsMacOS())
            {
                return new MacNotifier(loggers.CreateLogger<MacNotifier>());
            }
            if (OperatingSystem.IsLinux())
            {
                return NotifySendNotifier.TryCreate(launcher, loggers.CreateLogger<NotifySendNotifier>()) ?? (INotifier)NullNotifier.Instance;
            }
        }
        catch (Exception ex)
        {
            loggers.CreateLogger(typeof(Notifier)).LogWarning(ex, "OS notifications aren't available.");
        }
        return NullNotifier.Instance;
    }

    /// <summary>The Dock icon, taskbar button or launcher entry for this OS.</summary>
    /// <param name="windowHandle">The main window's native handle (Windows).</param>
    /// <param name="renderIcon">Draws the count as a small PNG icon (Windows overlay icons are images).</param>
    public static IAppBadge CreateBadgeForCurrentOS(Func<nint> windowHandle, Func<int, byte[]?> renderIcon, ILoggerFactory? loggerFactory = null)
    {
        var loggers = loggerFactory ?? NullLoggerFactory.Instance;
        try
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 10240))
            {
                return new WindowsTaskbarBadge(windowHandle, renderIcon, loggers.CreateLogger<WindowsTaskbarBadge>());
            }
            if (OperatingSystem.IsMacOS())
            {
                return new MacDockBadge(loggers.CreateLogger<MacDockBadge>());
            }
            if (OperatingSystem.IsLinux())
            {
                return new LauncherEntry(new SessionBusLauncher(loggers.CreateLogger<SessionBusLauncher>()));
            }
        }
        catch (Exception ex)
        {
            loggers.CreateLogger(typeof(Notifier)).LogWarning(ex, "The Dock or taskbar badge isn't available.");
        }
        return NullNotifier.Instance;
    }
}
