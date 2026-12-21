using Deventry.Core.Media;
using Deventry.Core.Processes;

namespace Deventry.IntegrationTests;

/// <summary>
/// Videos made into frames with the real ffmpeg and ffprobe (DESIGN.md §18, "Videos as frames"), on videos ffmpeg makes
/// itself. Skipped where ffmpeg isn't installed.
/// </summary>
public sealed class VideoFramesFfmpegTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly string _project = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"deventry-ffmpeg-{Guid.NewGuid():N}")).FullName;

    private readonly ProcessLauncher _launcher = new();

    public void Dispose()
    {
        try
        {
            Directory.Delete(_project, recursive: true);
        }
        catch (IOException)
        {
            // Left in the temporary folder.
        }
    }

    private async Task<(FfmpegTools Tools, FfmpegCheck Check)> FindAsync()
    {
        var tools = new FfmpegTools(_launcher, TimeProvider.System, UserEnvironment.Inherited);
        var check = await tools.CheckAsync(Token);
        Assert.SkipUnless(check.IsReady, $"ffmpeg isn't installed: {check.Problem}");
        return (tools, check);
    }

    /// <summary>A video ffmpeg makes from one of its own sources, such as <c>testsrc</c>.</summary>
    private async Task<string> MakeVideoAsync(FfmpegCheck check, string source, string name)
    {
        var path = Path.Combine(_project, name);
        var result = await ProcessRunner.RunAsync(_launcher,
            new ProcessStartSpec(check.FfmpegPath!, ["-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", source, "-pix_fmt", "yuv420p", path]),
            Waiting.Timeout, TimeProvider.System, Token);
        Assert.True(result.ExitCode == 0, result.StandardError);
        return path;
    }

    private sealed class Sheets : IContactSheetDrawer
    {
        public int Drawn { get; private set; }

        public void Draw(IReadOnlyList<SheetFrame> frames, ContactSheetLayout layout, string path)
        {
            Drawn = frames.Count;
            File.WriteAllBytes(path, []);
        }
    }

    [Fact]
    public async Task A_moving_video_keeps_a_frame_a_second_and_a_still_one_comes_down_to_one()
    {
        var (tools, check) = await FindAsync();
        var moving = await MakeVideoAsync(check, "testsrc=duration=4:size=640x360:rate=25", "moving.mp4");
        var still = await MakeVideoAsync(check, "color=c=0x404040:size=640x360:duration=4:rate=25", "still.mp4");
        var sheets = new Sheets();
        var maker = new VideoFrameMaker(_launcher, TimeProvider.System, tools, sheets);
        var now = new DateTimeOffset(2026, 12, 10, 14, 32, 5, TimeSpan.Zero);

        var movingFrames = await maker.MakeAsync(check, moving, _project, new VideoFrameOptions(), now, cancellationToken: Token);
        var stillFrames = await maker.MakeAsync(check, still, _project, new VideoFrameOptions(), now, cancellationToken: Token);

        Assert.Equal(4, movingFrames.Count);
        Assert.Equal(4, movingFrames.Duration.TotalSeconds, 1);
        Assert.Equal(1, stillFrames.Count);
        Assert.Equal(1, sheets.Drawn);
        var first = await File.ReadAllBytesAsync(Path.Combine(movingFrames.Folder, "frame-01.jpg"), Token);
        Assert.Equal([0xFF, 0xD8], first[..2]);
        var summary = await File.ReadAllTextAsync(stillFrames.SummaryPath, Token);
        Assert.Contains("- **Frames:** 1 of the 4 looked at, one every second; 3 that barely changed from the frame before were left out. Each is 640 × 360.", summary,
            StringComparison.Ordinal);
        Assert.Empty(Directory.GetDirectories(movingFrames.Folder));
    }

    [Fact]
    public async Task A_file_that_isnt_a_video_says_what_ffprobe_said()
    {
        var (tools, check) = await FindAsync();
        var broken = Path.Combine(_project, "broken.mp4");
        await File.WriteAllBytesAsync(broken, [0, 0, 0, 0x20, .. "ftypisom"u8, 1, 2, 3, 4], Token);

        var error = await Assert.ThrowsAsync<VideoFramesException>(() =>
            new VideoFrameMaker(_launcher, TimeProvider.System, tools).MakeAsync(check, broken, _project, new VideoFrameOptions(), DateTimeOffset.UnixEpoch, cancellationToken: Token));

        Assert.StartsWith("ffprobe couldn't read it: ", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(broken, error.Message, StringComparison.Ordinal);
    }
}
