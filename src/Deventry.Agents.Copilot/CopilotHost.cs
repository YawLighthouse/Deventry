namespace Deventry.Agents.Copilot;

/// <summary>
/// Which GitHub Copilot CLI signs in to: github.com, or a GitHub Enterprise Cloud host with data residency, such as
/// <c>https://example.ghe.com</c>. Every <c>copilot</c> Deventry starts gets the host as <c>COPILOT_GH_HOST</c>.
/// </summary>
public static class CopilotHost
{
    public const string Variable = "COPILOT_GH_HOST";

    /// <summary><c>example.ghe.com</c> or <c>https://example.ghe.com/</c> as <c>https://example.ghe.com</c>; null if it isn't a host.</summary>
    public static string? Normalize(string? host)
    {
        host = host?.Trim();
        if (string.IsNullOrEmpty(host))
        {
            return null;
        }
        if (!host.Contains("://", StringComparison.Ordinal))
        {
            host = "https://" + host;
        }
        return Uri.TryCreate(host, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Contains('.')
            && uri.AbsolutePath == "/" && uri.Query.Length == 0
            ? $"https://{uri.Authority}"
            : null;
    }

    /// <summary>What a <c>copilot</c> process's environment needs for <paramref name="host"/>: nothing for github.com.</summary>
    public static void Apply(IDictionary<string, string?> environment, string? host)
    {
        if (Normalize(host) is { } normalized)
        {
            environment[Variable] = normalized;
        }
    }
}
