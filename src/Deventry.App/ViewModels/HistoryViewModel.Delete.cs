using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Core.Agents;
using Deventry.Core.Files;
using Deventry.Core.Library;

namespace Deventry.App.ViewModels;

/// <summary>
/// <b>Delete…</b> in a session's details (DESIGN.md §9, "History"): it asks first, in place, then moves the session's files
/// to the trash: its agent's on this machine (<see cref="IAgentHistory.SessionFiles"/>) and the session library's copy,
/// which every machine lists. Not while it's open in a tab here, or another machine has it open.
/// </summary>
public sealed partial class HistoryViewModel
{
    /// <summary>What <b>Delete…</b> asks before it goes ahead; null when it isn't asking.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAskingToDelete))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmDeleteCommand))]
    public partial string? DeleteQuestion { get; private set; }

    public bool IsAskingToDelete => DeleteQuestion is not null;

    /// <summary>The trash isn't there to take it: the question is whether to delete it for good.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfirmDeleteText))]
    public partial bool IsDeletePermanent { get; private set; }

    public string ConfirmDeleteText => IsDeletePermanent ? "Delete permanently" : "Delete";

    /// <summary>Why it can't be deleted, or what went wrong; null when nothing did.</summary>
    [ObservableProperty]
    public partial string? DeleteProblem { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand), nameof(ConfirmDeleteCommand))]
    public partial bool IsDeleting { get; private set; }

    /// <summary>What deleting the session asked about moves: files and folders still there.</summary>
    private (HistoryEntry Entry, IReadOnlyList<string> Paths)? _deleting;

    /// <summary>Why the selected session can't be deleted: open in a tab here. Shown as <b>Delete…</b>'s tip.</summary>
    public string DeleteTip => SelectedEntry is { GoesToItsTab: true } ? "It's open in a tab. Close its tab to delete it." : "Move it to the trash";

    private bool CanDelete() => SelectedEntry is { GoesToItsTab: false } && !IsDeleting;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        if (SelectedEntry is not { } entry)
        {
            return;
        }
        DeleteProblem = null;
        // Another machine has it open: its tab would write it back, or lose its turns.
        if (entry is { Record: not null, IsConflictCopy: false })
        {
            switch (_services.Library.CheckLease(entry.SessionId))
            {
                case LeaseStatus.HeldByOther held:
                    DeleteProblem = $"{held.Machine} has it open. Close its tab there first, then delete it.";
                    return;
                case LeaseStatus.Unreadable:
                    DeleteProblem = "The session library's note of who has it open can't be read right now. Try again in a moment.";
                    return;
            }
        }
        if (entry.LocalTranscript is { } local && _services.Agents.For(entry.AgentType).History?.IsInUse(local) == true)
        {
            DeleteProblem = $"{entry.AgentType.Name} has it open, in a terminal or another app. Close it there first, then delete it.";
            return;
        }
        var paths = PathsOf(entry);
        if (paths.Count == 0)
        {
            DeleteProblem = "Its files aren't where Deventry can delete them from.";
            return;
        }
        _deleting = (entry, paths);
        IsDeletePermanent = false;
        DeleteQuestion = $"Delete “{entry.Title}”? {WhatGoes(entry)}";
    }

    private ITrash Trash => _services.Trash;

    /// <summary>The question's middle: what goes, and what that means for the other machines.</summary>
    private string WhatGoes(HistoryEntry entry) => entry switch
    {
        { IsConflictCopy: true } => $"This conflict copy goes to {Trash.Name}; the session it came from stays.",
        { IsLocal: true, Record: not null } => $"This machine's copy and the session library's go to {Trash.Name}, so your other machines don't list it either.",
        { IsLocal: false } => $"The session library's copy goes to {Trash.Name}, so none of your machines list it.",
        _ => $"Its {entry.AgentType.Name} session goes to {Trash.Name}, and it can't be resumed.",
    };

    [RelayCommand(CanExecute = nameof(CanConfirmDelete))]
    private async Task ConfirmDeleteAsync()
    {
        if (_deleting is not { } deleting)
        {
            return;
        }
        var permanent = IsDeletePermanent;
        DeleteQuestion = null;
        IsDeleting = true;
        try
        {
            var (left, problem) = await Task.Run(() => MoveAsync(deleting.Paths, permanent));
            if (left.Count > 0 && problem is null)
            {
                // The trash isn't there for some of it: ask whether to delete that for good.
                _deleting = (deleting.Entry, left);
                IsDeletePermanent = true;
                DeleteQuestion = $"It can't go to {Trash.Name}. Delete it permanently? It can't be put back.";
                return;
            }
            _deleting = null;
            if (problem is not null)
            {
                DeleteProblem = problem;
                // Some of it may be gone: the list says what's left.
                await LoadAsync();
                return;
            }
            Remove(deleting.Entry);
        }
        finally
        {
            IsDeleting = false;
        }
    }

    private bool CanConfirmDelete() => !IsDeleting && _deleting is not null;

    [RelayCommand]
    private void CancelDelete()
    {
        _deleting = null;
        DeleteQuestion = null;
        IsDeletePermanent = false;
        DeleteProblem = null;
    }

    /// <summary>The session's files and folders: its agent's here, and the library's copy, or the conflict copy alone.</summary>
    private List<string> PathsOf(HistoryEntry entry)
    {
        var library = _services.Library.Library;
        var paths = new List<string>();
        if (entry.IsConflictCopy)
        {
            if (entry.LibraryTranscript is { } copy && AgentFolders.IsDirectlyIn(copy, library.SessionsFolder, depth: 2) && File.Exists(copy))
            {
                paths.Add(copy);
            }
            return paths;
        }
        if (entry.LocalTranscript is { } local && _services.Agents.For(entry.AgentType).History is { } history)
        {
            paths.AddRange(history.SessionFiles(local).Where(p => File.Exists(p) || Directory.Exists(p)));
        }
        if (entry.Record is not null && library.GetSessionFolder(entry.SessionId) is var folder && Directory.Exists(folder))
        {
            paths.Add(folder);
        }
        return paths;
    }

    /// <summary>
    /// Moves each to the trash, or deletes it for good when <paramref name="permanent"/>. Returns what the trash couldn't
    /// take, to ask about, and what went wrong, if anything did.
    /// </summary>
    private async Task<(IReadOnlyList<string> Left, string? Problem)> MoveAsync(IReadOnlyList<string> paths, bool permanent)
    {
        var left = new List<string>();
        foreach (var path in paths)
        {
            if (permanent)
            {
                try
                {
                    if (Directory.Exists(path))
                    {
                        Directory.Delete(path, recursive: true);
                    }
                    else
                    {
                        File.Delete(path);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return (left, $"Deventry couldn't delete it: {ex.Message}");
                }
                continue;
            }
            var result = await Trash.MoveToTrashAsync(path).ConfigureAwait(false);
            switch (result.Outcome)
            {
                case TrashOutcome.NoTrash:
                    left.Add(path);
                    break;
                case TrashOutcome.Failed:
                    return (left, $"Deventry couldn't move it to {Trash.Name}.{(result.Reason is { Length: > 0 } reason ? " " + reason.TrimEnd('.') + "." : "")}");
            }
        }
        return (left, null);
    }

    /// <summary>A session deleted: it leaves the list, and the one after it is selected.</summary>
    private void Remove(HistoryEntry entry)
    {
        var entries = Rows.OfType<HistoryEntry>().ToList();
        var at = entries.IndexOf(entry);
        var next = at < 0 ? null : entries.Skip(at + 1).FirstOrDefault() ?? entries.Take(at).LastOrDefault();
        _all = [.. _all.Where(e => !ReferenceEquals(e, entry))];
        _replyMatches.Remove(entry);
        if (next is not null)
        {
            _chosen = true;
            SelectedEntry = next;
        }
        SearchWait.Cancel();
        Filtering = FilterAsync();
    }
}
