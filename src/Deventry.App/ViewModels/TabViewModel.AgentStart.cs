using Deventry.App.Conversation;
using Deventry.Core.Agents;
using Deventry.Core.Sessions;

namespace Deventry.App.ViewModels;

/// <summary>
/// A tab's start through the contracts alone (DESIGN.md §13, "Agents as plugins"): for an agent whose App half has no
/// start of its own, as GitHub Copilot's hasn't. It starts the agent's session with the launch every tab says, and shows a
/// resumed session's earlier conversation, which the agent hands back itself (<see cref="IReplaysConversation"/>).
/// </summary>
public partial class TabViewModel
{
    /// <summary>Starts the tab's session through its agent's runtime, as Claude Code's and Codex's starts do with their own steps.</summary>
    internal async Task StartAgentAsync()
    {
        if (_services.Agents.For(Agent).Sessions is not { } sessions)
        {
            ShowAgentNotFound();
            return;
        }
        _restartForExtraFolders = false;
        _restartForAccount = false;
        if (!Directory.Exists(Folder))
        {
            MarkFolderMissing();
            return;
        }
        if (!OffersSessionLibrary && State.SyncToLibrary)
        {
            // Its sessions stay on this machine (DESIGN.md §9).
            State.SyncToLibrary = false;
            OnPropertyChanged(nameof(SyncToLibrary));
        }
        ErrorMessage = null;
        Status = TabStatus.Starting;
        var settings = Agent.SettingsIn(_services.Settings.Agents);
        var resume = State.SessionId;
        try
        {
            var mode = Agent.Modes.Normalize?.Invoke(State.Overrides.PermissionMode ?? settings.NewTabs.Mode) ?? State.Overrides.PermissionMode ?? settings.NewTabs.Mode;
            ExpectedPermissionMode = mode;
            // The same notes Claude Code's system prompt gets: the project's, the Perforce workspace's and the subagents'.
            var launch = WithTabGates(WithSubagentNote(await Perforce.WithPerforceAsync(await ProjectTools.WithNoteAsync(new AgentLaunch
            {
                WorkingDirectory = Folder,
                Resume = resume,
                Model = State.Overrides.Model ?? settings.NewTabs.Model,
                Effort = State.Overrides.Effort ?? settings.NewTabs.Effort,
                Mode = mode,
                ExtraFolders = State.ExtraFolders,
                ClientVersion = _services.AppVersion.ToString(),
                ProtocolLogPath = _services.ProtocolLogPath(FolderName),
            }))));
            _closing.Token.ThrowIfCancellationRequested();
            var session = await sessions.StartAsync(launch, _closing.Token);
            if (_closing.IsCancellationRequested)
            {
                await session.DisposeAsync();
                return;
            }
            _session = session;
            _services.RememberModels(Agent, session.Initialization?.Models);
            _appliedState = SessionState.Starting;
            _sentSinceStart = false;
            State.SessionId = session.SessionId;
            State.SessionStartedAt ??= _services.Time.GetUtcNow();
            Tasks.Clear();
            ProcessMonitor.AttachTree(session);
            Effort = State.Overrides.Effort;
            PermissionMode = session.PermissionMode;
            _modelId = session.Model;
            ModelName = ModelDisplayName(_modelId) ?? CurrentModelInfo?.DisplayName;
            OnPropertyChanged(nameof(Models));
            OnPropertyChanged(nameof(EffortLevels));
            OnPropertyChanged(nameof(PermissionModeChoices));
            if (resume is not null && !_restoredTranscript && session is IReplaysConversation replays)
            {
                // Before the session's own events, which wait for the pump.
                _restoredTranscript = true;
                await ReplayTurnsAsync(replays, "Resumed.");
            }
            Status = TabStatus.Idle;
            _pump = PumpAsync(session);
            _contextRefresh = Context.RefreshUsageAsync(session);
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            // Closed: the start's process, if there was one, is stopped already.
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Couldn't start {Agent.Name}: {ex.Message}";
            Status = TabStatus.Error;
            _conversation.AddNote($"Couldn't start {Agent.Name}: {ex.Message}", NoteKind.Error);
            NotifyProcessError($"Couldn't start {Agent.Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// The tab's agent wasn't found, so its session can't start: Deventry can open on another agent without it (DESIGN.md
    /// §11, "The start screen").
    /// </summary>
    internal void ShowAgentNotFound()
    {
        ErrorMessage = $"{Agent.Name} isn't set up";
        Status = TabStatus.Error;
        _conversation.AddNote($"Deventry hasn't found {Agent.Name}. Point Deventry at it in Settings → Agents → {Agent.Name}; then restart the tab.", NoteKind.Error);
    }

    /// <summary>
    /// A resumed tab's earlier conversation, which its agent keeps and hands back (DESIGN.md §9, "History"), shown as a
    /// Claude Code tab's transcript is (<see cref="RestoreTranscriptAsync"/>).
    /// </summary>
    /// <param name="note">What the tab says under it: resumed, picked up from another machine, or opened as a copy.</param>
    private async Task ReplayTurnsAsync(IReplaysConversation session, string note)
    {
        IReadOnlyList<(SessionEvent Event, DateTimeOffset? Time)> turns;
        try
        {
            turns = await session.ReadTurnsAsync(_closing.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _conversation.AddNote($"Couldn't read the earlier conversation: {ex.Message}", NoteKind.Warning);
            return;
        }
        Agents.IsReplaying = true;
        var todoListClosed = State.TodoListClosed;
        var recallPrompts = _recall.Count == 0;
        using (Items.DeferNotifications())
        {
            foreach (var (sessionEvent, time) in turns)
            {
                if (sessionEvent is PromptReplayed { Message: var prompt })
                {
                    var text = prompt.PromptText ?? "";
                    _conversation.ReplayUserMessage(text, [], time, prompt.Uuid);
                    if (recallPrompts)
                    {
                        _recall.Add(text);
                    }
                    continue;
                }
                _conversation.Replay(sessionEvent, time);
                ChangedFiles.Record(sessionEvent, live: false, time);
            }
        }
        RestoreChosenPlan();
        RestoreTodoListClosed(todoListClosed);
        ChangedFiles.ChangesRead();
        if (turns.Count > 0)
        {
            _titleRequested = true;
            _conversation.AddNote(note);
        }
    }
}
