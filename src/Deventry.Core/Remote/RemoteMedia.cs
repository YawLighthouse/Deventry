using Deventry.Core.Media;

namespace Deventry.Core.Remote;

/// <summary>
/// What the agent showed in a tab's Media window within a few seconds, ready for the clients that send it (DESIGN.md §18,
/// "Remote clients", "Media"): its images, its videos and sounds, and the ones too large to send.
/// </summary>
/// <param name="Images">Its images, oldest first, at most <see cref="RemoteImage.MostPerAlbum"/>: the newest.</param>
/// <param name="ImagesLeftOut">How many more images there were: they're in the tab's Media window.</param>
/// <param name="Files">Its videos and sounds, oldest first.</param>
/// <param name="TooLarge">Its videos and sounds larger than <see cref="RemoteImage.MaxBytes"/>, named rather than sent.</param>
public sealed record RemoteMedia(IReadOnlyList<RemoteImage> Images, int ImagesLeftOut, IReadOnlyList<RemoteMediaFile> Files, IReadOnlyList<RemoteTooLarge> TooLarge)
{
    public static RemoteMedia None { get; } = new([], 0, [], []);

    public bool IsEmpty => Images.Count == 0 && Files.Count == 0 && TooLarge.Count == 0;
}

/// <summary>A video or a sound the agent showed, sent as a file: no larger than <see cref="RemoteImage.MaxBytes"/>.</summary>
/// <param name="Name">Its file's name: <c>clip.mp4</c>.</param>
/// <param name="MediaType">Its kind for the service, from its extension: <c>video/mp4</c>.</param>
public sealed record RemoteMediaFile(string Name, MediaKind Kind, string MediaType, byte[] Data)
{
    /// <summary>Claude only read it: a file that was there before the turn (<see cref="RemoteImage.WasRead"/>).</summary>
    public bool WasRead { get; init; }
}

/// <summary>A video or a sound larger than <see cref="RemoteImage.MaxBytes"/>: the clients say it's in the tab's Media window.</summary>
public sealed record RemoteTooLarge(string Name, MediaKind Kind, long Bytes)
{
    /// <summary>Claude only read it (<see cref="RemoteImage.WasRead"/>).</summary>
    public bool WasRead { get; init; }
}
