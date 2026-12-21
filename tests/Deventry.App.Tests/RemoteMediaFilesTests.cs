using Deventry.App.Conversation;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.Core.Media;
using Deventry.Core.Remote;
using SkiaSharp;

namespace Deventry.App.Tests;

/// <summary>What the agent showed made ready for the remote clients (DESIGN.md §18, "Remote clients", "Media").</summary>
public sealed class RemoteMediaFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("deventry-remote-media-").FullName;

    private static readonly DateTimeOffset TurnStarted = new(2026, 12, 5, 14, 0, 0, TimeSpan.Zero);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>A file the agent showed, written <paramref name="written"/> after the turn started (before it, when negative).</summary>
    private (MediaEntry Entry, DateTimeOffset Since) Shown(string name, byte[] data, TimeSpan written, long order)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, data);
        File.SetLastWriteTimeUtc(path, (TurnStarted + written).UtcDateTime);
        var kind = MediaFiles.KindOf(path)!.Value;
        return (new MediaEntry(kind, name, "Write", path, null, null, TurnStarted, path, order), TurnStarted);
    }

    [Fact]
    public void A_video_within_the_limit_goes_as_its_file_and_a_larger_one_is_named()
    {
        var small = Shown("rain.mp4", [1, 2, 3], TimeSpan.FromMinutes(1), 1);
        var large = Shown("day.mp4", [], TimeSpan.FromMinutes(1), 2);
        using (var file = File.OpenWrite(large.Entry.Path!))
        {
            file.SetLength(RemoteImage.MaxBytes + 1);
        }
        File.SetLastWriteTimeUtc(large.Entry.Path!, (TurnStarted + TimeSpan.FromMinutes(1)).UtcDateTime);

        var media = RemoteMediaFiles.Ready([small, large], withRead: false, new RemoteMediaSent());

        var video = Assert.Single(media.Files);
        Assert.Equal(("rain.mp4", MediaKind.Video, "video/mp4"), (video.Name, video.Kind, video.MediaType));
        Assert.Equal([1, 2, 3], video.Data);
        var named = Assert.Single(media.TooLarge);
        Assert.Equal(("day.mp4", MediaKind.Video, RemoteImage.MaxBytes + 1), (named.Name, named.Kind, named.Bytes));
    }

    [Fact]
    public void A_sound_that_was_there_before_goes_only_with_what_Claude_reads_marked()
    {
        var bell = Shown("bell.mp3", [7], -TimeSpan.FromDays(1), 1);

        Assert.True(RemoteMediaFiles.Ready([bell], withRead: false, new RemoteMediaSent()).IsEmpty);
        var sound = Assert.Single(RemoteMediaFiles.Ready([bell], withRead: true, new RemoteMediaSent()).Files);
        Assert.Equal(("bell.mp3", MediaKind.Audio, "audio/mpeg", true), (sound.Name, sound.Kind, sound.MediaType, sound.WasRead));
    }

    [Fact]
    public void A_file_goes_once_until_it_changes()
    {
        var sent = new RemoteMediaSent();
        var chart = Shown("chart.png", TestImages.Png, TimeSpan.FromMinutes(1), 1);

        Assert.Single(RemoteMediaFiles.Ready([chart], withRead: false, sent).Images);
        Assert.True(RemoteMediaFiles.Ready([chart], withRead: false, sent).IsEmpty);
        File.SetLastWriteTimeUtc(chart.Entry.Path!, (TurnStarted + TimeSpan.FromMinutes(2)).UtcDateTime);
        Assert.Single(RemoteMediaFiles.Ready([chart], withRead: false, sent).Images);
    }

    [Fact]
    public void Past_an_album_the_newest_go_and_the_rest_are_counted()
    {
        var shown = Enumerable.Range(1, RemoteImage.MostPerAlbum + 2)
            .Select(i => Shown($"shot{i:00}.png", TestImages.Png, TimeSpan.FromMinutes(1), i)).ToList();

        var media = RemoteMediaFiles.Ready(shown, withRead: false, new RemoteMediaSent());

        Assert.Equal([.. Enumerable.Range(3, RemoteImage.MostPerAlbum).Select(i => $"shot{i:00}.png")], media.Images.Select(i => i.Name));
        Assert.Equal(2, media.ImagesLeftOut);
    }

    [Fact]
    public void A_png_within_the_limits_goes_as_it_is_named_for_its_kind()
    {
        var image = RemoteMediaFiles.Prepare("Image", TestImages.Png)!;

        Assert.Equal(("Image.png", "image/png", 1, 1), (image.Name, image.MediaType, image.Width, image.Height));
        Assert.Same(TestImages.Png, image.Data);
    }

    [Fact]
    public void A_gif_or_a_bmp_is_drawn_again_as_a_png()
    {
        foreach (var (name, data) in new[] { ("loop.gif", TestImages.Gif([10, 10])), ("old.bmp", TestImages.Bmp()) })
        {
            var image = RemoteMediaFiles.Prepare(name, data)!;

            Assert.Equal("image/png", image.MediaType);
            Assert.Equal(Path.ChangeExtension(name, ".png"), image.Name);
            Assert.Equal("image/png", Core.Protocol.ViewerImages.DetectMediaType(image.Data));
        }
    }

    [Fact]
    public void One_larger_than_a_phone_shows_is_scaled_down_keeping_its_shape()
    {
        using var bitmap = new SKBitmap(RemoteImage.MaxSide * 2, 1000);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var encoded = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);

        var image = RemoteMediaFiles.Prepare("wide.png", encoded.ToArray())!;

        Assert.Equal((RemoteImage.MaxSide, 500), (image.Width, image.Height));
        Assert.True(image.Data.Length <= RemoteImage.MaxBytes);
    }

    [Fact]
    public void What_isnt_an_image_the_window_shows_isnt_sent() =>
        Assert.Null(RemoteMediaFiles.Prepare("logo.svg", "<svg/>"u8.ToArray()));
}
