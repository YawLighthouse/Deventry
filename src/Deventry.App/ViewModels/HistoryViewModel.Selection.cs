using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Core;
using Deventry.Core.Agents;
using Deventry.Core.History;

namespace Deventry.App.ViewModels;

/// <summary>
/// The selected session's details beside History's list (DESIGN.md §9, "History"): its agent, where and when it was
/// used, its first prompts, its last reply, which is read from its transcript once it's selected, and where it's kept.
/// </summary>
public sealed partial class HistorySessionDetails : ViewModelBase
{
    /// <summary>How many of its prompts it shows.</summary>
    public const int PromptCount = 3;

    public HistorySessionDetails(HistoryEntry entry, DateTimeOffset now, string? keptNote)
    {
        Entry = entry;
        var last = entry.LastActivity.ToLocalTime();
        LastUsedText = $"{entry.Machine}, {Formats.Ago(now - entry.LastActivity)} ({last:t})";
        var prompts = (entry.Prompts ?? entry.FirstPrompt ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Prompts = [.. prompts.Take(PromptCount)];
        MorePrompts = prompts.Length > PromptCount ? $"and {prompts.Length - PromptCount} more" : null;
        KeptNote = keptNote;
    }

    public HistoryEntry Entry { get; }

    public IAgentType Agent => Entry.AgentType;

    /// <summary>Where and when it was last used: "This machine, 9 h ago (14:12)".</summary>
    public string LastUsedText { get; }

    public string? MessagesText => Entry.MessageCount > 0 ? Entry.MessageCount.ToString(System.Globalization.CultureInfo.CurrentCulture) : null;

    /// <summary>Its first prompts, each on one line as History keeps them.</summary>
    public IReadOnlyList<string> Prompts { get; }

    public bool HasPrompts => Prompts.Count > 0;

    /// <summary>"and 4 more", under the prompts, when it has more than it shows.</summary>
    public string? MorePrompts { get; }

    /// <summary>The agent's last reply, once read; null before, or when it has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastReply), nameof(LastReplyText))]
    public partial string? LastReply { get; set; }

    /// <summary>
    /// A reply's Markdown as plain text for the details (DESIGN.md §9, "History"): without emphasis and code marks, with a
    /// bullet for a list's dash, and headings as their words.
    /// </summary>
    internal static string? PlainText(string? markdown)
    {
        if (markdown is null)
        {
            return null;
        }
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(line =>
        {
            var trimmed = line.TrimStart();
            var indent = line[..(line.Length - trimmed.Length)];
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                return null;
            }
            if (trimmed.StartsWith('#'))
            {
                trimmed = trimmed.TrimStart('#').TrimStart();
            }
            else if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                trimmed = "• " + trimmed[2..];
            }
            return indent + trimmed.Replace("**", "", StringComparison.Ordinal).Replace("__", "", StringComparison.Ordinal).Replace("`", "", StringComparison.Ordinal);
        });
        return string.Join('\n', lines.Where(l => l is not null));
    }

    /// <summary>Reading the transcript's end for <see cref="LastReply"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastReply), nameof(LastReplyText))]
    public partial bool IsReadingReply { get; set; } = true;

    public bool HasLastReply => IsReadingReply || LastReply is not null;

    public string LastReplyText => LastReply ?? (IsReadingReply ? "Reading…" : "");

    /// <summary>Where it's kept, when that's worth saying: only here, in the library, or from another machine.</summary>
    public string? KeptNote { get; }
}

public sealed partial class HistoryViewModel
{
    /// <summary>The session selected in the list, whose details show beside it; null when nothing is listed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeleteTip))]
    [NotifyCanExecuteChangedFor(nameof(OpenSelectedCommand), nameof(DeleteCommand), nameof(ShowFolderCommand), nameof(CopyIdCommand))]
    public partial HistoryEntry? SelectedEntry { get; private set; }

    [ObservableProperty]
    public partial HistorySessionDetails? Details { get; private set; }

    /// <summary>The user chose a session: a list that changes keeps it. Until then, the first is selected.</summary>
    private bool _chosen;

    private CancellationTokenSource? _replyRead;

    partial void OnSelectedEntryChanged(HistoryEntry? oldValue, HistoryEntry? newValue)
    {
        oldValue?.IsSelected = false;
        newValue?.IsSelected = true;
        CancelDelete();
        StopReadingReply();
        if (newValue is null)
        {
            Details = null;
            return;
        }
        var details = Details = new HistorySessionDetails(newValue, _services.Time.GetUtcNow(), KeptNote(newValue));
        ReadLastReply(details);
    }

    /// <summary>A click on a session's row: it's selected, and its details show.</summary>
    [RelayCommand]
    private void Select(HistoryEntry? entry)
    {
        if (entry is null)
        {
            return;
        }
        _chosen = true;
        SelectedEntry = entry;
    }

    /// <summary>↑ and ↓ from the search box or the list: the session before or after the selected one.</summary>
    public void MoveSelection(int by)
    {
        var entries = Rows.OfType<HistoryEntry>().ToList();
        if (entries.Count == 0)
        {
            return;
        }
        var at = SelectedEntry is { } selected ? entries.IndexOf(selected) : -1;
        _chosen = true;
        SelectedEntry = entries[Math.Clamp(at < 0 ? 0 : at + by, 0, entries.Count - 1)];
    }

    /// <summary>After the list changes: the session chosen stays while it's listed; otherwise the first is selected.</summary>
    private void KeepSelection()
    {
        var entries = Rows.OfType<HistoryEntry>().ToList();
        if (SelectedEntry is { } selected && (_chosen || ReferenceEquals(entries.FirstOrDefault(), selected)))
        {
            // A refresh reads every session again: the same session is a new entry.
            if (entries.Contains(selected))
            {
                return;
            }
            if (entries.FirstOrDefault(e => e.SessionId == selected.SessionId && e.IsConflictCopy == selected.IsConflictCopy
                && (!e.IsConflictCopy || e.LibraryTranscript == selected.LibraryTranscript)) is { } again)
            {
                SelectedEntry = again;
                return;
            }
        }
        _chosen = false;
        SelectedEntry = entries.FirstOrDefault();
    }

    /// <summary>Reads the selected session's last reply off the UI thread, dropping it if another is selected first.</summary>
    private void ReadLastReply(HistorySessionDetails details)
    {
        var entry = details.Entry;
        var format = _services.Agents.For(entry.AgentType).History?.Replies;
        if (format is null || (entry.LocalTranscript ?? entry.LibraryTranscript) is not { } transcript)
        {
            details.IsReadingReply = false;
            return;
        }
        var read = _replyRead = new CancellationTokenSource();
        _ = Task.Run(() =>
        {
            string? reply;
            try
            {
                reply = ReplySearch.Last(transcript, format, read.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            _services.Dispatcher.Post(() =>
            {
                if (!read.IsCancellationRequested)
                {
                    details.LastReply = HistorySessionDetails.PlainText(reply);
                    details.IsReadingReply = false;
                }
            });
        }, read.Token);
    }

    private void StopReadingReply()
    {
        _replyRead?.Cancel();
        _replyRead = null;
    }

    /// <summary>
    /// Where the session is kept, when that's worth saying (DESIGN.md §9, "History"): from another machine, carried on
    /// there since, in the library, or only here, which matters once the library is a folder other machines share.
    /// </summary>
    private string? KeptNote(HistoryEntry entry)
    {
        var shared = _services.Settings.Sessions.LibraryFolder is not null;
        var size = entry.LibrarySize is { } bytes ? $" ({Formats.Size(bytes)})" : "";
        if (entry.IsConflictCopy)
        {
            return "A conflict copy: two machines carried the session on at once. It opens as a session of its own.";
        }
        if (!entry.IsLocal)
        {
            return $"From {entry.Machine}, through the session library{size}. It opens from the library's copy.";
        }
        if (entry.ContinuedElsewhere)
        {
            return $"{entry.Record?.Machine ?? "Another machine"} carried it on since: it opens from the session library's copy{size}.";
        }
        if (entry.Record is not null)
        {
            return shared ? $"In the session library{size}, so your other machines list it too." : null;
        }
        if (!shared)
        {
            return null;
        }
        return entry.AgentType.SupportsSessionSync
            ? "On this machine only: it wasn't synced to the session library."
            : $"On this machine only. {entry.AgentType.Name}'s sessions aren't kept in the session library, so your other machines don't list it.";
    }

    [RelayCommand(CanExecute = nameof(CanShowFolder))]
    private Task ShowFolderAsync() => SelectedEntry?.Folder is { } folder ? _services.Platform.RevealFolderAsync(folder) : Task.CompletedTask;

    /// <summary>The keys the list takes, at the foot.</summary>
    public string KeysText => "↑ ↓ select · Enter or a double-click opens";

    private bool CanShowFolder() => SelectedEntry is { IsLocal: true, Folder: not null };

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task CopyIdAsync() => SelectedEntry is { } entry ? _services.Platform.SetClipboardTextAsync(entry.SessionId) : Task.CompletedTask;

    private bool HasSelection() => SelectedEntry is not null;
}
