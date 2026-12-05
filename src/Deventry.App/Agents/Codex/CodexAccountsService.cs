using System.Runtime.CompilerServices;
using Deventry.Agents.Codex;
using Deventry.App.Services;
using Deventry.Core.Settings;
using Deventry.Core.Credentials;

namespace Deventry.App.Agents.Codex;

/// <summary>
/// Codex's accounts besides Default (DESIGN.md §18, "Agents side by side", step 8): an OpenAI API key, or another ChatGPT
/// sign-in, each a Codex home of Deventry's own (<see cref="CodexHomes"/>) that runs the user's own configuration and
/// keeps its sign-in in the OS credential store. Which one a folder's new Codex tabs run under, and a tab's own, follow
/// Claude Code's accounts. On the UI thread.
/// </summary>
public sealed class CodexAccountsService(AppServices services)
{
    private static readonly ConditionalWeakTable<AppServices, CodexAccountsService> Services = [];

    /// <summary>The one for <paramref name="services"/>.</summary>
    public static CodexAccountsService Of(AppServices services) => Services.GetValue(services, s => new CodexAccountsService(s));

    /// <summary>An account was added, renamed or removed, or a folder's changed.</summary>
    public event Action? Changed;

    private CodexState State => services.State.Agents.Get<CodexState>(CodexAgent.KindName);

    /// <summary>The accounts tabs can run under, in the order they were added.</summary>
    public IReadOnlyList<CodexAccount> All => [.. State.Accounts.Where(a => a.IsUsable)];

    public bool HasAccounts => All.Count > 0;

    public CodexAccount? Find(string? id) => id is null ? null : State.Accounts.FirstOrDefault(a => a.Id == id && a.IsUsable);

    /// <summary>The account <paramref name="folder"/>'s new Codex tabs run under; null for Default.</summary>
    public CodexAccount? ForFolder(string folder) =>
        State.FolderAccounts.FirstOrDefault(f => FolderHistory.SamePath(f.Key, folder)).Value is { } id ? Find(id) : null;

    public void SetForFolder(string folder, string? accountId)
    {
        foreach (var path in State.FolderAccounts.Keys.Where(p => FolderHistory.SamePath(p, folder)).ToList())
        {
            State.FolderAccounts.Remove(path);
        }
        if (Find(accountId) is { } account)
        {
            State.FolderAccounts[folder] = account.Id;
        }
        services.SaveState();
        Changed?.Invoke();
    }

    public string HomeOf(CodexAccount account) => CodexHomes.HomeOf(services.Paths, account.Id);

    /// <summary>
    /// Readies <paramref name="account"/>'s home for a tab to start in: the user's own configuration copied in, as it is
    /// now (<see cref="CodexHomes.Prepare"/>). Off the UI thread.
    /// </summary>
    public Task<string> PrepareHomeAsync(CodexAccount account)
    {
        var home = HomeOf(account);
        var userHome = services.Agents.Codex().Home;
        return Task.Run(() =>
        {
            CodexHomes.Prepare(home, userHome);
            return home;
        });
    }

    /// <summary>
    /// <b>Add an account</b> with an OpenAI API key: a home of its own, the user's configuration in it, and
    /// <c>codex login --with-api-key</c> there, the key on standard input, which Codex keeps in the credential store.
    /// </summary>
    /// <returns>The account, or why it couldn't be added.</returns>
    public async Task<(CodexAccount? Account, string? Error)> AddApiKeyAsync(string name, string apiKey, string color)
    {
        if (services.Agents.Codex().Auth is not { } auth)
        {
            return (null, "Codex isn't found.");
        }
        var account = new CodexAccount { Name = name.Trim(), Kind = CodexAccountKinds.ApiKey, Color = color };
        var home = await PrepareHomeAsync(account);
        var signIn = await auth.ForHome(home).LoginWithApiKeyAsync(apiKey);
        if (!signIn.SignedIn)
        {
            await ForgetHomeAsync(home);
            return (null, signIn.Text);
        }
        account.Status = signIn.Text;
        Add(account);
        return (account, null);
    }

    /// <summary>
    /// <b>Add an account</b> with another ChatGPT sign-in: a home of its own, and <c>codex login</c> there, in the browser,
    /// as Codex's own sign-in is (DESIGN.md §18, "Installing and signing in").
    /// </summary>
    public async Task<(CodexAccount? Account, string? Error)> AddChatGptAsync(string name, string color, Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        if (services.Agents.Codex().Auth is not { } auth)
        {
            return (null, "Codex isn't found.");
        }
        var account = new CodexAccount { Name = name.Trim(), Kind = CodexAccountKinds.ChatGpt, Color = color };
        var home = await PrepareHomeAsync(account);
        var signIn = await auth.ForHome(home).LoginAsync(onOutput, cancellationToken);
        if (!signIn.SignedIn)
        {
            await ForgetHomeAsync(home);
            return (null, signIn.Text);
        }
        account.Status = signIn.Text;
        Add(account);
        return (account, null);
    }

    private void Add(CodexAccount account)
    {
        State.Accounts.Add(account);
        services.SaveState();
        Changed?.Invoke();
    }

    public void Rename(CodexAccount account, string name)
    {
        if (name.Trim() is { Length: > 0 } trimmed && trimmed != account.Name)
        {
            account.Name = trimmed;
            services.SaveState();
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// <b>Remove</b>: signs the account's home out, deletes the entry Codex kept in the credential store, which
    /// <c>codex logout</c> leaves, and the home with its sessions. Folders that used it go back to Default.
    /// </summary>
    public async Task RemoveAsync(CodexAccount account)
    {
        State.Accounts.Remove(account);
        foreach (var folder in State.FolderAccounts.Where(f => f.Value == account.Id).Select(f => f.Key).ToList())
        {
            State.FolderAccounts.Remove(folder);
        }
        services.SaveState();
        Changed?.Invoke();
        var home = HomeOf(account);
        if (services.Agents.Codex().Auth is { } auth)
        {
            try
            {
                await auth.ForHome(home).LogoutAsync();
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
        }
        await ForgetHomeAsync(home);
    }

    /// <summary>The credential store's entry for <paramref name="home"/>, then the home itself.</summary>
    private async Task ForgetHomeAsync(string home)
    {
        try
        {
            await services.Accounts.Credentials.DeleteOtherAsync(CodexHomes.KeyringService, CodexHomes.KeyringAccount(home));
        }
        catch (CredentialStoreException)
        {
        }
        await Task.Run(() =>
        {
            try
            {
                if (Directory.Exists(home))
                {
                    Directory.Delete(home, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        });
    }
}
