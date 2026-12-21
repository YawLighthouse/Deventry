using Deventry.Core.Protocol;

namespace Deventry.Core.Sessions;

/// <summary>
/// An agent's process ended while a request was waiting for it: Claude Code's, or another agent's, whose sessions fail
/// their requests with it too, with the process's exit (CLAUDE.md, "Claude Code integration").
/// </summary>
public sealed class ClaudeSessionExitedException(TransportExit exit, StartupFailure? startupFailure = null)
    : Exception(startupFailure?.Summary ?? $"Claude Code exited (code {exit.ExitCode?.ToString() ?? "unknown"}).")
{
    public TransportExit Exit { get; } = exit;

    /// <summary>Why Claude Code refused to start, when it said (DESIGN.md §4, "Why it couldn't start").</summary>
    public StartupFailure? StartupFailure { get; } = startupFailure;
}
