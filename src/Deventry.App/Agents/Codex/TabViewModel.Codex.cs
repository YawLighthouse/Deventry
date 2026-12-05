using Deventry.Agents.Codex;
using Deventry.App.Agents;
using Deventry.App.Conversation;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

/// <summary>
/// Codex's part of a tab's start (DESIGN.md §18, "Codex, a second agent"), which is one for every agent
/// (<c>TabViewModel.Start.cs</c>): Deventry's hook for Perforce, the point a rewind or branch goes back to, and once its
/// thread has started, its account, its session file, its sandbox and trusting the hook.
/// </summary>
public partial class TabViewModel
{
    public bool IsCodex => Agent.Kind == CodexAgent.KindName;

    /// <summary>Deventry's hook command this start gave Codex; null for none.</summary>
    private string? _codexHook;

    /// <summary>The launch, with Deventry's hook for Perforce and the point a copy goes back to (DESIGN.md §18, "Rewind and branch").</summary>
    internal async Task<AgentLaunch> CodexLaunchAsync(AgentLaunch launch, AgentStart start)
    {
        // Deventry's hook, which checks files out of Perforce before Codex's patches (DESIGN.md §18, "Perforce").
        var hook = _codexHook = await PerforceHookCommandAsync();
        return launch with
        {
            // Up to the point a rewind or branch goes back to.
            ResumeAt = start.Fork ? State.ResumeAt : null,
            // Codex starts each model at its own effort: only the tab's own choice is passed.
            Effort = State.Overrides.Effort,
            Extensions = hook is null ? launch.Extensions : [.. launch.Extensions, new CodexHookCommand(hook)],
        };
    }

    /// <summary>
    /// Once its thread has started: whose account it runs under, for the header (DESIGN.md §18), its session file, which
    /// the library copies, whether its sandbox is ready, and trusting Deventry's hook.
    /// </summary>
    internal Task CodexStartedAsync(IAgentSession started)
    {
        var session = (CodexSession)started;
        // The effort Codex started the model at, when the tab chose none.
        Effort = session.Effort ?? State.Overrides.Effort;
        if (session.Initialization?.Account is { } account)
        {
            _services.Agents.Codex().ReportAccount(account);
        }
        // Its session file is what the library copies (DESIGN.md §18, "The session library").
        State.TranscriptPath = session.ThreadPath ?? State.TranscriptPath;
        if (!session.SandboxReady)
        {
            // DESIGN.md §18, "Codex's sandbox": none of Codex's Windows sandboxes could be used.
            _conversation.AddNote("Codex's Windows sandbox isn't ready, so Codex asks before each command and edit. Choose one in Codex's own configuration (windows.sandbox) to let it work on its own.", NoteKind.Warning);
        }
        if (_codexHook is { } hook)
        {
            _ = AskToTrustHookAsync(session, hook);
        }
        return Task.CompletedTask;
    }

    /// <summary>The user said not to trust Deventry's hook, so the tab doesn't ask again until it's opened again.</summary>
    private bool _hookTrustDeclined;

    /// <summary>
    /// Deventry's hook command, when the tab's Codex should have it: Settings → Perforce checks files out before changes,
    /// the folder is in a workspace, and Deventry's own path can go in a command. Null otherwise.
    /// </summary>
    private async Task<string?> PerforceHookCommandAsync()
    {
        if (!_services.Settings.Perforce.CheckOutBeforeChanges || _services.Accounts.HelperExecutable is not { } executable
            || !Core.Accounts.ApiKeyHelper.IsSafePath(executable))
        {
            return null;
        }
        try
        {
            return await _services.Perforce.Files.WorkspaceForAsync(Folder, _closing.Token) is null ? null : CodexHooks.Command(executable);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Codex runs a hook only once the user has trusted it, as its own <c>/hooks</c> asks: while Deventry's isn't, the
    /// tab asks, saying what it runs, and writes the trust once they say yes (DESIGN.md §18, "Trusting Deventry's hook").
    /// </summary>
    private async Task AskToTrustHookAsync(CodexSession session, string command)
    {
        CodexHookState? hook;
        try
        {
            hook = await session.FindHookAsync(Folder, command, _closing.Token);
        }
        catch (Exception ex) when (ex is CodexRequestException or TimeoutException or OperationCanceledException or IOException)
        {
            return;
        }
        if (hook is null || hook.IsTrusted || _hookTrustDeclined || _closing.IsCancellationRequested)
        {
            return;
        }
        _services.Dispatcher.Post(() => _shell.Confirm(
            "Let Codex check files out of Perforce?",
            $"This folder is in a Perforce workspace, where files are read-only until they're checked out. Deventry can check them out before each of Codex's edits, through a hook that runs {command}. "
                + "Codex runs a hook only once you've trusted it: trusting it writes its hash to Codex's configuration (config.toml), as Codex's own /hooks does. A new version of Deventry asks again.",
            "Trust Deventry's hook",
            () => TrustHookAsync(session, hook),
            "Not now",
            () =>
            {
                _hookTrustDeclined = true;
                _conversation.AddNote("Codex's edits won't check files out of Perforce first: Deventry's hook isn't trusted.", NoteKind.Warning);
                return Task.CompletedTask;
            }));
    }

    private async Task TrustHookAsync(CodexSession session, CodexHookState hook)
    {
        try
        {
            await session.TrustHookAsync(hook, _closing.Token);
            _conversation.AddNote("Codex checks files out of Perforce before it changes them now.");
        }
        catch (Exception ex) when (ex is CodexRequestException or TimeoutException or IOException)
        {
            _conversation.AddNote($"Couldn't trust Deventry's hook in Codex's configuration: {ex.Message}", NoteKind.Warning);
        }
    }
}
