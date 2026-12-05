using System.ComponentModel;
using Deventry.Core.Credentials;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;

namespace Deventry.Platform.Credentials.Linux;

/// <summary>
/// The Secret Service (GNOME Keyring, KWallet) through libsecret's <c>secret-tool</c>, with the attributes
/// <c>application deventry</c> and <c>key &lt;key&gt;</c>. The secret goes to <c>secret-tool store</c> on standard
/// input, never on the command line. Linux isn't a polished target (DESIGN.md §1), so this stays a command-line tool
/// rather than D-Bus calls.
/// </summary>
/// <param name="application">The <c>application</c> attribute: <c>claudette</c> for Claudette's.</param>
public sealed class SecretToolCredentialStore(string secretTool, IProcessLauncher launcher, TimeProvider timeProvider, string application = SecretToolCredentialStore.DefaultApplication) : ICredentialStore
{
    /// <summary>Long enough for the keyring to ask the user to unlock it.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    public const string DefaultApplication = "deventry";

    public const string MissingReason = "Install secret-tool (the libsecret-tools package) to keep passwords and API keys in the Secret Service.";

    /// <summary>The path to <c>secret-tool</c>.</summary>
    public string SecretTool => secretTool;

    public string Name => "the Secret Service";

    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    /// <summary>The store, or null when <c>secret-tool</c> isn't installed.</summary>
    public static SecretToolCredentialStore? TryCreate(IProcessLauncher launcher, TimeProvider timeProvider, IFileProbe? probe = null, string application = DefaultApplication) =>
        (probe ?? FileProbe.Instance).FindOnPath("secret-tool") is { } path ? new SecretToolCredentialStore(path, launcher, timeProvider, application) : null;

    public IReadOnlyList<string> Attributes(string key) => ["application", application, "key", key];

    public async Task<string?> ReadAsync(string key, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(["lookup", .. Attributes(key)], null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            // Not found is exit 1 with nothing on standard error.
            return result.StandardError.Trim() is { Length: > 0 } error ? throw new CredentialStoreException($"secret-tool couldn't read it: {error}") : null;
        }
        // The secret is printed as stored; a password is one line.
        return result.StandardOutput.Split('\n')[0].TrimEnd('\r');
    }

    public async Task WriteAsync(string key, string label, string secret, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(["store", $"--label={label}", .. Attributes(key)], secret, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new CredentialStoreException($"secret-tool couldn't save it: {Detail(result)}");
        }
    }

    public async Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        var existed = await ReadAsync(key, cancellationToken).ConfigureAwait(false) is not null;
        var result = await RunAsync(["clear", .. Attributes(key)], null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 && result.StandardError.Trim().Length > 0)
        {
            throw new CredentialStoreException($"secret-tool couldn't remove it: {Detail(result)}");
        }
        return existed;
    }

    /// <summary>The <c>keyring</c> crate's item, by its <c>service</c> and <c>username</c> attributes.</summary>
    public async Task<bool> DeleteOtherAsync(string service, string account, CancellationToken cancellationToken = default)
    {
        string[] attributes = ["service", service, "username", account];
        var lookup = await RunAsync(["lookup", .. attributes], null, cancellationToken).ConfigureAwait(false);
        var result = await RunAsync(["clear", .. attributes], null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 && result.StandardError.Trim().Length > 0)
        {
            throw new CredentialStoreException($"secret-tool couldn't remove it: {Detail(result)}");
        }
        return lookup.ExitCode == 0;
    }

    private async Task<ProcessResult> RunAsync(IReadOnlyList<string> arguments, string? input, CancellationToken cancellationToken)
    {
        try
        {
            return await ProcessRunner.RunAsync(launcher, new ProcessStartSpec(secretTool, arguments), Timeout, timeProvider, cancellationToken, inputLine: input)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or Win32Exception or InvalidOperationException or IOException)
        {
            throw new CredentialStoreException($"Couldn't run secret-tool: {ex.Message}", ex);
        }
    }

    private static string Detail(ProcessResult result) =>
        result.StandardError.Trim() is { Length: > 0 } error ? error : $"exit code {result.ExitCode}";
}
