using System.ComponentModel;
using System.Globalization;
using System.Text;
using Deventry.Core.Composer;
using Deventry.Core.Files;
using Deventry.Core.Processes;
using Microsoft.Extensions.Logging;

namespace Deventry.Core.Media;

/// <summary>
/// Makes a video dropped on the composer into frames (DESIGN.md §18, "Videos as frames"): ffprobe reads it, ffmpeg takes a
/// frame every so often with a small grey copy of each, the copies are compared here to keep the frames where something
/// changed, the App draws the contact sheet, and <c>frames.md</c> says what they are, for Claude to read first. All in a
/// folder of the video's own in the project's <c>.deventry/attachments</c>. Reads and writes files and waits on
/// processes: keep it off the UI thread.
/// </summary>
/// <param name="sheets">Draws the contact sheet; null leaves it out.</param>
public sealed class VideoFrameMaker(IProcessLauncher launcher, TimeProvider timeProvider, FfmpegTools tools, IContactSheetDrawer? sheets = null, ILogger? logger = null)
{
    /// <summary>ffprobe reads a file's headers, which a local disk gives at once.</summary>
    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(30);

    /// <summary>A long video at a high resolution takes ffmpeg a while to decode.</summary>
    public static readonly TimeSpan MakeTimeout = TimeSpan.FromMinutes(30);

    /// <summary>The grey copies, deleted once the frames are chosen.</summary>
    private const string CompareFolder = ".compare";

    /// <summary>Two videos with the same name dropped in the same second get folders of their own.</summary>
    private static readonly Lock NamingLock = new();

    /// <summary>
    /// Makes the video at <paramref name="videoPath"/> into frames in <paramref name="projectFolder"/>'s attachments, in a
    /// folder named for <paramref name="now"/>, reporting ffmpeg's progress from 0 to 1. Cancelling stops ffmpeg and
    /// deletes the folder.
    /// </summary>
    /// <exception cref="VideoFramesException">Why it couldn't be done, in words for the note under the composer.</exception>
    public async Task<VideoFrames> MakeAsync(FfmpegCheck ffmpeg, string videoPath, string projectFolder, VideoFrameOptions options, DateTimeOffset now,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (ffmpeg is not { IsReady: true, FfmpegPath: { } ffmpegPath, FfprobePath: { } ffprobePath })
        {
            throw new VideoFramesException(ffmpeg.Problem ?? "Deventry needs ffmpeg to make frames.");
        }
        var video = await ProbeAsync(ffprobePath, videoPath, cancellationToken).ConfigureAwait(false);
        var plan = FramePlan.For(video, options);
        string folder;
        lock (NamingLock)
        {
            var attachments = ProjectAttachments.Create(projectFolder);
            folder = Path.Combine(attachments, ProjectAttachments.NewName(projectFolder, Path.GetFileNameWithoutExtension(videoPath), now));
            Directory.CreateDirectory(Path.Combine(folder, CompareFolder));
        }
        try
        {
            await RunFfmpegAsync(ffmpegPath, videoPath, folder, plan, progress, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var count = Keep(folder, video, plan, options, videoPath);
            return new VideoFrames(Path.GetFileName(videoPath), folder,
                ProjectAttachments.Mention($"{Path.GetFileName(folder)}/{VideoFrames.SummaryFile}"), count, video.Duration);
        }
        catch
        {
            Delete(folder);
            throw;
        }
    }

    private async Task<VideoInfo> ProbeAsync(string ffprobe, string videoPath, CancellationToken cancellationToken)
    {
        ProcessResult result;
        try
        {
            result = await ProcessRunner.RunAsync(launcher, await tools.SpecAsync(ffprobe, VideoProbe.Arguments(videoPath), cancellationToken).ConfigureAwait(false),
                ProbeTimeout, timeProvider, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new VideoFramesException("ffprobe took too long to read it.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            throw new VideoFramesException($"ffprobe couldn't be run: {ex.Message}");
        }
        if (result.ExitCode != 0)
        {
            throw new VideoFramesException(Sentence($"ffprobe couldn't read it: {LastLine(result.StandardError) ?? $"it stopped with exit code {result.ExitCode}"}"));
        }
        return VideoProbe.Parse(result.StandardOutput) ?? throw new VideoFramesException("ffprobe found no video in it.");
    }

    /// <summary>ffmpeg's arguments: each frame as a JPEG, and a grey PGM of it to compare, with its progress on standard output.</summary>
    public static IReadOnlyList<string> FfmpegArguments(string videoPath, string folder, FramePlan plan) =>
    [
        "-nostdin", "-hide_banner", "-nostats", "-loglevel", "error", "-y",
        // Only the local file: a file that's really a playlist can't have ffmpeg reach the network (DESIGN.md §18, "Running it").
        "-protocol_whitelist", "file", "-i", FfmpegTools.Input(videoPath),
        "-filter_complex", string.Create(CultureInfo.InvariantCulture,
            $"[0:v:0]fps={plan.Rate},split=2[a][b];[a]scale={plan.Width}:{plan.Height}[full];[b]scale={plan.CompareWidth}:{plan.CompareHeight},format=gray[small]"),
        "-map", "[full]", "-frames:v", plan.LookAt.ToString(CultureInfo.InvariantCulture), "-q:v", "3", Sequence(folder, "frame-%04d.jpg"),
        "-map", "[small]", "-frames:v", plan.LookAt.ToString(CultureInfo.InvariantCulture), "-f", "image2", Sequence(Path.Combine(folder, CompareFolder), "frame-%04d.pgm"),
        "-progress", "pipe:1",
    ];

    /// <summary>
    /// A numbered sequence of files in <paramref name="folder"/> as ffmpeg writes them: a <c>%</c> in the folder's own
    /// path doubled, so only <paramref name="pattern"/>'s is a number.
    /// </summary>
    private static string Sequence(string folder, string pattern) => "file:" + Path.Combine(Path.GetFullPath(folder).Replace("%", "%%", StringComparison.Ordinal), pattern);

    private async Task RunFfmpegAsync(string ffmpeg, string videoPath, string folder, FramePlan plan, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ProcessResult result;
        try
        {
            var spec = await tools.SpecAsync(ffmpeg, FfmpegArguments(videoPath, folder, plan), cancellationToken).ConfigureAwait(false);
            result = await ProcessRunner.RunAsync(launcher, spec, MakeTimeout, timeProvider, cancellationToken,
                onLine: line =>
                {
                    // -progress writes "frame=12" as each block of frames is written.
                    if (line.StartsWith("frame=", StringComparison.Ordinal) && int.TryParse(line.AsSpan(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out var frames))
                    {
                        progress?.Report(Math.Clamp((double)frames / plan.LookAt, 0, 1));
                    }
                }).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new VideoFramesException($"ffmpeg took more than {MakeTimeout.TotalMinutes:0} minutes.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            throw new VideoFramesException($"ffmpeg couldn't be run: {ex.Message}");
        }
        if (result.ExitCode != 0)
        {
            throw new VideoFramesException(Sentence($"ffmpeg couldn't read it: {LastLine(result.StandardError) ?? $"it stopped with exit code {result.ExitCode}"}"));
        }
    }

    /// <summary>
    /// Keeps the frames that changed, numbered from 1 in order, draws the sheet and writes the summary; returns how many
    /// were kept.
    /// </summary>
    private int Keep(string folder, VideoInfo video, FramePlan plan, VideoFrameOptions options, string videoPath)
    {
        var taken = Directory.GetFiles(folder, "frame-*.jpg").Order(StringComparer.Ordinal).ToList();
        if (taken.Count == 0)
        {
            throw new VideoFramesException("ffmpeg made no frames from it.");
        }
        var compare = Path.Combine(folder, CompareFolder);
        var grey = taken.Select(path => ReadGrey(Path.Combine(compare, Path.ChangeExtension(Path.GetFileName(path), ".pgm")))).ToList();
        var selection = FrameChoice.Choose(grey, options.MostFrames, options.SkipSimilar, plan.Width, plan.Height);
        var digits = selection.Frames.Count > 99 ? 3 : 2;
        var keptNames = new Dictionary<int, string>();
        for (var n = 0; n < selection.Frames.Count; n++)
        {
            keptNames[selection.Frames[n].Index] = $"frame-{(n + 1).ToString(new string('0', digits), CultureInfo.InvariantCulture)}.jpg";
        }
        // ffmpeg has just written them, which a virus scanner or the search indexer may have open for a moment.
        for (var i = 0; i < taken.Count; i++)
        {
            var frame = taken[i];
            if (keptNames.TryGetValue(i, out var name))
            {
                FileRetry.Run(() => File.Move(frame, Path.Combine(folder, name)));
            }
            else
            {
                FileRetry.Run(() => File.Delete(frame));
            }
        }
        FileRetry.Run(() => Directory.Delete(compare, recursive: true));

        var tenths = plan.Interval < 1;
        var frames = selection.Frames.Select((frame, n) => new SummaryFrame(n + 1, VideoTimes.Format(plan.TimeOf(frame.Index), tenths), keptNames[frame.Index],
            n == 0 ? "first frame" : frame.Change is { } change ? change.ToString() : frame.Compared ? "nothing" : "not compared")).ToList();
        var hasSheet = false;
        if (sheets is not null)
        {
            try
            {
                sheets.Draw([.. frames.Select(f => new SheetFrame(Path.Combine(folder, f.File), $"{f.Number} · {f.Time}"))],
                    ContactSheetLayout.For(frames.Count, plan.Width, plan.Height), Path.Combine(folder, VideoFrames.SheetFile));
                hasSheet = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The frames and the summary are still worth sending.
                logger?.LogWarning(ex, "Couldn't draw the contact sheet for {Video}", Path.GetFileName(videoPath));
            }
        }
        File.WriteAllText(Path.Combine(folder, VideoFrames.SummaryFile), Summary(videoPath, video, plan, options, taken.Count, selection.Different, frames, hasSheet));
        return frames.Count;
    }

    private static GrayFrame? ReadGrey(string path)
    {
        try
        {
            return File.Exists(path) ? GrayFrame.FromPgm(File.ReadAllBytes(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A frame as the summary lists it.</summary>
    public sealed record SummaryFrame(int Number, string Time, string File, string Change);

    /// <summary>
    /// <c>frames.md</c> (DESIGN.md §18, "Videos as frames"), written for Claude: what the video is, how the frames were
    /// chosen, the contact sheet to look at first, and a table of the frames.
    /// </summary>
    /// <param name="lookedAt">How many frames ffmpeg took.</param>
    /// <param name="different">How many of those differed from the one before, before they were thinned.</param>
    public static string Summary(string videoPath, VideoInfo video, FramePlan plan, VideoFrameOptions options, int lookedAt, int different,
        IReadOnlyList<SummaryFrame> frames, bool hasSheet)
    {
        var name = Path.GetFileName(videoPath);
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"# Frames from {name}\n\n");
        text.Append("Deventry made these stills from a video, since you can't watch video. They're in order, each with its time from the start of the video.\n\n");
        var what = string.Join(", ", new[] { video.Container, video.Codec }.Where(s => !string.IsNullOrWhiteSpace(s)));
        text.Append(CultureInfo.InvariantCulture, $"- **Video:** {videoPath}{(what.Length > 0 ? $" ({what})" : "")}\n");
        var length = new List<string>
        {
            video.Duration > TimeSpan.Zero ? VideoTimes.Format(video.Duration) : "unknown length",
            string.Create(CultureInfo.InvariantCulture, $"{video.Width} × {video.Height}"),
        };
        if (video.FrameRate is { } rate)
        {
            length.Add(string.Create(CultureInfo.InvariantCulture, $"{rate:0.##} frames a second"));
        }
        length.Add(video.HasSound ? "with sound, which you can't hear" : "no sound");
        text.Append(CultureInfo.InvariantCulture, $"- **Length:** {string.Join(" · ", length)}\n");
        var every = plan.Interval == 1 ? "one every second" : string.Create(CultureInfo.InvariantCulture, $"one every {plan.Interval:0.##} seconds");
        if (plan.Stretched)
        {
            every += ", to spread them over the video";
        }
        var kept = frames.Count;
        string chosen;
        if (options.SkipSimilar)
        {
            chosen = $"{kept} of the {lookedAt} looked at, {every}";
            if (lookedAt > different)
            {
                chosen += $"; {lookedAt - different} that barely changed from the frame before were left out";
            }
            if (different > kept)
            {
                chosen += $"{(lookedAt > different ? ", and" : ";")} the other {different} were thinned evenly to {kept}";
            }
        }
        else
        {
            chosen = $"{kept}, {every}";
            if (lookedAt > kept)
            {
                chosen += $"; the {lookedAt} looked at were thinned evenly to {kept}";
            }
        }
        text.Append(CultureInfo.InvariantCulture, $"- **Frames:** {chosen}. Each is {plan.Width} × {plan.Height}.\n");
        text.Append(hasSheet
            ? $"- **Contact sheet:** {VideoFrames.SheetFile} shows every frame small, labeled with its number and time. Look at it first, then read the frames you need.\n\n"
            : "- **Contact sheet:** none could be drawn. Read the frames you need.\n\n");
        text.Append("| # | Time | File | What changed since the frame before |\n|---|---|---|---|\n");
        foreach (var frame in frames)
        {
            text.Append(CultureInfo.InvariantCulture, $"| {frame.Number} | {frame.Time} | {frame.File} | {frame.Change} |\n");
        }
        return text.ToString();
    }

    /// <summary>The last line ffmpeg or ffprobe wrote, without the file's path it starts with; null when it wrote none.</summary>
    private static string? LastLine(string output)
    {
        var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        if (line is null)
        {
            return null;
        }
        // "file:C:\Captures\clip.mp4: Invalid data found when processing input"
        if (line.StartsWith("file:", StringComparison.Ordinal) && line.IndexOf(": ", 5, StringComparison.Ordinal) is var colon and > 0)
        {
            line = line[(colon + 2)..];
        }
        return line;
    }

    /// <summary><paramref name="text"/> ending as a sentence does, with a full stop unless it has one, or a <c>!</c> or <c>?</c>.</summary>
    private static string Sentence(string text) => text.TrimEnd() is var trimmed && trimmed.EndsWith('.') || trimmed.EndsWith('!') || trimmed.EndsWith('?') ? trimmed : trimmed + ".";

    /// <summary>
    /// Deletes a video's frames, trying again while a frame is open for a moment, as a virus scanner or the search indexer
    /// has a file just written. Blocks while it waits, so it's for a background thread.
    /// </summary>
    public static void Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                FileRetry.Run(() => Directory.Delete(folder, recursive: true));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for Keep attachments to delete.
        }
    }
}
