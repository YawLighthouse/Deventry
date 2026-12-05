using Deventry.Platform.Notifications;

namespace Deventry.App.Tests.Support;

/// <summary>
/// Records the OS notifications, badge, icon frames, system bar and requests for attention a test caused, and can "click"
/// a notification.
/// </summary>
internal sealed class FakeNotifier : INotifier, IAppBadge
{
    public List<OsNotification> Shown { get; } = [];

    public List<string> Removed { get; } = [];

    public int? Badge { get; private set; }

    /// <summary>The system draws the badge's number, not Deventry.</summary>
    public bool SystemBadge { get; private set; }

    /// <summary>The system's bar, and how full it is.</summary>
    public (AppIconBar Bar, double Value) Bar { get; private set; }

    public int BarChanges { get; private set; }

    /// <summary>None unless a test says otherwise, so the icon's animation stays out of tests that aren't about it.</summary>
    public AppIconSurface Surface { get; set; } = AppIconSurface.None;

    /// <summary>The animation frame the icon shows, or null.</summary>
    public byte[]? Frame { get; private set; }

    /// <summary>Its version for a dark taskbar, or null.</summary>
    public byte[]? FrameOnDark { get; private set; }

    public string? FrameDescription { get; private set; }

    public bool AskingForAttention { get; private set; }

    public int AttentionRequests { get; private set; }

    public bool IsAvailable { get; set; } = true;

    public event Action<string>? Activated;

    public void Show(OsNotification notification)
    {
        lock (Shown)
        {
            Shown.Add(notification);
        }
    }

    public void Remove(string id) => Removed.Add(id);

    public void SetCount(int count, bool system) => (Badge, SystemBadge) = (count, system);

    public void ShowFrame(byte[]? png, byte[]? onDark, string? description)
    {
        Frame = png;
        FrameOnDark = onDark;
        FrameDescription = description;
    }

    public void ShowBar(AppIconBar bar, double value)
    {
        Bar = (bar, value);
        BarChanges++;
    }

    public void RequestAttention(bool on)
    {
        AskingForAttention = on;
        AttentionRequests += on ? 1 : 0;
    }

    /// <summary>The user clicks the last notification shown with this id.</summary>
    public void Click(string id) => Activated?.Invoke(id);

    public OsNotification? Last(string idPrefix)
    {
        lock (Shown)
        {
            return Shown.LastOrDefault(n => n.Id.StartsWith(idPrefix, StringComparison.Ordinal));
        }
    }

    public void Dispose()
    {
    }
}
