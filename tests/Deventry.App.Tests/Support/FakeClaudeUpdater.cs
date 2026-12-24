using Deventry.Core.Agents;
using Deventry.Core.Processes;

namespace Deventry.App.Tests.Support;

/// <summary>Plays an agent's installation for update tests (DESIGN.md §12): what checks find and what updating does.</summary>
internal sealed class FakeClaudeUpdater(Version installed) : IAgentUpdater
{
    public Version Installed { get; set; } = installed;

    /// <summary>What the package manager has, or npm's release tags name, if newer.</summary>
    public Version? Available { get; set; }

    public bool KnowsLatest { get; set; } = true;

    public string? CheckError { get; set; }

    public string Method { get; set; } = "Native installer";

    /// <summary>What updating installs, when the installer doesn't have <see cref="Available"/> yet.</summary>
    public Version? InstallerHas { get; set; }

    /// <summary><c>claude doctor</c>'s <c>Auto-updates:</c>.</summary>
    public string AutoUpdates { get; set; } = "enabled";

    public AgentUpdateKind Kind { get; set; } = AgentUpdateKind.SelfUpdate;

    public int Checks { get; private set; }

    public List<AgentUpdatePlan> Updates { get; } = [];

    /// <summary>What an update prints and whether it works.</summary>
    public string[] UpdateOutput { get; set; } = ["Current version: 2.1.284", "Successfully updated from 2.1.284 to version 2.1.290"];

    public bool UpdateFails { get; set; }

    /// <summary>False when the program just updated doesn't say its version yet.</summary>
    public bool SaysVersionAfterUpdate { get; set; } = true;

    public AgentUpdatePlan Plan => Kind switch
    {
        AgentUpdateKind.Homebrew => new AgentUpdatePlan(Kind, "Homebrew (claude-code)", new ProcessStartSpec("brew", ["upgrade", "claude-code"])),
        AgentUpdateKind.WinGet => new AgentUpdatePlan(Kind, "WinGet", new ProcessStartSpec("winget.exe", ["upgrade", "--id", "Anthropic.ClaudeCode"])),
        AgentUpdateKind.Manual => new AgentUpdatePlan(Kind, "apt", ManualCommand: "sudo apt update && sudo apt upgrade claude-code"),
        AgentUpdateKind.None => new AgentUpdatePlan(Kind, "Native installer", Note: "Updates are turned off on this machine (DISABLE_UPDATES)."),
        _ => new AgentUpdatePlan(Kind, Method, new ProcessStartSpec("claude", ["update"])),
    };

    public Task<AgentUpdateCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        Checks++;
        return Task.FromResult(new AgentUpdateCheck(Installed, Plan, KnowsLatest ? Available ?? Installed : null,
            DateTimeOffset.Parse("2026-09-28T12:00:00Z"), CheckError)
        {
            AutoUpdates = AutoUpdates,
            AutoUpdatesOff = !AutoUpdates.StartsWith("enabled", StringComparison.Ordinal),
            Channel = "latest",
            Warnings = [new AgentUpdateWarning("Something is off", "Run claude install")],
            WarningsFrom = "claude doctor",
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
        Installed = InstallerHas ?? Available ?? Installed;
        if (InstallerHas is null)
        {
            Available = null;
        }
        return Task.FromResult(SaysVersionAfterUpdate
            ? new AgentUpdateResult(true, Installed, $"Claude Code {Installed} is installed.")
            : new AgentUpdateResult(true, null, "The update finished."));
    }
}
