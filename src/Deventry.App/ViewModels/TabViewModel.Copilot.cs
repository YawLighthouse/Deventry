using Deventry.App.Conversation;
using Deventry.Core.Auth;
using Deventry.Core.Copilot;
using Deventry.Core.Processes;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>Starts the tab's GitHub Copilot CLI ACP session.</summary>
public partial class TabViewModel
{
    private bool _copilotConfigurationReviewed;
    private bool _copilotRenameExplicitlyRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReviewingCopilotConfiguration))]
    public partial IReadOnlyList<TrustRow>? CopilotConfigurationRows { get; private set; }

    public bool IsReviewingCopilotConfiguration => CopilotConfigurationRows is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAskingCopilotAccount))]
    public partial string? CopilotAccountWarningText { get; private set; }

    public bool IsAskingCopilotAccount => CopilotAccountWarningText is not null;

    private string? _copilotAccountToConfirm;

    [RelayCommand]
    private async Task StartWithCopilotConfigurationAsync()
    {
        _copilotConfigurationReviewed = true;
        CopilotConfigurationRows = null;
        Status = TabStatus.NotStarted;
        await StartAndSendHeldAsync();
    }

    [RelayCommand]
    private void CancelCopilotConfiguration()
    {
        CopilotConfigurationRows = null;
        TakeBackHeldForAccount();
        Status = TabStatus.NotStarted;
    }

    [RelayCommand]
    private async Task ContinueWithCopilotAccountAsync()
    {
        if (State.SessionId is { } sessionId && _copilotAccountToConfirm is { } account)
        {
            State.ConfirmedCopilotAccount = $"{sessionId}|{account}";
            _services.SaveState();
        }
        CopilotAccountWarningText = null;
        _copilotAccountToConfirm = null;
        Status = TabStatus.NotStarted;
        await StartAndSendHeldAsync();
    }

    [RelayCommand]
    private void CancelCopilotAccount()
    {
        CopilotAccountWarningText = null;
        _copilotAccountToConfirm = null;
        TakeBackHeldForAccount();
        Status = TabStatus.NotStarted;
    }

    private async Task StartCopilotAsync()
    {
        SetSyncToLibrary(false);
        if (_services.CopilotSessions is not { } sessions)
        {
            ErrorMessage = "GitHub Copilot CLI isn't set up";
            Status = TabStatus.Error;
            _conversation.AddNote("Deventry hasn't found GitHub Copilot CLI. Install it, or point Deventry at it, in Settings → Agents → GitHub Copilot; then restart the tab.", NoteKind.Error);
            return;
        }
        if (!Directory.Exists(Folder))
        {
            MarkFolderMissing();
            return;
        }

        ErrorMessage = null;
        Status = TabStatus.Starting;
        var settings = _services.Settings.Copilot;
        var resume = State.SessionId;
        var requestedMode = State.Overrides.PermissionMode ?? (resume is null ? CopilotModes.Normalize(settings.DefaultMode) : null);
        ExpectedPermissionMode = requestedMode;
        try
        {
            if (resume is not null && await AskCopilotAccountAsync(resume, settings))
            {
                return;
            }
            if (!_copilotConfigurationReviewed && await AskCopilotConfigurationAsync())
            {
                return;
            }
            _copilotConfigurationReviewed = false;
            var notes = WithSubagentNote(await Perforce.WithPerforceAsync(
                await ProjectTools.WithNoteAsync(new ClaudeLaunchOptions { WorkingDirectory = Folder }))).AppendSystemPrompt ?? "";
            var instructionsDirectory = await CopilotInstructions.WriteAsync(_services.Paths.DataDirectory, Id, notes, _closing.Token);
            var environment = await _services.UserEnvironment.GetAsync(_closing.Token) ?? UserEnvironment.Snapshot();
            var customInstructionDirectories = environment.GetValueOrDefault("COPILOT_CUSTOM_INSTRUCTIONS_DIRS");
            var copilotInstructionsDirectories = customInstructionDirectories is { Length: > 0 }
                ? $"{customInstructionDirectories},{instructionsDirectory}"
                : instructionsDirectory;
            var start = new CopilotStartOptions
            {
                WorkingDirectory = Folder,
                Resume = resume,
                Model = State.Overrides.Model ?? (resume is null ? settings.DefaultModel : null),
                Effort = State.Overrides.Effort ?? (resume is null && State.Overrides.Model is null ? settings.DefaultEffort : null),
                Mode = requestedMode,
                ClientVersion = _services.AppVersion.ToString(),
            };
            var environmentOverrides = new Dictionary<string, string?> { ["COPILOT_CUSTOM_INSTRUCTIONS_DIRS"] = copilotInstructionsDirectories };
            var host = CopilotAccountTypes.Host(settings);
            if (settings.AccountType == CopilotAccountTypes.Enterprise && host is null)
            {
                throw new InvalidOperationException("Settings → GitHub Copilot needs your GitHub Enterprise host.");
            }
            CopilotAccountTypes.Apply(environmentOverrides, host);
            var options = new CopilotLaunchOptions
            {
                Start = start,
                EnvironmentOverrides = environmentOverrides,
                AutoTier = resume is null && start.Model is null or "auto" ? settings.DefaultAutoTier : null,
                ProtocolLogPath = _services.ProtocolLogPath(FolderName),
            };
            _closing.Token.ThrowIfCancellationRequested();
            var session = await sessions.StartAsync(options, _closing.Token);
            if (_closing.IsCancellationRequested)
            {
                await session.DisposeAsync();
                return;
            }
            session.ShowsElicitations = true;
            var copilotSessionId = session.SessionId ?? throw new InvalidDataException("GitHub Copilot's ACP response didn't include a session id.");
            _session = session;
            _appliedState = SessionState.Starting;
            _sentSinceStart = false;
            if (resume is null)
            {
                State.CopilotAccountLogin = null;
                State.CopilotAccountHost = null;
                State.ConfirmedCopilotAccount = null;
            }
            State.SessionId = copilotSessionId;
            State.SessionStartedAt ??= _services.Time.GetUtcNow();
            _services.RememberModels(Agent, session.Initialization?.Models);
            Tasks.Clear();
            ProcessMonitor.AttachTree(session);
            PermissionMode = session.PermissionMode;
            _modelId = session.Model;
            ModelName = ModelDisplayName(_modelId ?? settings.DefaultModel) ?? CurrentModelInfo?.DisplayName;
            OnPropertyChanged(nameof(Models));
            OnPropertyChanged(nameof(EffortLevels));
            OnPropertyChanged(nameof(PermissionModeChoices));
            OnPropertyChanged(nameof(IsAutoModeAvailable));
            if (resume is not null)
            {
                var earlier = session.TakeHistory();
                if (!_restoredTranscript)
                {
                    _restoredTranscript = true;
                    using var deferred = Items.DeferNotifications();
                    ReplayTranscriptItems(earlier);
                    ChangedFiles.ChangesRead();
                    if (earlier.Count > 0)
                    {
                        _titleRequested = true;
                        _conversation.AddNote("Resumed.");
                    }
                    else
                    {
                        _conversation.AddNote("Copilot loaded this session but returned no earlier messages.", NoteKind.Warning);
                    }
                }
            }
            Status = TabStatus.Idle;
            _pump = PumpAsync(session);
            _contextRefresh = Context.RefreshUsageAsync(session);
            if (resume is null && State.UserName is not null && settings.RenameSessions)
            {
                _copilotRenameExplicitlyRequested = true;
            }
            SyncClaudeName();
            if (resume is null)
            {
                RememberCopilotAccount(copilotSessionId, host);
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Couldn't start GitHub Copilot: {ex.Message}";
            Status = TabStatus.Error;
            _conversation.AddNote($"Couldn't start GitHub Copilot: {ex.Message}", NoteKind.Error);
            NotifyProcessError($"Couldn't start GitHub Copilot: {ex.Message}");
        }
    }

    private async Task<bool> AskCopilotConfigurationAsync()
    {
        var found = await Task.Run(() => CopilotProjectConfiguration.Review(Folder), _closing.Token);
        if (found.Count == 0)
        {
            return false;
        }
        CopilotConfigurationRows = [.. found.Select(item => new TrustRow(item.Kind, item.Text, item.File))];
        Status = TabStatus.NeedsInput;
        return true;
    }

    private async Task<bool> AskCopilotAccountAsync(string sessionId, CopilotSettings settings)
    {
        if (State.CopilotAccountLogin is null && State.CopilotAccountHost is null
            || _services.CopilotAuth is not { } auth)
        {
            return false;
        }
        var expectedHost = State.CopilotAccountHost;
        var expectedLogin = State.CopilotAccountLogin;
        try
        {
            var current = await Task.Run(
                () => auth.GetAccountAsync(Folder, includeModels: false, CopilotAccountTypes.Host(settings), _closing.Token), _closing.Token);
            if (!current.SignedIn)
            {
                return false;
            }
            var currentHost = current.Host ?? CopilotAccountTypes.Host(settings);
            if (!CopilotAccountDiffers(expectedLogin, expectedHost, current.Login, currentHost))
            {
                return false;
            }
            var key = CopilotAccountKey(current.Login, currentHost);
            if (State.ConfirmedCopilotAccount == $"{sessionId}|{key}")
            {
                return false;
            }
            _copilotAccountToConfirm = key;
            CopilotAccountWarningText = $"This Copilot session started as {AccountLabel(expectedLogin, expectedHost)}. "
                + $"You're now signed in as {AccountLabel(current.Login, currentHost)}. Continuing sends the entire earlier conversation "
                + "to this account and its organization.";
            Status = TabStatus.NeedsInput;
            return true;
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            _conversation.AddNote($"Couldn't verify the Copilot account before resuming: {ex.Message}", NoteKind.Error);
            return false;
        }
    }

    private static bool CopilotAccountDiffers(string? oldLogin, string? oldHost, string? newLogin, string? newHost)
    {
        var normalizedOldHost = NormalizeCopilotHost(oldHost);
        var normalizedNewHost = NormalizeCopilotHost(newHost);
        if (normalizedOldHost is not null && normalizedNewHost is not null
            && !string.Equals(normalizedOldHost, normalizedNewHost, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return oldLogin is { Length: > 0 } && newLogin is { Length: > 0 }
            && !string.Equals(oldLogin, newLogin, StringComparison.OrdinalIgnoreCase);
    }

    private static string CopilotAccountKey(string? login, string? host) =>
        $"{NormalizeCopilotHost(host) ?? ""}|{login?.Trim().ToLowerInvariant() ?? ""}";

    private static string? NormalizeCopilotHost(string? host) =>
        Uri.TryCreate(host, UriKind.Absolute, out var uri) ? uri.Host : host?.Trim().TrimEnd('/').ToLowerInvariant();

    private static string AccountLabel(string? login, string? host) =>
        $"{(string.IsNullOrWhiteSpace(login) ? "an unknown GitHub account" : login)}{(NormalizeCopilotHost(host) is { } domain && domain != "github.com" ? $" on {domain}" : "")}";

    private void RememberCopilotAccount(string sessionId, string? host)
    {
        if (_services.CopilotAuth is not { } auth)
        {
            return;
        }
        _ = RememberCopilotAccountAsync(auth, sessionId, host);
    }

    private async Task RememberCopilotAccountAsync(CopilotAuth auth, string sessionId, string? host)
    {
        try
        {
            var account = await Task.Run(() => auth.GetAccountAsync(Folder, includeModels: false, host, _closing.Token), _closing.Token);
            if (!account.SignedIn || account.Login is null && account.Host is null)
            {
                return;
            }
            _services.Dispatcher.Post(() =>
            {
                if (State.SessionId != sessionId || _closing.IsCancellationRequested)
                {
                    return;
                }
                State.CopilotAccountLogin = account.Login;
                State.CopilotAccountHost = account.Host ?? host;
                _services.SaveState();
            });
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            _services.Dispatcher.Post(() =>
            {
                if (State.SessionId == sessionId && !_closing.IsCancellationRequested)
                {
                    _conversation.AddNote($"Couldn't record the signed-in Copilot account for future resume checks: {ex.Message}", NoteKind.Error);
                }
            });
        }
    }
}
