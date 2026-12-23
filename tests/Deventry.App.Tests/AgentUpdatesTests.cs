using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Tests;

/// <summary>
/// Each agent's updates (DESIGN.md §12, "Each agent's updates"): <b>Install them automatically</b>, and an agent besides
/// Claude Code with its own checks and badge.
/// </summary>
public class AgentUpdatesTests
{
    private static readonly Version Old = new(2, 1, 284);
    private static readonly Version New = new(2, 1, 290);

    [Fact]
    public async Task Installing_automatically_installs_what_a_check_finds_and_says_so_once()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New };
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Install, updater);
        using var updates = Updates(h);

        await h.Services.ClaudeUpdates!.CheckNowAsync();
        await TabTestHarness.Eventually(() => h.Services.ClaudeUpdates.LastAutomaticInstall is { IsCompleted: true }, "the update to install itself");

        Assert.Single(updater.Updates);
        Assert.Equal(New, h.Services.InstalledClaudeVersion);
        Assert.False(updates.HasBadge);
        // Not "is ready, update it" first: only that it's installed.
        var shown = Assert.Single(h.Notifier.Shown);
        Assert.Equal("Claude Code 2.1.290 is installed", shown.Title);

        await h.Services.ClaudeUpdates.CheckNowAsync();
        Assert.Single(h.Notifier.Shown);
    }

    [Fact]
    public async Task Installing_automatically_waits_for_the_next_launch_where_WinGet_cant_replace_a_running_program()
    {
        var updater = new FakeClaudeUpdater(Old) { Kind = AgentUpdateKind.WinGet, Available = New };
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Install, updater);
        using var updates = Updates(h);
        await h.OpenTabAsync();

        await h.Services.ClaudeUpdates!.CheckNowAsync();
        await TabTestHarness.Eventually(() => h.Services.ClaudeUpdates.IsUpdateScheduled, "the update to wait for the next launch");

        Assert.Empty(updater.Updates);
        Assert.True(h.Services.State.Agents.Get<AgentState>(AgentKinds.ClaudeCode).UpdateOnNextLaunch);
        Assert.True(updates.IsUpdateScheduled);
    }

    [Fact]
    public async Task An_update_that_failed_by_itself_isnt_tried_by_itself_again()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New, UpdateFails = true };
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Install, updater);
        using var updates = Updates(h);

        await h.Services.ClaudeUpdates!.CheckNowAsync();
        await TabTestHarness.Eventually(() => h.Services.ClaudeUpdates.LastAutomaticInstall is { IsCompleted: true }, "the update to fail");
        await h.Services.ClaudeUpdates.CheckNowAsync();

        Assert.Single(updater.Updates);
        Assert.Equal(New, h.Services.ClaudeUpdates.AutomaticFailedVersion);
        // Still offered, and announced, for the user to try.
        Assert.True(updates.HasBadge);
        Assert.True(updates.CanUpdateNow);
        Assert.Contains("Failed to install native update", updates.ResultText);
    }

    [Fact]
    public async Task Telling_only_installs_nothing_by_itself()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);

        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.Null(h.Services.ClaudeUpdates.LastAutomaticInstall);
        Assert.Empty(updater.Updates);
        Assert.True(updates.HasBadge);
        Assert.Equal("Claude Code 2.1.290 is ready", Assert.Single(h.Notifier.Shown).Title);
    }

    [Fact]
    public async Task Another_agent_found_gets_update_checks_and_a_badge_of_its_own()
    {
        await using var h = new TabTestHarness();
        var codexUpdater = new FakeClaudeUpdater(new Version(0, 170, 0)) { Available = new Version(0, 179, 0) };
        h.Services.UpdaterFactory = (agent, _) => agent.Kind == CodexAgent.KindName ? codexUpdater : null;
        AgentUpdateService? added = null;
        h.Services.AgentUpdatesAdded += updates => added = updates;
        var codex = h.Services.Agents.Codex();

        codex.UseInstall(new CodexInstall("codex", new Version(0, 170, 0)));
        codex.UseSessionFactory(h.CodexFactory);

        Assert.NotNull(added);
        Assert.Same(added, h.Services.UpdatesFor(CodexAgent.Instance));
        Assert.Null(h.Services.ClaudeUpdates);
        using var updates = new AgentUpdateViewModel(h.Services, added, () => h.Shell.RunningVersionsOf(CodexAgent.Instance));
        await added.CheckNowAsync();

        Assert.Equal("Codex 0.179.0 is ready", updates.BadgeText);
        Assert.StartsWith("Codex 0.179.0 is out. You have 0.170.0.", updates.DetailText);
        Assert.Equal("What's new in Codex", updates.ChangelogText);
        await updates.OpenChangelogCommand.ExecuteAsync(null);
        Assert.Equal(["https://github.com/openai/codex/releases"], h.Platform.OpenedUrls);
        // Codex's own, apart from Claude Code's.
        Assert.Equal("0.179.0", h.Services.State.Agents.Get<AgentState>(CodexAgent.KindName).NotifiedUpdate);
    }

    [Fact]
    public async Task Found_again_at_the_same_program_keeps_its_checks()
    {
        var updater = new FakeClaudeUpdater(Old);
        await using var h = new TabTestHarness(updater: updater);
        var first = h.Services.ClaudeUpdates;

        h.Services.UseInstall(new ClaudeInstall("claude", New));

        Assert.Same(first, h.Services.ClaudeUpdates);
        Assert.Equal(New, h.Services.InstalledClaudeVersion);
    }

    private static AgentUpdateViewModel Updates(TabTestHarness h)
    {
        var viewModel = new AgentUpdateViewModel(h.Services, h.Services.ClaudeUpdates!, () => h.Shell.RunningVersionsOf(ClaudeCodeAgent.Instance));
        h.Shell.RunningVersionsChanged += viewModel.Refresh;
        return viewModel;
    }
}
