using Deventry.App.Conversation;
using Deventry.Core;
using Deventry.Core.Agents;
using Deventry.Core.Sessions;

namespace Deventry.App.ViewModels;

public sealed partial class TabViewModel
{
    // The first choice before a pending restart, so changing one's mind or a failed start can put it back.
    private (string? Model, string? Effort)? _beforeEffortRestart;

    private async Task ChooseLaunchEffortAsync(ModelInfo model, string? level)
    {
        var kind = EffortKindName.ToLowerInvariant();
        // The level it's on already: nothing to change, but a change still waiting is called off.
        if (level == Effort)
        {
            if (_beforeEffortRestart is { } before)
            {
                RestoreEffortChoice(before);
                _conversation.AddNote($"Cancelled the pending {kind} change.");
            }
            return;
        }
        if (level is null)
        {
            if (State.SessionId is not null)
            {
                _conversation.AddNote($"{AgentShortName} keeps this conversation's {kind} when it resumes. To use the default {kind}, choose {DefaultEffortLabel} in Settings and start a new tab.", NoteKind.Warning);
                return;
            }
            State.Overrides.Effort = null;
            ShowStartingModel();
            OnPropertyChanged(nameof(HasOverrides));
            _services.SaveState();
            return;
        }
        if (!model.SupportedEffortLevels.Contains(level))
        {
            _conversation.AddNote($"{model.DisplayName} doesn't offer the {level} {kind}.", NoteKind.Error);
            return;
        }
        if (_beforeEffortRestart is not null && level == State.Overrides.Effort)
        {
            return;
        }
        if (_session is not null)
        {
            _beforeEffortRestart ??= (State.Overrides.Model, State.Overrides.Effort);
        }
        // A resumed tab may be on a different model from the one Settings now starts new tabs on.
        State.Overrides.Model = model.Value;
        State.Overrides.Effort = level;
        OnPropertyChanged(nameof(HasOverrides));
        _services.SaveState();
        if (_session is null)
        {
            ShowStartingModel();
            return;
        }
        if (WaitForEffortRestart)
        {
            _conversation.AddNote($"{AgentShortName} will restart at the {Formats.Capitalize(level)} {kind} after the current and queued turns finish.");
            return;
        }
        await RestartForEffortAsync(_session);
    }

    private bool WaitForEffortRestart => IsInTurn || IsWorking || Items.OfType<UserMessageItem>().Any(m => m.IsQueued);

    private void RestoreEffortChoice((string? Model, string? Effort) before)
    {
        _beforeEffortRestart = null;
        (State.Overrides.Model, State.Overrides.Effort) = before;
        OnPropertyChanged(nameof(HasOverrides));
        _services.SaveState();
    }

    private async Task RestartForEffortAsync(IAgentSession session)
    {
        // A queued turn may have started since TurnCompleted posted this work.
        if (_beforeEffortRestart is not { } before || session != _session || _closing.IsCancellationRequested || WaitForEffortRestart)
        {
            return;
        }
        if (session.PermissionMode is not { } mode || State.SessionId is null || session.Model != State.Overrides.Model)
        {
            RestoreEffortChoice(before);
            _conversation.AddNote($"Couldn't change the {EffortKindName.ToLowerInvariant()} without losing the session, model or permission mode.", NoteKind.Error);
            return;
        }
        _beforeEffortRestart = null;
        var unread = IsUnread;
        ExpectedPermissionMode = mode;
        Status = TabStatus.Starting;
        // A send during shutdown must wait for the same start, not launch a second process.
        _starting = RestartAsync();
        await WaitForStartAsync(_starting);

        async Task RestartAsync()
        {
            try
            {
                await StopSessionAsync(interruptTurn: false);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                RestoreEffortChoice(before);
                ErrorMessage = $"Couldn't stop {Agent.Name} to change the {EffortKindName.ToLowerInvariant()}: {ex.Message}";
                Status = TabStatus.Error;
                _conversation.AddNote(ErrorMessage, NoteKind.Error);
                return;
            }
            ForgetPromptCache();
            await StartAsync(mode);
            if (_session is null || Status == TabStatus.Error)
            {
                RestoreEffortChoice(before);
                return;
            }
            // Keeping this session's mode doesn't change the next ordinary start's default.
            ShowStartingMode();
            if (unread && !IsShown && Status == TabStatus.Idle)
            {
                Status = TabStatus.Unread;
            }
            _conversation.AddNote($"Started {Agent.Name} again at the {EffortLevelName} {EffortKindName.ToLowerInvariant()}.");
        }
    }
}
