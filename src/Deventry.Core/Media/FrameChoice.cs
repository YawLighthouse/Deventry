using System.Globalization;
using System.Text;

namespace Deventry.Core.Media;

/// <summary>A frame in grey, small, to compare with others: one byte a pixel, row by row.</summary>
public sealed record GrayFrame(int Width, int Height, byte[] Pixels)
{
    /// <summary>
    /// A binary PGM (<c>P5</c>), as ffmpeg writes one: its header, then a byte a pixel. Null for anything else, a
    /// 16-bit one, or one cut short.
    /// </summary>
    public static GrayFrame? FromPgm(byte[] data)
    {
        var position = 0;
        if (Token(data, ref position) != "P5"
            || !int.TryParse(Token(data, ref position), NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            || !int.TryParse(Token(data, ref position), NumberStyles.None, CultureInfo.InvariantCulture, out var height)
            || !int.TryParse(Token(data, ref position), NumberStyles.None, CultureInfo.InvariantCulture, out var maxValue)
            || width <= 0 || height <= 0 || maxValue is <= 0 or > 255)
        {
            return null;
        }
        // One white-space byte ends the header.
        position++;
        var size = (long)width * height;
        if (position + size > data.Length)
        {
            return null;
        }
        return new GrayFrame(width, height, data[position..(position + (int)size)]);
    }

    /// <summary>The next header word, skipping white space and <c>#</c> comments; empty at the end.</summary>
    private static string Token(byte[] data, ref int position)
    {
        while (position < data.Length)
        {
            if (data[position] == '#')
            {
                while (position < data.Length && data[position] != '\n')
                {
                    position++;
                }
            }
            else if (data[position] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                position++;
            }
            else
            {
                break;
            }
        }
        var start = position;
        while (position < data.Length && data[position] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'#') && position - start < 16)
        {
            position++;
        }
        return Encoding.ASCII.GetString(data, start, position - start);
    }
}

/// <summary>
/// What changed between two frames: the box around it, in the full frame's pixels, and how much of the frame changed.
/// </summary>
public readonly record struct ChangeBox(int X, int Y, int Width, int Height, double Fraction)
{
    /// <summary>
    /// For the summary (DESIGN.md §18, "Videos as frames"): <c>310 × 180 at 640, 80</c>, or <c>most of the frame</c> when
    /// over half of it changed.
    /// </summary>
    public override string ToString() => Fraction > 0.5
        ? "most of the frame"
        : string.Create(CultureInfo.InvariantCulture, $"{Width} × {Height} at {X}, {Y}");
}

/// <summary>A frame kept, by its place among those looked at, with what changed since the one kept before it.</summary>
/// <param name="Change">Null for the first, one where nothing changed, and one that couldn't be compared.</param>
/// <param name="Compared">Whether it was compared with the one before: false for the first, and when either couldn't be read.</param>
public sealed record ChosenFrame(int Index, ChangeBox? Change, bool Compared);

/// <summary>The frames kept, and how many differed from the one before them, before they were thinned.</summary>
public sealed record FrameSelection(IReadOnlyList<ChosenFrame> Frames, int Different);

/// <summary>
/// Which of the frames ffmpeg took to keep (DESIGN.md §18, "Videos as frames", "Choosing the frames"): those that differ
/// from the last one kept, compared in grey, thinned evenly to at most so many. Done in .NET, so it costs no tokens.
/// </summary>
public static class FrameChoice
{
    /// <summary>A pixel has changed when it differs by more than this, of 255: more than a video's compression noise.</summary>
    public const int PixelThreshold = 24;

    /// <summary>A frame is kept when at least this much of it changed: a 60-pixel square in a 1280-pixel frame, compared at 256.</summary>
    public const double KeepFraction = 0.001;

    /// <summary>
    /// What changed from <paramref name="before"/> to <paramref name="after"/>, in a frame <paramref name="frameWidth"/>
    /// by <paramref name="frameHeight"/>; null when no pixel did, or the two can't be compared.
    /// </summary>
    public static ChangeBox? Changed(GrayFrame? before, GrayFrame? after, int frameWidth, int frameHeight)
    {
        if (before is null || after is null || before.Width != after.Width || before.Height != after.Height)
        {
            return null;
        }
        int width = after.Width, height = after.Height;
        int left = width, top = height, right = -1, bottom = -1, changed = 0;
        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                if (Math.Abs(before.Pixels[row + x] - after.Pixels[row + x]) > PixelThreshold)
                {
                    changed++;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
        }
        if (changed == 0)
        {
            return null;
        }
        // The box in the full frame's pixels, covering every compared pixel it touched.
        var x0 = (int)Math.Floor((double)left * frameWidth / width);
        var y0 = (int)Math.Floor((double)top * frameHeight / height);
        var x1 = (int)Math.Ceiling((double)(right + 1) * frameWidth / width);
        var y1 = (int)Math.Ceiling((double)(bottom + 1) * frameHeight / height);
        return new ChangeBox(x0, y0, Math.Min(frameWidth, x1) - x0, Math.Min(frameHeight, y1) - y0, (double)changed / (width * height));
    }

    /// <summary>
    /// The frames to keep of <paramref name="frames"/>, in order: with <paramref name="skipSimilar"/>, the first and each
    /// that differs from the last one kept by at least <see cref="KeepFraction"/>; then, past <paramref name="most"/>,
    /// thinned evenly, keeping the first and the last. A frame that can't be compared (null) is kept. Each says what
    /// changed since the one kept before it.
    /// </summary>
    public static FrameSelection Choose(IReadOnlyList<GrayFrame?> frames, int most, bool skipSimilar, int frameWidth, int frameHeight)
    {
        if (frames.Count == 0 || most <= 0)
        {
            return new FrameSelection([], 0);
        }
        var kept = new List<int> { 0 };
        for (var i = 1; i < frames.Count; i++)
        {
            if (!skipSimilar || frames[i] is null || frames[kept[^1]] is null
                || Changed(frames[kept[^1]], frames[i], frameWidth, frameHeight) is { Fraction: >= KeepFraction })
            {
                kept.Add(i);
            }
        }
        var different = kept.Count;
        if (kept.Count > most)
        {
            var all = kept;
            kept = most == 1
                ? [all[0]]
                : [.. Enumerable.Range(0, most).Select(j => all[(int)Math.Round((double)j * (all.Count - 1) / (most - 1))]).Distinct()];
        }
        return new FrameSelection([.. kept.Select((index, n) => n == 0
            ? new ChosenFrame(index, null, Compared: false)
            : new ChosenFrame(index, Changed(frames[kept[n - 1]], frames[index], frameWidth, frameHeight), frames[kept[n - 1]] is not null && frames[index] is not null))], different);
    }
}
