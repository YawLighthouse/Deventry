using Deventry.App.Conversation;
using Deventry.Core.Media;
using Deventry.Core.Protocol;
using Deventry.Core.Remote;
using SkiaSharp;

namespace Deventry.App.Services;

/// <summary>
/// What the agent showed in a tab's Media window, ready for the remote clients that send it (DESIGN.md §18, "Remote
/// clients", "Media"): of its images, videos and sounds, the ones it made, and those it only read when a client sends
/// those too; each image as a PNG or a JPEG that both services take, each video or sound as its file. Off the UI thread:
/// it reads files.
/// </summary>
public static class RemoteMediaFiles
{
    /// <summary>
    /// Of <paramref name="shown"/>, oldest first, each with the time from which a file written counts as made (its turn's
    /// start, less a little), those to send: an image with no file (a screenshot, a tool's picture), or a file written
    /// since (a chart a script drew, a clip a command made). One it only read, which was there before, only when
    /// <paramref name="withRead"/> says to, marked <see cref="RemoteImage.WasRead"/>. None <paramref name="sent"/> has had
    /// before, as its file was then. The newest <see cref="RemoteImage.MostPerAlbum"/> images that can be sent, and how
    /// many more there were; the videos and sounds up to <see cref="RemoteImage.MaxBytes"/>, and those larger, named.
    /// </summary>
    public static RemoteMedia Ready(IReadOnlyList<(MediaEntry Entry, DateTimeOffset Since)> shown, bool withRead, RemoteMediaSent sent)
    {
        var taken = shown.Select(s => (s.Entry, WasRead: !IsMade(s.Entry, s.Since))).Where(e => !e.WasRead || (withRead && HasFile(e.Entry))).ToList();
        var images = new List<RemoteImage>();
        var leftOut = 0;
        // The newest first, until an album is full; the rest are counted, and can go if they're shown again.
        foreach (var (entry, wasRead) in taken.Where(e => e.Entry.Kind == MediaKind.Image).Reverse())
        {
            if (KeyOf(entry) is not { } key)
            {
                continue;
            }
            if (images.Count == RemoteImage.MostPerAlbum)
            {
                leftOut += sent.Contains(key) ? 0 : 1;
            }
            else if (sent.TryAdd(key) && Read(entry) is { } image)
            {
                images.Add(image with { WasRead = wasRead });
            }
        }
        images.Reverse();
        var files = new List<RemoteMediaFile>();
        var tooLarge = new List<RemoteTooLarge>();
        foreach (var (entry, wasRead) in taken.Where(e => e.Entry.Kind != MediaKind.Image))
        {
            if (entry.Path is not { } path || KeyOf(entry) is not { } key || !sent.TryAdd(key))
            {
                continue;
            }
            try
            {
                var length = new FileInfo(path).Length;
                if (length > RemoteImage.MaxBytes)
                {
                    tooLarge.Add(new RemoteTooLarge(Path.GetFileName(path), entry.Kind, length) { WasRead = wasRead });
                }
                else
                {
                    files.Add(new RemoteMediaFile(Path.GetFileName(path), entry.Kind, MediaFiles.MediaTypeOf(path), File.ReadAllBytes(path)) { WasRead = wasRead });
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // It went, or can't be read: it stays in the Media window.
            }
        }
        return new RemoteMedia(images, leftOut, files, tooLarge);
    }

    /// <summary>What it is now, to know it again: an image with no file by its bytes, a file by its path, time and size; null when it's gone.</summary>
    private static string? KeyOf(MediaEntry entry)
    {
        if (entry.Image is { FilePath: null })
        {
            return entry.Key;
        }
        if ((entry.Path ?? entry.Image?.FilePath) is not { } path)
        {
            return null;
        }
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? FormattableString.Invariant($"{entry.Key}|{file.LastWriteTimeUtc.Ticks}|{file.Length}") : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>One the agent showed from a file: one Claude may only have read.</summary>
    private static bool HasFile(MediaEntry entry) => (entry.Path ?? entry.Image?.FilePath) is { Length: > 0 };

    private static bool IsMade(MediaEntry entry, DateTimeOffset since)
    {
        if (entry.Image is { FilePath: null })
        {
            return true;
        }
        if ((entry.Path ?? entry.Image?.FilePath) is not { } path)
        {
            return false;
        }
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.LastWriteTimeUtc >= since.UtcDateTime;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static RemoteImage? Read(MediaEntry entry)
    {
        if (entry.Image is { FilePath: null } shown)
        {
            return Prepare(entry.Name, shown.Image.Data);
        }
        return (entry.Path ?? entry.Image?.FilePath) is { } path && ViewerImages.ReadFile(path) is { } file ? Prepare(Path.GetFileName(path), file.Data) : null;
    }

    /// <summary>
    /// <paramref name="data"/> as an image both services take: a PNG or a JPEG as it is, when it's no larger than
    /// <see cref="RemoteImage.MaxBytes"/> and <see cref="RemoteImage.MaxSide"/> across; anything else (a GIF's first
    /// frame, a WebP, a BMP, one too large) drawn again as a PNG, scaled down to fit, or a JPEG when the PNG is too large
    /// still. Null for what isn't an image the image window shows, or can't be read.
    /// </summary>
    public static RemoteImage? Prepare(string name, byte[] data)
    {
        if (ViewerImages.DetectMediaType(data) is not { } mediaType)
        {
            return null;
        }
        using var skData = SKData.CreateCopy(data);
        using var codec = SKCodec.Create(skData);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
        {
            return null;
        }
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (mediaType is "image/png" or "image/jpeg" && data.Length <= RemoteImage.MaxBytes && Math.Max(width, height) <= RemoteImage.MaxSide)
        {
            return new RemoteImage(Named(name, mediaType), mediaType, data, width, height);
        }
        using var image = MediaThumbnails.Decode(codec, RemoteImage.MaxSide, RemoteImage.MaxSide);
        if (image is null)
        {
            return null;
        }
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        if (png is not null && png.Size <= RemoteImage.MaxBytes)
        {
            return new RemoteImage(Named(name, "image/png"), "image/png", png.ToArray(), image.Width, image.Height);
        }
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return jpeg is not null && jpeg.Size <= RemoteImage.MaxBytes
            ? new RemoteImage(Named(name, "image/jpeg"), "image/jpeg", jpeg.ToArray(), image.Width, image.Height)
            : null;
    }

    /// <summary>A file's name for the image, with its kind's extension: <c>chart.png</c>, <c>Screenshot.png</c>.</summary>
    private static string Named(string name, string mediaType)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var safe = new string([.. name.Select(c => invalid.Contains(c) ? '-' : c)]).Trim();
        var stem = Path.GetFileNameWithoutExtension(safe) is { Length: > 0 } s ? s : "image";
        return stem + (mediaType == "image/jpeg" ? ".jpg" : ".png");
    }
}

/// <summary>
/// What a tab has sent the remote clients, each file as it was then (DESIGN.md §18, "Remote clients", "Media"): the same
/// unchanged file shown again, read again say, doesn't go again. The latest few hundred; read and written off the UI thread.
/// </summary>
public sealed class RemoteMediaSent
{
    private const int Most = 500;

    private readonly Lock _lock = new();
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();

    public bool Contains(string key)
    {
        lock (_lock)
        {
            return _keys.Contains(key);
        }
    }

    /// <summary>Records <paramref name="key"/> as sent, in the same step as finding it wasn't: false when it was.</summary>
    public bool TryAdd(string key)
    {
        lock (_lock)
        {
            if (!_keys.Add(key))
            {
                return false;
            }
            _order.Enqueue(key);
            while (_order.Count > Most)
            {
                _keys.Remove(_order.Dequeue());
            }
            return true;
        }
    }
}
