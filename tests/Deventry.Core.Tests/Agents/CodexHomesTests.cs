using Deventry.Agents.Codex;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Agents;

/// <summary>
/// The Codex homes of Deventry's own, one an account (DESIGN.md §18, "Agents side by side", step 8): the user's own
/// configuration in each, its sign-in kept in the credential store, and the entry Codex keeps there for it.
/// </summary>
public sealed class CodexHomesTests
{
    [Fact]
    public void A_homes_config_is_the_users_with_its_sign_in_in_the_credential_store()
    {
        Assert.Equal("cli_auth_credentials_store = \"keyring\"\n", CodexHomes.WithKeyring(""));
        Assert.Equal("cli_auth_credentials_store = \"keyring\"\nmodel = \"gpt-5\"\n\n[mcp_servers.tracker]\ncommand = \"npx\"\n",
            CodexHomes.WithKeyring("model = \"gpt-5\"\r\n\r\n[mcp_servers.tracker]\r\ncommand = \"npx\"\r\n"));
        // The user's own choice is replaced, which TOML would refuse twice; one inside a table is that table's.
        Assert.Equal("cli_auth_credentials_store = \"keyring\"\nmodel = \"gpt-5\"\n[profiles.x]\ncli_auth_credentials_store = \"file\"\n",
            CodexHomes.WithKeyring("cli_auth_credentials_store = \"file\"\nmodel = \"gpt-5\"\n[profiles.x]\ncli_auth_credentials_store = \"file\"\n"));
    }

    [Fact]
    public void Preparing_a_home_copies_the_users_configuration_and_drops_what_they_no_longer_have()
    {
        using var temp = new TempFolder();
        var user = temp.Combine("user");
        var home = temp.Combine("accounts", "a1");
        Directory.CreateDirectory(user);
        File.WriteAllText(Path.Combine(user, "config.toml"), "model = \"gpt-5\"\n");
        File.WriteAllText(Path.Combine(user, "hooks.json"), "{}");

        CodexHomes.Prepare(home, user);

        Assert.Equal("cli_auth_credentials_store = \"keyring\"\nmodel = \"gpt-5\"\n", File.ReadAllText(Path.Combine(home, "config.toml")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(home, "hooks.json")));

        // Kept in step: a change of the user's reaches it the next time, and a file they removed goes.
        File.WriteAllText(Path.Combine(user, "config.toml"), "model = \"gpt-6\"\n");
        File.Delete(Path.Combine(user, "hooks.json"));
        CodexHomes.Prepare(home, user);
        Assert.Contains("gpt-6", File.ReadAllText(Path.Combine(home, "config.toml")), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(home, "hooks.json")));
    }

    [Fact]
    public void A_homes_credential_entry_is_named_after_its_canonical_path()
    {
        // As Codex 0.174.0 named the two homes of the check that found it.
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal("secrets|2ec2a96891039ac4", CodexHomes.KeyringAccount(@"C:\Users\reapazor\AppData\Local\Temp\codexcheck-homes\A"));
            Assert.Equal("secrets|a6ac7c40041e1daf", CodexHomes.KeyringAccount(@"C:\Users\reapazor\AppData\Local\Temp\codexcheck-homes\B\"));
        }
        else
        {
            // A home that isn't there, such as one already removed, is named all the same
            Assert.Matches("^secrets\\|[0-9a-f]{16}$", CodexHomes.KeyringAccount("/tmp/codex-home-not-there"));
            // Every link along the path is resolved, as Codex's canonical path has it (macOS's /var is /private/var)
            using var temp = new TempFolder();
            var real = temp.Combine("real");
            Directory.CreateDirectory(real);
            var link = temp.Combine("link");
            Directory.CreateSymbolicLink(link, real);
            Assert.Equal(CodexHomes.KeyringAccount(Path.Combine(real, "home")), CodexHomes.KeyringAccount(Path.Combine(link, "home")));
        }
    }
}
