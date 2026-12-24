using Deventry.Agents.ClaudeCode;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Tests;

/// <summary>Claude Code updates in the app (DESIGN.md §12): the sidebar badge, Update now, the tab note and scheduling.</summary>
public class ClaudeUpdateTests
{
    private static readonly Version Old = new(2, 1, 284);
    private static readonly Version New = new(2, 1, 290);

    [Fact]
    public async Task A_newer_installed_version_is_announced_while_a_tab_runs_the_old_one()
    {
        var updater = new FakeClaudeUpdater(Old);
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        var tab = await h.OpenTabAsync();

        // The native installer updated itself in the background.
        updater.Installed = New;
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.Equal(Old, tab.RunningVersion);
        Assert.Equal(New, updates.ReadyVersion);
        Assert.True(updates.IsReadyInstalled);
        Assert.True(updates.HasBadge);
        Assert.Equal("Claude Code 2.1.290 is ready", updates.BadgeText);
        Assert.Contains("open tabs keep running 2.1.284", updates.DetailText);
        // It's installed already: there's nothing to update.
        Assert.False(updates.CanUpdateNow);
        Assert.Contains(tab.InfoRows, r => r is { Label: "Claude Code", Value: "Running 2.1.284; 2.1.290 is installed. New tabs use 2.1.290." });
    }

    [Fact]
    public async Task Nothing_is_announced_when_tabs_run_the_installed_version()
    {
        var updater = new FakeClaudeUpdater(Old);
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        var tab = await h.OpenTabAsync();

        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.Null(updates.ReadyVersion);
        Assert.False(updates.HasBadge);
        Assert.Contains(tab.InfoRows, r => r is { Label: "Claude Code", Value: "2.1.284" });
        Assert.Equal("Up to date. Checked just now.", updates.CheckStatusText);
    }

    [Fact]
    public async Task An_up_to_date_install_offers_no_update()
    {
        // The release feed names the version installed: Update now has nothing to do.
        var updater = new FakeClaudeUpdater(New);
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);

        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.False(updates.CanUpdateNow);
        Assert.False(updates.CanUpdateOnNextLaunch);
        Assert.Null(updates.ReadyVersion);
        Assert.Equal("Up to date. Checked just now.", updates.CheckStatusText);
    }

    [Fact]
    public async Task A_check_that_cant_learn_the_newest_version_still_lets_you_try_an_update()
    {
        // The release feed couldn't be reached: there may be an update, which claude update finds out.
        var updater = new FakeClaudeUpdater(Old) { KnowsLatest = false, InstallerHas = Old };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);

        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.True(updates.CanUpdateNow);
        Assert.False(updates.HasBadge);
        Assert.Empty(h.Notifier.Shown);
        Assert.Equal("Couldn't find out whether a newer version is out. Checked just now.", updates.CheckStatusText);

        await updates.UpdateNowCommand.ExecuteAsync(null);

        // It found nothing newer, so there's nothing left to try until the next check.
        Assert.Single(updater.Updates);
        Assert.Equal("Claude Code 2.1.284 is up to date.", updates.ResultText);
        Assert.Equal("Up to date. Checked just now.", updates.CheckStatusText);
        Assert.False(updates.CanUpdateNow);
        Assert.Null(h.Services.ClaudeUpdates.NotInstallableVersion);

        await updates.CheckNowCommand.ExecuteAsync(null);
        Assert.True(updates.CanUpdateNow);
    }

    [Fact]
    public async Task An_update_tried_without_knowing_of_one_installs_what_the_installer_has()
    {
        var updater = new FakeClaudeUpdater(Old) { KnowsLatest = false, InstallerHas = New };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        await updates.UpdateNowCommand.ExecuteAsync(null);

        Assert.Equal("Claude Code 2.1.290 is installed. New tabs use it.", updates.ResultText);
        Assert.Equal(New, h.Services.InstalledClaudeVersion);
    }

    [Fact]
    public async Task An_update_tried_offline_says_what_went_wrong_and_can_be_tried_again()
    {
        var updater = new FakeClaudeUpdater(Old) { KnowsLatest = false, UpdateFails = true };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        await updates.UpdateNowCommand.ExecuteAsync(null);

        Assert.Contains("Failed to install native update", updates.ResultText);
        Assert.True(updates.CanUpdateNow);
    }

    [Fact]
    public async Task Without_knowing_the_newest_version_the_way_to_update_is_the_installs_own()
    {
        var updater = new FakeClaudeUpdater(Old) { KnowsLatest = false, Kind = AgentUpdateKind.Manual };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);

        await h.Services.ClaudeUpdates!.CheckNowAsync();
        Assert.False(updates.CanUpdateNow);
        Assert.Equal("sudo apt update && sudo apt upgrade claude-code", updates.ManualCommand);

        // WinGet can't replace a program a tab is running: it waits for the next launch here too.
        updater.Kind = AgentUpdateKind.WinGet;
        await h.OpenTabAsync();
        await h.Services.ClaudeUpdates.CheckNowAsync();
        Assert.False(updates.CanUpdateNow);
        Assert.True(updates.CanUpdateOnNextLaunch);

        // Updates turned off on this machine: nothing to try.
        updater.Kind = AgentUpdateKind.None;
        await h.Services.ClaudeUpdates.CheckNowAsync();
        Assert.False(updates.CanUpdateNow || updates.CanUpdateOnNextLaunch || updates.HasManualCommand);
    }

    [Fact]
    public async Task A_native_update_is_offered_once_the_feed_has_a_newer_version()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.Equal(New, updates.ReadyVersion);
        Assert.True(updates.CanUpdateNow);
        Assert.StartsWith("Claude Code 2.1.290 is out. You have 2.1.284.", updates.DetailText);

        await updates.UpdateNowCommand.ExecuteAsync(null);

        Assert.Equal("Claude Code 2.1.290 is installed. New tabs use it.", updates.ResultText);
        Assert.False(updates.CanUpdateNow);
    }

    [Fact]
    public async Task An_update_for_an_install_Deventry_cant_place_doesnt_say_where_it_comes_from()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New, Method = "Unknown" };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.StartsWith("Claude Code 2.1.290 is out. You have 2.1.284.", updates.DetailText);
    }

    [Fact]
    public async Task The_badge_goes_away_when_the_old_tab_closes()
    {
        var updater = new FakeClaudeUpdater(Old);
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        var tab = await h.OpenTabAsync();
        updater.Installed = New;
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        await h.Shell.CloseTabCommand.ExecuteAsync(tab);
        await TabTestHarness.Eventually(() => !updates.HasBadge, "the badge to go");

        Assert.Empty(h.Shell.RunningVersions(AgentsService.Default));
    }

    [Fact]
    public async Task A_package_manager_update_is_offered_and_applied()
    {
        var updater = new FakeClaudeUpdater(Old) { Kind = AgentUpdateKind.Homebrew, Available = New };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.Equal(New, updates.ReadyVersion);
        Assert.False(updates.IsReadyInstalled);
        Assert.Contains("available from Homebrew (claude-code). You have 2.1.284", updates.DetailText);
        // Older than the version Deventry was last tested with, so the badge says so (DESIGN.md §16).
        Assert.EndsWith($"Deventry was last tested with {ClaudeLocator.LastTestedVersion}.", updates.DetailText);
        Assert.True(updates.CanUpdateNow);

        await updates.UpdateNowCommand.ExecuteAsync(null);

        Assert.Single(updater.Updates);
        Assert.Contains("Successfully updated from 2.1.284 to version 2.1.290", updates.Output);
        Assert.Equal("Claude Code 2.1.290 is installed. New tabs use it.", updates.ResultText);
        Assert.Equal(New, h.Services.InstalledClaudeVersion);
        Assert.False(updates.HasBadge);
    }

    [Fact]
    public async Task Settings_says_whether_the_installed_version_is_older_or_newer_than_the_last_tested_one()
    {
        await using var h = new TabTestHarness();

        h.Services.UseInstall(new ClaudeInstall("claude", Old));
        Assert.EndsWith($"Last tested with {ClaudeLocator.LastTestedVersion} (this version is older).",
            new SettingsViewModel(h.Services, null).ClaudeCode.InstalledText);

        h.Services.UseInstall(new ClaudeInstall("claude", ClaudeLocator.LastTestedVersion));
        Assert.EndsWith($"Last tested with {ClaudeLocator.LastTestedVersion}.", new SettingsViewModel(h.Services, null).ClaudeCode.InstalledText);

        h.Services.UseInstall(new ClaudeInstall("claude", new Version(ClaudeLocator.LastTestedVersion.Major, ClaudeLocator.LastTestedVersion.Minor + 1, 0)));
        Assert.EndsWith("(this version is newer).", new SettingsViewModel(h.Services, null).ClaudeCode.InstalledText);
    }

    [Fact]
    public async Task A_failed_update_says_why()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New, UpdateFails = true };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        await updates.UpdateNowCommand.ExecuteAsync(null);

        Assert.Contains("Failed to install native update", updates.ResultText);
        Assert.Equal(Old, h.Services.InstalledClaudeVersion);
    }

    [Fact]
    public async Task WinGet_waits_for_the_next_launch_while_a_tab_runs()
    {
        var updater = new FakeClaudeUpdater(Old) { Kind = AgentUpdateKind.WinGet, Available = New };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.OpenTabAsync();
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.False(updates.CanUpdateNow);
        Assert.True(updates.CanUpdateOnNextLaunch);
        Assert.Contains("WinGet can't replace Claude Code while a tab is running it", updates.Note);

        updates.UpdateOnNextLaunchCommand.Execute(null);

        Assert.True(ClaudeState(h).UpdateOnNextLaunch);
        Assert.True(updates.IsUpdateScheduled);

        updates.CancelUpdateOnNextLaunchCommand.Execute(null);

        Assert.False(ClaudeState(h).UpdateOnNextLaunch);
    }

    [Fact]
    public async Task WinGet_updates_now_when_no_tab_runs()
    {
        var updater = new FakeClaudeUpdater(Old) { Kind = AgentUpdateKind.WinGet, Available = New };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.True(updates.CanUpdateNow);
        Assert.False(updates.CanUpdateOnNextLaunch);
    }

    [Fact]
    public async Task Linux_packages_show_the_command_to_run_once_a_newer_version_is_out()
    {
        var updater = new FakeClaudeUpdater(Old) { Kind = AgentUpdateKind.Manual };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.False(updates.HasManualCommand);

        updater.Available = New;
        await h.Services.ClaudeUpdates.CheckNowAsync();

        Assert.False(updates.CanUpdateNow);
        Assert.Equal("sudo apt update && sudo apt upgrade claude-code", updates.ManualCommand);

        await updates.CopyManualCommandCommand.ExecuteAsync(null);

        Assert.Equal("sudo apt update && sudo apt upgrade claude-code", h.Platform.Clipboard);
    }

    [Fact]
    public async Task Turned_off_updates_show_the_version_but_offer_nothing()
    {
        var updater = new FakeClaudeUpdater(Old) { Kind = AgentUpdateKind.None };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.False(updates.CanUpdateNow);
        Assert.False(updates.HasManualCommand);
        Assert.Contains("DISABLE_UPDATES", updates.Note);
        // Older than the version Deventry was last tested with: a quiet note, not a requirement (DESIGN.md §16).
        Assert.Equal($"Claude Code 2.1.284, installed with: Native installer. Older than the last tested version ({ClaudeLocator.LastTestedVersion})",
            updates.VersionText);
    }

    [Fact]
    public async Task Settings_shows_the_agents_details_and_warnings()
    {
        var updater = new FakeClaudeUpdater(Old);
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();
        using var settings = new SettingsViewModel(h.Services, "me@example.com", [updates]);

        Assert.True(settings.ClaudeCode.HasUpdates);
        Assert.Same(updates, settings.ClaudeCode.Updates);
        Assert.Equal("Auto-updates: enabled · channel: latest", updates.AutoUpdateText);
        Assert.Equal([new AgentUpdateWarning("Something is off", "Run claude install")], updates.Warnings);
        Assert.Equal("claude doctor found:", updates.WarningsTitle);
    }

    [Fact]
    public async Task Dismissing_hides_the_badge_until_a_newer_version()
    {
        var updater = new FakeClaudeUpdater(Old) { Kind = AgentUpdateKind.Homebrew, Available = New };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        updates.DismissCommand.Execute(null);
        Assert.False(updates.HasBadge);
        // Saved on this machine, so it stays dismissed after a restart.
        Assert.Equal("2.1.290", ClaudeState(h).DismissedUpdate);
        using (var afterRestart = Updates(h))
        {
            Assert.False(afterRestart.HasBadge);
        }

        updater.Available = new Version(2, 1, 300);
        await h.Services.ClaudeUpdates.CheckNowAsync();
        Assert.True(updates.HasBadge);
    }

    [Fact]
    public async Task Checks_run_at_launch_and_every_few_hours_while_turned_on()
    {
        var updater = new FakeClaudeUpdater(Old);
        await using var h = new TabTestHarness(updater: updater);
        var service = h.Services.ClaudeUpdates!;

        service.Start();
        await TabTestHarness.Eventually(() => updater.Checks == 1, "the launch check");
        // A tick while a check is still finishing joins it instead of starting another, so let it finish first.
        await service.LastCheck!;
        h.Time.Advance(AgentUpdateService.CheckInterval);
        await TabTestHarness.Eventually(() => updater.Checks == 2, "the next check");
        await service.LastCheck!;

        h.Services.Settings.Agents.ClaudeCode().Updates = AgentUpdateMode.Off;
        h.Services.SaveSettings();
        h.Time.Advance(AgentUpdateService.CheckInterval * 2);
        // A tick starts its check at once, so a check it started is the last one.
        await service.LastCheck!;

        Assert.Equal(2, updater.Checks);
    }

    [Fact]
    public async Task The_changelog_opens()
    {
        var updater = new FakeClaudeUpdater(Old);
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);

        await updates.OpenChangelogCommand.ExecuteAsync(null);

        Assert.Equal(ClaudeCodeAgent.Instance.ChangelogUrl, Assert.Single(h.Platform.OpenedUrls));
    }

    [Fact]
    public async Task Claude_Codes_panel_updates_a_version_that_is_too_old()
    {
        var rechecked = false;
        var setup = new ClaudeInstallViewModel(
            new ClaudeLocateResult(new ClaudeInstall("claude", new Version(2, 1, 100)), ClaudeInstallProblem.TooOld, "Too old", "claude"),
            new NoPlatform(),
            _ => Task.CompletedTask,
            output =>
            {
                output("Successfully updated from 2.1.100 to version 2.1.290");
                return Task.FromResult(new AgentUpdateResult(true, New, "Claude Code 2.1.290 is installed."));
            },
            () =>
            {
                rechecked = true;
                return Task.CompletedTask;
            });

        Assert.True(setup.CanUpdate);
        await setup.UpdateNowCommand.ExecuteAsync(null);

        Assert.True(rechecked);
        Assert.Contains("Successfully updated", setup.Output);
        Assert.Equal("Claude Code 2.1.290 is installed.", setup.ResultText);
    }

    [Fact]
    public void Claude_Codes_panel_offers_no_update_when_claude_is_missing()
    {
        var setup = new ClaudeInstallViewModel(new ClaudeLocateResult(null, ClaudeInstallProblem.NotFound, "Not found"), new NoPlatform(), _ => Task.CompletedTask);

        Assert.False(setup.CanUpdate);
    }

    [Fact]
    public async Task A_release_an_install_that_updates_itself_hasnt_installed_is_offered()
    {
        // npm's release tags name it; Claude Code's own updater is off, so it would never install it by itself.
        var updater = new FakeClaudeUpdater(Old) { Available = New, AutoUpdates = "disabled (config)" };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.Equal(New, updates.ReadyVersion);
        Assert.False(updates.IsReadyInstalled);
        Assert.StartsWith("Claude Code 2.1.290 is out. You have 2.1.284. Its own updates are off, so it won't install it by itself.", updates.DetailText);
        Assert.True(updates.CanUpdateNow);

        await updates.UpdateNowCommand.ExecuteAsync(null);

        Assert.Equal("Claude Code 2.1.290 is installed. New tabs use it.", updates.ResultText);
        Assert.Equal(New, h.Services.InstalledClaudeVersion);
        Assert.False(updates.HasBadge);
    }

    [Fact]
    public async Task A_release_the_installer_doesnt_have_yet_isnt_offered_again()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New, InstallerHas = Old, UpdateOutput = ["Claude Code is up to date (2.1.284)"] };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();
        Assert.True(updates.HasBadge);

        await updates.UpdateNowCommand.ExecuteAsync(null);

        Assert.Equal("Claude Code's installer doesn't have 2.1.290 yet. 2.1.284 is the newest it has.", updates.ResultText);
        Assert.False(updates.HasBadge);
        Assert.False(updates.CanUpdateNow);

        // npm still names it at the next check, which doesn't bring the badge back; a newer release does.
        await updates.CheckNowCommand.ExecuteAsync(null);
        Assert.False(updates.HasBadge);
        updater.Available = new Version(2, 1, 300);
        await updates.CheckNowCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => updates.ReadyVersion == new Version(2, 1, 300), "the newer release");
        Assert.True(updates.HasBadge);
    }

    [Fact]
    public async Task Check_now_looks_at_the_selected_path_then_checks_only_that_installation()
    {
        var previous = new FakeClaudeUpdater(Old) { Available = New };
        var selected = new FakeClaudeUpdater(New);
        var launcher = new FakeLauncher
        {
            OnStart = (spec, process) =>
            {
                process.WriteOutput(spec.Arguments is ["--version"] ? $"{New} (Claude Code)" : """{"loggedIn":false}""");
                process.Exit(0);
            },
        };
        await using var h = new TabTestHarness(updater: previous, launcher: launcher);
        using var updates = Updates(h);
        using var settings = new SettingsViewModel(h.Services, null, [updates]);
        var path = Path.Combine(h.Root, "other claude");
        File.WriteAllText(path, "");
        h.Services.Agents.ClaudeCode().Locate = configured => h.Services.Locator.LocateAsync(configured);
        h.Services.UpdaterFactory = (_, program) => program == path ? selected : previous;
        settings.ClaudeCode.ProgramPath = path;

        await InlineDispatcher.RunAsync(() => updates.CheckNowCommand.ExecuteAsync(null));

        Assert.Equal(path, Assert.Single(launcher.Started, s => s.Arguments is ["--version"]).FileName);
        Assert.Equal(new ClaudeInstall(path, New), h.Services.Install);
        Assert.Equal(0, previous.Checks);
        Assert.Equal(1, selected.Checks);
        Assert.False(updates.IsBusy);
        Assert.False(updates.CanUpdateNow);
        Assert.Equal("Up to date. Checked just now.", updates.CheckStatusText);

        await h.Services.Auth!.GetStatusAsync(TestContext.Current.CancellationToken);
        var auth = Assert.Single(launcher.Started, s => s.Arguments is ["auth", "status"]);
        Assert.Equal(path, auth.FileName);
        Assert.All(h.Services.ClaudeVariables, variable => Assert.Equal(variable.Value, auth.Environment![variable.Key]));
    }

    [Fact]
    public async Task A_missing_path_clears_the_old_offer_and_installing_looks_again_without_the_bad_path()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New };
        await using var h = new TabTestHarness(updater: updater);
        var tab = await h.OpenTabAsync();
        using var updates = Updates(h);
        using var settings = new SettingsViewModel(h.Services, null, [updates]);
        var service = h.Services.ClaudeUpdates!;
        service.Start();
        await TabTestHarness.Eventually(() => updates.CanUpdateNow, "the update to be offered");
        await service.LastCheck!;
        settings.ClaudeCode.ProgramPath = Path.Combine(h.Root, "missing");
        h.Services.Agents.ClaudeCode().Locate = path => Task.FromResult(path is null && h.Installer.Installs > 0
            ? new ClaudeLocateResult(new ClaudeInstall("claude", New), null, null)
            : new ClaudeLocateResult(null, ClaudeInstallProblem.NotFound, "That file doesn't exist.", path));

        await InlineDispatcher.RunAsync(() => updates.CheckNowCommand.ExecuteAsync(null));

        Assert.False(settings.ClaudeCode.IsFound);
        Assert.False(updates.HasBadge);
        Assert.False(updates.CanUpdateNow);
        Assert.False(updates.CanUpdateOnNextLaunch);
        Assert.False(updates.HasManualCommand);
        Assert.Null(h.Services.ClaudeUpdates);
        Assert.Equal(1, updater.Checks);
        var missing = Assert.IsType<ClaudeInstallViewModel>(settings.ClaudeCode.NotFound);
        Assert.Equal("That file doesn't exist.", missing.Detail);
        Assert.True(missing.CanInstall);
        Assert.Equal(0, h.Installer.Installs);

        var installed = new FakeClaudeUpdater(New);
        h.Services.UpdaterFactory = (_, _) => installed;
        await InlineDispatcher.RunAsync(() => missing.InstallCommand.ExecuteAsync(null));

        Assert.Equal(1, h.Installer.Installs);
        Assert.Empty(settings.ClaudeCode.ProgramPath);
        Assert.True(settings.ClaudeCode.IsFound);
        Assert.Null(settings.ClaudeCode.NotFound);
        Assert.Equal(1, installed.Checks);
        Assert.False(updates.CanUpdateNow);
        Assert.Equal(New, h.Services.InstalledClaudeVersion);
        Assert.Equal(Old, tab.RunningVersion);
        Assert.Equal(TabStatus.Idle, tab.Status);
        h.Time.Advance(AgentUpdateService.CheckInterval);
        await service.LastCheck!;
        Assert.Equal(2, installed.Checks);
    }

    [Fact]
    public async Task A_lookup_error_is_visible_and_never_checks_the_old_program()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        await h.Services.ClaudeUpdates!.CheckNowAsync();
        Assert.True(updates.CanUpdateNow);
        h.Services.Agents.ClaudeCode().Locate = _ => throw new IOException("Can't read the program.");

        await InlineDispatcher.RunAsync(() => updates.CheckNowCommand.ExecuteAsync(null));

        Assert.Contains("Can't read the program.", updates.CheckStatusText);
        Assert.False(updates.CanUpdateNow);
        Assert.False(updates.HasBadge);
        Assert.False(updates.IsBusy);
        Assert.Equal(1, updater.Checks);
    }

    private static AgentState ClaudeState(TabTestHarness h) => h.Services.State.Agents.Get<AgentState>(AgentKinds.ClaudeCode);

    private static AgentUpdateViewModel Updates(TabTestHarness h)
    {
        var viewModel = new AgentUpdateViewModel(h.Services, h.Services.ClaudeUpdates!, () => h.Shell.RunningVersions(AgentsService.Default));
        h.Shell.RunningVersionsChanged += viewModel.Refresh;
        return viewModel;
    }
}