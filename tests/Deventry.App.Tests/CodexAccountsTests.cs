using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.App.Agents.Codex;
using Deventry.App.Conversation;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Accounts;

namespace Deventry.App.Tests;

/// <summary>
/// Codex's accounts besides Default (DESIGN.md §18, "Agents side by side", step 8): each a Codex home of Deventry's own
/// that runs the user's own configuration, chosen per folder and per tab, and a folder group's <b>Account ▸</b> with a
/// section for each agent.
/// </summary>
public sealed class CodexAccountsTests
{
    /// <summary>An account as Settings would have added it, without signing in: the harness has no real Codex.</summary>
    private static CodexAccount AddAccount(TabTestHarness h, string name = "Work")
    {
        var account = new CodexAccount { Name = name, Kind = CodexAccountKinds.ChatGpt, Color = "#3DBE72" };
        h.Services.State.Agents.Get<CodexState>(CodexAgent.KindName).Accounts.Add(account);
        return account;
    }

    /// <summary>The user's own Codex folder, with a configuration of theirs.</summary>
    private static string UserHome(TabTestHarness h)
    {
        var home = Path.Combine(h.Root, "user-codex");
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, "config.toml"), "model = \"gpt-fake-2\"\n");
        h.Services.Agents.Codex().Home = home;
        return home;
    }

    private static async Task<TabViewModel> OpenCodexAsync(TabTestHarness h)
    {
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CodexAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Codex tab to start");
        return tab;
    }

    [Fact]
    public async Task A_folders_new_codex_tabs_run_in_its_accounts_home_with_the_users_configuration()
    {
        await using var h = new TabTestHarness();
        UserHome(h);
        var work = AddAccount(h);
        var accounts = CodexAccountsService.Of(h.Services);
        accounts.SetForFolder(h.WorkFolder, work.Id);

        var tab = await OpenCodexAsync(h);

        var home = accounts.HomeOf(work);
        Assert.Equal(work.Id, tab.CodexAccount?.Id);
        Assert.Equal(home, Assert.Single(h.CodexFactory.Launches).EnvironmentOverrides["CODEX_HOME"]);
        Assert.Equal("cli_auth_credentials_store = \"keyring\"\nmodel = \"gpt-fake-2\"\n", File.ReadAllText(Path.Combine(home, "config.toml")));
        // Its tag shows only where it isn't the folder's
        Assert.Null(tab.RowAccountTag);
        Assert.Equal("Work", tab.AccountName);
    }

    [Fact]
    public async Task Account_moves_a_codex_tab_and_its_session_file_into_the_accounts_home()
    {
        await using var h = new TabTestHarness();
        var userHome = UserHome(h);
        var work = AddAccount(h);
        var tab = await OpenCodexAsync(h);
        Assert.Null(tab.CodexAccount);
        // Its session's file, where Codex wrote it under Default
        var sessionId = tab.State.SessionId!;
        var transcript = CodexHistory.PlaceFor(userHome, sessionId, h.Time.GetUtcNow());
        Directory.CreateDirectory(Path.GetDirectoryName(transcript)!);
        File.WriteAllText(transcript, "{}\n");
        tab.State.TranscriptPath = transcript;

        var item = Assert.Single(tab.AccountMenu, i => i.Id == work.Id);
        await InlineDispatcher.RunAsync(() => ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand<string?>)item.Pick!).ExecuteAsync(work.Id));
        await TabTestHarness.Eventually(() => h.CodexFactory.Launches.Count == 2 && tab.Status == TabStatus.Idle && tab.IsSettled, "Codex to start again");

        var home = CodexAccountsService.Of(h.Services).HomeOf(work);
        Assert.Equal(work.Id, tab.State.AccountId);
        Assert.Equal(home, h.CodexFactory.Launches[1].EnvironmentOverrides["CODEX_HOME"]);
        Assert.NotNull(CodexHistory.Find(home, sessionId));
        Assert.Contains(tab.Items, i => i is NoteItem n && n.Text.StartsWith("This conversation goes on under Work", StringComparison.Ordinal));
        // Not the folder's account: its row says so
        Assert.Equal("Work", tab.RowAccountTag?.Name);
    }

    [Fact]
    public async Task A_folder_groups_account_menu_has_a_section_for_each_agent_with_accounts_the_usual_first()
    {
        await using var h = new TabTestHarness();
        h.Services.State.Accounts.Add(new ClaudeAccount { Name = "Studio", Kind = AccountKinds.ApiKey, Color = "#8A5CF6" });
        var work = AddAccount(h);
        await h.OpenTabAsync();
        await OpenCodexAsync(h);
        var group = Assert.Single(h.Shell.Groups);

        // Codex is the folder's usual now, so its section is first
        Assert.Equal(["Codex", "Default", "Work", "Claude Code", "Default", "Studio"], group.AccountMenu.Select(i => i.Name));
        Assert.Equal([true, false, false, true, false, false], group.AccountMenu.Select(i => i.IsHeader));

        // Picking Work sets the folder's Codex account, and its label's tag, Codex being its usual agent
        var pick = group.AccountMenu.Single(i => i.Id == work.Id);
        pick.Pick!.Execute(work.Id);
        Assert.Equal(work.Id, CodexAccountsService.Of(h.Services).ForFolder(h.WorkFolder)?.Id);
        Assert.Equal("Work", group.LabelAccountTag?.Name);
    }

    [Fact]
    public async Task Removing_an_account_deletes_its_home_and_the_credential_entry_codex_leaves()
    {
        await using var h = new TabTestHarness();
        var keys = new FakeCredentialStore();
        h.Services.Accounts.Credentials = keys;
        UserHome(h);
        var work = AddAccount(h);
        var accounts = CodexAccountsService.Of(h.Services);
        accounts.SetForFolder(h.WorkFolder, work.Id);
        var home = await accounts.PrepareHomeAsync(work);

        await InlineDispatcher.RunAsync(() => accounts.RemoveAsync(work));

        Assert.Empty(accounts.All);
        Assert.Null(accounts.ForFolder(h.WorkFolder));
        Assert.False(Directory.Exists(home));
        Assert.Equal([(CodexHomes.KeyringService, CodexHomes.KeyringAccount(home))], keys.OthersDeleted);
    }

    [Fact]
    public async Task A_claude_code_tab_keeps_claude_codes_folder_account_whatever_codexs_is()
    {
        await using var h = new TabTestHarness();
        var work = AddAccount(h);
        CodexAccountsService.Of(h.Services).SetForFolder(h.WorkFolder, work.Id);

        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: ClaudeCodeAgent.Instance));
        var claude = h.Shell.SelectedTab!;

        Assert.Null(claude.State.AccountId);
        Assert.Null(claude.Account);
    }
}
