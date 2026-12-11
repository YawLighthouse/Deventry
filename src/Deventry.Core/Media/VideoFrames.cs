using System.Globalization;
using System.Text.Json.Serialization;

namespace Deventry.Core.Media;

/// <summary>
/// Settings → Attachments' choices for making a video into frames (DESIGN.md §18, "Videos as frames", "Choosing the
/// frames").
/// </summary>
/// <param name="FrameEverySeconds"><b>One frame every</b>, in seconds.</param>
/// <param name="MostFrames"><b>At most</b>, frames kept.</param>
/// <param name="LargestSide"><b>Largest side</b> of each frame, in pixels.</param>
/// <param name="SkipSimilar"><b>Skip frames that barely change</b>.</param>
public sealed record VideoFrameOptions(double FrameEverySeconds = 1, int MostFrames = 40, int LargestSide = 1280, bool SkipSimilar = true)
{
    /// <summary>With frames skipped, up to this many times <see cref="MostFrames"/> are looked at, so there are enough left.</summary>
    public const int LookedAtPerKept = 5;

    /// <summary>The longer side of the grey copies frames are compared at.</summary>
    public const int CompareSide = 256;
}

/// <summary>
/// How a video is made into frames: one every <see cref="Interval"/> seconds, up to <see cref="LookAt"/> of them, each
/// <see cref="Width"/> by <see cref="Height"/>, compared at <see cref="CompareWidth"/> by <see cref="CompareHeight"/>.
/// </summary>
/// <param name="Stretched">The interval is longer than <b>One frame every</b>, to spread the frames over a long video.</param>
public sealed record FramePlan(double Interval, int LookAt, int Width, int Height, int CompareWidth, int CompareHeight, bool Stretched)
{
    /// <summary>The plan for <paramref name="video"/>, as <paramref name="options"/> say.</summary>
    public static FramePlan For(VideoInfo video, VideoFrameOptions options)
    {
        var every = Math.Max(0.1, options.FrameEverySeconds);
        var most = Math.Max(1, options.MostFrames) * (options.SkipSimilar ? VideoFrameOptions.LookedAtPerKept : 1);
        var seconds = video.Duration.TotalSeconds;
        var interval = seconds > 0 ? Math.Max(every, seconds / most) : every;
        var lookAt = seconds > 0 ? Math.Clamp((int)Math.Ceiling(seconds / interval - 1e-9), 1, most) : 1;
        var scale = Math.Min(1, (double)Math.Max(16, options.LargestSide) / Math.Max(video.Width, video.Height));
        var wide = video.Width >= video.Height;
        var side = VideoFrameOptions.CompareSide;
        return new FramePlan(interval, lookAt, Even(video.Width * scale), Even(video.Height * scale),
            wide ? side : Math.Max(8, (int)Math.Round((double)side * video.Width / video.Height)),
            wide ? Math.Max(8, (int)Math.Round((double)side * video.Height / video.Width)) : side,
            interval > every + 1e-9);
    }

    /// <summary>When the frame at <paramref name="index"/>, from 0, was taken: about that many intervals from the start.</summary>
    public TimeSpan TimeOf(int index) => TimeSpan.FromSeconds(index * Interval);

    /// <summary>The rate ffmpeg's <c>fps</c> filter takes: frames a second.</summary>
    public string Rate => (1 / Interval).ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>JPEG frames scaled with even sides, as the encoder likes; never under 2.</summary>
    private static int Even(double size) => Math.Max(2, (int)Math.Round(size / 2) * 2);
}

/// <summary>Times in a video, as the summary, the sheet and the chip write them (DESIGN.md §18, "Videos as frames").</summary>
public static class VideoTimes
{
    /// <summary><c>0:12</c>, <c>1:02:03</c> past an hour, and <c>0:12.5</c> with <paramref name="tenths"/>.</summary>
    public static string Format(TimeSpan time, bool tenths = false)
    {
        if (time < TimeSpan.Zero)
        {
            time = TimeSpan.Zero;
        }
        // Rounded down, so a frame is never said to be later than it is.
        var whole = TimeSpan.FromSeconds(Math.Floor(time.TotalSeconds));
        var text = whole.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)whole.TotalHours}:{whole.Minutes:00}:{whole.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{whole.Minutes}:{whole.Seconds:00}");
        return tenths ? text + string.Create(CultureInfo.InvariantCulture, $".{(int)Math.Floor((time.TotalSeconds - whole.TotalSeconds) * 10)}") : text;
    }
}

/// <summary>
/// Where the contact sheet's frames go (DESIGN.md §18, "Videos as frames"): in rows, each with its label under it, the
/// sheet no more than <see cref="MaxSide"/> pixels on a side, so looking at it costs Claude at most about 3,400 tokens.
/// </summary>
public sealed record ContactSheetLayout(int Count, int Columns, int Rows, int TileWidth, int TileHeight)
{
    public const int MaxSide = 1600;

    /// <summary>A tile's longer side, before the sheet is fitted in <see cref="MaxSide"/>.</summary>
    public const int TileSide = 256;

    public const int LabelHeight = 22;

    public const int Gap = 8;

    public int Width => Columns * TileWidth + (Columns + 1) * Gap;

    public int Height => Rows * (TileHeight + LabelHeight) + (Rows + 1) * Gap;

    /// <summary>The top-left corner of the frame at <paramref name="index"/>, from 0; its label is under it.</summary>
    public (int X, int Y) TileAt(int index) => (Gap + index % Columns * (TileWidth + Gap), Gap + index / Columns * (TileHeight + LabelHeight + Gap));

    /// <summary>The layout for <paramref name="count"/> frames <paramref name="frameWidth"/> by <paramref name="frameHeight"/>: about as wide as it's tall.</summary>
    public static ContactSheetLayout For(int count, int frameWidth, int frameHeight)
    {
        count = Math.Max(1, count);
        var aspect = (double)Math.Max(1, frameWidth) / Math.Max(1, frameHeight);
        var tileWidth = aspect >= 1 ? TileSide : TileSide * aspect;
        var tileHeight = aspect >= 1 ? TileSide / aspect : TileSide;
        var columns = Math.Clamp((int)Math.Ceiling(Math.Sqrt(count * (tileHeight + LabelHeight) / tileWidth)), 1, count);
        var rows = (count + columns - 1) / columns;
        var scale = Math.Min(1, Math.Min(
            (MaxSide - (columns + 1) * Gap) / (columns * tileWidth),
            (MaxSide - (rows + 1) * Gap - rows * LabelHeight) / (rows * tileHeight)));
        // A hair over, so a size that works out whole isn't floored to the pixel under it.
        return new ContactSheetLayout(count, columns, rows, Math.Max(16, (int)Math.Floor(tileWidth * scale + 1e-6)), Math.Max(9, (int)Math.Floor(tileHeight * scale + 1e-6)));
    }
}

/// <summary>A frame on the contact sheet: its file, and the label under it (<c>7 · 0:12</c>).</summary>
public sealed record SheetFrame(string Path, string Label);

/// <summary>
/// Draws the contact sheet (DESIGN.md §18, "Videos as frames"): the App's, with SkiaSharp, which Core doesn't reference.
/// </summary>
public interface IContactSheetDrawer
{
    /// <summary>Draws <paramref name="frames"/> as <paramref name="layout"/> says, as a PNG at <paramref name="path"/>. Throws when it can't.</summary>
    void Draw(IReadOnlyList<SheetFrame> frames, ContactSheetLayout layout, string path);
}

/// <summary>A video made into frames, for the composer's chip and the line sent after what's typed.</summary>
/// <param name="VideoName">The video's file name, <c>clip.mp4</c>.</param>
/// <param name="Folder">The frames' folder, in the project's <c>.deventry/attachments</c>.</param>
/// <param name="Mention">The summary's <c>@path</c> from the project.</param>
public sealed record VideoFrames(string VideoName, string Folder, string Mention, int Count, TimeSpan Duration)
{
    public const string SummaryFile = "frames.md";

    public const string SheetFile = "sheet.png";

    [JsonIgnore]
    public string SummaryPath => Path.Combine(Folder, SummaryFile);

    /// <summary><c>24 frames</c>.</summary>
    [JsonIgnore]
    public string CountText => Count == 1 ? "1 frame" : string.Create(CultureInfo.InvariantCulture, $"{Count} frames");

    /// <summary>
    /// What's sent after what's typed (DESIGN.md §18, "Videos as frames", "What's sent"): <c>Attached video clip.mp4
    /// (0:42), as 24 frames described in @.deventry/attachments/20261210-143205-clip/frames.md</c>.
    /// </summary>
    [JsonIgnore]
    public string Line => $"Attached video {VideoName} ({VideoTimes.Format(Duration)}), as {CountText} described in {Mention}";
}

/// <summary>Why a video couldn't be made into frames, in words for the note under the composer.</summary>
public sealed class VideoFramesException(string message) : Exception(message);
