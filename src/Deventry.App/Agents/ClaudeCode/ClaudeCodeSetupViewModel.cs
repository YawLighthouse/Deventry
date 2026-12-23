using CommunityToolkit.Mvvm.ComponentModel;
using Deventry.Agents.ClaudeCode;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Auth;

namespace Deventry.App.ViewModels;

/// <summary>
/// Claude Code's panel on the start screen (DESIGN.md §11, "The start screen"): found, installed or updated (§12), then
/// signed in (§11, "Signing in"), or an Ollama or llama.cpp account in place of a sign-in (§18, "Without a Claude account").
/// What it learns as it goes is the window's too: Claude Code's install, and its sign-in for the account menu.
/// </summary>
public sealed partial class ClaudeCodeSetupViewModel : AgentSetupViewModel
{
    private readonly MainWindowViewModel _window;
    private readonly AppServices _services;
    private AgentUpdateResult? _launchUpdate;

    /// <summary>What Deventry keeps for Claude Code, <b>Update on next launch</b> among it (DESIGN.md §12).</summary>
    private AgentState ClaudeState => _services.State.Agents.Get<AgentState>(ClaudeCodeAgent.Instance.Kind);

    public ClaudeCodeSetupViewModel(MainWindowViewModel window) : base(ClaudeCodeAgent.Instance)
    {
        _window = window;
        _services = window.Services;
    }

    /// <summary>Claude Code missing, too old or unusable: installing or updating it, or pointing Deventry at it. Null once it's found.</summary>
    [ObservableProperty]
    public partial ClaudeInstallViewModel? Install { get; private set; }

    partial void OnInstallChanged(ClaudeInstallViewModel? oldValue, ClaudeInstallViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnPartChanged;
        }
        if (newValue is not null)
        {
            newValue.PropertyChanged += OnPartChanged;
        }
        UpdateActivity();
    }

    /// <summary>Found and signed out: Claude Code's sign-in, with Ollama and llama.cpp under <b>More options</b>. Null until then.</summary>
    [ObservableProperty]
    public partial SignInViewModel? SignIn { get; private set; }

    partial void OnSignInChanged(SignInViewModel? oldValue, SignInViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnPartChanged;
        }
        if (newValue is not null)
        {
            newValue.PropertyChanged += OnPartChanged;
        }
        UpdateActivity();
    }

    private void OnPartChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ClaudeInstallViewModel.IsRunning) or nameof(ClaudeInstallViewModel.IsInstalling) or nameof(SignInViewModel.IsWaiting))
        {
            UpdateActivity();
        }
    }

    /// <summary>Installing, updating or signing in: what the start screen's list says meanwhile.</summary>
    private void UpdateActivity() => Activity =
        SignIn is { IsWaiting: true } ? "Signing in…"
        : Install is { IsInstalling: true } ? "Installing…"
        : Install is { IsRunning: true } ? "Updating…"
        : null;

    /// <summary>Where Claude Code stands while it's looked for or asked about.</summary>
    public string LookingText => Version is null ? "Looking for Claude Code…" : "Checking your sign-in…";

    private void UseVersion(Version? version)
    {
        Version = version?.ToString();
        OnPropertyChanged(nameof(LookingText));
    }

    /// <summary>Looks for Claude Code, as Settings names it or where it's installed, then asks whether it's signed in.</summary>
    public override Task CheckAsync() => LocateAsync(_services.Settings.Agents.ClaudeCode().Path);

    /// <summary>Looks for Claude Code at <paramref name="path"/>, or where it's installed when null.</summary>
    private async Task LocateAsync(string? path)
    {
        State = AgentSetupState.Looking;
        var result = await _services.Locator.LocateAsync(path);
        if (result.Install is { } found && ClaudeState.UpdateOnNextLaunch)
        {
            // Update on next launch (DESIGN.md §12): before any tab or the utility session starts a claude process.
            ClaudeState.UpdateOnNextLaunch = false;
            _services.SaveState();
            _window.ShowStarting("Updating Claude Code…");
            _launchUpdate = await UpdateAsync(found.Path, null);
            result = await _services.Locator.LocateAsync(path);
        }
        if (!result.IsUsable)
        {
            // Too old: the same Update now as the header (DESIGN.md §12, "Minimum version").
            var update = result is { Problem: ClaudeInstallProblem.TooOld, Install: { } old }
                ? output => UpdateAsync(old.Path, output)
                : (Func<Action<string>, Task<AgentUpdateResult>>?)null;
            // Missing, or only the desktop app's or npm's: Install Claude Code (DESIGN.md §12, "Installing Claude Code").
            var install = result.Problem is ClaudeInstallProblem.NotFound or ClaudeInstallProblem.DesktopApp or ClaudeInstallProblem.UnsupportedLauncher
                ? new SetupInstall(_services.CreateInstaller().CommandText, InstallAsync)
                : null;
            SignIn = null;
            Install = new ClaudeInstallViewModel(result, _services.Platform, LocateAsync, update, () => LocateAsync(path), install);
            UseVersion(result.Install?.Version);
            State = result.Problem switch
            {
                ClaudeInstallProblem.TooOld => AgentSetupState.NeedsUpdate,
                ClaudeInstallProblem.VersionUnreadable or ClaudeInstallProblem.UnsupportedLauncher => AgentSetupState.Unusable,
                _ => AgentSetupState.NotInstalled,
            };
            return;
        }
        if (path != _services.Settings.Agents.ClaudeCode().Path)
        {
            // The user pointed Deventry at claude from its panel: remember it. Or it was found by looking, after the
            // path in Settings didn't work: forget that path, so the next launch looks too.
            _services.Settings.Agents.ClaudeCode().Path = path;
            _services.SaveSettings();
        }
        _services.UseInstall(result.Install!);
        if (_launchUpdate is { } launchUpdate)
        {
            _services.ClaudeUpdates!.RecordLaunchUpdate(launchUpdate);
            _launchUpdate = null;
        }
        Install = null;
        UseVersion(result.Install!.Version);
        await CheckSignInAsync();
    }

    /// <summary>
    /// Runs <c>claude auth status</c> (DESIGN.md §11, "Detecting"): signed in, or with an Ollama or llama.cpp account, Claude
    /// Code is ready; otherwise its panel signs in.
    /// </summary>
    private async Task CheckSignInAsync()
    {
        AuthStatus status;
        try
        {
            status = await _services.Auth!.GetStatusAsync();
        }
        catch (Exception ex)
        {
            ShowSignIn().ShowCheckFailed($"Couldn't check your sign-in: {ex.Message}");
            State = AgentSetupState.SignedOut;
            return;
        }
        _window.UseClaudeStatus(status);
        // An Ollama or llama.cpp account's tabs need no sign-in (DESIGN.md §18, "Without a Claude account").
        if (status.LoggedIn || _services.Accounts.HasLocalAccounts)
        {
            State = AgentSetupState.Ready;
            return;
        }
        if (SignIn is { } shown)
        {
            shown.ShowStillSignedOut();
        }
        else
        {
            ShowSignIn();
        }
        State = AgentSetupState.SignedOut;
    }

    private SignInViewModel ShowSignIn() => SignIn ??= new SignInViewModel(_services, CheckSignInAsync)
    {
        LocalAccount = new LocalAccountOfferViewModel(_services, CheckSignInAsync),
    };

    /// <summary>
    /// Runs Claude Code's installer, then makes sure Deventry can find what it installed, so the panel can say why not
    /// before looking again.
    /// </summary>
    private async Task<ClaudeInstallResult> InstallAsync(Action<string> onOutput)
    {
        try
        {
            var installer = _services.CreateInstaller();
            var result = await Task.Run(() => installer.InstallAsync(line => _services.Dispatcher.Post(() => onOutput(line))));
            if (!result.Succeeded)
            {
                return result;
            }
            var located = await _services.Locator.LocateAsync(null);
            return located.IsUsable
                ? result
                : new ClaudeInstallResult(false, $"The installer finished, but Deventry still can't use Claude Code: {located.Detail} Restart Deventry, or use Choose claude… to point Deventry at the new claude.");
        }
        catch (Exception ex)
        {
            return new ClaudeInstallResult(false, $"The install failed: {ex.Message}");
        }
    }

    /// <summary>Checks how <paramref name="claudePath"/> was installed, then runs its update command.</summary>
    private async Task<AgentUpdateResult> UpdateAsync(string claudePath, Action<string>? onOutput)
    {
        try
        {
            if (_services.CreateUpdater(ClaudeCodeAgent.Instance, claudePath) is not { } updater)
            {
                return new AgentUpdateResult(false, null, "Deventry can't update this installation.");
            }
            var check = await Task.Run(() => updater.CheckAsync());
            if (!check.Plan.CanRun)
            {
                return new AgentUpdateResult(false, check.InstalledVersion,
                    check.Plan.ManualCommand is { } manual ? $"Run this to update Claude Code: {manual}" : check.Plan.Note ?? "Deventry can't update this installation.");
            }
            return await Task.Run(() => updater.UpdateAsync(check.Plan, onOutput is null ? null : line => _services.Dispatcher.Post(() => onOutput(line))));
        }
        catch (Exception ex)
        {
            return new AgentUpdateResult(false, null, $"The update failed: {ex.Message}");
        }
    }
}
