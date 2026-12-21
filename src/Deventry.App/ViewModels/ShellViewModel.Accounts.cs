using Deventry.App.Services;
using Deventry.Core.Accounts;

namespace Deventry.App.ViewModels;

/// <summary>
/// The accounts in the sidebar (DESIGN.md §4, "Accounts"): which one each group's new tabs use, and keeping the groups'
/// and tabs' tags and <b>Account ▸</b> menus current as accounts come and go.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>The selected tab's account, which the header follows; null for Default.</summary>
    public ClaudeAccount? SelectedAccount => SelectedTab?.Account;

    /// <summary>The selected tab's agent, whose plan the header shows (DESIGN.md §18, "The usage header"); Claude Code with none.</summary>
    public Core.Agents.IAgentType SelectedAgent => SelectedTab?.Agent ?? AgentsService.Default;

    /// <summary>A tab moved to another account: the header follows if it's the selected one.</summary>
    internal void OnTabAccountChanged(TabViewModel tab)
    {
        if (tab == SelectedTab)
        {
            OnPropertyChanged(nameof(SelectedAccount));
        }
    }

    /// <summary>A new group: its account and its menu.</summary>
    private void SetUpGroupAccount(TabGroupViewModel group)
    {
        group.AccountChosen = SetGroupAccount;
        RefreshGroupAccount(group);
        RefreshWorktreeOffer(group);
    }

    /// <summary>
    /// The group's <b>Account ▸</b> and the tag on its label (DESIGN.md §18, "Agents side by side", step 8): a section for
    /// each agent with accounts besides Default that has tabs in the folder or is its usual, the usual first, each with the
    /// agent's name over it once there's more than one; and the usual agent's account as the tag.
    /// </summary>
    private void RefreshGroupAccount(TabGroupViewModel group)
    {
        var accounts = _services.Accounts;
        group.Account = accounts.Find(accounts.ForFolder(group.Folder));
        var usual = UsualAgentFor(group.Folder);
        IEnumerable<Core.Agents.IAgentType> agents = [usual, .. group.Tabs.Select(t => t.Agent)];
        var sections = agents.DistinctBy(a => a.Kind)
            .Select(a => (Agent: a, Items: AgentsService.Ui(a).FolderAccountMenu(_services, group.Folder)))
            .Where(s => s.Items is { Count: > 0 })
            .ToList();
        group.AccountMenu = sections.Count == 1 ? sections[0].Items!
            : [.. sections.SelectMany(s => (IEnumerable<AccountMenuItem>)[AccountMenuItem.Header(s.Agent.Name), .. s.Items!])];
        group.LabelAccountTag = AgentsService.Ui(usual).FolderAccountTag(_services, group.Folder);
    }

    /// <summary>
    /// <b>Account ▸</b> in a group's menu: the group's new tabs use the account, remembered for its folder. The tabs it
    /// has keep theirs; each has its own <b>Account ▸</b>.
    /// </summary>
    public void SetGroupAccount(TabGroupViewModel group, string? accountId) => _services.Accounts.SetForFolder(group.Folder, accountId);

    /// <summary>An agent's accounts, or a folder's, changed: every group's and tab's menus and tags follow.</summary>
    private void OnAccountsChanged()
    {
        foreach (var group in Groups)
        {
            RefreshGroupAccount(group);
        }
        foreach (var tab in AllTabs)
        {
            tab.AccountChanged();
        }
    }
}
