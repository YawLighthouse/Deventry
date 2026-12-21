namespace Deventry.Core.Remote;

/// <summary>
/// An image the agent showed in a tab's Media window, ready for a client to send as it shows, when its page in Settings
/// says to (DESIGN.md §18, "Remote clients", "Media"): a PNG or a JPEG, no larger than <see cref="MaxBytes"/> or
/// <see cref="MaxSide"/> pixels across.
/// </summary>
/// <param name="Name">Its name, with its kind's extension: <c>chart.png</c>, or <c>Screenshot.png</c> for one with no file.</param>
/// <param name="MediaType"><c>image/png</c> or <c>image/jpeg</c>.</param>
public sealed record RemoteImage(string Name, string MediaType, byte[] Data, int Width, int Height)
{
    /// <summary>
    /// Claude only read it: a file that was there before the turn, which it opened to look at. Sent only by a client that
    /// sends what Claude reads (<see cref="IRemoteDesk.SendsReadImages"/>).
    /// </summary>
    public bool WasRead { get; init; }

    /// <summary>The most that go at once: one album, as Telegram and Discord each take ten in one message.</summary>
    public const int MostPerAlbum = 10;

    /// <summary>
    /// The largest an image, a video or a sound is sent: what Telegram takes as a photo and Discord as a bot's file, and
    /// what Deventry puts in one of Discord's messages.
    /// </summary>
    public const long MaxBytes = 10 * 1024 * 1024;

    /// <summary>The most pixels across either way: a larger image is scaled down to it, as a phone shows no more.</summary>
    public const int MaxSide = 4096;
}
