using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Agents.Copilot;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// Settings → Agents → GitHub Copilot (DESIGN.md §18, "GitHub Copilot CLI, a third agent"): the Copilot CLI Deventry
/// found, the GitHub host it signs in to and its own sign-in, and how a new Copilot tab starts. What applies to every agent
/// is All agents' (<see cref="AllAgentsPage"/>). Dispose it with the window.
/// </summary>
public sealed partial class CopilotPage : SettingsPage, IDisposable
{
    public CopilotPage(SettingsContext context) : base(context, SettingsCategory.Copilot)
    {
        Section("installed", "GitHub Copilot",
        [
            Info("agents.copilot.found", "Found", keywords: ["installed", "version", "look again", "copilot cli"]),
            Info("agents.copilot.version", "Installed version", keywords: ["installed with", "update now", "what's new"]),
            Setting("agents.copilot.updates", "Updates", s => s.Agents.Copilot().Updates, (s, v) => s.Agents.Copilot().Updates = v,
                AgentUpdateChoice.Description, keywords: [.. AgentUpdateChoice.Keywords, "update copilot", "copilot update"]),
            Setting("agents.copilot.path", "Path to copilot", s => s.Agents.Copilot().Path, (s, v) => s.Agents.Copilot().Path = v,
                "Empty finds GitHub Copilot CLI by itself: on your PATH, or where its installers put it.", keywords: ["executable", "binary", "location", "github"]),
        ], description: "GitHub's coding agent. Deventry runs it through its Agent Client Protocol endpoint, a tab at a time.");
        Section("account", "Account",
        [
            Info("agents.copilot.account", "Signed in", "Copilot signs itself in, as copilot login does in a terminal: with your GitHub account in the browser.",
                keywords: ["sign in", "sign out", "login", "logout", "github"]),
            Setting("agents.copilot.host", "GitHub host", s => s.Agents.Copilot().Host, (s, v) => s.Agents.Copilot().Host = v,
                "Empty signs in to github.com. A GitHub Enterprise Cloud host with data residency, such as example.ghe.com, signs in there instead.",
                keywords: ["enterprise", "ghe", "data residency", "server"]),
        ]);
        Section("newTabs", "New GitHub Copilot tabs",
        [
            Setting("agents.copilot.newTabs.model", "Model", s => s.Agents.Copilot().NewTabs.Model, (s, v) => s.Agents.Copilot().NewTabs.Model = v,
                "Which model new Copilot tabs start with. Copilot's default leaves the choice to Copilot.", keywords: ["model", "auto", "fusion"]),
            Setting("agents.copilot.newTabs.effort", "Effort", s => s.Agents.Copilot().NewTabs.Effort, (s, v) => s.Agents.Copilot().NewTabs.Effort = v,
                "How hard the model thinks before it answers.", keywords: ["default effort", "thinking", "reasoning", "tier", "fusion"]),
            Setting("agents.copilot.newTabs.mode", "Mode", s => s.Agents.Copilot().NewTabs.Mode, (s, v) => s.Agents.Copilot().NewTabs.Mode = v,
                "What Copilot may do without asking. Each tab can change it.", keywords: ["agent", "plan", "autopilot", "approval"]),
        ], description: "These apply to tabs started after a change.");
        Section("sessions", "Sessions",
        [
            Info("agents.copilot.sessions", "Syncing", "GitHub Copilot keeps its sessions itself, on this machine. History lists them here, but they don't sync to your other machines through the session library, and a Copilot tab has no Sync to other machines.",
                keywords: ["sync", "session library", "other machines", "history", "session-state"]),
        ]);
        Services.Agents.Copilot().Changed += OnRuntimeChanged;
    }

    public override string IconKey => "IconAgentCopilot";

    public override string Description => "GitHub Copilot CLI: finding it, its sign-in, and how its tabs start.";

    public void Dispose() => Services.Agents.Copilot().Changed -= OnRuntimeChanged;

    private CopilotRuntime Runtime => Services.Agents.Copilot();

    /// <summary>What looking for it found: its version and path, or why it can't be used.</summary>
    public string FoundText => Runtime.Found switch
    {
        null => "Looking for GitHub Copilot CLI…",
        { Install: { } install, IsUsable: true } => $"Version {install.Version}, at {install.Path}",
        { Detail: { } detail } => detail,
        _ => "GitHub Copilot CLI wasn't found.",
    };

    public bool IsFound => Runtime.Auth is not null;

    /// <summary>Who Copilot says it's signed in as, or that it isn't.</summary>
    public string SignInText => !IsFound ? "Copilot signs in once Deventry has found it."
        : Runtime.SignedIn switch
        {
            null => "Copilot hasn't said whether it's signed in yet.",
            false => "Copilot isn't signed in.",
            true => Runtime.Account?.Email is { } login ? $"Signed in as {login}." : "Signed in.",
        };

    public bool CanSignIn => IsFound && Runtime.SignedIn != true && !IsBusy;

    public bool CanSignOut => IsFound && Runtime.SignedIn == true && !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSignIn), nameof(CanSignOut))]
    public partial bool IsBusy { get; set; }

    /// <summary>What the last sign-in or sign-out said, when it didn't work.</summary>
    [ObservableProperty]
    public partial string? SignInProblem { get; set; }

    [RelayCommand]
    private async Task LookAgainAsync()
    {
        IsBusy = true;
        try
        {
            await Runtime.LocateCopilotAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (Runtime.Auth is not { } auth)
        {
            return;
        }
        IsBusy = true;
        SignInProblem = null;
        try
        {
            var result = await auth.SignInAsync();
            SignInProblem = result.Succeeded ? null : result.Text;
            await Runtime.CheckSignInAsync(Services.Paths.DataDirectory);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        if (Runtime.Auth is not { } auth)
        {
            return;
        }
        IsBusy = true;
        SignInProblem = null;
        try
        {
            var result = await auth.SignOutAsync(Services.Paths.DataDirectory);
            SignInProblem = result.Succeeded ? null : result.Text;
            if (result.Succeeded)
            {
                Runtime.ReportSignedOut();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public string? CopilotPath
    {
        get => Settings.Agents.Copilot().Path;
        set => Set(string.IsNullOrWhiteSpace(value) ? null : value.Trim(), v => Settings.Agents.Copilot().Path = v);
    }

    public string? Host
    {
        get => Settings.Agents.Copilot().Host;
        set => Set(string.IsNullOrWhiteSpace(value) ? null : CopilotHost.Normalize(value) ?? value.Trim(), v => Settings.Agents.Copilot().Host = v);
    }

    // ---- Its updates --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Version, install method, update checks and <b>Update now</b> (DESIGN.md §12): the sidebar's badge's. Null before
    /// GitHub Copilot is found.
    /// </summary>
    public AgentUpdateViewModel? Updates => Context.UpdatesOf(CopilotAgent.Instance);

    public bool HasUpdates => Updates is not null;

    public IReadOnlyList<AgentUpdateChoice> UpdateChoices => AgentUpdateChoice.All;

    /// <summary><b>Updates</b>: tell, install by themselves, or don't check (DESIGN.md §12, "Each agent's updates").</summary>
    public AgentUpdateChoice UpdatesChoice
    {
        get => AgentUpdateChoice.Of(Settings.Agents.Copilot().Updates);
        set => Set(value?.Mode ?? AgentUpdateMode.Tell, v => Settings.Agents.Copilot().Updates = v);
    }

    // ---- New Copilot tabs ----------------------------------------------------------------------------------------------

    private NewTabModelChoices Models => field ??= new NewTabModelChoices(Runtime.Models, "Copilot");

    private AgentNewTabSettings NewTabs => Settings.Agents.Copilot().NewTabs;

    /// <summary>
    /// The Model dropdown's choices: Copilot's own default, then the account's models, Auto (Fusion) among them. They're kept
    /// until the models change or the page is shown again, as swapping them while a choice is being made would upset the
    /// dropdown, so a saved model that isn't offered stays in the list for as long as the page is shown.
    /// </summary>
    public IReadOnlyList<Choice> ModelChoices => _modelChoices ??= Models.ModelChoices(NewTabs.Model);

    private IReadOnlyList<Choice>? _modelChoices;

    public Choice DefaultModel
    {
        get => ModelChoices.FirstOrDefault(c => c.Value == NewTabs.Model) ?? new Choice(NewTabs.Model, NewTabs.Model ?? "");
        set
        {
            if (value is not null)
            {
                ChooseModel(value.Value);
            }
        }
    }

    private void ChooseModel(string? id)
    {
        if (id != NewTabs.Model)
        {
            // An effort the new model doesn't offer goes back to its default.
            var effort = Models.EffortKept(id, NewTabs.Effort);
            Set(id, v =>
            {
                NewTabs.Model = v;
                NewTabs.Effort = effort;
            }, nameof(DefaultModel));
        }
        OnModelChanged();
    }

    /// <summary>What the model, the effort and the lines under them show, read again.</summary>
    private void OnModelChanged()
    {
        OnPropertyChanged(nameof(DefaultModel));
        OnPropertyChanged(nameof(ModelNote));
        OnPropertyChanged(nameof(EffortChoices));
        OnPropertyChanged(nameof(DefaultEffort));
        OnPropertyChanged(nameof(EffortNote));
    }

    public string? ModelNote => Models.ModelNote(NewTabs.Model);

    public IReadOnlyList<Choice> EffortChoices => Models.EffortChoices(NewTabs.Model, NewTabs.Effort);

    public Choice DefaultEffort
    {
        get => EffortChoices.First(c => c.Value == NewTabs.Effort);
        set
        {
            if (value is not null)
            {
                Set(value.Value, v => NewTabs.Effort = v);
            }
        }
    }

    /// <summary>Auto (Fusion)'s effort is its tier: a line says so while it's the model chosen, and none otherwise.</summary>
    public string? EffortNote => Models.EffortNote(NewTabs.Model);

    public IReadOnlyList<AgentMode> ModeChoices => CopilotAgent.Instance.Modes.Choices;

    public AgentMode DefaultMode
    {
        get => ModeChoices.First(c => c.Value == CopilotModes.Normalize(Settings.Agents.Copilot().NewTabs.Mode));
        set
        {
            if (value is not null)
            {
                Set(value.Value == CopilotModes.Agent ? null : value.Value, v => Settings.Agents.Copilot().NewTabs.Mode = v);
            }
        }
    }

    private void OnRuntimeChanged()
    {
        OnPropertyChanged(nameof(FoundText));
        OnPropertyChanged(nameof(IsFound));
        OnPropertyChanged(nameof(SignInText));
        OnPropertyChanged(nameof(CanSignIn));
        OnPropertyChanged(nameof(CanSignOut));
        // The models the account offers arrive with its sign-in check.
        ReadModelsAgain();
    }

    /// <summary>A Copilot tab's start says its models too, which can be while the window is open: the page reads them again as it's shown.</summary>
    public override void OnShown() => ReadModelsAgain();

    private void ReadModelsAgain()
    {
        _modelChoices = null;
        OnPropertyChanged(nameof(ModelChoices));
        OnModelChanged();
    }
}
