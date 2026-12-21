using System.Globalization;
using System.Text;
using Deventry.App.Conversation;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Sessions;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>
/// <b>Continue in Codex ▾</b> (or <b>in Claude Code</b>, <b>in GitHub Copilot</b>) on the limit bar (DESIGN.md §18,
/// "Continuing in the other agent" and "Agents side by side"): while Settings → All agents offers it, a tab stopped at its
/// agent's usage limit opens a tab of another agent in its folder, whose first message, a draft the user sends, hands the
/// work over. The button is the agent with the most room; its arrow lists the others with theirs. Either opens a window
/// of what the message carries first.
/// </summary>
public sealed partial class TabViewModel
{
    /// <summary>The largest file whose change goes in the diffs: beyond it, the message would be mostly that file.</summary>
    private const int MaxDiffFileLength = 200_000;

    /// <summary>
    /// Every other agent, in the order offered (<see cref="AgentRoom.Order"/>): those that can take the work, the most
    /// room first, then those that can't, at their limit or not set up.
    /// </summary>
    private IReadOnlyList<(IAgentType Agent, AgentRoom Room, bool CanStart)> HandoverCandidates()
    {
        var now = _services.Time.GetUtcNow();
        var others = AgentsService.AllTypes.Where(a => a.Kind != Agent.Kind).Select(a => (Agent: a, Room: RoomOf(a, now), CanStart: AgentsService.CanStart(_services, a))).ToList();
        var startable = AgentRoom.Order(others.Where(o => o.CanStart).Select(o => (o.Agent, o.Room)), AgentsService.AllTypes);
        return [.. startable.Select(o => (o.Agent, o.Room, true)), .. others.Where(o => !o.CanStart).Select(o => (o.Agent, o.Room, false))];
    }

    /// <summary>
    /// What's known of <paramref name="agent"/>'s room: none to speak of under an account with no plan limits, else its
    /// limits as the header has them.
    /// </summary>
    private AgentRoom RoomOf(IAgentType agent, DateTimeOffset now)
    {
        if (agent.Features.HasFlag(AgentFeatures.Accounts) && _services.Accounts.ForFolder(Folder) is { } account)
        {
            return new AgentRoom(null, null, NoPlanLimits: true, _services.Accounts.NameOf(account));
        }
        return AgentRoom.From(_services.Usage?.ReadingOf(agent), now);
    }

    /// <summary>The agent the work is offered to first: the one with the most room that can take it; null when none can.</summary>
    public IAgentType? OtherAgent => HandoverCandidates().FirstOrDefault(c => c.CanStart && !c.Room.IsFull).Agent;

    /// <summary>The bar offers it: the tab waits for its agent's limit, the setting is on, and another agent can take it.</summary>
    public bool OffersOtherAgent => LimitWait is { Cause: LimitWaitCause.Limit } && _services.Settings.Agents.OfferOtherAgentAtLimit
        && OtherAgent is not null;

    public string ContinueInOtherAgentText => OtherAgent is { } other ? $"Continue in {other.Name}" : "";

    public string ContinueInOtherAgentTip => OtherAgent is { } other
        ? $"Open a {other.Name} tab in this folder, with a first message that hands this work over, which you choose and send. This tab waits for its reset."
        : "";

    /// <summary>The arrow's menu: each other agent with its room, those that can't take the work greyed with why.</summary>
    public IReadOnlyList<HandoverAgentItem> HandoverAgents
    {
        get
        {
            var first = OtherAgent;
            return
            [
                .. HandoverCandidates().Select(c => new HandoverAgentItem(c.Agent,
                    c.CanStart ? c.Room.Describe(_services.Time) : "isn't set up",
                    IsFirst: c.Agent.Kind == first?.Kind && c.Room.Rank == 0,
                    CanTake: c.CanStart && !c.Room.IsFull,
                    ContinueInAgentCommand)),
            ];
        }
    }

    /// <summary>The button: the agent offered first.</summary>
    [RelayCommand]
    private Task ContinueInOtherAgentAsync() => OtherAgent is { } other ? ContinueInAgentAsync(other) : Task.CompletedTask;

    /// <summary>An agent from the arrow's menu, or the button's: the window of what the work carries, before its tab opens.</summary>
    [RelayCommand]
    private async Task ContinueInAgentAsync(IAgentType? agent)
    {
        if (agent is null)
        {
            return;
        }
        var parts = await HandoverPartsAsync();
        _shell.ShowHandover(new HandoverViewModel(agent, HandoverLead, parts,
            message => _shell.ContinueInAgentAsync(this, agent, $"{DisplayName} ({agent.ShortName})", message),
            () => _shell.ShowHandover(null)));
    }

    private string HandoverLead => $"Please carry on with this work. {Agent.Name} was doing it in this folder and stopped at its usage limit.";

    /// <summary>
    /// What the message can carry, each ticked as it's carried by default: what the user asked (the first message and the
    /// last two), the to-do list, the files changed with their line counts, and the last reply; the approved plan and the
    /// changes as diffs, unticked. A part with nothing to carry isn't listed.
    /// </summary>
    internal async Task<IReadOnlyList<HandoverPart>> HandoverPartsAsync()
    {
        var parts = new List<HandoverPart>();
        var prompts = Items.OfType<UserMessageItem>().Select(m => m.Text.Trim()).Where(t => t.Length > 0).ToList();
        if (prompts.Count > 0)
        {
            var asked = prompts.Count > 3 ? [prompts[0], .. prompts[^2..]] : prompts;
            parts.Add(new HandoverPart(prompts.Count > 3 ? "What you asked: the first message and the last two" : "What you asked",
                "What I asked:\n" + string.Join("\n", asked.Select(Quoted)), null, included: true));
        }
        if (TodoList.Items.Count > 0)
        {
            var todos = TodoList.Items.Select(todo => $"- [{(todo.Status == "completed" ? "x" : todo.Status == "in_progress" ? "~" : " ")}] {todo.Content}");
            parts.Add(new HandoverPart("The to-do list and how far it got", "The to-do list:\n" + string.Join("\n", todos), null, included: true));
        }
        var files = ChangedFiles.Files.Where(f => !f.FromGit).GroupBy(f => f.DisplayPath, StringComparer.Ordinal).Select(g => g.First()).ToList();
        if (files.Count > 0)
        {
            var lines = files.Select(f => f.Added is { } added && f.Removed is { } removed
                ? string.Create(CultureInfo.InvariantCulture, $"- {f.DisplayPath} (+{added} −{removed})")
                : $"- {f.DisplayPath}");
            parts.Add(new HandoverPart("The files changed so far, with their line counts", "Files changed so far:\n" + string.Join("\n", lines),
                files.Count == 1 ? "1 file" : $"{files.Count} files", included: true));
        }
        if (Items.OfType<AssistantTextItem>().LastOrDefault()?.Text.Trim() is { Length: > 0 } reply)
        {
            parts.Add(new HandoverPart($"{AgentShortName}'s last reply", $"{AgentShortName}'s last reply:\n{Quoted(reply)}", null, included: true));
        }
        if (TodoList.Plans.LastOrDefault(p => p.State == PlanState.Approved)?.Text.Trim() is { Length: > 0 } plan)
        {
            parts.Add(new HandoverPart("The plan you approved", $"The plan I approved:\n{Quoted(plan)}", null, included: false));
        }
        // Reading and diffing the files is off the UI thread: a session can change many. How the session's last change left
        // a file when that's known, else the file now, as the diff view compares it.
        var changes = files.Where(f => f.BeforeKnown).Select(f => (f.DisplayPath, f.Before, f.AfterKnown ? f.After : null, f.AfterKnown, f.Path)).ToList();
        var diffs = await Task.Run(() => Diffs(changes));
        if (diffs.Count > 0)
        {
            parts.Add(new HandoverPart("The changes themselves, as diffs", "The changes so far:\n```diff\n" + string.Join("\n", diffs.Select(d => d.Text)) + "\n```",
                diffs.Count == 1 ? "1 file" : $"{diffs.Count} files", included: false));
        }
        return parts;

        static string Quoted(string text) => string.Join("\n", text.ReplaceLineEndings("\n").Split('\n').Select(line => $"> {line}"));
    }

    /// <summary>Each change as a unified diff, from before the session's first change to how its last change left the file.</summary>
    private static List<(string Path, string Text)> Diffs(IEnumerable<(string Path, string? Before, string? After, bool AfterKnown, string File)> changes)
    {
        var diffs = new List<(string, string)>();
        foreach (var (path, before, known, afterKnown, file) in changes)
        {
            var after = afterKnown ? known : ReadNow(file);
            if ((before?.Length ?? 0) + (after?.Length ?? 0) > MaxDiffFileLength || LineDiff.LooksBinary(before ?? "") || LineDiff.LooksBinary(after ?? ""))
            {
                continue;
            }
            var hunks = LineDiff.Hunks(before, after);
            if (hunks.Count == 0)
            {
                continue;
            }
            var text = new StringBuilder();
            text.Append("--- a/").Append(path).Append("\n+++ b/").Append(path);
            foreach (var hunk in hunks)
            {
                text.Append('\n').Append(hunk.Header);
                foreach (var line in hunk.Lines)
                {
                    text.Append('\n').Append(line.Op switch { DiffOp.Added => '+', DiffOp.Removed => '-', _ => ' ' }).Append(line.Text);
                }
            }
            diffs.Add((path, text.ToString()));
        }
        return diffs;
    }

    /// <summary>The file as it is now, unless it's gone or too big to diff for a message; null then.</summary>
    private static string? ReadNow(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.Length <= MaxDiffFileLength ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The message as it's carried by default, everything ticked that's ticked at first.</summary>
    internal async Task<string> HandoverMessageAsync() =>
        string.Join("\n\n", [HandoverLead, .. (await HandoverPartsAsync()).Where(p => p.IsIncluded).Select(p => p.Text)]);
}
