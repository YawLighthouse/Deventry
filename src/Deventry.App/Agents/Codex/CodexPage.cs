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
                "Empty uses Codex's own default.", keywords: ["gpt", "model"]),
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

    // ---- New Codex tabs ------------------------------------------------------------------------------------------------

    public string? DefaultModel
    {
        get => Settings.Agents.Codex().NewTabs.Model;
        set => Set(string.IsNullOrWhiteSpace(value) ? null : value.Trim(), v => Settings.Agents.Codex().NewTabs.Model = v);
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
