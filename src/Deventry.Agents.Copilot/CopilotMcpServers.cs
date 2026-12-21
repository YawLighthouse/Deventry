using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Json;
using Deventry.Core.Protocol;

namespace Deventry.Agents.Copilot;

/// <summary>
/// The names of the MCP servers Copilot may have for a folder, which tell an MCP tool's call from Copilot's own: ACP titles
/// one <c>&lt;server&gt;-&lt;tool&gt;</c>, and a server's name can have hyphens (<see cref="CopilotToolCalls"/>).
/// </summary>
internal static class CopilotMcpServers
{
    /// <summary>
    /// The servers in Copilot's own <c>mcp-config.json</c> in <paramref name="copilotHome"/>, and in <c>.mcp.json</c> and
    /// <c>.github/mcp.json</c> from the repository's root down to <paramref name="workingDirectory"/>.
    /// </summary>
    public static IReadOnlyList<string> Names(string workingDirectory, string? copilotHome)
    {
        IEnumerable<string> files = FoldersFromRoot(workingDirectory)
            .SelectMany(folder => new[] { Path.Combine(folder, ".mcp.json"), Path.Combine(folder, ".github", "mcp.json") });
        if (copilotHome is { Length: > 0 })
        {
            files = files.Prepend(Path.Combine(copilotHome, "mcp-config.json"));
        }
        return [.. files
            .Select(Read)
            .OfType<JsonObject>()
            .SelectMany(root => (root.GetObject("mcpServers") ?? root).Where(server => server.Value is JsonObject).Select(server => server.Key))
            .Distinct(StringComparer.Ordinal)];
    }

    internal static JsonObject? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonTree.ParseObject(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The folders from the repository's root down to <paramref name="workingDirectory"/>; outside one, just it.</summary>
    internal static IReadOnlyList<string> FoldersFromRoot(string workingDirectory)
    {
        if (!Directory.Exists(workingDirectory))
        {
            return [];
        }
        var chain = new List<string>();
        for (var current = new DirectoryInfo(workingDirectory); current is not null; current = current.Parent)
        {
            chain.Add(current.FullName);
            if (File.Exists(Path.Combine(current.FullName, ".git")) || Directory.Exists(Path.Combine(current.FullName, ".git")))
            {
                chain.Reverse();
                return chain;
            }
        }
        return [Path.GetFullPath(workingDirectory)];
    }
}
