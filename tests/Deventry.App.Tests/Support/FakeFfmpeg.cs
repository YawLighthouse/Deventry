using System.Globalization;
using System.Text;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;
using SkiaSharp;

namespace Deventry.App.Tests.Support;

/// <summary>
/// ffmpeg and ffprobe as the tests have them (DESIGN.md §18, "Videos as frames"): found at a made-up path, answering
/// <c>-version</c>, ffprobe saying the video is <see cref="Seconds"/> long at 640 × 360, and ffmpeg writing a small JPEG and
/// a grey copy for each of <see cref="Shades"/> where its arguments say, with its progress. With <see cref="Hold"/> set,
/// ffmpeg writes its progress and waits, for the test to <see cref="Finish"/> or stop it.
/// </summary>
internal sealed class FakeFfmpeg : IProcessLauncher, IFileProbe
{
    public static readonly string Folder = OperatingSystem.IsWindows() ? @"C:\fake\ffmpeg" : "/fake/ffmpeg";

    private static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    public static string FfmpegPath => Path.Combine(Folder, Exe("ffmpeg"));

    public static string FfprobePath => Path.Combine(Folder, Exe("ffprobe"));

    /// <summary>Each frame ffmpeg takes, by its grey shade and, when given, where a white square is.</summary>
    public IReadOnlyList<(byte Shade, int? Square)> Shades { get; set; } = [(40, null), (40, null), (40, 100), (40, 100), (40, 200)];

    public double Seconds { get; set; } = 10;

    /// <summary>ffmpeg fails, with this on its standard error.</summary>
    public string? Fails { get; set; }

    /// <summary>ffmpeg reports half its frames and waits.</summary>
    public bool Hold { get; set; }

    private readonly Lock _lock = new();
    private readonly List<ProcessStartSpec> _started = [];
    private FakeProcess? _held;
    private Action? _finish;

    public IReadOnlyList<ProcessStartSpec> Started
    {
        get
        {
            lock (_lock)
            {
                return [.. _started];
            }
        }
    }

    /// <summary>The ffmpeg that's waiting, while <see cref="Hold"/> holds one.</summary>
    public FakeProcess? Held
    {
        get
        {
            lock (_lock)
            {
                return _held;
            }
        }
    }

    public IRunningProcess Start(ProcessStartSpec spec)
    {
        var process = new FakeProcess();
        lock (_lock)
        {
            _started.Add(spec);
        }
        if (spec.FileName == FfprobePath)
        {
            process.WriteOutput(string.Create(CultureInfo.InvariantCulture,
                $$"""{ "streams": [ { "codec_type": "video", "codec_name": "h264", "width": 640, "height": 360, "avg_frame_rate": "30/1" } ], "format": { "duration": "{{Seconds}}" } }"""));
            process.Exit(0);
        }
        else if (spec.Arguments.Contains("-version"))
        {
            process.WriteOutput("ffmpeg version 7.1-fake Copyright (c) 2000-2026 the FFmpeg developers");
            process.Exit(0);
        }
        else if (Fails is { } error)
        {
            process.WriteError(error);
            process.Exit(1);
        }
        else
        {
            void Write()
            {
                WriteFrames(spec);
                process.WriteOutput(string.Create(CultureInfo.InvariantCulture, $"frame={Shades.Count}"));
                process.WriteOutput("progress=end");
                process.Exit(0);
            }
            if (Hold)
            {
                process.WriteOutput(string.Create(CultureInfo.InvariantCulture, $"frame={Shades.Count / 2}"));
                process.WriteOutput("progress=continue");
                lock (_lock)
                {
                    _held = process;
                    _finish = Write;
                }
            }
            else
            {
                Write();
            }
        }
        return process;
    }

    /// <summary>The held ffmpeg writes its frames and exits.</summary>
    public void Finish()
    {
        Action? finish;
        lock (_lock)
        {
            finish = _finish;
            _finish = null;
        }
        finish?.Invoke();
    }

    private void WriteFrames(ProcessStartSpec spec)
    {
        var jpegs = Pattern(spec, ".jpg");
        var pgms = Pattern(spec, ".pgm");
        for (var i = 0; i < Shades.Count; i++)
        {
            var number = (i + 1).ToString("0000", CultureInfo.InvariantCulture);
            var (shade, square) = Shades[i];
            File.WriteAllBytes(jpegs.Replace("%04d", number, StringComparison.Ordinal), Jpeg(shade));
            var pixels = Enumerable.Repeat(shade, 256 * 144).ToArray();
            if (square is { } x)
            {
                for (var row = 20; row < 30; row++)
                {
                    Array.Fill(pixels, (byte)255, row * 256 + x, 10);
                }
            }
            File.WriteAllBytes(pgms.Replace("%04d", number, StringComparison.Ordinal), [.. Encoding.ASCII.GetBytes("P5\n256 144\n255\n"), .. pixels]);
        }
    }

    private static string Pattern(ProcessStartSpec spec, string extension) =>
        spec.Arguments.Single(a => a.EndsWith(extension, StringComparison.Ordinal))["file:".Length..].Replace("%%", "%", StringComparison.Ordinal);

    /// <summary>A small grey JPEG, as a frame.</summary>
    private static byte[] Jpeg(byte shade)
    {
        using var bitmap = new SKBitmap(64, 36);
        bitmap.Erase(new SKColor(shade, shade, shade));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 80);
        return data.ToArray();
    }

    // ---- Where ffmpeg is ----------------------------------------------------------------------------------------------

    public bool FileExists(string path) => path == FfmpegPath || path == FfprobePath;

    public string? FindOnPath(string fileName) => fileName == Exe("ffmpeg") ? FfmpegPath : null;

    public string ExpandEnvironmentVariables(string path) => path;
}

/// <summary>No ffmpeg anywhere: the tests' default, whatever the machine running them has.</summary>
internal sealed class NoFfmpeg : IFileProbe
{
    public static readonly NoFfmpeg Instance = new();

    public bool FileExists(string path) => false;

    public string? FindOnPath(string fileName) => null;

    public string ExpandEnvironmentVariables(string path) => path;
}
