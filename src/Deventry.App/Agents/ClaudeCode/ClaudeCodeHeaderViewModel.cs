using System.ComponentModel;
using System.Windows.Input;
using Deventry.Agents.ClaudeCode;
using Deventry.App.Services;
using Deventry.Core;
using Microsoft.Extensions.Logging;

namespace Deventry.App.ViewModels;

/// <summary>
/// Claude Code in the header's agents (DESIGN.md §6, "The header's agents"): its account and plan from
/// <c>claude auth status</c> (the window's <see cref="AccountViewModel"/>, whose menu this takes over), its plan's limits,
/// and the other accounts its tabs run under, with their spend. It signs in through its own dialog.
/// </summary>
public sealed class ClaudeCodeHeaderViewModel : AgentHeaderViewModel
{
    private readonly AccountViewModel _account;
    private readonly ILogger _logger;

    public ClaudeCodeHeaderViewModel(MainWindowViewModel window) : base(window, ClaudeCodeAgent.Instance)
    {
        _account = window.Account;
        _logger = Services.Loggers.CreateLogger("Accounts");
        _account.PropertyChanged += OnAccountChanged;
        Services.Accounts.Changed += Refresh;
    }

    public override void Dispose()
    {
        _account.PropertyChanged -= OnAccountChanged;
        Services.Accounts.Changed -= Refresh;
        base.Dispose();
    }

    private void OnAccountChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AccountViewModel.Status) or nameof(AccountViewModel.NeedsSignIn))
        {
            Refresh();
        }
    }

    /// <summary>
    /// Signed in, as <c>claude auth status</c> says, or ready without it on an Ollama or llama.cpp account (DESIGN.md §18);
    /// null before it has said, or while Claude Code isn't found.
    /// </summary>
    public override bool? SignedIn => _account.NeedsSignIn ? false
        : _account.Status is null ? null
        : _account.IsSignedIn || Services.Accounts.HasLocalAccounts;

    /// <summary>Who it's signed in as, or, ready on an Ollama or llama.cpp account alone, the servers its tabs run on.</summary>
    public override string? AccountName => _account.IsSignedIn ? _account.Email ?? _account.Summary
        : RunsLocallyAlone ? string.Join(", ", Services.Accounts.All.Where(a => a.IsLocal).Select(a => a.KindName).Distinct())
        : null;

    public override string? PlanText => _account.PlanText;

    public override string? AccountDetail => RunsLocallyAlone ? "Not signed in to Claude: its tabs run on your own models."
        : _account.Organization ?? (_account.HasTokenNote ? _account.TokenNote : null);

    /// <summary>Ready without a Claude sign-in, on an Ollama or llama.cpp account (DESIGN.md §18).</summary>
    private bool RunsLocallyAlone => !_account.IsSignedIn && !_account.NeedsSignIn && _account.Status is not null && Services.Accounts.HasLocalAccounts;

    /// <summary>The session's projection, as the meters say it while a Claude Code tab is selected.</summary>
    public override string? LimitsNote =>
        string.Join(" ", new[] { Window.Usage is { ShownAgent: var shown, ProjectionText: { Length: > 0 } projection } && shown.Kind == Agent.Kind ? projection : null, base.LimitsNote }
            .Where(s => s is not null));

    public override string NoLimitsText => _account.IsSignedIn
        ? "Claude Code hasn't said the plan's limits yet."
        : "No plan's limits: Claude Code isn't signed in to a Claude account.";

    public override AgentHeaderAction? LimitsLink => _account.HeaderPlan is not null
        ? new($"{_account.HeaderPlanName} ›", _account.OpenHeaderPlanCommand)
        : null;

    public override IReadOnlyList<AgentHeaderAction> Actions
    {
        get
        {
            var actions = new List<AgentHeaderAction>();
            if (Window.Usage is { } usage)
            {
                actions.Add(new("Usage window", usage.OpenPanelCommand));
            }
            if (_account.HasBilling)
            {
                actions.Add(new(_account.BillingText, _account.OpenBillingCommand));
            }
            if (Window.Shell is { } shell)
            {
                actions.Add(new("Settings", shell.OpenSettingCommand, SettingsCategory.ClaudeCode + "#accounts"));
            }
            if (_account.IsSignedIn)
            {
                actions.Add(new("Sign out…", _account.SignOutCommand));
            }
            else if (RunsLocallyAlone)
            {
                actions.Add(new("Sign in to Claude", _account.BeginSignInCommand));
            }
            return actions;
        }
    }

    /// <summary>Claude Code signs in through its own dialog (DESIGN.md §11, "Signing in"), not its start screen panel.</summary>
    public override ICommand? SignInCommand => _account.BeginSignInCommand;

    protected override AgentSetupViewModel? CreateSignInPanel() => null;

    public override void OnDetailsOpened()
    {
        base.OnDetailsOpened();
        _ = ReadOtherAccountsAsync();
    }

    /// <summary>The accounts besides Default, with each one's spend today and this month, read off the UI thread.</summary>
    private async Task ReadOtherAccountsAsync()
    {
        var accounts = Services.Accounts.All;
        if (accounts.Count == 0 || Services.Usage is not { } tracker)
        {
            OtherAccounts = [.. accounts.Select(a => new AgentOtherAccount(a.Name, AccountTag.For(a, showDefault: false)?.Brush, a.KindName, ""))];
            return;
        }
        var now = Services.Time.GetLocalNow();
        try
        {
            var spend = await Task.Run(() => tracker.ReadRecorded(store => accounts.Select(a => a.IsLocal ? ((double, double)?)null
                : (store.GetSpend(a.Id, SpendPeriods.StartOfDay(now), a.Name), store.GetSpend(a.Id, SpendPeriods.StartOfMonth(now), a.Name))).ToList()));
            Services.Dispatcher.Post(() => OtherAccounts = [.. accounts.Select((a, i) => new AgentOtherAccount(a.Name, AccountTag.For(a, showDefault: false)?.Brush,
                a.IsLocal ? $"{a.KindName} · {Core.Accounts.LocalServers.Where(a.Local!.Address)}" : a.KindName,
                spend[i] is { } s ? $"{Formats.Dollars(s.Item1 + tracker.RunningSpend(a.Id))} today · {Formats.Dollars(s.Item2 + tracker.RunningSpend(a.Id))} this month" : ""))]);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't read the accounts' spend for the header.");
        }
    }
}
