using Deventry.Agents.Codex;
using Deventry.App.Agents;
using Deventry.App.Agents.Codex;
using Deventry.App.Conversation;
using Deventry.Core.Agents;
using CommunityToolkit.Mvvm.Input;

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

    /// <summary>The Codex account the tab runs under (DESIGN.md §18, "Agents side by side", step 8); null for Default.</summary>
    public CodexAccount? CodexAccount => IsCodex ? CodexAccountsService.Of(_services).Find(State.AccountId) : null;

    /// <summary>A Codex tab's <b>Account ▸</b>: Default and each Codex account, its own ticked; null while there are none.</summary>
    public IReadOnlyList<AccountMenuItem>? CodexAccountMenu
    {
        get
        {
            var accounts = CodexAccountsService.Of(_services);
            return IsCodex && accounts.HasAccounts ? CodexAccountsMenu.Items(accounts, CodexAccount?.Id, SwitchCodexAccountCommand) : null;
        }
    }

    /// <summary>Its row's tag, while its account isn't the one its folder's new Codex tabs use.</summary>
    public AccountTag? CodexAccountTag => !IsCodex || CodexAccount?.Id == CodexAccountsService.Of(_services).ForFolder(GroupFolder)?.Id ? null
        : CodexAccount is { } account ? CodexAccountsMenu.Tag(account) : AccountTag.DefaultOf(Agent.Name);

    /// <summary>
    /// <b>Account ▸</b> on a Codex tab: it goes on under the account picked, Codex starting again in that account's home
    /// with the session's file copied in (DESIGN.md §18, "Agents side by side", step 8): now, or once a running turn ends.
    /// </summary>
    [RelayCommand]
    private async Task SwitchCodexAccountAsync(string? accountId)
    {
        var target = CodexAccountsService.Of(_services).Find(accountId);
        if (target?.Id == CodexAccount?.Id)
        {
            // The menu item ticked itself as it was clicked: reading the list again puts it back.
            OnPropertyChanged(nameof(AccountMenu));
            return;
        }
        State.AccountId = target?.Id;
        _services.SaveState();
        AccountChanged();
        if (_session is null)
        {
            return;
        }
        _conversation.AddNote($"This conversation goes on under {AccountName}: Codex reads it again in that account's own folder, and its turns from now are that account's.");
        if (IsWorking)
        {
            _restartForAccount = true;
            return;
        }
        await RestartForAccountAsync();
    }

    /// <summary>
    /// The launch, with Deventry's hook for Perforce, the point a copy goes back to (DESIGN.md §18, "Rewind and branch"),
    /// and the tab's Codex account's home, kept in step with the user's configuration, as Codex's folder.
    /// </summary>
    internal async Task<AgentLaunch> CodexLaunchAsync(AgentLaunch launch, AgentStart start)
    {
        // Deventry's hook, which checks files out of Perforce before Codex's patches (DESIGN.md §18, "Perforce").
        var hook = _codexHook = await PerforceHookCommandAsync();
        var environment = launch.Environment;
        var home = _services.Agents.Codex().Home;
        if (CodexAccount is { } account)
        {
            home = await CodexAccountsService.Of(_services).PrepareHomeAsync(account);
            environment = new Dictionary<string, string?>(launch.Environment) { ["CODEX_HOME"] = home };
        }
        // A session that moved here from another account's home, or the user's, goes on in this one: its file comes along.
        if (home is not null && start.Resume is { } resume && State.TranscriptPath is { } transcript)
        {
            var now = _services.Time.GetUtcNow();
            if (await Task.Run(() => BringSessionInto(home, resume, transcript, now)) is { } moved)
            {
                State.TranscriptPath = moved;
            }
        }
        return launch with
        {
            Environment = environment,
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
        // The header's is the user's own sign-in, not an account's (DESIGN.md §18, "Agents side by side").
        if (session.Initialization?.Account is { } account && CodexAccount is null)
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

    /// <summary>
    /// The session's file in <paramref name="home"/>, copied there from <paramref name="transcript"/> when that home doesn't
    /// have it: Codex finds a thread only in its own folder. Null when it's there already or there's nothing to copy.
    /// </summary>
    private static string? BringSessionInto(string home, string sessionId, string transcript, DateTimeOffset now)
    {
        if (CodexHistory.Find(home, sessionId) is not null || !File.Exists(transcript))
        {
            return null;
        }
        var place = CodexHistory.PlaceFor(home, sessionId, now);
        Directory.CreateDirectory(Path.GetDirectoryName(place)!);
        File.Copy(transcript, place, overwrite: false);
        return place;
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
