using System.Collections.Concurrent;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Git;
using Deventry.Core.History;
using Deventry.Core.Library;
using Deventry.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>One past session in History.</summary>
public sealed partial class HistoryEntry : ObservableObject
{
    public required string SessionId { get; init; }

    /// <summary>The agent the session ran; null for Claude Code (DESIGN.md §18, "Codex, a second agent").</summary>
    public string? Agent { get; init; }

    /// <summary>The agent's type, whose icon starts its row and whose name its details say.</summary>
    public IAgentType AgentType => AgentsService.Find(Agent);

    public string IconKey => AgentType.IconKey;

    /// <summary>What a reply that matched the search starts with: "Claude: ", "Copilot: ".</summary>
    public string ReplyLabel => $"{AgentType.ShortName}: ";

    /// <summary>The session selected, whose details show beside the list (DESIGN.md §9, "History").</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public required string Title { get; init; }

    public string? FirstPrompt { get; init; }

    /// <summary>Every prompt in the session, for search (DESIGN.md §9, "Search by title and prompt text").</summary>
    public string? Prompts { get; init; }

    public bool HasFirstPrompt => !string.IsNullOrEmpty(FirstPrompt) && FirstPrompt != Title;

    /// <summary>The session's folder: on this machine for local sessions, on the other machine for library-only ones.</summary>
    public string? Folder { get; init; }

    /// <summary>
    /// The project it's listed under: its folder, or for a worktree Claude Code made, the repository's main checkout
    /// (DESIGN.md §9, "History").
    /// </summary>
    public string? ProjectFolder { get; init; }

    /// <summary><see cref="ProjectFolder"/> normalized, to group by; empty when the folder isn't known.</summary>
    public string ProjectKey { get; init; } = "";

    /// <summary>"This machine", or the machine that last used it.</summary>
    public required string Machine { get; init; }

    public DateTimeOffset LastActivity { get; init; }

    public int MessageCount { get; init; }

    public string? Branch { get; init; }

    /// <summary>Claude Code's transcript on this machine, if there is one.</summary>
    public string? LocalTranscript { get; init; }

    /// <summary>The session's library record, if it's in the library.</summary>
    public SessionRecord? Record { get; init; }

    /// <summary>The library's transcript (for a conflict copy, that copy).</summary>
    public string? LibraryTranscript { get; init; }

    /// <summary>A copy a sync client made when two machines changed the session at once. Opens as a fork.</summary>
    public bool IsConflictCopy { get; init; }

    public string? ConflictLabel { get; init; }

    public bool IsOpen { get; set; }

    /// <summary>A session open in a tab here goes to that tab when it's opened (a conflict copy still opens on its own).</summary>
    public bool GoesToItsTab => IsOpen && !IsConflictCopy;

    /// <summary>What opening it does: double-clicking it, Enter, or its details' first button.</summary>
    public string OpenText => GoesToItsTab ? "Go to its tab" : "Resume in a new tab";

    /// <summary>What the session takes in the session library, for one that's there.</summary>
    public long? LibrarySize { get; init; }

    /// <summary>How long ago it was last used, at the row's end: "5 h ago".</summary>
    public string Ago { get; init; } = "";

    /// <summary>
    /// The session's mark as stored (DESIGN.md §4, "Marks"): the library record's or this machine's, whichever is newer.
    /// Kept as written, so opening the session keeps a mark a later Deventry added.
    /// </summary>
    public string? MarkKey { get; init; }

    public TabMark? Mark => TabMarks.Parse(MarkKey);

    public string? MarkTip => Mark is { } mark ? TabMarkText.Tip(mark) : null;

    /// <summary>Where the agent's replies matched the search, when only they did (DESIGN.md §9, "History").</summary>
    public string? MatchedReply { get; set; }

    public bool HasMatchedReply => MatchedReply is not null;

    public bool IsLocal => LocalTranscript is not null;

    /// <summary>
    /// Another machine used it after this one's copy: the library's transcript is newer, so it opens from the library
    /// (DESIGN.md §9, "Merging the sources").
    /// </summary>
    public bool ContinuedElsewhere { get; init; }

    public required string Details { get; init; }
}

/// <summary>A folder in History, with its sessions.</summary>
public sealed record HistoryGroup(string Label, string? Folder, IReadOnlyList<HistoryEntry> Entries);

/// <summary>A folder's heading in History's list, above its sessions.</summary>
public sealed record HistoryHeading(string Label, string? Folder);

/// <summary>
/// A project among History's chips (DESIGN.md §9, "History"): a folder, with the worktrees Claude Code made in it.
/// Picking one lists only its sessions.
/// </summary>
public sealed partial class HistoryProject(string key, string? folder) : ViewModelBase
{
    /// <summary>The folder normalized, as <see cref="HistoryEntry.ProjectKey"/>; empty for sessions whose folder isn't known.</summary>
    public string Key { get; } = key;

    public string? Folder { get; } = folder;

    public string Label { get; } = HistoryViewModel.ProjectLabel(folder);

    /// <summary>How many of its sessions the search matches.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial int Count { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Its chip to a screen reader, which would otherwise read the name and a bare number: "starfall, 5 sessions".</summary>
    public string AccessibleName => HistoryViewModel.ChipName(Label, Count);
}

/// <summary>
/// History (DESIGN.md §9): past sessions grouped by folder, from Claude Code's own storage on this machine (so it
/// includes terminal sessions) and from the session library (which can include other machines). Opening one resumes it
/// in a new tab.
/// </summary>
public sealed partial class HistoryViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly ShellViewModel _shell;
    private IReadOnlyList<HistoryEntry> _all = [];

    /// <param name="project">A folder to list only the project of, as <b>History for this folder</b> does; null for every project.</param>
    public HistoryViewModel(AppServices services, ShellViewModel shell, string? project = null)
    {
        _services = services;
        _shell = shell;
        AgentChoices = [AllAgents, .. AgentsService.AllTypes.Where(a => services.Agents.For(a).History is not null).Select(a => new HistoryAgent(a))];
        SelectedAgent = AllAgents;
        if (project is not null)
        {
            // Its chip shows straight away, and stays even if the project has no sessions yet.
            var selected = new HistoryProject(ProjectKey(project), GitWorktrees.MainCheckoutOf(project) ?? project) { IsSelected = true };
            _projects[selected.Key] = selected;
            SelectedProject = selected;
            LayOutChips();
        }
        _ = LoadAsync();
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchRepliesCommand))]
    public partial string Search { get; set; } = "";

    /// <summary>How long typing pauses before History filters: a long one is thousands of sessions' prompts.</summary>
    public static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(150);

    private UiTimeout SearchWait => field ??= new(_services.Time, _services.Dispatcher);
    private int _filterVersion;
    private bool _replyFilterQueued;

    /// <summary>The latest filtering, for tests to wait on.</summary>
    internal Task Filtering { get; private set; } = Task.CompletedTask;

    /// <summary>A search is waiting for typing to pause, or being filtered.</summary>
    internal bool IsFilterPending => SearchWait.IsPending || !Filtering.IsCompleted;

    partial void OnSearchChanged(string value)
    {
        // A new search: the replies' matches were for the old one.
        StopSearchingReplies();
        SearchWait.Restart(SearchDelay, () => Filtering = FilterAsync());
    }

    /// <summary>Filters again once, however many replies were found meanwhile.</summary>
    private void QueueFilter()
    {
        if (_replyFilterQueued)
        {
            return;
        }
        _replyFilterQueued = true;
        _services.Dispatcher.Post(() =>
        {
            _replyFilterQueued = false;
            Filtering = FilterAsync();
        });
    }

    // ---- Search the replies too --------------------------------------------------------------------------------

    private readonly Dictionary<HistoryEntry, string> _replyMatches = [];
    private CancellationTokenSource? _replySearch;

    /// <summary>Looking through transcripts for <see cref="SearchRepliesCommand"/>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchRepliesCommand))]
    public partial bool IsSearchingReplies { get; set; }

    /// <summary>"Searching the replies…", then what it found; null before a search.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReplySearchText))]
    public partial string? ReplySearchText { get; set; }

    public bool HasReplySearchText => ReplySearchText is not null;

    private bool CanSearchReplies() => !IsSearchingReplies && !IsLoading && Words().Length > 0;

    /// <summary>
    /// Looks through the agents' replies in the sessions the search didn't match, reading each transcript (History keeps
    /// only prompts), and adds those whose replies have the words the rest lacks. Results appear as they're found.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSearchReplies))]
    private async Task SearchRepliesAsync()
    {
        StopSearchingReplies();
        var words = Words();
        var candidates = _all
            .Where(e => !MatchesWithoutReplies(e, words) && (e.LocalTranscript ?? e.LibraryTranscript) is not null)
            .ToArray();
        var search = _replySearch = new CancellationTokenSource();
        IsSearchingReplies = true;
        ReplySearchText = $"Searching the replies in {Sessions(candidates.Length)}…";
        try
        {
            // Each session's replies as its agent writes them (DESIGN.md §13, "Agents as plugins").
            var formats = candidates.Select(e => _services.Agents.For(AgentsService.Find(e.Agent)).History?.Replies).ToArray();
            var found = await Task.Run(() =>
            {
                var count = 0;
                foreach (var (entry, format) in candidates.Zip(formats))
                {
                    search.Token.ThrowIfCancellationRequested();
                    var known = string.Join('\n', entry.Title, entry.FirstPrompt, entry.Prompts, entry.Folder);
                    if (format is not null && ReplySearch.Find((entry.LocalTranscript ?? entry.LibraryTranscript)!, words, known, search.Token, format) is { } snippet)
                    {
                        count++;
                        _services.Dispatcher.Post(() =>
                        {
                            if (!search.IsCancellationRequested)
                            {
                                _replyMatches[entry] = snippet;
                                QueueFilter();
                            }
                        });
                    }
                }
                return count;
            }, search.Token);
            // A search that finished just as the words changed says nothing about the new ones.
            if (ReferenceEquals(_replySearch, search) && !search.IsCancellationRequested)
            {
                ReplySearchText = found == 0 ? "The replies in the other sessions don't mention that either." : $"Found {found} more session{(found == 1 ? "" : "s")} in the replies.";
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_replySearch, search))
            {
                IsSearchingReplies = false;
            }
        }

        static string Sessions(int n) => $"{n} session{(n == 1 ? "" : "s")}";
    }

    private void StopSearchingReplies()
    {
        _replySearch?.Cancel();
        _replySearch = null;
        IsSearchingReplies = false;
        ReplySearchText = null;
        foreach (var entry in _replyMatches.Keys)
        {
            entry.MatchedReply = null;
        }
        _replyMatches.Clear();
    }

    private string[] Words() => Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    // ---- Projects (DESIGN.md §9, "History") --------------------------------------------------------------------

    /// <summary>How many projects have a chip of their own; the rest are under <see cref="MoreText"/>.</summary>
    public const int ChipCount = 5;

    /// <summary>Every project made so far, by key, so a chip keeps its place and focus as History updates.</summary>
    private readonly Dictionary<string, HistoryProject> _projects = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every project, the most recently used first.</summary>
    private IReadOnlyList<HistoryProject> _projectOrder = [];

    /// <summary>The project listed, or null for every project.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllSelected))]
    public partial HistoryProject? SelectedProject { get; private set; }

    public bool IsAllSelected => SelectedProject is null;

    /// <summary>How many sessions the search matches in every project, for the All chip.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AllAccessibleName))]
    public partial int AllCount { get; private set; }

    public string AllAccessibleName => ChipName("All projects", AllCount);

    internal static string ChipName(string label, int count) => $"{label}, {count} session{(count == 1 ? "" : "s")}";

    /// <summary>The most recently used projects, and the selected one, which takes the last place when it isn't among them.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<HistoryProject> Chips { get; private set; } = [];

    /// <summary>The projects without a chip, under <see cref="MoreText"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMoreProjects), nameof(MoreText))]
    public partial IReadOnlyList<HistoryProject> MoreProjects { get; private set; } = [];

    public bool HasMoreProjects => MoreProjects.Count > 0;

    public string MoreText => $"+{MoreProjects.Count} more";

    /// <summary>Lists only <paramref name="project"/>'s sessions; null, or the selected project again, lists every project's.</summary>
    [RelayCommand]
    private void SelectProject(HistoryProject? project)
    {
        if (ReferenceEquals(project, SelectedProject))
        {
            project = null;
        }
        SelectedProject?.IsSelected = false;
        SelectedProject = project;
        project?.IsSelected = true;
        LayOutChips();
        // Straight away, with any search still waiting for typing to pause.
        SearchWait.Cancel();
        Filtering = FilterAsync();
    }

    /// <summary>The projects a filtering found, in order, with how many sessions the search matches in each.</summary>
    private void ShowProjects(IReadOnlyList<(string Key, string? Folder)> found, Dictionary<string, int> counts, int total)
    {
        var order = new List<HistoryProject>(found.Count + 1);
        foreach (var (key, folder) in found)
        {
            if (!_projects.TryGetValue(key, out var project))
            {
                _projects[key] = project = new HistoryProject(key, folder);
            }
            order.Add(project);
        }
        // History opened on a project with no sessions yet: it keeps its chip, so it's clear what's listed.
        if (SelectedProject is { } selected && !order.Contains(selected))
        {
            order.Add(selected);
        }
        foreach (var project in order)
        {
            project.Count = counts.GetValueOrDefault(project.Key);
        }
        AllCount = total;
        _projectOrder = order;
        LayOutChips();
    }

    private void LayOutChips()
    {
        var chips = _projectOrder.Take(ChipCount).ToList();
        // A project picked from "+N more" takes the last chip's place while it's selected, so the selection always shows.
        if (SelectedProject is { } selected && !chips.Contains(selected))
        {
            if (chips.Count == ChipCount)
            {
                chips[^1] = selected;
            }
            else
            {
                chips.Add(selected);
            }
        }
        var more = _projectOrder.Where(p => !chips.Contains(p)).ToArray();
        // Replaced only when they change, so the chips aren't built again, losing focus, on every keystroke.
        if (!chips.SequenceEqual(Chips))
        {
            Chips = chips;
        }
        if (!more.SequenceEqual(MoreProjects))
        {
            MoreProjects = more;
        }
    }

    /// <summary>The project a folder is in: the folder itself, or for a worktree Claude Code made, its main checkout; normalized.</summary>
    internal static string ProjectKey(string? folder) => HistorySessions.ProjectKey(folder);

    internal static string ProjectLabel(string? folder) => HistorySessions.ProjectLabel(folder);

    /// <summary>The sessions the search matches, by folder, most recent first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<HistoryGroup> Groups { get; private set; } = [];

    /// <summary>
    /// <see cref="Groups"/> as one list, each folder's <see cref="HistoryHeading"/> before its sessions, so the view
    /// virtualizes it: only the rows on screen are built, however long History is.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstLoad))]
    public partial IReadOnlyList<object> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(IsFirstLoad))]
    [NotifyCanExecuteChangedFor(nameof(SearchRepliesCommand))]
    public partial bool IsLoading { get; set; } = true;

    /// <summary>Loading with nothing listed yet. A refresh leaves the list in place rather than pushing it down.</summary>
    public bool IsFirstLoad => IsLoading && Rows.Count == 0;

    [ObservableProperty]
    public partial string? Error { get; set; }

    public bool IsEmpty => !IsLoading && Groups.Count == 0;

    /// <summary>What <see cref="IsEmpty"/> says: a project with no sessions yet says so.</summary>
    [ObservableProperty]
    public partial string EmptyText { get; private set; } = NoSessions;

    private const string NoSessions = "No sessions found.";

    [RelayCommand]
    private async Task OpenAsync(HistoryEntry? entry)
    {
        if (entry is null)
        {
            return;
        }
        StopReadingReply();
        _shell.CloseHistory();
        await _shell.OpenFromHistoryAsync(entry);
    }

    /// <summary>Double-click, Enter, or the details' first button: the selected session.</summary>
    [RelayCommand]
    private Task OpenSelectedAsync() => OpenAsync(SelectedEntry);

    [RelayCommand]
    private void Close()
    {
        StopReadingReply();
        _shell.CloseHistory();
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        StopSearchingReplies();
        IsLoading = true;
        Error = null;
        // With nothing listed yet, sessions show as they're read. A refresh keeps the list in place until the new one is whole.
        var reading = _reading = _all.Count == 0 ? new Reading() : null;
        IReadOnlyList<HistoryEntry> all;
        try
        {
            all = await HistorySessions.ReadAsync(_services, _shell.AllTabs.Select(t => t.State.SessionId).OfType<string>().ToHashSet(),
                reading is null ? null : entry => Found(reading, entry));
        }
        catch (Exception ex)
        {
            Error = $"Couldn't read the session history: {ex.Message}";
            all = [];
        }
        // Before the whole list, so a show still waiting can't put back part of it.
        reading?.Done = true;
        _all = all;
        // Fill the list before saying it's loaded, so nothing sees "loaded" with an empty list.
        SearchWait.Cancel();
        await (Filtering = FilterAsync());
        IsLoading = false;
    }

    // ---- Showing sessions as they're read ----------------------------------------------------------------------

    /// <summary>
    /// A load that shows sessions as the scan finds them (DESIGN.md §9, "History"): the first, which has no list to
    /// keep in place. The scan adds to <see cref="Found"/> on its thread; the UI thread takes them from there.
    /// </summary>
    private sealed class Reading
    {
        private int _showQueued;

        public ConcurrentQueue<HistoryEntry> Found { get; } = new();

        /// <summary>The load's whole list has replaced what was shown.</summary>
        public bool Done { get; set; }

        /// <summary>True for the first caller since the last <see cref="Showing"/>, which queues the show.</summary>
        public bool ClaimShow() => Interlocked.Exchange(ref _showQueued, 1) == 0;

        public void Showing() => Volatile.Write(ref _showQueued, 0);
    }

    private Reading? _reading;

    /// <summary>On the scan's thread: shows the session soon, along with any others found by then.</summary>
    private void Found(Reading reading, HistoryEntry entry)
    {
        reading.Found.Enqueue(entry);
        if (reading.ClaimShow())
        {
            _services.Dispatcher.Post(() => Show(reading));
        }
    }

    private void Show(Reading reading)
    {
        reading.Showing();
        if (!ReferenceEquals(reading, _reading) || reading.Done)
        {
            return;
        }
        var found = new List<HistoryEntry>();
        while (reading.Found.TryDequeue(out var entry))
        {
            found.Add(entry);
        }
        if (found.Count == 0)
        {
            return;
        }
        _all = [.. _all.Concat(found).OrderByDescending(e => e.LastActivity)];
        Filtering = FilterAsync();
    }

    /// <summary>
    /// Search by title, prompt text and folder, plus the sessions <see cref="SearchRepliesCommand"/> found, in the
    /// selected project; grouped by project, most recent first. The matching runs off the UI thread; a later filtering
    /// wins over an earlier one.
    /// </summary>
    private async Task FilterAsync()
    {
        var version = ++_filterVersion;
        var words = Words();
        var all = _all;
        var replies = new Dictionary<HistoryEntry, string>(_replyMatches);
        var project = SelectedProject;
        var agent = SelectedAgent.Agent;
        var filtered = await Task.Run(() => Match(all, words, replies, project?.Key, agent?.Kind));
        if (version != _filterVersion)
        {
            return;
        }
        foreach (var entry in all)
        {
            entry.MatchedReply = filtered.Matched.GetValueOrDefault(entry);
        }
        ShowProjects(filtered.Projects, filtered.Counts, filtered.Total);
        ShowAgents(filtered.AgentCounts, filtered.InProject, filtered.AgentsWithSessions);
        EmptyText = words.Length > 0 ? NoSessions
            : project is not null ? $"No {(agent is null ? "" : agent.Name + " ")}sessions in {project.Label} yet."
            : agent is not null ? $"No {agent.Name} sessions yet."
            : NoSessions;
        Groups = filtered.Groups;
        Rows = [.. filtered.Groups.SelectMany(g => g.Entries.Prepend<object>(new HistoryHeading(g.Label, g.Folder)))];
        KeepSelection();
    }

    /// <summary>What a filtering found.</summary>
    /// <param name="Projects">Every project, matched or not, the most recently used first.</param>
    /// <param name="Counts">The sessions the search matches, by project.</param>
    /// <param name="Total">The sessions the search matches in every project, of the agent chosen.</param>
    /// <param name="AgentCounts">The sessions the search matches in the project chosen, by agent.</param>
    /// <param name="InProject">The sessions the search matches in the project chosen, of every agent.</param>
    /// <param name="AgentsWithSessions">How many agents have any session at all.</param>
    private sealed record Filtered(IReadOnlyList<HistoryGroup> Groups, Dictionary<HistoryEntry, string> Matched,
        IReadOnlyList<(string Key, string? Folder)> Projects, Dictionary<string, int> Counts, int Total,
        Dictionary<string, int> AgentCounts, int InProject, int AgentsWithSessions);

    private static Filtered Match(IReadOnlyList<HistoryEntry> all, string[] words, Dictionary<HistoryEntry, string> replies, string? project, string? agent)
    {
        var matched = new Dictionary<HistoryEntry, string>();
        var matches = all.Where(e =>
        {
            if (MatchesWithoutReplies(e, words))
            {
                return true;
            }
            if (replies.TryGetValue(e, out var reply))
            {
                matched[e] = reply;
                return true;
            }
            return false;
        }).ToArray();
        // Each filter counts within the other: the chips the agent's sessions, the agents the project's (DESIGN.md §9, "History").
        var ofAgent = agent is null ? matches : matches.Where(e => e.AgentType.Kind == agent).ToArray();
        var inProject = project is null ? matches : matches.Where(e => string.Equals(e.ProjectKey, project, StringComparison.OrdinalIgnoreCase)).ToArray();
        var counts = ofAgent.CountBy(e => e.ProjectKey, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
        var agentCounts = inProject.CountBy(e => e.AgentType.Kind, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var agentsWithSessions = all.Select(e => e.AgentType.Kind).Distinct(StringComparer.Ordinal).Count();
        // In the order of each project's latest session, since the list is newest first: the chips hold still as the search changes.
        var projects = all.DistinctBy(e => e.ProjectKey, StringComparer.OrdinalIgnoreCase).Select(e => (e.ProjectKey, e.ProjectFolder)).ToArray();
        var shown = project is null ? ofAgent : ofAgent.Where(e => string.Equals(e.ProjectKey, project, StringComparison.OrdinalIgnoreCase));
        var groups = new List<HistoryGroup>();
        foreach (var group in shown.GroupBy(e => e.ProjectKey, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Max(e => e.LastActivity)))
        {
            var folder = group.First().ProjectFolder;
            groups.Add(new HistoryGroup(ProjectLabel(folder), folder, group.ToArray()));
        }
        return new Filtered(groups, matched, projects, counts, ofAgent.Length, agentCounts, inProject.Length, agentsWithSessions);
    }

    private static bool MatchesWithoutReplies(HistoryEntry e, string[] words) => words.All(w =>
        e.Title.Contains(w, StringComparison.OrdinalIgnoreCase)
        || (e.FirstPrompt?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false)
        || (e.Prompts?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false)
        || (e.Folder?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false));
}
