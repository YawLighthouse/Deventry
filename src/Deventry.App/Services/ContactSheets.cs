using Avalonia.Platform;
using Deventry.Core.Media;
using SkiaSharp;

namespace Deventry.App.Services;

/// <summary>
/// Draws a video's contact sheet (DESIGN.md §18, "Videos as frames"): every frame kept, small, in rows on white, each
/// with its number and time under it in Deventry's own monospace font, so it reads the same on every system. Drawn here
/// rather than by ffmpeg, whose text needs fonts it may not have been built with.
/// </summary>
public sealed class ContactSheets : IContactSheetDrawer
{
    private static readonly Lazy<SKTypeface> Font = new(LoadFont);

    public void Draw(IReadOnlyList<SheetFrame> frames, ContactSheetLayout layout, string path)
    {
        var info = new SKImageInfo(layout.Width, layout.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info) ?? throw new InvalidOperationException($"Couldn't make a {layout.Width} × {layout.Height} canvas.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        using var border = new SKPaint { Color = new SKColor(0xD0, 0xD0, 0xD0), Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
        using var ink = new SKPaint { Color = new SKColor(0x20, 0x20, 0x20), IsAntialias = true };
        using var font = new SKFont(Font.Value, 13);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        for (var i = 0; i < frames.Count && i < layout.Count; i++)
        {
            var (x, y) = layout.TileAt(i);
            var tile = SKRect.Create(x, y, layout.TileWidth, layout.TileHeight);
            // Read through .NET, whose handles the processes Deventry starts don't inherit: Skia's open by path is inheritable
            // on Windows, so a tab's git starting just then kept the frame open, and it couldn't be deleted until git ended.
            using (var data = SKData.CreateCopy(File.ReadAllBytes(frames[i].Path)))
            using (var codec = SKCodec.Create(data))
            using (var image = MediaThumbnails.Decode(codec, layout.TileWidth * 2, layout.TileHeight * 2))
            {
                if (image is not null)
                {
                    canvas.DrawImage(image, Fit(image.Width, image.Height, tile), sampling);
                }
            }
            canvas.DrawRect(tile, border);
            canvas.DrawText(frames[i].Label, x, y + layout.TileHeight + ContactSheetLayout.LabelHeight - 6, SKTextAlign.Left, font, ink);
        }
        using var snapshot = surface.Snapshot();
        using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        png.SaveTo(file);
    }

    /// <summary>An image <paramref name="width"/> by <paramref name="height"/> fitted in <paramref name="tile"/>, keeping its shape, in the middle.</summary>
    private static SKRect Fit(int width, int height, SKRect tile)
    {
        var scale = Math.Min(tile.Width / width, tile.Height / height);
        var (w, h) = (width * scale, height * scale);
        return SKRect.Create(tile.Left + (tile.Width - w) / 2, tile.Top + (tile.Height - h) / 2, w, h);
    }

    /// <summary>JetBrains Mono, which Deventry ships; the system's default where the app's resources can't be read.</summary>
    private static SKTypeface LoadFont()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://Deventry.App/Assets/Fonts/JetBrainsMonoNL-SemiBold.ttf"));
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            using var data = SKData.CreateCopy(copy.ToArray());
            return SKTypeface.FromData(data) ?? SKTypeface.Default;
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or InvalidOperationException)
        {
            return SKTypeface.Default;
        }
    }
}
