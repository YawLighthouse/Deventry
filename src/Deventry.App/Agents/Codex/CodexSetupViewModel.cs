using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Agents.Codex;
using Deventry.App.Services;

namespace Deventry.App.ViewModels;

/// <summary>
/// Codex found or installed, and signed in (DESIGN.md §18, "Codex, a second agent", "Installing and signing in"): Settings
/// → Agents → Codex (its install panel while it isn't found, and its <b>Default</b> row), and its panel on the start screen
/// (DESIGN.md §11, "The start screen"). Dispose it with what shows it.
/// </summary>
public sealed partial class CodexSetupViewModel : AgentSetupViewModel, IAgentSignIn
{
    private readonly AppServices _services;

    // Bumped by every look at the sign-in, so an earlier one that finishes later doesn't undo it.
    private int _signInChecks;
    private Task? _signInCheck;
    private CodexInstall? _signInCheckedFor;
    private bool _signInKnown;

    public CodexSetupViewModel(AppServices services) : base(CodexAgent.Instance)
    {
        _services = services;
        services.Agents.Codex().Changed += OnCodexChanged;
        UpdateState();
        _ = RefreshSignInAsync();
    }

    public override void Dispose()
    {
        _services.Agents.Codex().Changed -= OnCodexChanged;
        base.Dispose();
    }

    private CodexRuntime Runtime => _services.Agents.Codex();

    private void OnCodexChanged()
    {
        OnPropertyChanged(nameof(FoundText));
        OnPropertyChanged(nameof(IsFound));
        OnPropertyChanged(nameof(HasLooked));
        OnPropertyChanged(nameof(CanInstall));
        UpdateState();
        _ = RefreshSignInAsync();
    }

    /// <summary>Looks for Codex, as at launch, then asks whether it's signed in.</summary>
    public override async Task CheckAsync()
    {
        try
        {
            var found = await Runtime.LocateCodexAsync();
            // The runtime takes what it found on the UI thread: the sign-in is asked of that.
            await WhenRuntimeHasAsync(found);
        }
        catch (Exception ex)
        {
            SignInText = $"Couldn't look for Codex: {ex.Message}";
        }
        await RefreshSignInAsync();
        UpdateState();
    }

    /// <summary>Once the runtime has taken <paramref name="found"/>, or anything since.</summary>
    private Task WhenRuntimeHasAsync(CodexLocateResult found)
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
        State = IsFound
            ? !_signInKnown ? AgentSetupState.Looking : IsSignedIn ? AgentSetupState.Ready : AgentSetupState.SignedOut
            : Runtime.Found switch
            {
                null => AgentSetupState.Looking,
                { Problem: CodexInstallProblem.TooOld } => AgentSetupState.NeedsUpdate,
                { Problem: CodexInstallProblem.VersionUnreadable } => AgentSetupState.Unusable,
                _ => AgentSetupState.NotInstalled,
            };
        OnPropertyChanged(nameof(Summary));
    }

    /// <summary>Installing, looking again, or signing in: what the start screen's list says meanwhile.</summary>
    private void UpdateActivity()
    {
        Activity = IsSigningIn ? "Signing in…" : _installing ? "Installing…" : _looking ? "Looking…" : null;
        OnPropertyChanged(nameof(CanInstall));
    }

    // ---- Found ---------------------------------------------------------------------------------------------------------

    public bool IsFound => Runtime.Install is not null;

    /// <summary>Deventry has looked for Codex at least once, so not finding it means it isn't there.</summary>
    public bool HasLooked => Runtime.Found is not null;

    /// <summary>"Codex 0.169.0, at C:\…\codex.exe", or why it can't be used.</summary>
    public string FoundText => Runtime.Install is { } install
        ? $"Codex {install.Version}, at {install.Path}"
        : Runtime.Found?.Detail ?? "Looking for Codex…";

    private bool _looking;
    private bool _installing;

    /// <summary><b>Look again</b>: as at launch, with the path Settings names.</summary>
    [RelayCommand]
    private async Task LookAgainAsync()
    {
        _looking = true;
        UpdateActivity();
        try
        {
            await Runtime.LocateCodexAsync();
        }
        finally
        {
            _looking = false;
            UpdateActivity();
        }
    }

    public bool CanInstall => !IsFound && !IsBusy;

    /// <summary>The command <b>Install Codex</b> runs, shown before it does.</summary>
    public string InstallCommandText => Runtime.CreateInstaller().CommandText;

    [ObservableProperty]
    public partial string? InstallOutput { get; private set; }

    /// <summary><b>Install Codex</b>: Codex's own installer, then looking again.</summary>
    [RelayCommand]
    private async Task InstallAsync()
    {
        _installing = true;
        UpdateActivity();
        InstallOutput = null;
        try
        {
            var installer = Runtime.CreateInstaller();
            var result = await Task.Run(() => installer.InstallAsync(line => _services.Dispatcher.Post(() => InstallOutput = line)));
            InstallOutput = result.Message;
            if (result.Succeeded)
            {
                await Runtime.LocateCodexAsync();
            }
        }
        finally
        {
            _installing = false;
            UpdateActivity();
        }
    }

    /// <summary><b>Install instructions</b>: Codex's own page.</summary>
    [RelayCommand]
    private Task OpenInstallDocsAsync() => _services.Platform.OpenUrlAsync(InstallDocsUrl);

    public const string InstallDocsUrl = "https://learn.chatgpt.com/docs/codex/cli";

    // ---- Signed in -----------------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSignIn), nameof(CanSignOut), nameof(Summary))]
    public partial bool IsSignedIn { get; private set; }

    [ObservableProperty]
    public partial string SignInText { get; private set; } = "Not checked yet";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSignIn), nameof(CanSignOut))]
    public partial bool IsSigningIn { get; private set; }

    partial void OnIsSigningInChanged(bool value) => UpdateActivity();

    public bool CanSignIn => IsFound && !IsSignedIn && !IsSigningIn;

    public bool CanSignOut => IsFound && IsSignedIn && !IsSigningIn;

    /// <summary>Codex says what went wrong in <see cref="SignInText"/>.</summary>
    public string? SignInProblem => null;

    /// <summary><b>Sign out…</b>, which asks first: it signs Codex out on this computer, in a terminal too.</summary>
    public InlineConfirmation SignOut => field ??= new InlineConfirmation(SignOutAsync);

    /// <summary>Where Codex stands, for its panel: what's left to do before Codex tabs can start.</summary>
    public string Summary => State switch
    {
        AgentSetupState.Looking => IsFound ? "Asking Codex whether it's signed in…" : "Looking for Codex…",
        AgentSetupState.NotInstalled => "Codex isn't installed.",
        AgentSetupState.Unusable or AgentSetupState.NeedsUpdate => Runtime.Found?.Detail ?? "Deventry can't use this Codex.",
        AgentSetupState.SignedOut => "Codex is installed. Sign in to use it.",
        _ => "Codex is ready: a folder group's menu opens Codex tabs.",
    };

    /// <summary>Asks Codex whether it's signed in: once for each Codex found, however many ask while it does.</summary>
    private Task RefreshSignInAsync()
    {
        var install = Runtime.Install;
        if (_signInCheck is { IsCompleted: false } running && Equals(_signInCheckedFor, install))
        {
            return running;
        }
        _signInCheckedFor = install;
        return _signInCheck = ReadSignInAsync(++_signInChecks);
    }

    private async Task ReadSignInAsync(int check)
    {
        if (Runtime.Auth is not { } auth)
        {
            IsSignedIn = false;
            SignInText = "Codex isn't found yet.";
            _signInKnown = false;
            UpdateState();
            return;
        }
        bool signedIn;
        string text;
        try
        {
            var status = await Task.Run(() => auth.GetStatusAsync());
            (signedIn, text) = (status.SignedIn, status.Text);
        }
        catch (Exception ex)
        {
            (signedIn, text) = (false, $"Couldn't ask Codex: {ex.Message}");
        }
        if (check != _signInChecks)
        {
            return;
        }
        IsSignedIn = signedIn;
        SignInText = text;
        _signInKnown = true;
        Runtime.ReportSignedIn(signedIn);
        UpdateState();
    }

    /// <summary><b>I've already signed in</b>: for a sign-in done in a terminal, asks Codex again.</summary>
    [RelayCommand]
    private Task CheckSignInAgainAsync()
    {
        _signInCheck = null;
        return RefreshSignInAsync();
    }

    /// <summary><b>Sign in</b>: <c>codex login</c>, which opens the browser; done once Codex says it's signed in.</summary>
    [RelayCommand]
    private async Task SignInAsync()
    {
        if (Runtime.Auth is not { } auth)
        {
            return;
        }
        IsSigningIn = true;
        SignInText = "Finish signing in in your browser…";
        try
        {
            var result = await Task.Run(() => auth.LoginAsync());
            ++_signInChecks;
            IsSignedIn = result.SignedIn;
            SignInText = result.Text;
            _signInKnown = true;
            Runtime.ReportSignedIn(result.SignedIn);
        }
        catch (Exception ex)
        {
            SignInText = $"Couldn't sign in: {ex.Message}";
        }
        finally
        {
            IsSigningIn = false;
            UpdateState();
        }
    }

    private async Task SignOutAsync()
    {
        if (Runtime.Auth is not { } auth)
        {
            return;
        }
        try
        {
            await Task.Run(() => auth.LogoutAsync());
        }
        finally
        {
            await CheckSignInAgainAsync();
            if (!IsSignedIn)
            {
                // The header no longer names the account Codex was signed in to.
                Runtime.ReportAccount(null);
            }
        }
    }
}
