using Deventry.Core.Diffs;
using Deventry.Core.Media;
using Deventry.Core.Processes;
using Deventry.Core.ProjectTools;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Media;

/// <summary>Finding, checking and installing the user's ffmpeg (DESIGN.md §18, "Videos as frames", "ffmpeg"; §14, Attachments).</summary>
public sealed class FfmpegToolsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly ToolOS Os = ToolOSExtensions.Current;

    private static string Exe(string name) => Os == ToolOS.Windows ? name + ".exe" : name;

    /// <summary>A folder ffmpeg could be in, written as this system writes paths.</summary>
    private static readonly string Tools = OperatingSystem.IsWindows() ? @"C:\tools\ffmpeg\bin" : "/opt/ffmpeg/bin";

    private static string InTools(string name) => Path.Combine(Tools, Exe(name));

    private const string VersionOutput = "ffmpeg version 7.1-full_build-www.gyan.dev Copyright (c) 2000-2024 the FFmpeg developers\nbuilt with gcc 14.2.0\n";

    private static FakeProcessLauncher Answering(string output = VersionOutput, int exitCode = 0) =>
        new() { Respond = _ => new ProcessResult(exitCode, output, "") };

    private static FfmpegTools Tools_(FakeProcessLauncher launcher, Probe probe, string? configured = null, ToolOS? os = null) =>
        new(launcher, new FakeTimeProvider(), os: os ?? Os, probe: probe) { ConfiguredPath = () => configured };

    [Theory]
    [InlineData(VersionOutput, "7.1-full_build-www.gyan.dev")]
    [InlineData("ffmpeg version N-125478-gc6498178bb-20260706 Copyright (c) 2000-2026", "N-125478-gc6498178bb-20260706")]
    [InlineData("\r\nffmpeg version 6.0\r\n", "6.0")]
    [InlineData("git version 2.47.1", null)]
    [InlineData("", null)]
    public void The_version_is_read_from_ffmpegs_first_line(string output, string? expected) => Assert.Equal(expected, FfmpegTools.ParseVersion(output));

    [Fact]
    public async Task The_ffmpeg_on_the_PATH_is_used_with_the_ffprobe_beside_it_and_its_version_read()
    {
        var launcher = Answering();
        var probe = new Probe(InTools("ffmpeg"), InTools("ffprobe")) { OnPath = { [Exe("ffmpeg")] = InTools("ffmpeg") } };

        var check = await Tools_(launcher, probe).CheckAsync(Token);

        Assert.True(check.IsReady);
        Assert.Equal((InTools("ffmpeg"), InTools("ffprobe"), "7.1-full_build-www.gyan.dev"), (check.FfmpegPath, check.FfprobePath, check.Version));
        var started = Assert.Single(launcher.Started);
        Assert.Equal(InTools("ffmpeg"), started.FileName);
        Assert.Equal(["-hide_banner", "-version"], started.Arguments);
    }

    [Fact]
    public async Task Without_one_on_the_PATH_it_is_found_where_installers_put_it()
    {
        // Deventry's PATH is the one it started with: an install since isn't on it.
        var tools = Tools_(Answering(), new Probe());
        var known = new Probe().ExpandEnvironmentVariables(tools.KnownLocations[0]);
        var probe = new Probe(known, Path.Combine(Path.GetDirectoryName(known)!, Exe("ffprobe")));

        var check = await Tools_(Answering(), probe).CheckAsync(Token);

        Assert.True(check.IsReady, check.Problem);
        Assert.Equal(known, check.FfmpegPath);
    }

    [Fact]
    public async Task Each_reason_it_cant_be_used_is_said()
    {
        Assert.Equal("No ffmpeg was found on your PATH or where installers put it. Install it, or set where it is.",
            (await Tools_(Answering(), new Probe()).CheckAsync(Token)).Problem);
        Assert.Equal("There's no file at that path.", (await Tools_(Answering(), new Probe(), configured: InTools("ffmpeg")).CheckAsync(Token)).Problem);
        Assert.Equal("There's no ffprobe beside it. Deventry needs both, which ffmpeg's downloads have together.",
            (await Tools_(Answering(), new Probe(InTools("ffmpeg")), configured: InTools("ffmpeg")).CheckAsync(Token)).Problem);
        Assert.Equal("It isn't ffmpeg: it didn't answer as ffmpeg does.",
            (await Tools_(Answering("git version 2.47.1"), new Probe(InTools("ffmpeg"), InTools("ffprobe")), configured: InTools("ffmpeg")).CheckAsync(Token)).Problem);
        Assert.Equal("It isn't ffmpeg: it didn't answer as ffmpeg does.",
            (await Tools_(Answering(VersionOutput, exitCode: 1), new Probe(InTools("ffmpeg"), InTools("ffprobe")), configured: InTools("ffmpeg")).CheckAsync(Token)).Problem);
        using var folder = new TempFolder();
        Assert.Equal("That's a folder. Choose the ffmpeg program in it.", (await Tools_(Answering(), new Probe(), configured: folder.Path).CheckAsync(Token)).Problem);
    }

    [Fact]
    public async Task The_path_set_wins_over_the_PATH()
    {
        var mine = Path.Combine(Tools, "mine", Exe("ffmpeg"));
        var probe = new Probe(InTools("ffmpeg"), InTools("ffprobe"), mine, Path.Combine(Tools, "mine", Exe("ffprobe"))) { OnPath = { [Exe("ffmpeg")] = InTools("ffmpeg") } };

        var check = await Tools_(Answering(), probe, configured: $"  {mine} ").CheckAsync(Token);

        Assert.Equal(mine, check.FfmpegPath);
    }

    [Fact]
    public void Install_ffmpeg_runs_WinGet_or_Homebrew_where_they_are_and_on_Linux_gives_the_command_to_copy()
    {
        var winget = new Probe { OnPath = { ["winget.exe"] = @"C:\Users\me\AppData\Local\Microsoft\WindowsApps\winget.exe" } };
        var windows = Tools_(Answering(), winget, os: ToolOS.Windows).InstallPlan();
        Assert.NotNull(windows?.Spec);
        Assert.Equal(@"C:\Users\me\AppData\Local\Microsoft\WindowsApps\winget.exe", windows.Spec.FileName);
        Assert.StartsWith("winget install --id Gyan.FFmpeg --exact --source winget", windows.CommandText);
        Assert.Contains("--accept-package-agreements", windows.Spec.Arguments);
        Assert.Null(Tools_(Answering(), new Probe(), os: ToolOS.Windows).InstallPlan());

        var mac = Tools_(Answering(), new Probe("/opt/homebrew/bin/brew"), os: ToolOS.MacOS).InstallPlan();
        Assert.Equal("brew install ffmpeg", mac?.CommandText);
        Assert.Equal("/opt/homebrew/bin/brew", mac!.Spec!.FileName);
        Assert.Equal(["install", "ffmpeg"], mac.Spec.Arguments);
        Assert.Null(Tools_(Answering(), new Probe(), os: ToolOS.MacOS).InstallPlan());

        // It needs sudo, so the user runs it.
        Assert.Equal(new FfmpegInstall("sudo apt install ffmpeg", null), Tools_(Answering(), new Probe { OnPath = { ["apt"] = "/usr/bin/apt" } }, os: ToolOS.Linux).InstallPlan());
        Assert.Equal("sudo dnf install ffmpeg-free", Tools_(Answering(), new Probe { OnPath = { ["dnf"] = "/usr/bin/dnf" } }, os: ToolOS.Linux).InstallPlan()?.CommandText);
        Assert.Equal("sudo pacman -S ffmpeg", Tools_(Answering(), new Probe { OnPath = { ["pacman"] = "/usr/bin/pacman" } }, os: ToolOS.Linux).InstallPlan()?.CommandText);
        Assert.Null(Tools_(Answering(), new Probe(), os: ToolOS.Linux).InstallPlan());
    }

    [Fact]
    public async Task Installing_says_how_it_went_with_the_last_of_what_the_installer_said_when_it_failed()
    {
        var plan = new FfmpegInstall("brew install ffmpeg", new ProcessStartSpec("/opt/homebrew/bin/brew", ["install", "ffmpeg"]));
        var lines = new List<string>();

        var done = await Tools_(Answering("==> Pouring ffmpeg\n==> Summary\n"), new Probe(), os: ToolOS.MacOS).InstallAsync(plan, lines.Add, Token);
        var failed = await Tools_(new FakeProcessLauncher { Respond = _ => new ProcessResult(1, "one\ntwo\n", "Error: no bottle\nfor this macOS\n") }, new Probe(), os: ToolOS.MacOS)
            .InstallAsync(plan, cancellationToken: Token);
        var copied = await Tools_(Answering(), new Probe(), os: ToolOS.Linux).InstallAsync(new FfmpegInstall("sudo apt install ffmpeg", null), cancellationToken: Token);

        Assert.Equal(new FfmpegInstallResult(true, "ffmpeg is installed."), done);
        Assert.Equal(["==> Pouring ffmpeg", "==> Summary"], lines);
        Assert.Equal(new FfmpegInstallResult(false, "'brew install ffmpeg' failed (exit code 1). for this macOS one two"), failed);
        Assert.Equal(new FfmpegInstallResult(false, "Run 'sudo apt install ffmpeg' in a terminal, then look again."), copied);
    }

    /// <summary>Files that "exist", and what's found on the PATH by name.</summary>
    private sealed class Probe(params string[] files) : IFileProbe
    {
        public Dictionary<string, string> OnPath { get; } = [];

        public bool FileExists(string path) => files.Contains(path);

        public string? FindOnPath(string fileName) => OnPath.GetValueOrDefault(fileName);

        public string ExpandEnvironmentVariables(string path) => path
            .Replace("%LOCALAPPDATA%", @"C:\Users\me\AppData\Local", StringComparison.Ordinal)
            .Replace("%ProgramFiles%", @"C:\Program Files", StringComparison.Ordinal);
    }
}
