using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Agents.Copilot;
using Deventry.App.Services;
using Deventry.Core.ProjectTools;

namespace Deventry.App.ViewModels;

/// <summary>
/// GitHub Copilot CLI found and signed in, as its panel on the start screen shows it (DESIGN.md §11, "The start screen";
/// §18, "GitHub Copilot CLI, a third agent"), and its page in Settings: its install panel while it isn't found, and its
/// <b>Default</b> row. Deventry doesn't install it: the panel gives the command for this system, and looks again. Dispose
/// it with what shows it.
/// </summary>
public sealed partial class CopilotSetupViewModel : AgentSetupViewModel, IAgentSignIn
{
    /// <summary>GitHub's page on installing Copilot CLI.</summary>
    public const string InstallDocsUrl = "https://docs.github.com/en/copilot/how-tos/set-up/install-copilot-cli";

    /// <summary>Its installer for any system, which needs Node.js 22 or later.</summary>
    public const string NpmCommand = "npm install -g @github/copilot";

    private readonly AppServices _services;

    // Bumped by every look at the sign-in, so an earlier one that finishes later doesn't undo it.
    private int _signInChecks;
    private bool? _signedIn;

    public CopilotSetupViewModel(AppServices services) : base(CopilotAgent.Instance)
    {
        _services = services;
        services.Agents.Copilot().Changed += OnCopilotChanged;
        _signedIn = Runtime.SignedIn;
        ShowsHost = Host is not null;
        UpdateState();
    }

    public override void Dispose()
    {
        _services.Agents.Copilot().Changed -= OnCopilotChanged;
        base.Dispose();
    }

    private CopilotRuntime Runtime => _services.Agents.Copilot();

    private void OnCopilotChanged()
    {
        _signedIn = Runtime.SignedIn;
        UpdateState();
    }

    /// <summary>Looks for Copilot, as at launch, then asks whether it's signed in.</summary>
    public override async Task CheckAsync()
    {
        try
        {
            var found = await Runtime.LocateCopilotAsync();
            await WhenRuntimeHasAsync(found);
        }
        catch (Exception ex)
        {
            Problem = $"Couldn't look for GitHub Copilot CLI: {ex.Message}";
        }
        await CheckSignInAsync();
    }

    /// <summary>Once the runtime has taken <paramref name="found"/>, or anything since.</summary>
    private Task WhenRuntimeHasAsync(CopilotLocateResult found)
    {
        if (ReferenceEquals(Runtime.Found, found))
        {
            return Task.CompletedTask;
        }
        var taken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged()
        {
            Runtime.Changed -= OnChanged;
            taken.TrySetResult();
        }
        Runtime.Changed += OnChanged;
        return taken.Task;
    }

    private void UpdateState()
    {
        Version = Runtime.Install?.Version.ToString();
        State = Runtime.Install is not null
            ? _signedIn switch { null => AgentSetupState.Looking, true => AgentSetupState.Ready, false => AgentSetupState.SignedOut }
            : Runtime.Found switch
            {
                null => AgentSetupState.Looking,
                { Problem: CopilotInstallProblem.VersionUnreadable } => AgentSetupState.Unusable,
                _ => AgentSetupState.NotInstalled,
            };
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(IsInstalled));
        OnSignInChanged();
    }

    private void UpdateActivity() => Activity = _signingIn ? "Signing in…" : _signingOut ? "Signing out…" : _looking ? "Looking…" : null;

    private void OnSignInChanged()
    {
        OnPropertyChanged(nameof(CanSignIn));
        OnPropertyChanged(nameof(CanSignOut));
        OnPropertyChanged(nameof(IsSigningIn));
        OnPropertyChanged(nameof(SignInText));
    }

    /// <summary>Where Copilot stands, for its panel.</summary>
    public string Summary => State switch
    {
        AgentSetupState.Looking => Runtime.Install is null ? "Looking for GitHub Copilot CLI…" : "Asking Copilot whether it's signed in…",
        AgentSetupState.NotInstalled => "GitHub Copilot CLI isn't installed.",
        AgentSetupState.Unusable => "Deventry can't use this GitHub Copilot CLI.",
        AgentSetupState.SignedOut => "GitHub Copilot CLI is installed, but not signed in. Sign in with your GitHub account.",
        _ => Runtime.Account?.Email is { } login ? $"Signed in to GitHub as {login}." : "Signed in to GitHub.",
    };

    /// <summary>Why it can't be used, as looking for it said; null when there's nothing to add.</summary>
    public string? Detail => Runtime.Install is null && Runtime.Found is { Problem: CopilotInstallProblem.VersionUnreadable } or { FoundPath: not null }
        ? Runtime.Found.Detail : null;

    // ---- Found ---------------------------------------------------------------------------------------------------------

    /// <summary>It's found and usable: its panel signs it in rather than saying how to install it.</summary>
    public bool IsInstalled => Runtime.Install is not null;

    /// <summary>The command that installs it on this system, for the user to run: Deventry doesn't.</summary>
    public string InstallCommandText => ToolOSExtensions.Current switch
    {
        ToolOS.Windows => "winget install GitHub.Copilot",
        ToolOS.MacOS => "brew install --cask copilot-cli",
        _ => "curl -fsSL https://gh.io/copilot-install | bash",
    };

    /// <summary><b>Copy</b>, beside the install command on its Settings page.</summary>
    [RelayCommand]
    private Task CopyInstallCommandAsync() => _services.Platform.SetClipboardTextAsync(InstallCommandText);

    private bool _looking;

    /// <summary><b>Look again</b>: as at launch, with the path Settings names, then its sign-in.</summary>
    [RelayCommand]
    private async Task LookAgainAsync()
    {
        _looking = true;
        UpdateActivity();
        try
        {
            await CheckAsync();
        }
        finally
        {
            _looking = false;
            UpdateActivity();
        }
    }

    /// <summary><b>Choose copilot…</b>: Settings names the one chosen, and Deventry looks there.</summary>
    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (await _services.Platform.PickFileAsync("Choose the copilot executable") is { } path)
        {
            _services.Settings.Agents.Copilot().Path = path;
            _services.SaveSettings();
            await LookAgainAsync();
        }
    }

    [RelayCommand]
    private Task OpenInstallDocsAsync() => _services.Platform.OpenUrlAsync(InstallDocsUrl);

    // ---- Signed in -----------------------------------------------------------------------------------------------------

    private bool _signingIn;
    private bool _signingOut;

    public bool CanSignIn => IsInstalled && _signedIn != true && !_signingIn && !_signingOut;

    public bool CanSignOut => IsInstalled && _signedIn == true && !_signingIn && !_signingOut;

    /// <summary>Copilot's sign-in is open in the browser.</summary>
    public bool IsSigningIn => _signingIn;

    /// <summary>Who Copilot says it's signed in as, or that it isn't.</summary>
    public string SignInText => !IsInstalled ? "Copilot signs in once Deventry has found it."
        : _signedIn switch
        {
            null => "Copilot hasn't said whether it's signed in yet.",
            false => "Copilot isn't signed in.",
            true => Runtime.Account?.Email is { } login ? $"Signed in as {login}." : "Signed in.",
        };

    /// <summary>What the last sign-in, or asking about it, said when it didn't work.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SignInProblem))]
    public partial string? Problem { get; private set; }

    public string? SignInProblem => Problem;

    /// <summary><b>Sign out…</b>, which asks first: it signs Copilot out on this computer, in a terminal too.</summary>
    public InlineConfirmation SignOut => field ??= new InlineConfirmation(SignOutAsync);

    /// <summary>The GitHub host it signs in to: empty for github.com, or a GitHub Enterprise Cloud host such as example.ghe.com.</summary>
    public string? Host
    {
        get => _services.Settings.Agents.Copilot().Host;
        set
        {
            var host = string.IsNullOrWhiteSpace(value) ? null : CopilotHost.Normalize(value) ?? value.Trim();
            if (host != _services.Settings.Agents.Copilot().Host)
            {
                _services.Settings.Agents.Copilot().Host = host;
                _services.SaveSettings();
                OnPropertyChanged();
            }
        }
    }

    /// <summary>The GitHub host field shows: <b>More options</b> opened it, or Settings names a host already.</summary>
    [ObservableProperty]
    public partial bool ShowsHost { get; private set; }

    [RelayCommand]
    private void ShowHost() => ShowsHost = true;

    /// <summary>Asks Copilot whether it's signed in, and as whom.</summary>
    internal async Task CheckSignInAsync()
    {
        var check = ++_signInChecks;
        if (Runtime.Install is null)
        {
            Problem = null;
            _signedIn = null;
            UpdateState();
            return;
        }
        var status = await Runtime.CheckSignInAsync(_services.Paths.DataDirectory);
        if (check != _signInChecks)
        {
            return;
        }
        Problem = status is null ? "Copilot couldn't say whether it's signed in. Try again, or run copilot login in a terminal." : null;
        _signedIn = status?.SignedIn ?? false;
        UpdateState();
    }

    /// <summary><b>I've already signed in</b>: for a sign-in done in a terminal, asks Copilot again.</summary>
    [RelayCommand]
    private Task CheckSignInAgainAsync() => CheckSignInAsync();

    /// <summary><b>Sign in</b>: Copilot's own sign-in in the browser, then asking who it's signed in as.</summary>
    [RelayCommand]
    private async Task SignInAsync()
    {
        if (Runtime.Auth is not { } auth)
        {
            return;
        }
        _signingIn = true;
        UpdateActivity();
        OnSignInChanged();
        Problem = null;
        try
        {
            var result = await Task.Run(() => auth.SignInAsync());
            if (!result.Succeeded)
            {
                Problem = result.Text;
                return;
            }
            await CheckSignInAsync();
        }
        finally
        {
            _signingIn = false;
            UpdateActivity();
            OnSignInChanged();
        }
    }

    /// <summary>Copilot's own sign-out; the header and the start screen learn it's signed out.</summary>
    private async Task SignOutAsync()
    {
        if (Runtime.Auth is not { } auth)
        {
            return;
        }
        _signingOut = true;
        UpdateActivity();
        OnSignInChanged();
        Problem = null;
        try
        {
            var result = await auth.SignOutAsync(_services.Paths.DataDirectory);
            if (!result.Succeeded)
            {
                Problem = result.Text;
                return;
            }
            _signedIn = false;
            Runtime.ReportSignedOut();
        }
        finally
        {
            _signingOut = false;
            UpdateActivity();
            UpdateState();
        }
    }
}
