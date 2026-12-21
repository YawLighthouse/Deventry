using Microsoft.Extensions.Logging;
using Tmds.DBus.Protocol;

namespace Deventry.Platform.Notifications.Linux;

/// <summary>What Deventry's launcher entry shows (DESIGN.md §10): the number, the bar and the request for attention.</summary>
/// <param name="Progress">How full the bar is, from 0 to 1; null for no bar.</param>
public sealed record LauncherState(int Count, double? Progress, bool Urgent)
{
    public static LauncherState Empty { get; } = new(0, null, false);

    /// <summary>
    /// The properties of the launcher API's <c>Update</c> signal, as D-Bus types: the number is an <c>int64</c>, the bar a
    /// <c>double</c>, the rest booleans. Each is sent every time, so a dock that missed one still ends up right.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, object>> Properties =>
    [
        new("count", (long)Count),
        new("count-visible", Count > 0),
        new("progress", Progress ?? 0d),
        new("progress-visible", Progress is not null),
        new("urgent", Urgent),
    ];
}

/// <summary>Sends the launcher entry's state to the docks and panels listening for it.</summary>
public interface ILauncherBus : IDisposable
{
    void Send(LauncherState state);
}

/// <summary>
/// Deventry's entry in a Linux dock or panel (DESIGN.md §10), through the launcher API Unity began, which KDE Plasma's task
/// manager, Ubuntu's dock, Dash to Dock and Plank follow: the number of tabs needing input, a bar filling up to a usage
/// limit's reset, and urgency while a tab needs input. There's nowhere for Deventry's own animation, so whichever
/// choice is made, Linux shows these. A dock that doesn't follow the API shows nothing, as before.
/// </summary>
public sealed class LauncherEntry(ILauncherBus bus) : IAppBadge, IDisposable
{
    private LauncherState _state = LauncherState.Empty;

    public AppIconSurface Surface => AppIconSurface.None;

    /// <summary>The dock always draws the number itself.</summary>
    public void SetCount(int count, bool system) => Show(_state with { Count = count });

    public void ShowFrame(byte[]? png, byte[]? onDark, string? description)
    {
    }

    /// <summary>The launcher's bar has a value and nothing else, so only <see cref="AppIconBar.Waiting"/> shows.</summary>
    public void ShowBar(AppIconBar bar, double value) =>
        Show(_state with { Progress = bar == AppIconBar.Waiting ? Math.Clamp(value, 0, 1) : null });

    public void RequestAttention(bool on) => Show(_state with { Urgent = on });

    /// <summary>Takes it all away: a dock that doesn't notice Deventry leave the bus would keep showing it.</summary>
    public void Dispose()
    {
        Show(LauncherState.Empty);
        bus.Dispose();
    }

    private void Show(LauncherState state)
    {
        if (state == _state)
        {
            return;
        }
        _state = state;
        bus.Send(state);
    }
}

/// <summary>
/// The session bus, which the launcher API's <c>com.canonical.Unity.LauncherEntry.Update</c> signal goes out on, naming
/// <c>deventry.desktop</c>, the desktop entry the guide has Linux users add. The connection is made with the first signal
/// and kept: KDE Plasma forgets an entry once the connection that sent it closes. Without a session bus, as over SSH,
/// nothing is sent.
/// </summary>
public sealed class SessionBusLauncher(ILogger logger) : ILauncherBus
{
    public const string AppUri = "application://deventry.desktop";

    private const string ObjectPath = "/com/dotbunny/Deventry/LauncherEntry";

    private readonly Lock _lock = new();
    private DBusConnection? _connection;
    private bool _connecting;
    private bool _unavailable;
    private bool _disposed;
    private LauncherState _latest = LauncherState.Empty;

    public void Send(LauncherState state)
    {
        lock (_lock)
        {
            _latest = state;
            if (_connection is { } connection)
            {
                // Under the lock, so a state sent as the connection comes up can't overtake a later one.
                Write(connection, state);
                return;
            }
            if (_connecting || _unavailable || _disposed)
            {
                return;
            }
            _connecting = true;
        }
        _ = ConnectAsync();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _connection?.Dispose();
            _connection = null;
        }
    }

    private async Task ConnectAsync()
    {
        DBusConnection? connection = null;
        try
        {
            if (DBusAddress.Session is not { Length: > 0 } address)
            {
                throw new InvalidOperationException("DBUS_SESSION_BUS_ADDRESS isn't set.");
            }
            connection = new DBusConnection(address);
            await connection.ConnectAsync().ConfigureAwait(false);
            lock (_lock)
            {
                _connecting = false;
                if (_disposed)
                {
                    connection.Dispose();
                    return;
                }
                _connection = connection;
                Write(connection, _latest);
            }
        }
        catch (Exception ex)
        {
            connection?.Dispose();
            logger.LogDebug(ex, "There's no session bus for the launcher entry.");
            lock (_lock)
            {
                _connecting = false;
                _unavailable = true;
            }
        }
    }

    private void Write(DBusConnection connection, LauncherState state)
    {
        try
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteSignalHeader(null, ObjectPath, "com.canonical.Unity.LauncherEntry", "Update", "sa{sv}");
            writer.WriteString(AppUri);
            writer.WriteDictionary(state.Properties.Select(property => new KeyValuePair<string, VariantValue>(property.Key, property.Value switch
            {
                long number => number,
                double fraction => fraction,
                bool flag => flag,
                var other => throw new InvalidOperationException($"A launcher property can't be a {other.GetType().Name}."),
            })));
            connection.TrySendMessage(writer.CreateMessage());
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Couldn't update the launcher entry.");
        }
    }
}
