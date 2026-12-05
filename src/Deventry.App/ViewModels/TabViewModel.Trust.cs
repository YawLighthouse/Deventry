using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Claude;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>One line of what a folder's configuration runs, on the trust card; new since the folder was trusted.</summary>
public sealed record TrustRow(string Kind, string Text, string File, bool IsNew = false);

/// <summary>What one agent would run from the folder, under its name on the trust card.</summary>
public sealed record TrustGroup(string AgentName, string IconKey, IReadOnlyList<TrustRow> Rows);

public partial class TabViewModel
{
    // ---- Folder trust (DESIGN.md §7, "Folder trust"; §18, "Agents side by side") -----------------------------------

    /// <summary>Messages sent while the tab asks about the folder: they go once the user has answered.</summary>
    private readonly List<PendingMessage> _heldForTrust = [];

    /// <summary>What the card listed, as <see cref="AppServices.TrustFolder"/> remembers it.</summary>
    private IReadOnlyList<string> _trustListed = [];

    /// <summary>
    /// What the folder's own configuration would make each agent run, the tab's own first, while the tab asks whether to
    /// trust the folder before it starts. Null when it isn't asking.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAskingTrust))]
    public partial IReadOnlyList<TrustGroup>? TrustGroups { get; private set; }

    public bool IsAskingTrust => TrustGroups is not null;

    /// <summary>The card asks again, about what's new since the folder was trusted.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrustText))]
    public partial bool IsTrustAskingAgain { get; private set; }

    public string TrustText => IsTrustAskingAgain
        ? $"{FolderName}'s own configuration has something new since you trusted it, marked New. These would run as the agents start and work here:"
        : $"{FolderName} has its own configuration for its agents. A tab never shows an agent's own question about a folder, so Deventry asks first: these would run as the agents start and work here.";

    /// <summary>
    /// <b>Start without it</b>: the tab's agent can leave the folder's configuration out, or has none of its own in it.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartWithoutTip), nameof(CantStartWithoutText))]
    public partial bool OffersStartWithout { get; private set; }

    public string StartWithoutTip => Agent.StartsWithoutFolderConfiguration
        ? $"{Agent.Name} starts without this folder's own settings, MCP servers and instructions"
        : $"{Agent.Name} starts here without your trusting the folder: it runs none of what's listed";

    /// <summary>Where the tab's agent has no way to start without the folder's configuration, the card says so.</summary>
    public string? CantStartWithoutText => IsAskingTrust && !OffersStartWithout
        ? $"{Agent.Name} can't start without the folder's own configuration: trust the folder, or close the tab."
        : null;

    /// <summary>The tab runs without the folder's own settings: the tab's menu offers to trust it after all.</summary>
    public bool IsWithoutFolderSettings => State.WithoutProjectSettings;

    /// <summary>
    /// Before the tab first starts in a folder that isn't trusted, or that has something new since it was trusted on the
    /// card, reads what the folder's configuration would make each agent run: the tab's own and every other that's set up.
    /// True when there's something, and the tab now asks instead of starting.
    /// </summary>
    private async Task<bool> AskTrustAsync()
    {
        if (State.WithoutProjectSettings || !_services.Settings.Agents.AskBeforeUsingFolderSettings)
        {
            return false;
        }
        var remembered = _services.IsFolderTrusted(Folder) ? _services.TrustedConfigurationOf(Folder) : null;
        if (_services.IsFolderTrusted(Folder) && remembered is null)
        {
            return false;
        }
        var found = await FolderConfigurationAsync();
        var listed = Listed(found);
        if (listed.Count == 0 || remembered is not null && listed.All(remembered.Contains))
        {
            return false;
        }
        _trustListed = listed;
        IsTrustAskingAgain = remembered is not null;
        OffersStartWithout = Agent.StartsWithoutFolderConfiguration || !found.Any(f => f.Agent.Kind == Agent.Kind);
        TrustGroups =
        [
            .. found.Select(f => new TrustGroup(f.Agent.Name, f.Agent.IconKey,
                [.. f.Settings.Select(s => new TrustRow(KindText(s.Kind), s.Text, s.File, IsNew: remembered is not null && !remembered.Contains(Fingerprint(f.Agent, s))))])),
        ];
        OnPropertyChanged(nameof(CantStartWithoutText));
        Status = TabStatus.NeedsInput;
        return true;
    }

    /// <summary>
    /// What the folder's own files would make each agent run (<see cref="IAgentType.FolderConfiguration"/>): the tab's
    /// own agent first, then every other that's set up here, those with nothing left out. Read off the UI thread.
    /// </summary>
    private Task<List<(IAgentType Agent, IReadOnlyList<ProjectSetting> Settings)>> FolderConfigurationAsync()
    {
        var folder = Folder;
        IAgentType[] agents = [Agent, .. AgentsService.AllTypes.Where(a => a.Kind != Agent.Kind && AgentsService.CanStart(_services, a))];
        return Task.Run(() => agents.Select(a => (Agent: a, Settings: a.FolderConfiguration(folder))).Where(f => f.Settings.Count > 0).ToList());
    }

    private static List<string> Listed(IEnumerable<(IAgentType Agent, IReadOnlyList<ProjectSetting> Settings)> found) =>
        [.. found.SelectMany(f => f.Settings.Select(s => Fingerprint(f.Agent, s)))];

    private static string Fingerprint(IAgentType agent, ProjectSetting setting) => $"{agent.Kind}|{setting.Kind}|{setting.File}|{setting.Text}";

    private static string KindText(ProjectSettingKind kind) => kind switch
    {
        ProjectSettingKind.Hook => "Hook",
        ProjectSettingKind.Helper => "Command",
        ProjectSettingKind.Environment => "Environment variables",
        ProjectSettingKind.McpServer => "MCP server",
        ProjectSettingKind.Plugin => "Plugin",
        ProjectSettingKind.SkillHook => "Skill with hooks",
        ProjectSettingKind.AllowRule => "Allowed without asking",
        _ => kind.ToString(),
    };

    /// <summary>
    /// <b>Trust this folder</b>, for every agent: on the card, the tab starts with the folder's configuration; from the
    /// tab's menu, in a tab that started without it, its session starts again with it, where leaving it out changed it.
    /// </summary>
    [RelayCommand]
    private async Task TrustFolderAsync()
    {
        var listed = IsAskingTrust ? _trustListed : Listed(await FolderConfigurationAsync());
        _services.TrustFolder(Folder, listed);
        var restart = State.WithoutProjectSettings && _session is not null && Agent.StartsWithoutFolderConfiguration;
        State.WithoutProjectSettings = false;
        _services.SaveState();
        OnPropertyChanged(nameof(IsWithoutFolderSettings));
        if (restart)
        {
            await StopSessionAsync();
            _conversation.AddNote($"Trusted {FolderName}. Started again with its own configuration.");
        }
        TrustGroups = null;
        if (_session is null)
        {
            Status = TabStatus.NotStarted;
        }
        await StartAndSendHeldAsync();
    }

    /// <summary>
    /// <b>Start without it</b>: the tab's agent starts without the folder's configuration (Claude Code without its
    /// settings, MCP servers and CLAUDE.md), or, having none of its own there, without the folder being trusted.
    /// </summary>
    [RelayCommand]
    private async Task StartWithoutFolderSettingsAsync()
    {
        if (!OffersStartWithout)
        {
            return;
        }
        State.WithoutProjectSettings = true;
        _services.SaveState();
        OnPropertyChanged(nameof(IsWithoutFolderSettings));
        TrustGroups = null;
        Status = TabStatus.NotStarted;
        _conversation.AddNote(Agent.StartsWithoutFolderConfiguration
            ? $"Started without {FolderName}'s own settings, MCP servers and instructions. To use them, choose Trust this folder in the tab's menu."
            : $"Started without trusting {FolderName}: {Agent.Name} runs none of what its configuration lists. To trust it, choose Trust this folder in the tab's menu.");
        await StartAndSendHeldAsync();
    }

    private async Task StartAndSendHeldAsync()
    {
        await EnsureStartedAsync();
        var held = _heldForTrust.ToArray();
        _heldForTrust.Clear();
        foreach (var message in held)
        {
            await SendRawAsync(message.Text, message.Images, message.Suffix, message.Stamp);
        }
    }
}
