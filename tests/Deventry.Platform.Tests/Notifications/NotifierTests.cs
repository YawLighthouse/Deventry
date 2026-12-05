using System.Runtime.Versioning;
using Deventry.Core.Diffs;
using Deventry.Platform.Notifications;
using Deventry.Platform.Notifications.Linux;
using Deventry.Platform.Notifications.Windows;
using Deventry.Platform.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.Platform.Tests.Notifications;

/// <summary>OS notifications (DESIGN.md §10). The Windows and macOS tests run on those OSes only, in CI.</summary>
public class NotifierTests
{
    private static readonly OsNotification Sample = new("NeedsInput:tab1", "fix login bug", "Allow this command? dotnet test");

    [Fact]
    public void NotifySend_is_used_when_installed()
    {
        Assert.NotNull(NotifySendNotifier.TryCreate(new FakeLauncher(), NullLogger.Instance, new Probe("/usr/bin/notify-send")));
        Assert.Null(NotifySendNotifier.TryCreate(new FakeLauncher(), NullLogger.Instance, new Probe(null)));
    }

    [Fact]
    public void NotifySend_arguments_end_the_options_before_the_text()
    {
        Assert.Equal(["--app-name=Deventry", "--action=default=Open", "--wait", "--", "fix login bug", "Allow this command? dotnet test"], NotifySendNotifier.Arguments(Sample, withActions: true));
        Assert.Equal(["--app-name=Deventry", "--", "-weird title", "body"], NotifySendNotifier.Arguments(Sample with { Title = "-weird title", Body = "body" }, withActions: false));
    }

    [Fact]
    public async Task NotifySend_reports_a_click()
    {
        var launcher = new FakeLauncher();
        using var notifier = new NotifySendNotifier("/usr/bin/notify-send", launcher, NullLogger.Instance);
        var clicked = new TaskCompletionSource<string>();
        notifier.Activated += id => clicked.TrySetResult(id);

        notifier.Show(Sample);
        launcher.Started[0].WriteOutput("default");
        launcher.Started[0].Exit(0);

        Assert.Equal("NeedsInput:tab1", await clicked.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal("/usr/bin/notify-send", launcher.Specs[0].FileName);
    }

    [Fact]
    public async Task NotifySend_without_actions_falls_back_to_plain_notifications()
    {
        var launcher = new FakeLauncher();
        using var notifier = new NotifySendNotifier("/usr/bin/notify-send", launcher, NullLogger.Instance);

        notifier.Show(Sample);
        launcher.Started[0].WriteError("Unknown option --action=default=Open");
        launcher.Started[0].Exit(1);
        // The fallback starts on another thread, and the launcher lists the process before its spec, which is read here.
        await WaitFor(() => launcher.Specs.Count == 2);

        Assert.DoesNotContain("--wait", launcher.Specs[1].Arguments);
        Assert.Contains("fix login bug", launcher.Specs[1].Arguments);
    }

    [Fact]
    public void NotifySend_replacing_a_notification_stops_waiting_for_the_old_one()
    {
        var launcher = new FakeLauncher();
        using var notifier = new NotifySendNotifier("/usr/bin/notify-send", launcher, NullLogger.Instance);

        notifier.Show(Sample);
        notifier.Show(Sample with { Body = "Allow editing a.txt?" });

        Assert.Equal(1, launcher.Started[0].KillCalls);
        Assert.Equal(2, launcher.Started.Count);
    }

    [Fact]
    public void Toast_xml_escapes_the_text()
    {
        var xml = ToastContent.Xml(new OsNotification("a&b", "Tom's <tab>", "\"quoted\" & more"));

        Assert.Contains("<text>Tom&apos;s &lt;tab&gt;</text>", xml);
        Assert.Contains("<text>&quot;quoted&quot; &amp; more</text>", xml);
        Assert.Contains("launch=\"a&amp;b\"", xml);
        Assert.NotNull(System.Xml.Linq.XDocument.Parse(xml));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void The_taskbar_is_dark_unless_Windows_says_it_is_light(int systemUsesLightTheme, bool dark) =>
        Assert.Equal(dark, TaskbarTheme.IsDark(systemUsesLightTheme));

    [Fact]
    public void A_Windows_with_no_light_taskbar_has_a_dark_one() => Assert.True(TaskbarTheme.IsDark(null));

    [Fact]
    public void Null_notifier_shows_nothing()
    {
        Assert.False(NullNotifier.Instance.IsAvailable);
        NullNotifier.Instance.Show(Sample);
        NullNotifier.Instance.SetCount(3, system: true);
        Assert.Equal(AppIconSurface.None, NullNotifier.Instance.Surface);
        NullNotifier.Instance.ShowFrame([1, 2, 3], [4, 5, 6], "Claude is working");
        NullNotifier.Instance.ShowBar(AppIconBar.Waiting, 0.5);
        NullNotifier.Instance.RequestAttention(true);
    }

    [Fact]
    public void Windows_badge_xml_is_the_number()
    {
        Assert.Equal("""<badge value="3"/>""", BadgeContent.Xml(3));
        Assert.NotNull(System.Xml.Linq.XDocument.Parse(BadgeContent.Xml(120)));
    }

    /// <summary>
    /// Builds a real badge through WinRT without showing it: checks the hand-written interface ids and vtable order
    /// against Windows itself. The test host has no package identity, so there's no updater to give it to.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows10.0.10240")]
    public void Windows_builds_a_badge()
    {
        Assert.SkipUnless(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 10240), "Windows only.");
        var document = WinRt.ActivateInstance("Windows.Data.Xml.Dom.XmlDocument");
        using (var xml = new HString(BadgeContent.Xml(3)))
        {
            ((IXmlDocumentIO)document).LoadXml(xml.Handle);
        }
        var factory = WinRt.GetActivationFactory<IBadgeNotificationFactory>("Windows.UI.Notifications.BadgeNotification");

        Assert.NotNull(factory.CreateBadgeNotification((IXmlDocument)document));
        // The statics' interface id is right, though only a packaged Deventry can make an updater from them.
        Assert.NotNull(WinRt.GetActivationFactory<IBadgeUpdateManagerStatics>("Windows.UI.Notifications.BadgeUpdateManager"));
    }

    /// <summary>
    /// The taskbar button's bar and Windows' badge with no window and no package: neither throws, and the overlay is left
    /// as it was.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows10.0.10240")]
    public void Windows_taskbar_button_without_a_window_does_nothing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 10240), "Windows only.");
        using var badge = new WindowsTaskbarBadge(() => 0, _ => null, NullLogger.Instance);

        badge.SetCount(2, system: true);
        badge.ShowBar(AppIconBar.Waiting, 0.4);
        badge.ShowBar(AppIconBar.NeedsInput, 0);
        badge.RequestAttention(true);
    }

    [Fact]
    public void The_launcher_entry_sends_its_number_bar_and_urgency()
    {
        var bus = new FakeLauncherBus();
        using (var entry = new LauncherEntry(bus))
        {
            entry.SetCount(2, system: false);
            entry.ShowBar(AppIconBar.Waiting, 0.25);
            entry.RequestAttention(true);
            // Windows' moving and red bars have nothing to show on the launcher's.
            entry.ShowBar(AppIconBar.NeedsInput, 0);
            entry.ShowBar(AppIconBar.Working, 0);

            Assert.Equal(AppIconSurface.None, entry.Surface);
            Assert.Equal(
            [
                new LauncherState(2, null, false),
                new LauncherState(2, 0.25, false),
                new LauncherState(2, 0.25, true),
                new LauncherState(2, null, true),
            ], bus.Sent);
        }
        // Leaving takes it all away, for a dock that doesn't notice Deventry leave the bus.
        Assert.Equal(LauncherState.Empty, bus.Sent[^1]);
        Assert.True(bus.Disposed);
    }

    [Fact]
    public void The_launcher_entry_says_each_property_as_the_launcher_api_types_it()
    {
        Assert.Equal(
        [
            new("count", 3L),
            new("count-visible", true),
            new("progress", 0.5),
            new("progress-visible", true),
            new("urgent", false),
        ], new LauncherState(3, 0.5, false).Properties);
        Assert.Equal(
        [
            new("count", 0L),
            new("count-visible", false),
            new("progress", 0d),
            new("progress-visible", false),
            new("urgent", true),
        ], new LauncherState(0, null, true).Properties);
    }

    /// <summary>
    /// Builds a real toast through WinRT without showing it: checks the hand-written interface ids and vtable order
    /// against Windows itself.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows10.0.10240")]
    public void Windows_builds_a_toast()
    {
        Assert.SkipUnless(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 10240), "Windows only.");
        using var notifier = new WindowsToastNotifier(NullLogger<WindowsToastNotifier>.Instance);

        var toast = notifier.Create(Sample);
        var token = toast.AddActivated(new ToastActivatedHandler(() => { }));
        toast.RemoveActivated(token);

        Assert.True(notifier.IsAvailable);
    }

    /// <summary>The test host isn't an app bundle, so macOS notifications report themselves unavailable instead of crashing.</summary>
    [Fact]
    [SupportedOSPlatform("macos")]
    public void Mac_outside_a_bundle_is_unavailable()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only.");
        using var notifier = new Deventry.Platform.Notifications.Mac.MacNotifier(NullLogger<Deventry.Platform.Notifications.Mac.MacNotifier>.Instance);

        Assert.False(notifier.IsAvailable);
        notifier.Show(Sample);
        notifier.Remove(Sample.Id);
    }

    [Fact]
    [SupportedOSPlatform("macos")]
    public void Mac_strings_round_trip_through_Objective_C()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only.");
        var nsString = Deventry.Platform.Notifications.Mac.ObjC.NSString("Claude Code 2.1.290 is ready ✓");
        try
        {
            Assert.Equal("Claude Code 2.1.290 is ready ✓", Deventry.Platform.Notifications.Mac.ObjC.ToManagedString(nsString));
        }
        finally
        {
            Deventry.Platform.Notifications.Mac.ObjC.Release(nsString);
        }
    }

    /// <summary>Builds a real jump list without committing it: checks the shell interfaces against Windows itself.</summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void Windows_builds_a_jump_list()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        Assert.SkipWhen(RecentItemsTurnedOff(), "Windows refuses jump list categories while Settings → Personalization → Start → Show recently opened items is off.");
        var jumpList = new Deventry.Platform.Shell.Windows.WindowsJumpList(Environment.ProcessPath!, NullLogger.Instance);

        var list = jumpList.Build([new("api", Path.GetTempPath()), new("docs", Environment.CurrentDirectory)], out var added);
        list.AbortList();

        Assert.Equal(2, added);
    }

    /// <summary>Whether "Show recently opened items in Start, Jump Lists and File Explorer" is off, which Windows keeps as Start_TrackDocs.</summary>
    [SupportedOSPlatform("windows")]
    private static bool RecentItemsTurnedOff()
    {
        using var advanced = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
        return advanced?.GetValue("Start_TrackDocs") is 0;
    }

    private static Task WaitFor(Func<bool> condition) => Waiting.UntilAsync(condition);

    private sealed class FakeLauncherBus : ILauncherBus
    {
        public List<LauncherState> Sent { get; } = [];

        public bool Disposed { get; private set; }

        public void Send(LauncherState state) => Sent.Add(state);

        public void Dispose() => Disposed = true;
    }

    private sealed class Probe(string? notifySend) : IFileProbe
    {
        public bool FileExists(string path) => path == notifySend;

        public string? FindOnPath(string fileName) => fileName == "notify-send" ? notifySend : null;

        public string ExpandEnvironmentVariables(string path) => path;
    }
}
