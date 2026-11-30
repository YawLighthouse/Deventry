using System.Security.Cryptography;
using System.Text;

namespace Deventry.Core.Copilot;

/// <summary>Writes Deventry's per-tab instructions where Copilot CLI can load them without changing the project.</summary>
public static class CopilotInstructions
{
    public static async Task<string> WriteAsync(string dataDirectory, string tabId, string instructions, CancellationToken cancellationToken = default)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tabId)));
        var directory = Path.Combine(dataDirectory, "copilot-instructions", key);
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "AGENTS.md"), instructions, cancellationToken).ConfigureAwait(false);
        return directory;
    }
}
