using System.Security.Cryptography;
using System.Text;
using Deventry.Core;
using Deventry.Core.Agents;

namespace Deventry.Agents.Codex;

/// <summary>The kinds of <see cref="CodexAccount"/>, as they're saved; a kind a later Deventry adds reads as unknown.</summary>
public static class CodexAccountKinds
{
    /// <summary>An OpenAI API key, billed by the token, with no plan limits.</summary>
    public const string ApiKey = "apiKey";

    /// <summary>Another ChatGPT sign-in: a second plan, such as a work account, with its own limits.</summary>
    public const string ChatGpt = "chatgpt";
}

/// <summary>
/// An account Codex tabs can run under besides Default, the user's own sign-in in their Codex home (DESIGN.md §18,
/// "Agents side by side", step 8): an OpenAI API key or another ChatGPT sign-in. Codex keeps one sign-in a home, so each
/// is a Codex home of Deventry's own (<see cref="CodexHomes"/>), whose sign-in Codex keeps in the OS credential store.
/// Kept per machine in the state; its key is never in it.
/// </summary>
public sealed class CodexAccount
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "";

    public string Kind { get; set; } = CodexAccountKinds.ApiKey;

    /// <summary>Its tag's color, as <c>#RRGGBB</c>.</summary>
    public string Color { get; set; } = "";

    /// <summary>What <c>codex login status</c> last said in its home: "API key configured - sk-ab***xy12", "Logged in using ChatGPT".</summary>
    public string? Status { get; set; }

    public bool IsApiKey => Kind == CodexAccountKinds.ApiKey;

    /// <summary>A kind this Deventry knows: tabs can run under it.</summary>
    public bool IsUsable => Kind is CodexAccountKinds.ApiKey or CodexAccountKinds.ChatGpt;

    /// <summary>What it is, as Settings and the menus say it.</summary>
    public string KindName => Kind switch
    {
        CodexAccountKinds.ApiKey => "OpenAI API key",
        CodexAccountKinds.ChatGpt => "ChatGPT sign-in",
        _ => "An account this Deventry doesn't know",
    };
}

/// <summary>
/// What Deventry keeps for Codex between runs (<c>agents.codex</c> in <c>state.json</c>): the models it last offered, its
/// accounts besides Default, and which account each folder's new Codex tabs run under. Per machine: it doesn't sync.
/// </summary>
public sealed class CodexState : AgentState
{
    public List<CodexAccount> Accounts { get; set; } = [];

    /// <summary>A folder's new Codex tabs' account, by folder; a folder not listed uses Default.</summary>
    public Dictionary<string, string> FolderAccounts { get; set; } = [];
}

/// <summary>
/// The Codex homes of Deventry's own, one an account (DESIGN.md §18, "Agents side by side", step 8): where Codex keeps
/// the account's sign-in and sessions. Each runs the user's own configuration, copied in before each of its tabs starts,
/// with one line more: <c>cli_auth_credentials_store = "keyring"</c>, so its sign-in is kept in the OS credential store,
/// never in a plain <c>auth.json</c>.
/// </summary>
public static class CodexHomes
{
    /// <summary>The line that keeps a home's sign-in in the OS credential store (Codex's config reference).</summary>
    public const string KeyringSetting = "cli_auth_credentials_store = \"keyring\"";

    /// <summary>The service Codex keeps a home's credential store entry under (checked with Codex 0.174.0).</summary>
    public const string KeyringService = "codex";

    /// <summary>The user's own files besides <c>config.toml</c> that a home is kept in step with: hooks and instructions.</summary>
    public static readonly IReadOnlyList<string> SharedFiles = ["hooks.json", "AGENTS.md", "AGENTS.override.md"];

    /// <summary>An account's home: <c>codex-accounts/&lt;id&gt;</c> in Deventry's data folder.</summary>
    public static string HomeOf(AppPaths paths, string accountId) => Path.Combine(paths.DataDirectory, "codex-accounts", accountId);

    /// <summary>
    /// Makes <paramref name="home"/> run the user's own configuration from <paramref name="userHome"/>: their
    /// <c>config.toml</c> with <see cref="KeyringSetting"/> first in place of any choice of their own, and their hooks and
    /// instructions; one the user doesn't have is removed. Before each of its tabs starts, so a change of theirs reaches it.
    /// </summary>
    public static void Prepare(string home, string? userHome)
    {
        Directory.CreateDirectory(home);
        var config = userHome is not null && Read(Path.Combine(userHome, "config.toml")) is { } own ? own : "";
        File.WriteAllText(Path.Combine(home, "config.toml"), WithKeyring(config));
        foreach (var name in SharedFiles)
        {
            var from = userHome is null ? null : Path.Combine(userHome, name);
            var to = Path.Combine(home, name);
            if (from is not null && File.Exists(from))
            {
                File.Copy(from, to, overwrite: true);
            }
            else if (File.Exists(to))
            {
                File.Delete(to);
            }
        }
    }

    /// <summary>
    /// <paramref name="config"/> with <see cref="KeyringSetting"/> as its first line, and any top-level
    /// <c>cli_auth_credentials_store</c> of its own (before its first table) left out, which TOML would refuse twice.
    /// </summary>
    public static string WithKeyring(string config)
    {
        var lines = config.ReplaceLineEndings("\n").Split('\n');
        var kept = new List<string> { KeyringSetting };
        var inTable = false;
        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();
            inTable |= trimmed.StartsWith('[');
            if (!inTable && trimmed.StartsWith("cli_auth_credentials_store", StringComparison.Ordinal)
                && trimmed["cli_auth_credentials_store".Length..].TrimStart().StartsWith('='))
            {
                continue;
            }
            kept.Add(line);
        }
        return string.Join("\n", kept).TrimEnd('\n') + "\n";
    }

    /// <summary>
    /// The account Codex keeps <paramref name="home"/>'s credential store entry under, beside <see cref="KeyringService"/>:
    /// <c>secrets|</c> and the first sixteen hex digits of the SHA-256 of the home's canonical path (on Windows with its
    /// <c>\\?\</c> prefix), as Codex 0.174.0 named it. <c>codex logout</c> leaves the entry, so removing an account deletes it.
    /// </summary>
    public static string KeyringAccount(string home)
    {
        var full = Path.GetFullPath(home).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var canonical = OperatingSystem.IsWindows() ? @"\\?\" + full : RealPath(full);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return $"secrets|{hash[..16]}";
    }

    /// <summary>How many links <see cref="RealPath"/> follows before taking a path as it is, as the OS gives up on a loop.</summary>
    private const int MostLinks = 40;

    /// <summary>
    /// <paramref name="path"/> with every link along it resolved, as Codex's own canonical path has it (macOS's <c>/var</c>
    /// is <c>/private/var</c>), the links along a link's target too. What doesn't exist, such as a home already removed,
    /// is taken as it is.
    /// </summary>
    private static string RealPath(string path, int links = 0)
    {
        var root = Path.GetPathRoot(path) is { Length: > 0 } found ? found : "/";
        var current = root;
        foreach (var part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(current, part);
            try
            {
                var info = new DirectoryInfo(next);
                if (links < MostLinks && info.Exists && info.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                {
                    // The target is written as the link has it, which can go through a link itself: /var/folders/… on macOS.
                    next = RealPath(target.FullName, links + 1);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
            current = next;
        }
        return current;
    }

    private static string? Read(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
