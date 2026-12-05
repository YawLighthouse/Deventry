using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;

namespace Deventry.Platform.Notifications.Windows;

/// <summary>
/// Deventry's taskbar button (DESIGN.md §10). Its overlay icon, through <c>ITaskbarList3::SetOverlayIcon</c>, shows the
/// number of tabs needing input, or else a frame of the working animation; Windows takes the button's own icon from the
/// package or the AppUserModelID, so the overlay is what can change. The app draws both as PNGs; this turns them into
/// icons, and shows a frame's version for a dark taskbar while the taskbar is dark (<see cref="TaskbarTheme"/>). The
/// system's own are the button's progress bar (<c>ITaskbarList3::SetProgressState</c>) and, for an installed Deventry,
/// Windows' badge (<c>BadgeUpdateManager</c>), which Windows keeps after Deventry quits, so it's cleared on the way out
/// and again at the start, after a crash. The button flashes through <c>FlashWindowEx</c>.
/// </summary>
[SupportedOSPlatform("windows10.0.10240")]
public sealed unsafe class WindowsTaskbarBadge : IAppBadge, IDisposable
{
    private static readonly Guid TaskbarListClsid = new("56FDF344-FD6D-11d0-958A-006097C9A090");

    /// <summary>For <c>CreateIconFromResourceEx</c>: icon resources are version 3.0.</summary>
    private const uint IconResourceVersion = 0x0003_0000;

    /// <summary>The progress bar's steps: <see cref="AppIconBar.Waiting"/> fills it by tenths of a percent.</summary>
    private const ulong BarSteps = 1000;

    private readonly Func<nint> _windowHandle;
    private readonly Func<int, byte[]?> _renderIcon;
    private readonly ILogger _logger;

    /// <summary>An animation's few frames are shown over and over, so each is made into an icon once.</summary>
    private readonly Dictionary<byte[], nint> _frameIcons = new(ReferenceEqualityComparer.Instance);

    private ITaskbarList3? _taskbar;
    private nint _countIcon;
    private int _count;
    private byte[]? _frame;
    private byte[]? _frameOnDark;
    private string? _frameDescription;
    private (IBadgeUpdater Updater, IBadgeNotificationFactory Factory)? _badge;
    private bool _badgeTried;
    private int _systemCount;

    public WindowsTaskbarBadge(Func<nint> windowHandle, Func<int, byte[]?> renderIcon, ILogger logger)
    {
        _windowHandle = windowHandle;
        _renderIcon = renderIcon;
        _logger = logger;
        // A badge left by a Deventry that didn't get to clear it.
        if (SystemBadge() is { } badge)
        {
            ClearSystemCount(badge.Updater);
        }
    }

    public AppIconSurface Surface => AppIconSurface.Overlay;

    public void SetCount(int count, bool system)
    {
        if (system && SystemBadge() is { } badge)
        {
            SetOverlayCount(0);
            SetSystemCount(badge, count);
            return;
        }
        if (_systemCount != 0 && _badge is { } shown)
        {
            ClearSystemCount(shown.Updater);
        }
        SetOverlayCount(count);
    }

    public void ShowFrame(byte[]? png, byte[]? onDark, string? description)
    {
        _frame = png;
        _frameOnDark = onDark;
        _frameDescription = description;
        if (_count == 0)
        {
            SetOverlay(FrameIcon(), description);
        }
    }

    public void ShowBar(AppIconBar bar, double value)
    {
        var hwnd = _windowHandle();
        if (hwnd == 0)
        {
            return;
        }
        try
        {
            _taskbar ??= CreateTaskbarList();
            // The state first: setting a value while there's no bar would show it green for a moment.
            _taskbar.SetProgressState(hwnd, bar switch
            {
                AppIconBar.Working => WinRt.ProgressIndeterminate,
                AppIconBar.Waiting => WinRt.ProgressPaused,
                AppIconBar.NeedsInput => WinRt.ProgressError,
                _ => WinRt.ProgressNone,
            });
            if (bar is AppIconBar.Waiting or AppIconBar.NeedsInput)
            {
                var full = bar == AppIconBar.NeedsInput ? 1 : Math.Clamp(value, 0, 1);
                _taskbar.SetProgressValue(hwnd, (ulong)Math.Round(full * BarSteps), BarSteps);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Couldn't set the taskbar button's progress.");
        }
    }

    public void RequestAttention(bool on)
    {
        var hwnd = _windowHandle();
        if (hwnd == 0)
        {
            return;
        }
        var info = new FlashWindowInfo
        {
            Size = (uint)sizeof(FlashWindowInfo),
            Window = hwnd,
            Flags = on ? WinRt.FlashTray | WinRt.FlashUntilForeground : WinRt.FlashStop,
        };
        WinRt.FlashWindowEx(&info);
    }

    /// <summary>Windows keeps its badge after Deventry quits; the overlay and the bar go with the window.</summary>
    public void Dispose()
    {
        if (_systemCount != 0 && _badge is { } badge)
        {
            ClearSystemCount(badge.Updater);
        }
    }

    private void SetOverlayCount(int count)
    {
        if (count == _count)
        {
            return;
        }
        var icon = count > 0 ? CreateIcon(_renderIcon(count)) : 0;
        var shown = icon != 0
            ? SetOverlay(icon, $"{count} {(count == 1 ? "tab needs" : "tabs need")} your input")
            : SetOverlay(FrameIcon(), _frameDescription);
        if (!shown)
        {
            // The taskbar button may not exist yet; the next change tries again.
            if (icon != 0)
            {
                WinRt.DestroyIcon(icon);
            }
            return;
        }
        if (_countIcon != 0)
        {
            WinRt.DestroyIcon(_countIcon);
        }
        _countIcon = icon;
        _count = count;
    }

    /// <summary>Windows' own badge, for a process with package identity; null for a build run from source.</summary>
    private (IBadgeUpdater Updater, IBadgeNotificationFactory Factory)? SystemBadge()
    {
        if (_badgeTried)
        {
            return _badge;
        }
        _badgeTried = true;
        if (!WindowsAppIdentity.IsPackaged)
        {
            return null;
        }
        try
        {
            var manager = WinRt.GetActivationFactory<IBadgeUpdateManagerStatics>("Windows.UI.Notifications.BadgeUpdateManager");
            _badge = (manager.CreateBadgeUpdaterForApplication(),
                WinRt.GetActivationFactory<IBadgeNotificationFactory>("Windows.UI.Notifications.BadgeNotification"));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Windows' own badge isn't available.");
        }
        return _badge;
    }

    private void SetSystemCount((IBadgeUpdater Updater, IBadgeNotificationFactory Factory) badge, int count)
    {
        if (count == _systemCount)
        {
            return;
        }
        if (count == 0)
        {
            ClearSystemCount(badge.Updater);
            return;
        }
        try
        {
            var document = WinRt.ActivateInstance("Windows.Data.Xml.Dom.XmlDocument");
            using (var xml = new HString(BadgeContent.Xml(count)))
            {
                ((IXmlDocumentIO)document).LoadXml(xml.Handle);
            }
            badge.Updater.Update(badge.Factory.CreateBadgeNotification((IXmlDocument)document));
            _systemCount = count;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Couldn't set Windows' badge.");
        }
    }

    private void ClearSystemCount(IBadgeUpdater updater)
    {
        try
        {
            updater.Clear();
            _systemCount = 0;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Couldn't clear Windows' badge.");
        }
    }

    private bool SetOverlay(nint icon, string? description)
    {
        var hwnd = _windowHandle();
        if (hwnd == 0)
        {
            return false;
        }
        try
        {
            _taskbar ??= CreateTaskbarList();
            _taskbar.SetOverlayIcon(hwnd, icon, icon != 0 ? description : null);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Couldn't set the taskbar overlay.");
            return false;
        }
    }

    private nint FrameIcon()
    {
        // The taskbar's mode is read for each frame, so switching it shows at the next one.
        var png = _frameOnDark is not null && TaskbarTheme.IsDark() ? _frameOnDark : _frame;
        if (png is null)
        {
            return 0;
        }
        if (!_frameIcons.TryGetValue(png, out var icon))
        {
            _frameIcons[png] = icon = CreateIcon(png);
        }
        return icon;
    }

    private static ITaskbarList3 CreateTaskbarList()
    {
        var taskbar = WinRt.CreateComInstance<ITaskbarList3>(TaskbarListClsid);
        taskbar.HrInit();
        return taskbar;
    }

    private static nint CreateIcon(byte[]? png)
    {
        if (png is not { Length: > 0 })
        {
            return 0;
        }
        fixed (byte* bytes = png)
        {
            // Since Vista, an icon resource may be a whole PNG file.
            return WinRt.CreateIconFromResourceEx(bytes, (uint)png.Length, isIcon: true, IconResourceVersion, 0, 0, 0);
        }
    }
}

/// <summary>Windows' badge's XML: a number, which Windows shows as 99+ past 99.</summary>
public static class BadgeContent
{
    public static string Xml(int count) => $"""<badge value="{count.ToString(CultureInfo.InvariantCulture)}"/>""";
}
