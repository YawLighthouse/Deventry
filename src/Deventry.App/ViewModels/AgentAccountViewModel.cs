using Deventry.Core.Agents;
using Deventry.Core.Sessions;

namespace Deventry.App.ViewModels;

/// <summary>
/// An agent's account in the header while one of its tabs is selected (DESIGN.md §18, "The header follows the selected
/// tab's agent"), for an agent whose App half has no header of its own: who it says it's signed in as
/// (<see cref="IAgentSignIn"/>), and a way to its settings, where it signs in and out. The window keeps one per agent.
/// </summary>
public sealed class AgentAccountViewModel : ViewModelBase, IDisposable
{
    private readonly IAgentRuntime _runtime;

    /// <param name="settingsTarget">Its settings' page and section, as <c>OpenSetting</c> takes them: <c>GitHub Copilot#account</c>.</param>
    public AgentAccountViewModel(IAgentRuntime runtime, string settingsTarget)
    {
        _runtime = runtime;
        SettingsTarget = settingsTarget;
        runtime.Changed += OnChanged;
    }

    public void Dispose() => _runtime.Changed -= OnChanged;

    private AccountInfo? Account => _runtime.SignIn?.Account;

    public string AgentName => _runtime.Type.Name;

    /// <summary>The agent has said which account it's signed in to.</summary>
    public bool IsKnown => Account is not null;

    /// <summary>The account's name, as the agent gives it: an email, or a GitHub login.</summary>
    public string? Name => Account?.Email;

    /// <summary>Where it's signed in, when the agent says: GitHub Copilot's host.</summary>
    public string? Detail => Account?.Organization;

    /// <summary>The header's name: the account's, or the agent's until it has said.</summary>
    public string HeaderName => Name ?? _runtime.Type.ShortName;

    /// <summary>The menu's first line.</summary>
    public string SignedInText => IsKnown
        ? $"Signed in to {AgentName} as"
        : $"{AgentName} isn't signed in, or hasn't said yet. Its settings sign it in.";

    public string SettingsTarget { get; }

    public string SettingsText => $"{AgentName} settings…";

    public string Tip => $"Your {AgentName} account";

    private void OnChanged()
    {
        OnPropertyChanged(nameof(IsKnown));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(HeaderName));
        OnPropertyChanged(nameof(SignedInText));
    }
}
