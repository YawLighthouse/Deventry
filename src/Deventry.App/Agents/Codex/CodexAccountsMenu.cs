using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Deventry.Agents.Codex;
using Deventry.App.Services;
using Deventry.App.ViewModels;

namespace Deventry.App.Agents.Codex;

/// <summary>Codex's accounts as the menus and tags show them (DESIGN.md §18, "Agents side by side", step 8).</summary>
public static class CodexAccountsMenu
{
    /// <summary>Default, then each account, <paramref name="chosen"/> ticked.</summary>
    public static IReadOnlyList<AccountMenuItem> Items(CodexAccountsService accounts, string? chosen, IRelayCommand<string?> pick) =>
    [
        new(null, AccountsService.DefaultName, chosen is null, null, pick),
        .. accounts.All.Select(a => new AccountMenuItem(a.Id, a.Name, a.Id == chosen, Brush(a), pick)),
    ];

    public static AccountTag Tag(CodexAccount account) =>
        AccountTag.Of(account.Name, account.Color, $"Runs Codex under {account.Name}, {(account.IsApiKey ? "an OpenAI API key" : "another ChatGPT sign-in")}");

    private static SolidColorBrush Brush(CodexAccount account) => new(Color.TryParse(account.Color, out var color) ? color : Colors.Gray);
}
