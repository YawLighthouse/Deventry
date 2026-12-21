using System.Globalization;
using System.Text.Json;

namespace Deventry.Core.Media;

/// <summary>
/// What ffprobe says of a video (DESIGN.md §18, "Videos as frames"): its length, its size as it's shown (turned for its
/// rotation, and its pixels' shape), its frame rate, whether it has sound, and what it's in.
/// </summary>
/// <param name="Duration">Zero when ffprobe doesn't know it, as for a single still in a container.</param>
/// <param name="FrameRate">Frames a second; null when ffprobe doesn't say.</param>
/// <param name="Codec">The video's codec, as ffprobe names it (<c>h264</c>); null when it doesn't.</param>
/// <param name="Container">The container's name, as ffprobe gives it (<c>QuickTime / MOV</c>); null when it doesn't.</param>
public sealed record VideoInfo(TimeSpan Duration, int Width, int Height, double? FrameRate, bool HasSound, string? Codec = null, string? Container = null);

/// <summary>Asks ffprobe about a video, and reads its answer tolerantly.</summary>
public static class VideoProbe
{
    /// <summary>
    /// ffprobe's arguments for the video at <paramref name="path"/>: JSON with the container and every stream, reading
    /// only local files (DESIGN.md §18, "Videos as frames", "Running it").
    /// </summary>
    public static IReadOnlyList<string> Arguments(string path) =>
        ["-v", "error", "-protocol_whitelist", "file", "-print_format", "json", "-show_format", "-show_streams", FfmpegTools.Input(path)];

    /// <summary>The video ffprobe's JSON describes; null when it has no video stream or isn't JSON.</summary>
    public static VideoInfo? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array)
            {
                return null;
            }
            JsonElement? video = null;
            var hasSound = false;
            foreach (var stream in streams.EnumerateArray())
            {
                var type = Text(stream, "codec_type");
                // A cover picture in a sound file is a "video" stream that's one still: not the video.
                var isPicture = stream.TryGetProperty("disposition", out var disposition) && Number(disposition, "attached_pic") == 1;
                if (type == "video" && !isPicture && video is null)
                {
                    video = stream;
                }
                hasSound |= type == "audio";
            }
            if (video is not { } v || Number(v, "width") is not ({ } width and > 0) || Number(v, "height") is not ({ } height and > 0))
            {
                return null;
            }
            // Pixels that aren't square are shown wider or narrower than they're stored.
            if (Ratio(Text(v, "sample_aspect_ratio")) is { } sampleAspect and > 0 && Math.Abs(sampleAspect - 1) > 0.001)
            {
                width = (int)Math.Round(width * sampleAspect);
            }
            if (Math.Abs(Rotation(v)) % 180 == 90)
            {
                (width, height) = (height, width);
            }
            var format = root.TryGetProperty("format", out var f) && f.ValueKind == JsonValueKind.Object ? f : (JsonElement?)null;
            var seconds = Seconds(format, "duration") ?? Seconds(v, "duration") ?? 0;
            var rate = Ratio(Text(v, "avg_frame_rate")) ?? Ratio(Text(v, "r_frame_rate"));
            return new VideoInfo(TimeSpan.FromSeconds(Math.Max(0, seconds)), (int)width, (int)height, rate is > 0 and < 10_000 ? rate : null, hasSound,
                Text(v, "codec_name"), format is { } c ? Text(c, "format_long_name") ?? Text(c, "format_name") : null);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// How far the video is turned to be shown, in degrees: from its display matrix's side data, or an older file's
    /// <c>rotate</c> tag.
    /// </summary>
    private static int Rotation(JsonElement stream)
    {
        if (stream.TryGetProperty("side_data_list", out var sideData) && sideData.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in sideData.EnumerateArray())
            {
                if (Number(item, "rotation") is { } rotation)
                {
                    return (int)rotation;
                }
            }
        }
        return stream.TryGetProperty("tags", out var tags) && Text(tags, "rotate") is { } rotate && int.TryParse(rotate, NumberStyles.Integer, CultureInfo.InvariantCulture, out var degrees)
            ? degrees
            : 0;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>A number, written as one or as a string, as ffprobe writes some.</summary>
    private static double? Number(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => number,
            _ => null,
        };
    }

    private static double? Seconds(JsonElement? element, string name) =>
        element is { } e && Number(e, name) is { } seconds && double.IsFinite(seconds) && seconds > 0 ? seconds : null;

    /// <summary><c>30000/1001</c> as a number; null for <c>0/0</c> or anything else.</summary>
    private static double? Ratio(string? text)
    {
        if (text is null)
        {
            return null;
        }
        var parts = text.Split('/', ':');
        if (parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var top)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var bottom) && bottom != 0)
        {
            return top / bottom;
        }
        return parts.Length == 1 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var whole) ? whole : null;
    }
}
