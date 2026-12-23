using Deventry.Agents.Codex;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// Settings → Agents → Codex (DESIGN.md §18, "Codex, a second agent"): the Codex Deventry found, or installing it; its own
/// sign-in and its accounts besides it (<c>CodexPage.Accounts.cs</c>); and how a new Codex tab starts. What applies to both agents is All agents' (<see cref="AllAgentsPage"/>).
/// Dispose it with the window.
/// </summary>
public sealed partial class CodexPage : SettingsPage, IDisposable
{
    public CodexPage(SettingsContext context) : base(context, SettingsCategory.Codex)
    {
        Section("installed", "Codex",
        [
            Info("agents.codex.found", "Found", keywords: ["installed", "version", "look again", "install codex"]),
            Info("agents.codex.version", "Installed version", keywords: ["installed with", "update now", "what's new"]),
            Setting("agents.codex.updates", "Updates", s => s.Agents.Codex().Updates, (s, v) => s.Agents.Codex().Updates = v,
                AgentUpdateChoice.Description, keywords: [.. AgentUpdateChoice.Keywords, "update codex"]),
            Setting("agents.codex.path", "Path to codex", s => s.Agents.Codex().Path, (s, v) => s.Agents.Codex().Path = v,
                "Empty finds Codex by itself: on your PATH, or where its installer puts it.", keywords: ["executable", "binary", "location", "openai"]),
        ], description: "OpenAI's coding agent. Deventry runs it through codex app-server, a tab at a time.");
        Section("account", "Accounts",
        [
            Info("agents.codex.account", "Default", "Your own sign-in, as codex login does in a terminal: with your ChatGPT account in the browser.",
                keywords: ["sign in", "sign out", "login", "logout", "chatgpt", "openai"]),
            Info("agents.codex.accounts", "Add an account", "An OpenAI API key, or another ChatGPT sign-in, for a folder's or a tab's Codex tabs to run under, from their Account menu.",
                "Each is a Codex folder of Deventry's own, which runs your own Codex configuration and keeps its sign-in in your credential store. Its tabs' sessions are kept there.",
                ["api key", "openai", "accounts", "chatgpt", "work account", "second account"]),
        ], description: "What Codex tabs run under. A folder remembers its own; each tab's Account menu changes it.");
        Section("newTabs", "New Codex tabs",
        [
            Setting("agents.codex.newTabs.model", "Model", s => s.Agents.Codex().NewTabs.Model, (s, v) => s.Agents.Codex().NewTabs.Model = v,
                "Which model new Codex tabs start with. Codex's default leaves the choice to Codex.", keywords: ["gpt", "model"]),
            Setting("agents.codex.newTabs.effort", "Effort", s => s.Agents.Codex().NewTabs.Effort, (s, v) => s.Agents.Codex().NewTabs.Effort = v,
                "How hard the model thinks before it answers.", keywords: ["default effort", "thinking", "reasoning"]),
            Setting("agents.codex.newTabs.mode", "Mode", s => s.Agents.Codex().NewTabs.Mode, (s, v) => s.Agents.Codex().NewTabs.Mode = v,
                "What Codex may do without asking. Each tab can change it.", keywords: ["sandbox", "approval", "read only", "full access", "plan"]),
        ], description: "These apply to tabs started after a change.");
        Setup = new CodexSetupViewModel(Services);
        LoadAccounts();
    }

    public override string IconKey => "IconAgentCodex";

    public override string Description => "Codex, the second agent: finding or installing it, its sign-in, and how its tabs start.";

    /// <summary>Finding or installing Codex, and its sign-in, as the setup and sign-in screens offer them.</summary>
    public CodexSetupViewModel Setup { get; }

    public void Dispose()
    {
        DisposeAccounts();
        Setup.Dispose();
    }

    public string? CodexPath
    {
        get => Settings.Agents.Codex().Path;
        set => Set(string.IsNullOrWhiteSpace(value) ? null : value.Trim(), v => Settings.Agents.Codex().Path = v);
    }

    // ---- Its updates --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Version, install method, update checks and <b>Update now</b> (DESIGN.md §12): the sidebar's badge's. Null before
    /// Codex is found.
    /// </summary>
    public AgentUpdateViewModel? Updates => Context.UpdatesOf(CodexAgent.Instance);

    public bool HasUpdates => Updates is not null;

    public IReadOnlyList<AgentUpdateChoice> UpdateChoices => AgentUpdateChoice.All;

    /// <summary><b>Updates</b>: tell, install by themselves, or don't check (DESIGN.md §12, "Each agent's updates").</summary>
    public AgentUpdateChoice UpdatesChoice
    {
        get => AgentUpdateChoice.Of(Settings.Agents.Codex().Updates);
        set => Set(value?.Mode ?? AgentUpdateMode.Tell, v => Settings.Agents.Codex().Updates = v);
    }

    // ---- New Codex tabs ------------------------------------------------------------------------------------------------

    private NewTabModelChoices Models => field ??= new NewTabModelChoices(Services.Agents.Codex().Models, "Codex");

    private AgentNewTabSettings NewTabs => Settings.Agents.Codex().NewTabs;

    /// <summary>
    /// The Model dropdown's choices: Codex's own default, then the models Codex last offered on this machine. They're kept as
    /// they were when the page was shown, as swapping them while a choice is being made would upset the dropdown, so a saved
    /// model that isn't offered stays in the list for as long as the page is.
    /// </summary>
    public IReadOnlyList<Choice> ModelChoices => _modelChoices ??= Models.ModelChoices(NewTabs.Model);

    private IReadOnlyList<Choice>? _modelChoices;

    /// <summary>Codex lists its models as a tab starts, which can be while the window is open: the page reads them again as it's shown.</summary>
    public override void OnShown()
    {
        _modelChoices = null;
        OnPropertyChanged(nameof(ModelChoices));
        OnModelChanged();
    }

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

    /// <summary>What the model, the effort and the line under the model show, read again.</summary>
    private void OnModelChanged()
    {
        OnPropertyChanged(nameof(DefaultModel));
        OnPropertyChanged(nameof(ModelNote));
        OnPropertyChanged(nameof(EffortChoices));
        OnPropertyChanged(nameof(DefaultEffort));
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

    public IReadOnlyList<AgentMode> ModeChoices => CodexAgent.Instance.Modes.Choices;

    public AgentMode DefaultMode
    {
        get => ModeChoices.First(c => c.Value == CodexModes.Normalize(Settings.Agents.Codex().NewTabs.Mode));
        set
        {
            if (value is not null)
            {
                Set(value.Value == CodexModes.Auto ? null : value.Value, v => Settings.Agents.Codex().NewTabs.Mode = v);
            }
        }
    }
}
