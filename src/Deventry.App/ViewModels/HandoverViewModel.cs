using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Core.Agents;
using Deventry.Usage;

namespace Deventry.App.ViewModels;

/// <summary>
/// How much room an agent has left for work handed over at a limit (DESIGN.md §18, "Agents side by side"), from the
/// readings the header shows.
/// </summary>
/// <param name="Fullness">The fuller of its session and weekly limits, 0 to 100; null when its limits aren't known.</param>
/// <param name="ResetsAt">When that one resets, when known.</param>
/// <param name="NoPlanLimits">A tab of it runs under an account with no plan limits: an API key, a cloud provider, a local model.</param>
/// <param name="AccountName">That account's name.</param>
public sealed record AgentRoom(double? Fullness, DateTimeOffset? ResetsAt, bool NoPlanLimits = false, string? AccountName = null)
{
    /// <summary>From here an agent is offered after one whose limits aren't known: it would stop soon.</summary>
    public const double NearlyOut = 90;

    public static AgentRoom Unknown { get; } = new(null, null);

    /// <summary>
    /// The fuller of <paramref name="reading"/>'s session and weekly limits; one whose reset has passed counts as empty.
    /// Unknown without either.
    /// </summary>
    public static AgentRoom From(UsageSnapshot? reading, DateTimeOffset now)
    {
        var limits = reading?.Limits.Where(l => l.Kind is LimitKind.Session or LimitKind.WeeklyAll).ToList();
        if (limits is not { Count: > 0 })
        {
            return Unknown;
        }
        var fullest = limits.Select(l => (Percent: l.ResetsAt is { } at && at <= now ? 0 : l.Percent, l.ResetsAt)).MaxBy(l => l.Percent);
        return new AgentRoom(fullest.Percent, fullest.Percent > 0 ? fullest.ResetsAt : null);
    }

    /// <summary>At its limit: it can't take the work until it resets.</summary>
    public bool IsFull => !NoPlanLimits && Fullness >= 100;

    /// <summary>Room first, then not known, then nearly out, then full.</summary>
    internal int Rank => IsFull ? 3 : NoPlanLimits ? 0 : Fullness is null ? 1 : Fullness >= NearlyOut ? 2 : 0;

    /// <summary>What the menu says of it: "38% used · resets at 16:10", "limits not known", "Studio · no plan limits".</summary>
    public string Describe(TimeProvider clock)
    {
        var resets = ResetsAt is { } at ? $" · resets {Core.Formats.When(at, clock)}" : "";
        return NoPlanLimits ? $"{AccountName ?? "Its account"} · no plan limits"
            : Fullness is not { } full ? "limits not known"
            : IsFull ? $"at its limit{resets}"
            : string.Create(CultureInfo.CurrentCulture, $"{full:0}% used{resets}");
    }

    /// <summary>
    /// <paramref name="candidates"/> in the order they're offered: the most room first, then those whose limits aren't
    /// known, then those nearly out, then those full; ties in the App's order, <paramref name="order"/>.
    /// </summary>
    public static IReadOnlyList<(IAgentType Agent, AgentRoom Room)> Order(IEnumerable<(IAgentType Agent, AgentRoom Room)> candidates, IReadOnlyList<IAgentType> order) =>
        [.. candidates.OrderBy(c => c.Room.Rank).ThenBy(c => c.Room.NoPlanLimits ? 0 : c.Room.Fullness ?? 0).ThenBy(c => IndexOf(order, c.Agent))];

    private static int IndexOf(IReadOnlyList<IAgentType> order, IAgentType agent)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i].Kind == agent.Kind)
            {
                return i;
            }
        }
        return order.Count;
    }
}

/// <summary>
/// An agent in <b>Continue in…</b>'s menu (DESIGN.md §18, "Agents side by side"): its room, the one offered first marked
/// <i>most room</i>, and one that can't take the work greyed with why.
/// </summary>
public sealed record HandoverAgentItem(IAgentType Agent, string Detail, bool IsFirst, bool CanTake, IAsyncRelayCommand<IAgentType> Pick)
{
    public string Name => IsFirst ? $"{Agent.Name} · most room" : Agent.Name;

    public string IconKey => Agent.IconKey;
}

/// <summary>One thing the work's first message can carry, with its size, ticked when it's carried.</summary>
public sealed partial class HandoverPart : ObservableObject
{
    public HandoverPart(string title, string text, string? count, bool included)
    {
        Title = title;
        Text = text;
        Tokens = Estimate(text);
        Size = count is null ? $"≈ {Core.Formats.Tokens(Tokens)} tokens" : $"{count} · ≈ {Core.Formats.Tokens(Tokens)} tokens";
        IsIncluded = included;
    }

    /// <summary>"What you asked: the first message and the last two".</summary>
    public string Title { get; }

    /// <summary>Its part of the message, under its own heading.</summary>
    public string Text { get; }

    public long Tokens { get; }

    /// <summary>"6 files · ≈ 150 tokens".</summary>
    public string Size { get; }

    [ObservableProperty]
    public partial bool IsIncluded { get; set; }

    /// <summary>About four characters a token, which is near enough for English and code to say what's big.</summary>
    internal static long Estimate(string text) => (text.Length + 3) / 4;
}

/// <summary>
/// <b>Continue in Codex</b>'s window (DESIGN.md §18, "Agents side by side", H): what the new tab's first message would carry,
/// each ticked as it's carried by default and with its size, before the tab opens. The message is still the user's to
/// trim and send.
/// </summary>
public sealed partial class HandoverViewModel : ObservableObject
{
    private readonly string _lead;
    private readonly Func<string, Task> _open;
    private readonly Action _close;

    /// <param name="lead">The message's first line, always carried.</param>
    /// <param name="open">Opens the tab with the message as its draft.</param>
    /// <param name="close">Takes the window away.</param>
    public HandoverViewModel(IAgentType agent, string lead, IReadOnlyList<HandoverPart> parts, Func<string, Task> open, Action close)
    {
        Agent = agent;
        _lead = lead;
        Parts = parts;
        _open = open;
        _close = close;
        foreach (var part in parts)
        {
            part.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(HandoverPart.IsIncluded))
                {
                    OnPropertyChanged(nameof(Total));
                }
            };
        }
    }

    public IAgentType Agent { get; }

    public IReadOnlyList<HandoverPart> Parts { get; }

    public string Title => $"Continue in {Agent.Name}";

    public string Lead => $"What the new {Agent.Name} tab's first message carries, for it to pick up from. Nothing is sent until you send it.";

    /// <summary>"≈ 1,040 tokens": the message with what's ticked.</summary>
    public string Total => $"≈ {Core.Formats.Tokens(HandoverPart.Estimate(_lead) + Parts.Where(p => p.IsIncluded).Sum(p => p.Tokens))} tokens";

    public string OpenText => $"Open {Agent.Name} tab";

    /// <summary>The message: its first line, then each part that's ticked.</summary>
    public string Message => string.Join("\n\n", [_lead, .. Parts.Where(p => p.IsIncluded).Select(p => p.Text)]);

    [RelayCommand]
    private Task OpenAsync()
    {
        var message = Message;
        _close();
        return _open(message);
    }

    [RelayCommand]
    private void Cancel() => _close();
}
