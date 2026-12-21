using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Agents.Codex;
using Deventry.App.Agents.Codex;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// An account on Codex's page (DESIGN.md §18, "Agents side by side", step 8): its name, kind and what Codex last said
/// of its sign-in, and <b>Remove</b>, which asks first, as it deletes the account's Codex home and its sessions with it.
/// </summary>
public sealed partial class CodexAccountRow(CodexAccount account, Func<CodexAccount, Task> remove) : ObservableObject
{
    public CodexAccount Account => account;

    public string Name => account.Name;

    /// <summary>"OpenAI API key · API key configured - sk-ab***xy12".</summary>
    public string Detail => account.Status is { Length: > 0 } status ? $"{account.KindName} · {status}" : account.KindName;

    public string Color => account.Color;

    public InlineConfirmation Remove { get; } = new(() => remove(account));
}

/// <summary>A kind of Codex account <b>Add an account</b> offers.</summary>
public sealed record CodexAccountKindChoice(string Kind, string Label, string Description)
{
    public override string ToString() => Label;
}

/// <summary>Codex's <b>Accounts</b>: Default, its own sign-in, then the accounts besides it, and adding one.</summary>
public sealed partial class CodexPage
{
    private CodexAccountsService CodexAccounts => CodexAccountsService.Of(Services);

    public ObservableCollection<CodexAccountRow> Accounts { get; } = [];

    public IReadOnlyList<CodexAccountKindChoice> AccountKinds { get; } =
    [
        new(CodexAccountKinds.ApiKey, "OpenAI API key", "Billed by the token on the OpenAI platform, with no plan limits. Codex keeps the key in your credential store."),
        new(CodexAccountKinds.ChatGpt, "Another ChatGPT sign-in", "A second plan, such as a work account, with its own limits. You sign in in the browser, as Codex does."),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAddingApiKey))]
    [NotifyCanExecuteChangedFor(nameof(AddAccountCommand))]
    public partial CodexAccountKindChoice? NewAccountKind { get; set; }

    public bool IsAddingApiKey => NewAccountKind?.Kind == CodexAccountKinds.ApiKey;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddAccountCommand))]
    public partial string NewAccountName { get; set; } = "";

    /// <summary>The key as it's typed; it goes to <c>codex login</c> on standard input, and is cleared once it has.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddAccountCommand))]
    public partial string NewAccountKey { get; set; } = "";

    /// <summary>Signing in, or why the last account couldn't be added.</summary>
    [ObservableProperty]
    public partial string? AddAccountText { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddAccountCommand))]
    public partial bool IsAddingAccount { get; private set; }

    private void LoadAccounts()
    {
        NewAccountKind = AccountKinds[0];
        RefreshAccounts();
        CodexAccounts.Changed += RefreshAccounts;
    }

    private void RefreshAccounts()
    {
        Accounts.Clear();
        foreach (var account in CodexAccounts.All)
        {
            Accounts.Add(new CodexAccountRow(account, CodexAccounts.RemoveAsync));
        }
    }

    private bool CanAddAccount() => !IsAddingAccount && NewAccountKind is not null && NewAccountName.Trim().Length > 0
        && (!IsAddingApiKey || NewAccountKey.Trim().Length > 0);

    /// <summary><b>Add</b>: makes the account's Codex home and signs in there, with the key or in the browser.</summary>
    [RelayCommand(CanExecute = nameof(CanAddAccount))]
    private async Task AddAccountAsync()
    {
        IsAddingAccount = true;
        var color = TabGroupViewModel.ToHex(GroupColors.Next([.. CodexAccounts.All.Select(a => Avalonia.Media.Color.TryParse(a.Color, out var c) ? c : default)]));
        try
        {
            if (IsAddingApiKey)
            {
                AddAccountText = "Signing in with the key…";
                var key = NewAccountKey;
                NewAccountKey = "";
                var (account, error) = await CodexAccounts.AddApiKeyAsync(NewAccountName, key, color);
                AddAccountText = account is null ? $"Couldn't add it: {error}" : null;
            }
            else
            {
                AddAccountText = "Sign in in the browser Codex opened…";
                var (account, error) = await CodexAccounts.AddChatGptAsync(NewAccountName, color);
                AddAccountText = account is null ? $"Couldn't sign in: {error}" : null;
            }
            if (AddAccountText is null)
            {
                NewAccountName = "";
            }
        }
        finally
        {
            IsAddingAccount = false;
        }
    }

    private void DisposeAccounts() => CodexAccounts.Changed -= RefreshAccounts;
}
