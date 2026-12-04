using System.Text;
using Deventry.App.Conversation;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Sessions;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>
/// <b>Continue in Codex</b> (or <b>in Claude Code</b>, <b>in GitHub Copilot</b>) on the limit bar (DESIGN.md §18,
/// "Continuing in the other agent"): while Settings → All agents offers it, a tab stopped at its agent's usage limit opens
/// a tab of another agent in its folder, whose first message, a draft the user sends, hands the work over.
/// </summary>
public sealed partial class TabViewModel
{
    /// <summary>
    /// The agent the work would go on in: the first other one that can start, in the App's order, so Claude Code from any
    /// other; null when none can.
    /// </summary>
    public IAgentType? OtherAgent => AgentsService.OtherThan(_services, Agent);

    /// <summary>The bar offers it: the tab waits for its agent's limit, the setting is on, and another agent can start.</summary>
    public bool OffersOtherAgent => LimitWait is { Cause: LimitWaitCause.Limit } && _services.Settings.Agents.OfferOtherAgentAtLimit
        && OtherAgent is not null;

    public string ContinueInOtherAgentText => OtherAgent is { } other ? $"Continue in {other.Name}" : "";

    public string ContinueInOtherAgentTip => OtherAgent is { } other
        ? $"Open a {other.Name} tab in this folder, with a first message that hands this work over: what you asked, the to-do list, the files changed and the last reply. It's yours to send. This tab waits for its reset."
        : "";

    [RelayCommand]
    private Task ContinueInOtherAgentAsync() => OtherAgent is { } other
        ? _shell.ContinueInAgentAsync(this, other, $"{DisplayName} ({other.ShortName})", HandoverMessage())
        : Task.CompletedTask;

    /// <summary>
    /// The first message of the other agent's tab: what the user asked, the to-do list and its state, the files changed
    /// so far, and the last reply.
    /// </summary>
    internal string HandoverMessage()
    {
        var text = new StringBuilder();
        text.AppendLine($"Please carry on with this work. {Agent.Name} was doing it in this folder and stopped at its usage limit.");
        var prompts = Items.OfType<UserMessageItem>().Select(m => m.Text.Trim()).Where(t => t.Length > 0).ToList();
        if (prompts.Count > 0)
        {
            text.AppendLine().AppendLine("What I asked:");
            foreach (var prompt in prompts.Count > 3 ? [prompts[0], .. prompts[^2..]] : prompts)
            {
                text.AppendLine(Quoted(prompt));
            }
        }
        if (TodoList.Items.Count > 0)
        {
            text.AppendLine().AppendLine("The to-do list:");
            foreach (var todo in TodoList.Items)
            {
                text.AppendLine($"- [{(todo.Status == "completed" ? "x" : todo.Status == "in_progress" ? "~" : " ")}] {todo.Content}");
            }
        }
        var changed = ChangedFiles.Files.Select(f => f.DisplayPath).Distinct(StringComparer.Ordinal).ToList();
        if (changed.Count > 0)
        {
            text.AppendLine().AppendLine("Files changed so far:");
            foreach (var path in changed)
            {
                text.AppendLine($"- {path}");
            }
        }
        if (Items.OfType<AssistantTextItem>().LastOrDefault()?.Text.Trim() is { Length: > 0 } reply)
        {
            text.AppendLine().AppendLine($"{AgentShortName}'s last reply:").AppendLine(Quoted(reply));
        }
        // The same on every system, as the composer keeps it.
        return text.ToString().ReplaceLineEndings("\n").TrimEnd();

        static string Quoted(string text) => string.Join("\n", text.ReplaceLineEndings("\n").Split('\n').Select(line => $"> {line}"));
    }
}
