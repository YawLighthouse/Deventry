using System.Globalization;
using System.Text;
using Deventry.Core.Media;
using Deventry.Core.Processes;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Media;

/// <summary>
/// A video made into frames, against a fake ffprobe and ffmpeg that write what the real ones would (DESIGN.md §18,
/// "Videos as frames"). The real ones are tried in <c>VideoFramesFfmpegTests</c>, in the integration tests.
/// </summary>
public sealed class VideoFrameMakerTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 14, 32, 5, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly TempFolder _project = new("deventry-frames");

    public void Dispose() => _project.Dispose();

    private static readonly FfmpegCheck Ready = new("ffmpeg", "ffprobe", "7.1", null);

    /// <summary>What ffprobe says of a 10-second clip, 640 × 360, with sound.</summary>
    private const string Probed = """
        { "streams": [ { "codec_type": "video", "codec_name": "h264", "width": 640, "height": 360, "avg_frame_rate": "30/1" },
                       { "codec_type": "audio" } ],
          "format": { "format_long_name": "QuickTime / MOV", "duration": "10.000000" } }
        """;

    private string Video => Path.Combine(_project.Path, "clip.mp4");

    private string Attachments => Path.Combine(_project.Path, ".deventry", "attachments");

    /// <summary>
    /// ffprobe answers <see cref="Probed"/>; ffmpeg writes a JPEG and a grey copy for each of <paramref name="shades"/>,
    /// the grey copy that shade with a white square where one's given, at the paths its arguments name, and says it's done.
    /// </summary>
    private static FakeProcessLauncher Fake(IReadOnlyList<(byte Shade, int? Square)> shades, string probed = Probed) => new()
    {
        Respond = spec =>
        {
            if (spec.FileName == "ffprobe")
            {
                return new ProcessResult(0, probed, "");
            }
            var jpegs = Pattern(spec, ".jpg");
            var pgms = Pattern(spec, ".pgm");
            for (var i = 0; i < shades.Count; i++)
            {
                var number = (i + 1).ToString("0000", CultureInfo.InvariantCulture);
                File.WriteAllText(jpegs.Replace("%04d", number, StringComparison.Ordinal), $"jpeg {i + 1}");
                File.WriteAllBytes(pgms.Replace("%04d", number, StringComparison.Ordinal), Pgm(shades[i].Shade, shades[i].Square));
            }
            return new ProcessResult(0, $"frame={shades.Count}\nprogress=end\n", "");
        },
    };

    /// <summary>The output ffmpeg's arguments name ending in <paramref name="extension"/>, as a path.</summary>
    private static string Pattern(ProcessStartSpec spec, string extension) =>
        spec.Arguments.Single(a => a.EndsWith(extension, StringComparison.Ordinal))["file:".Length..].Replace("%%", "%", StringComparison.Ordinal);

    /// <summary>A 256 × 144 grey copy of <paramref name="shade"/>, with a white 10-pixel square at (<paramref name="square"/>, 20).</summary>
    private static byte[] Pgm(byte shade, int? square)
    {
        var pixels = Enumerable.Repeat(shade, 256 * 144).ToArray();
        if (square is { } x)
        {
            for (var row = 20; row < 30; row++)
            {
                Array.Fill(pixels, (byte)255, row * 256 + x, 10);
            }
        }
        return [.. Encoding.ASCII.GetBytes("P5\n256 144\n255\n"), .. pixels];
    }

    private sealed class SheetDrawer : IContactSheetDrawer
    {
        public List<SheetFrame> Frames { get; } = [];

        public ContactSheetLayout? Layout { get; private set; }

        public bool Fails { get; init; }

        public void Draw(IReadOnlyList<SheetFrame> frames, ContactSheetLayout layout, string path)
        {
            if (Fails)
            {
                throw new InvalidOperationException("No canvas.");
            }
            Frames.AddRange(frames);
            Layout = layout;
            File.WriteAllText(path, "png");
        }
    }

    private static VideoFrameMaker Maker(FakeProcessLauncher launcher, IContactSheetDrawer? sheets = null) =>
        new(launcher, new FakeTimeProvider(), new FfmpegTools(launcher, new FakeTimeProvider()), sheets);

    private sealed class Reports : IProgress<double>
    {
        public List<double> Values { get; } = [];

        public void Report(double value)
        {
            lock (Values)
            {
                Values.Add(value);
            }
        }
    }

    [Fact]
    public async Task The_frames_that_changed_are_kept_numbered_in_order_with_a_sheet_and_a_summary_for_Claude()
    {
        // One frame every 2 seconds of 10: the second and fourth barely differ from the one before them.
        var launcher = Fake([(40, null), (40, null), (40, 100), (40, 100), (40, 200)]);
        var sheets = new SheetDrawer();
        var progress = new Reports();

        var frames = await Maker(launcher, sheets).MakeAsync(Ready, Video, _project.Path, new VideoFrameOptions(FrameEverySeconds: 2), Now, progress, Token);

        var folder = Path.Combine(Attachments, "20261210-143205-clip");
        Assert.Equal(new VideoFrames("clip.mp4", folder, "@.deventry/attachments/20261210-143205-clip/frames.md", 3, TimeSpan.FromSeconds(10)), frames);
        Assert.Equal("Attached video clip.mp4 (0:10), as 3 frames described in @.deventry/attachments/20261210-143205-clip/frames.md", frames.Line);
        Assert.Equal(["frame-01.jpg", "frame-02.jpg", "frame-03.jpg", "frames.md", "sheet.png"], Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Empty(Directory.GetDirectories(folder));
        Assert.Equal(["jpeg 1", "jpeg 3", "jpeg 5"], new[] { "frame-01.jpg", "frame-02.jpg", "frame-03.jpg" }.Select(f => File.ReadAllText(Path.Combine(folder, f))));
        Assert.Contains(1.0, progress.Values);

        Assert.Equal(["1 · 0:00", "2 · 0:04", "3 · 0:08"], sheets.Frames.Select(f => f.Label));
        Assert.Equal(Path.Combine(folder, "frame-02.jpg"), sheets.Frames[1].Path);
        Assert.Equal(ContactSheetLayout.For(3, 640, 360), sheets.Layout);

        var summary = File.ReadAllText(Path.Combine(folder, "frames.md"));
        Assert.StartsWith("# Frames from clip.mp4\n\nDeventry made these stills from a video, since you can't watch video.", summary, StringComparison.Ordinal);
        Assert.Contains($"- **Video:** {Video} (QuickTime / MOV, h264)\n", summary, StringComparison.Ordinal);
        Assert.Contains("- **Length:** 0:10 · 640 × 360 · 30 frames a second · with sound, which you can't hear\n", summary, StringComparison.Ordinal);
        Assert.Contains("- **Frames:** 3 of the 5 looked at, one every 2 seconds; 2 that barely changed from the frame before were left out. Each is 640 × 360.\n", summary, StringComparison.Ordinal);
        Assert.Contains("- **Contact sheet:** sheet.png shows every frame small, labeled with its number and time. Look at it first, then read the frames you need.\n", summary, StringComparison.Ordinal);
        // The grey copies are 256 across, 2.5 times smaller than the frames.
        Assert.EndsWith("""
            | # | Time | File | What changed since the frame before |
            |---|---|---|---|
            | 1 | 0:00 | frame-01.jpg | first frame |
            | 2 | 0:04 | frame-02.jpg | 25 × 25 at 250, 50 |
            | 3 | 0:08 | frame-03.jpg | 275 × 25 at 250, 50 |

            """.ReplaceLineEndings("\n"), summary, StringComparison.Ordinal);
        Assert.Contains("*", File.ReadAllLines(Path.Combine(_project.Path, ".deventry", ".gitignore")));
    }

    [Fact]
    public async Task ffprobe_and_ffmpeg_read_only_the_local_file_and_ffmpeg_writes_a_frame_and_a_grey_copy_each_interval()
    {
        var launcher = Fake([(40, null)]);

        await Maker(launcher).MakeAsync(Ready, Video, _project.Path, new VideoFrameOptions(FrameEverySeconds: 2), Now, cancellationToken: Token);

        var input = "file:" + Path.GetFullPath(Video);
        Assert.Equal(["-v", "error", "-protocol_whitelist", "file", "-print_format", "json", "-show_format", "-show_streams", input], launcher.Started[0].Arguments);
        var ffmpeg = launcher.Started[1].Arguments;
        Assert.Equal(["-nostdin", "-hide_banner", "-nostats", "-loglevel", "error", "-y", "-protocol_whitelist", "file", "-i", input], ffmpeg.Take(10));
        Assert.Contains("[0:v:0]fps=0.5,split=2[a][b];[a]scale=640:360[full];[b]scale=256:144,format=gray[small]", ffmpeg);
        Assert.Equal(["-progress", "pipe:1"], ffmpeg.TakeLast(2));
        Assert.Equal(2, ffmpeg.Count(a => a == "5"));
    }

    [Fact]
    public async Task Without_a_sheet_the_summary_says_to_read_the_frames_and_without_skipping_every_frame_is_kept()
    {
        var launcher = Fake([(40, null), (40, null)]);

        var frames = await Maker(launcher, new SheetDrawer { Fails = true })
            .MakeAsync(Ready, Video, _project.Path, new VideoFrameOptions(FrameEverySeconds: 5, SkipSimilar: false), Now, cancellationToken: Token);

        var summary = File.ReadAllText(frames.SummaryPath);
        Assert.Equal(2, frames.Count);
        Assert.Contains("- **Frames:** 2, one every 5 seconds. Each is 640 × 360.\n", summary, StringComparison.Ordinal);
        Assert.Contains("- **Contact sheet:** none could be drawn. Read the frames you need.\n", summary, StringComparison.Ordinal);
        Assert.Contains("| 2 | 0:05 | frame-02.jpg | nothing |", summary, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(frames.Folder, "sheet.png")));
    }

    [Fact]
    public async Task A_file_ffprobe_cant_read_says_why_and_leaves_nothing_behind()
    {
        var launcher = new FakeProcessLauncher
        {
            Respond = _ => new ProcessResult(1, "", $"file:{Video}: Invalid data found when processing input\n"),
        };

        var error = await Assert.ThrowsAsync<VideoFramesException>(() =>
            Maker(launcher).MakeAsync(Ready, Video, _project.Path, new VideoFrameOptions(), Now, cancellationToken: Token));

        Assert.Equal("ffprobe couldn't read it: Invalid data found when processing input.", error.Message);
        Assert.False(Directory.Exists(Path.Combine(_project.Path, ".deventry")));
        Assert.Equal("ffprobe found no video in it.", (await Assert.ThrowsAsync<VideoFramesException>(() =>
            Maker(Fake([], probed: """{ "streams": [ { "codec_type": "audio" } ] }""")).MakeAsync(Ready, Video, _project.Path, new VideoFrameOptions(), Now, cancellationToken: Token))).Message);
    }

    [Fact]
    public async Task When_ffmpeg_fails_or_makes_nothing_its_folder_is_deleted()
    {
        var failing = new FakeProcessLauncher
        {
            Respond = spec => spec.FileName == "ffprobe" ? new ProcessResult(0, Probed, "") : new ProcessResult(69, "", "Error while decoding stream #0:0\nConversion failed!\n"),
        };

        var error = await Assert.ThrowsAsync<VideoFramesException>(() =>
            Maker(failing).MakeAsync(Ready, Video, _project.Path, new VideoFrameOptions(), Now, cancellationToken: Token));
        var none = await Assert.ThrowsAsync<VideoFramesException>(() =>
            Maker(Fake([])).MakeAsync(Ready, Video, _project.Path, new VideoFrameOptions(), Now, cancellationToken: Token));

        Assert.Equal("ffmpeg couldn't read it: Conversion failed!", error.Message);
        Assert.Equal("ffmpeg made no frames from it.", none.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Attachments));
    }

    [Fact]
    public async Task Cancelling_stops_ffmpeg_and_deletes_its_folder()
    {
        var launcher = new FakeProcessLauncher { Respond = spec => spec.FileName == "ffprobe" ? new ProcessResult(0, Probed, "") : null };
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var making = Maker(launcher).MakeAsync(Ready, Video, _project.Path, new VideoFrameOptions(), Now, cancellationToken: cancel.Token);
        await Waiting.UntilAsync(() => launcher.Processes.Count == 2, "ffmpeg starts");
        Assert.Single(Directory.GetDirectories(Attachments));
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => making);
        Assert.True(launcher.Processes[1].Disposed.IsCompleted);
        Assert.Empty(Directory.GetFileSystemEntries(Attachments));
    }

    [Fact]
    public async Task Without_ffmpeg_ready_nothing_runs_and_the_note_says_why()
    {
        var launcher = Fake([]);

        var error = await Assert.ThrowsAsync<VideoFramesException>(() =>
            Maker(launcher).MakeAsync(new FfmpegCheck(null, null, null, "There's no file at that path."), Video, _project.Path, new VideoFrameOptions(), Now, cancellationToken: Token));

        Assert.Equal("There's no file at that path.", error.Message);
        Assert.Empty(launcher.Started);
    }
}
