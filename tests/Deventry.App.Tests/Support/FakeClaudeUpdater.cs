using Deventry.Agents.ClaudeCode;
using Deventry.Core.Agents;
using Deventry.Core.Processes;

namespace Deventry.App.Tests.Support;

/// <summary>Plays Claude Code's installation for update tests (DESIGN.md §12): what checks find and what updating does.</summary>
internal sealed class FakeClaudeUpdater(Version installed) : IAgentUpdates
{
    public Version Installed { get; set; } = installed;

    /// <summary>What the package manager or the release feed has, if newer.</summary>
    public Version? Available { get; set; }

    /// <summary>Whether a check learns the newest version; false is a check that can't say, as when the feed can't be reached.</summary>
    public bool KnowsLatest { get; set; } = true;

    public ClaudeUpdateKind Kind { get; set; } = ClaudeUpdateKind.SelfUpdate;

    /// <summary>How a self-updating install was installed, in words.</summary>
    public string Method { get; set; } = "Native installer";

    public int Checks { get; private set; }

    public List<AgentUpdatePlan> Updates { get; } = [];

    /// <summary>What an update prints and whether it works.</summary>
    public string[] UpdateOutput { get; set; } = ["Current version: 2.1.284", "Successfully updated from 2.1.284 to version 2.1.290"];

    public bool UpdateFails { get; set; }

    /// <summary>The update finds nothing newer on the install's channel, though the check named a newer version.</summary>
    public bool UpdateIsUpToDate { get; set; }

    public string? ChangelogUrl => ClaudeUpdater.Changelog;

    public AgentUpdatePlan Plan => Kind switch
    {
        ClaudeUpdateKind.Homebrew => new AgentUpdatePlan("Homebrew (claude-code)", new ProcessStartSpec("brew", ["upgrade", "claude-code"])),
        ClaudeUpdateKind.WinGet => new AgentUpdatePlan("WinGet", new ProcessStartSpec("winget.exe", ["upgrade", "--id", "Anthropic.ClaudeCode"])) { NeedsAgentStopped = true },
        ClaudeUpdateKind.Manual => new AgentUpdatePlan("apt", ManualCommand: "sudo apt update && sudo apt upgrade claude-code"),
        ClaudeUpdateKind.None => new AgentUpdatePlan("Native installer", Note: "Updates are turned off on this machine (DISABLE_UPDATES)."),
        _ => new AgentUpdatePlan(Method, new ProcessStartSpec("claude", ["update"])),
    };

    public Task<AgentUpdateCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        Checks++;
        var latest = Available is { } a && a > Installed ? a : KnowsLatest ? Installed : null;
        return Task.FromResult(new AgentUpdateCheck(Installed, Plan, latest, DateTimeOffset.Parse("2026-09-28T12:00:00Z"))
        {
            Details = ["Auto-updates: enabled · channel: latest"],
            Warnings = [new AgentUpdateWarning("Something is off", "Run claude install")],
        });
    }

    public Task<AgentUpdateResult> UpdateAsync(AgentUpdatePlan plan, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        Updates.Add(plan);
        foreach (var line in UpdateOutput)
        {
            onOutput?.Invoke(line);
        }
        if (UpdateFails)
        {
            return Task.FromResult(new AgentUpdateResult(false, Installed, "'claude update' failed (exit code 1). Error: Failed to install native update"));
        }
        if (UpdateIsUpToDate)
        {
            return Task.FromResult(new AgentUpdateResult(true, Installed, $"Claude Code {Installed} is installed."));
        }
        Installed = Available ?? Installed;
        Available = null;
        return Task.FromResult(new AgentUpdateResult(true, Installed, $"Claude Code {Installed} is installed."));
    }
}