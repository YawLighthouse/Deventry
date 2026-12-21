using System.Text;
using Deventry.Core.Composer;
using Deventry.Core.Media;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Media;

/// <summary>
/// What a video is, how it's made into frames and which are kept (DESIGN.md §18, "Videos as frames"): the parts that need
/// neither ffmpeg nor a file.
/// </summary>
public sealed class VideoFramesTests
{
    // ---- Which files are videos -----------------------------------------------------------------------------------

    public static TheoryData<string, byte[], bool> Heads => new()
    {
        { "MP4", [0, 0, 0, 0x20, .. "ftypisom"u8], true },
        { "an old QuickTime file", [0, 0, 0, 0x08, .. "wide"u8, 0, 0, 0, 0, .. "mdat"u8], true },
        { "Matroska and WebM", [0x1A, 0x45, 0xDF, 0xA3, 0x9F], true },
        { "AVI", [.. "RIFF"u8, 0, 0, 0, 0, .. "AVI LIST"u8], true },
        { "ASF (WMV)", [0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11, 0xA6, 0xD9, 0x00, 0xAA, 0x00, 0x62, 0xCE, 0x6C], true },
        { "Ogg", [.. "OggS"u8, 0], true },
        { "an MPEG program stream", [0, 0, 1, 0xBA, 0x44], true },
        { "an MPEG transport stream", [0x47, .. new byte[187], 0x47, 0, 0, 0], true },
        { "a playlist named .mp4", [.. "#EXTM3U\n#EXT-X-VERSION:3\n"u8], false },
        { "a WAV file, which is RIFF too", [.. "RIFF"u8, 0, 0, 0, 0, .. "WAVEfmt "u8], false },
        { "a PNG", [0x89, .. "PNG"u8, 0x0D, 0x0A, 0x1A, 0x0A], false },
        { "nothing", [], false },
    };

    [Theory]
    [MemberData(nameof(Heads))]
    public void A_video_is_known_by_its_containers_first_bytes(string what, byte[] head, bool isVideo) =>
        Assert.True(VideoContainers.IsVideo(head) == isVideo, what);

    // ---- What ffprobe says ----------------------------------------------------------------------------------------

    /// <summary>What ffprobe 7 says of a phone's clip, cut down: a turned H.264 video with sound and a cover picture.</summary>
    private const string PhoneClip = """
        {
          "streams": [
            { "index": 0, "codec_name": "h264", "codec_type": "video", "width": 1920, "height": 1080, "sample_aspect_ratio": "1:1",
              "avg_frame_rate": "30000/1001", "r_frame_rate": "30/1", "duration": "12.512000",
              "side_data_list": [ { "side_data_type": "Display Matrix", "rotation": -90 } ], "disposition": { "default": 1, "attached_pic": 0 } },
            { "index": 1, "codec_name": "aac", "codec_type": "audio", "sample_rate": "48000" },
            { "index": 2, "codec_name": "mjpeg", "codec_type": "video", "width": 300, "height": 300, "disposition": { "attached_pic": 1 } },
            { "index": 3, "codec_type": "data", "some_field_from_a_later_version": { "x": 1 } }
          ],
          "format": { "format_name": "mov,mp4,m4a,3gp,3g2,mj2", "format_long_name": "QuickTime / MOV", "duration": "12.533333" }
        }
        """;

    [Fact]
    public void ffprobes_answer_gives_the_videos_length_its_size_as_shown_and_whether_it_has_sound()
    {
        var video = VideoProbe.Parse(PhoneClip);

        Assert.NotNull(video);
        Assert.Equal(12.533333, video.Duration.TotalSeconds, 3);
        // Turned a quarter, it's shown upright.
        Assert.Equal((1080, 1920), (video.Width, video.Height));
        Assert.Equal(29.97, video.FrameRate!.Value, 2);
        Assert.True(video.HasSound);
        Assert.Equal("h264", video.Codec);
        Assert.Equal("QuickTime / MOV", video.Container);
    }

    [Fact]
    public void Pixels_that_arent_square_an_older_rotate_tag_and_a_length_only_the_stream_knows_are_read_too()
    {
        var video = VideoProbe.Parse("""
            { "streams": [ { "codec_type": "video", "width": 720, "height": 576, "sample_aspect_ratio": "16:15", "avg_frame_rate": "0/0",
                             "r_frame_rate": "25/1", "duration": "4.0", "tags": { "rotate": "180" } } ],
              "format": { "format_name": "avi" } }
            """);

        Assert.NotNull(video);
        Assert.Equal((768, 576), (video.Width, video.Height));
        Assert.Equal(25, video.FrameRate);
        Assert.Equal(TimeSpan.FromSeconds(4), video.Duration);
        Assert.False(video.HasSound);
        Assert.Equal("avi", video.Container);
    }

    [Theory]
    [InlineData("""{ "streams": [ { "codec_type": "audio" } ], "format": {} }""")]
    [InlineData("""{ "streams": [ { "codec_type": "video", "width": 0, "height": 0 } ] }""")]
    [InlineData("""{ "streams": [ { "codec_type": "video", "width": 640, "height": 480, "disposition": { "attached_pic": 1 } } ] }""")]
    [InlineData("""{ "format": {} }""")]
    [InlineData("[]")]
    [InlineData("not json")]
    public void Without_a_video_in_it_there_is_nothing_to_make_frames_from(string json) => Assert.Null(VideoProbe.Parse(json));

    // ---- The plan ---------------------------------------------------------------------------------------------------

    private static VideoInfo Wide(double seconds, int width = 1920, int height = 1080) => new(TimeSpan.FromSeconds(seconds), width, height, 30, false);

    [Fact]
    public void A_short_video_gives_a_frame_each_interval_scaled_to_the_largest_side()
    {
        var plan = FramePlan.For(Wide(42.5), new VideoFrameOptions());

        Assert.Equal(1, plan.Interval);
        Assert.Equal(43, plan.LookAt);
        Assert.False(plan.Stretched);
        Assert.Equal((1280, 720), (plan.Width, plan.Height));
        Assert.Equal((256, 144), (plan.CompareWidth, plan.CompareHeight));
        Assert.Equal("1", plan.Rate);
        Assert.Equal(TimeSpan.FromSeconds(7), plan.TimeOf(7));
    }

    [Fact]
    public void A_long_video_spreads_at_most_five_times_At_most_over_it_or_At_most_alone_without_skipping()
    {
        var skipping = FramePlan.For(Wide(1800), new VideoFrameOptions(FrameEverySeconds: 1, MostFrames: 40));
        Assert.Equal(200, skipping.LookAt);
        Assert.Equal(9, skipping.Interval);
        Assert.True(skipping.Stretched);

        var everyOne = FramePlan.For(Wide(1800), new VideoFrameOptions(FrameEverySeconds: 1, MostFrames: 40, SkipSimilar: false));
        Assert.Equal(40, everyOne.LookAt);
        Assert.Equal(45, everyOne.Interval);
    }

    [Fact]
    public void A_small_video_is_never_enlarged_an_upright_one_is_compared_upright_and_a_still_gives_one_frame()
    {
        var small = FramePlan.For(Wide(3, 641, 359), new VideoFrameOptions());
        Assert.Equal((640, 360), (small.Width, small.Height));

        var upright = FramePlan.For(Wide(3, 1080, 1920), new VideoFrameOptions(LargestSide: 960));
        Assert.Equal((540, 960), (upright.Width, upright.Height));
        Assert.Equal((144, 256), (upright.CompareWidth, upright.CompareHeight));

        var still = FramePlan.For(Wide(0), new VideoFrameOptions(FrameEverySeconds: 0.5));
        Assert.Equal(1, still.LookAt);
        Assert.Equal("2", still.Rate);
    }

    [Theory]
    [InlineData(0, false, "0:00")]
    [InlineData(12.97, false, "0:12")]
    [InlineData(12.5, true, "0:12.5")]
    [InlineData(3723, false, "1:02:03")]
    [InlineData(-1, false, "0:00")]
    public void Times_are_minutes_and_seconds_hours_past_an_hour_and_tenths_when_asked(double seconds, bool tenths, string expected) =>
        Assert.Equal(expected, VideoTimes.Format(TimeSpan.FromSeconds(seconds), tenths));

    [Fact]
    public void The_line_sent_names_the_video_its_length_its_frames_and_the_summary()
    {
        var frames = new VideoFrames("clip.mp4", "C:/p/.deventry/attachments/x", "@.deventry/attachments/20261210-143205-clip/frames.md", 24, TimeSpan.FromSeconds(42.6));

        Assert.Equal("Attached video clip.mp4 (0:42), as 24 frames described in @.deventry/attachments/20261210-143205-clip/frames.md", frames.Line);
        Assert.Equal("1 frame", (frames with { Count = 1 }).CountText);
    }

    // ---- The contact sheet ------------------------------------------------------------------------------------------

    [Fact]
    public void Forty_wide_frames_go_six_across_and_the_sheet_stays_within_1600_pixels()
    {
        var layout = ContactSheetLayout.For(40, 1280, 720);

        Assert.Equal((6, 7), (layout.Columns, layout.Rows));
        Assert.Equal((256, 144), (layout.TileWidth, layout.TileHeight));
        Assert.InRange(layout.Width, 1, ContactSheetLayout.MaxSide);
        Assert.InRange(layout.Height, 1, ContactSheetLayout.MaxSide);
        Assert.Equal((8, 8), layout.TileAt(0));
        Assert.Equal((8 + 264, 8), layout.TileAt(1));
        Assert.Equal((8, 8 + 144 + 22 + 8), layout.TileAt(6));
    }

    [Theory]
    [InlineData(1, 1280, 720)]
    [InlineData(100, 1280, 720)]
    [InlineData(100, 720, 1280)]
    [InlineData(7, 4000, 100)]
    public void Any_number_of_frames_of_any_shape_fits_within_1600_pixels(int count, int width, int height)
    {
        var layout = ContactSheetLayout.For(count, width, height);

        Assert.True(layout.Columns * layout.Rows >= count);
        Assert.InRange(layout.Width, 1, ContactSheetLayout.MaxSide);
        Assert.InRange(layout.Height, 1, ContactSheetLayout.MaxSide);
    }

    // ---- Choosing the frames ------------------------------------------------------------------------------------------

    /// <summary>A grey frame <paramref name="width"/> by <paramref name="height"/> of <paramref name="shade"/>, with a square of white where asked.</summary>
    private static GrayFrame Frame(int width = 64, int height = 36, byte shade = 40, (int X, int Y, int Size)? square = null)
    {
        var pixels = Enumerable.Repeat(shade, width * height).ToArray();
        if (square is { } s)
        {
            for (var y = s.Y; y < s.Y + s.Size; y++)
            {
                for (var x = s.X; x < s.X + s.Size; x++)
                {
                    pixels[y * width + x] = 255;
                }
            }
        }
        return new GrayFrame(width, height, pixels);
    }

    [Fact]
    public void A_PGM_as_ffmpeg_writes_one_is_read_and_anything_else_isnt()
    {
        var pgm = Encoding.ASCII.GetBytes("P5\n# from ffmpeg\n4 2\n255\n").Concat(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }).ToArray();

        var frame = GrayFrame.FromPgm(pgm);

        Assert.NotNull(frame);
        Assert.Equal((4, 2), (frame.Width, frame.Height));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], frame.Pixels);
        Assert.Null(GrayFrame.FromPgm(pgm[..^1]));
        Assert.Null(GrayFrame.FromPgm(Encoding.ASCII.GetBytes("P6\n4 2\n255\n")));
        Assert.Null(GrayFrame.FromPgm(Encoding.ASCII.GetBytes("P5\n4 2\n65535\n")));
        Assert.Null(GrayFrame.FromPgm([]));
    }

    [Fact]
    public void What_changed_is_a_box_in_the_full_frames_pixels_and_noise_isnt_a_change()
    {
        // A 4-pixel square at (32, 8) in a 64 × 36 copy of a 1280 × 720 frame: 20 times the size.
        var change = FrameChoice.Changed(Frame(), Frame(square: (32, 8, 4)), 1280, 720);

        Assert.Equal(new ChangeBox(640, 160, 80, 80, 16.0 / (64 * 36)), change);
        Assert.Equal("80 × 80 at 640, 160", change.ToString());
        Assert.Null(FrameChoice.Changed(Frame(shade: 40), Frame(shade: 40 + FrameChoice.PixelThreshold), 1280, 720));
        Assert.Equal("most of the frame", FrameChoice.Changed(Frame(shade: 0), Frame(shade: 200), 1280, 720).ToString());
        // Frames of another size, or one that couldn't be read, can't be compared.
        Assert.Null(FrameChoice.Changed(Frame(), Frame(width: 32), 1280, 720));
        Assert.Null(FrameChoice.Changed(null, Frame(), 1280, 720));
    }

    [Fact]
    public void Frames_that_barely_change_from_the_last_one_kept_are_skipped_and_each_kept_one_says_what_changed()
    {
        GrayFrame?[] frames =
        [
            Frame(),
            Frame(),                        // the same: skipped
            Frame(square: (0, 0, 1)),       // one pixel of 2,304: under 0.1%, skipped
            Frame(square: (10, 10, 3)),     // nine pixels: kept, against the first
            Frame(square: (10, 10, 3)),     // the same as the one kept before: skipped
            null,                           // couldn't be read: kept
            Frame(shade: 200),
        ];

        var selection = FrameChoice.Choose(frames, most: 40, skipSimilar: true, 640, 360);

        Assert.Equal([0, 3, 5, 6], selection.Frames.Select(f => f.Index));
        Assert.Equal(4, selection.Different);
        Assert.False(selection.Frames[0].Compared);
        Assert.Equal("30 × 30 at 100, 100", selection.Frames[1].Change.ToString());
        Assert.False(selection.Frames[2].Compared);
        Assert.Null(selection.Frames[2].Change);
    }

    [Fact]
    public void Past_At_most_they_are_thinned_evenly_keeping_the_first_and_the_last()
    {
        var frames = Enumerable.Range(0, 10).Select(i => (GrayFrame?)Frame(shade: (byte)(i * 25))).ToList();

        var selection = FrameChoice.Choose(frames, most: 4, skipSimilar: true, 640, 360);

        Assert.Equal([0, 3, 6, 9], selection.Frames.Select(f => f.Index));
        Assert.Equal(10, selection.Different);
        // Each says what changed since the one kept before it, not the one looked at before it.
        Assert.All(selection.Frames.Skip(1), f => Assert.Equal("most of the frame", f.Change.ToString()));
        Assert.Equal([0], FrameChoice.Choose(frames, most: 1, skipSimilar: true, 640, 360).Frames.Select(f => f.Index));
    }

    [Fact]
    public void Without_skipping_every_frame_is_kept_up_to_At_most_and_one_that_didnt_change_says_so()
    {
        GrayFrame?[] frames = [Frame(), Frame(), Frame(square: (1, 1, 5))];

        var selection = FrameChoice.Choose(frames, most: 40, skipSimilar: false, 640, 360);

        Assert.Equal([0, 1, 2], selection.Frames.Select(f => f.Index));
        Assert.True(selection.Frames[1].Compared);
        Assert.Null(selection.Frames[1].Change);
        Assert.Empty(FrameChoice.Choose([], most: 40, skipSimilar: true, 640, 360).Frames);
    }

    // ---- The project's attachments folder ---------------------------------------------------------------------------

    [Fact]
    public void A_new_name_is_stamped_made_safe_for_a_mention_and_never_one_a_file_or_folder_has()
    {
        using var folder = new TempFolder();
        var now = new DateTimeOffset(2026, 12, 10, 14, 32, 5, TimeSpan.Zero);
        var attachments = ProjectAttachments.Create(folder.Path);

        Assert.Equal("20261210-143205-My-clip", ProjectAttachments.NewName(folder.Path, "My clip", now));
        Directory.CreateDirectory(Path.Combine(attachments, "20261210-143205-My-clip"));
        Assert.Equal("20261210-143205-My-clip-2", ProjectAttachments.NewName(folder.Path, "My clip", now));
        Assert.Equal("@.deventry/attachments/x/frames.md", ProjectAttachments.Mention(@"x\frames.md"));
    }
}
