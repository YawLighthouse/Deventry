using System.Text.Json.Nodes;
using Deventry.Core.Claude;
using Deventry.Core.Protocol;

namespace Deventry.Agents.Copilot;

/// <summary>
/// What a folder's own files make GitHub Copilot CLI run, for the trust card (DESIGN.md §7, "Folder trust"): its hooks in
/// <c>.github/hooks/*.json</c>, which are shell commands, and the servers in <c>.mcp.json</c> and <c>.github/mcp.json</c>,
/// each read from the repository's root down to the folder, as Copilot reads its servers' names
/// (<see cref="CopilotMcpServers"/>). Copilot keeps a trust of its own, but what it does in a folder it hasn't been told to
/// trust, under ACP, isn't documented, and it has no way to start without these: so Deventry lists them, and the card
/// doesn't offer to start without them.
/// </summary>
internal static class CopilotFolderConfiguration
{
    public static IReadOnlyList<ProjectSetting> WhatRuns(string folder)
    {
        var found = new List<ProjectSetting>();
        var folders = CopilotMcpServers.FoldersFromRoot(folder);
        foreach (var directory in folders)
        {
            ReadHooks(folder, directory, found);
        }
        var servers = new HashSet<string>(StringComparer.Ordinal);
        // The nearest file's server wins a name, as with Claude Code's .mcp.json.
        foreach (var directory in folders.Reverse())
        {
            foreach (var file in new[] { Path.Combine(directory, ".mcp.json"), Path.Combine(directory, ".github", "mcp.json") })
            {
                if (CopilotMcpServers.Read(file) is not { } root)
                {
                    continue;
                }
                foreach (var (name, server) in root.GetObject("mcpServers") ?? root)
                {
                    if (server is JsonObject definition && servers.Add(name))
                    {
                        found.Add(new ProjectSetting(ProjectSettingKind.McpServer, Path.GetRelativePath(folder, file), $"{name}: {Describe(definition)}"));
                    }
                }
            }
        }
        return found;
    }

    /// <summary>Each command in <c>.github/hooks/*.json</c>: <c>{"hooks": {"preToolUse": [{"bash": …, "powershell": …}]}}</c>.</summary>
    private static void ReadHooks(string folder, string directory, List<ProjectSetting> found)
    {
        var hooks = Path.Combine(directory, ".github", "hooks");
        string[] files;
        try
        {
            files = Directory.Exists(hooks) ? Directory.GetFiles(hooks, "*.json") : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }
        foreach (var file in files.Order(StringComparer.Ordinal))
        {
            if (CopilotMcpServers.Read(file)?.GetObject("hooks") is not { } events)
            {
                continue;
            }
            foreach (var (hookEvent, list) in events)
            {
                foreach (var hook in (list as JsonArray ?? []).OfType<JsonObject>())
                {
                    found.Add(new ProjectSetting(ProjectSettingKind.Hook, Path.GetRelativePath(folder, file), $"{hookEvent}: {Command(hook)}"));
                }
            }
        }
    }

    /// <summary>The command this system runs: PowerShell's on Windows, bash's elsewhere, else whichever it has.</summary>
    private static string Command(JsonObject hook)
    {
        var (mine, other) = OperatingSystem.IsWindows() ? ("powershell", "bash") : ("bash", "powershell");
        return hook.GetString(mine) ?? hook.GetString(other) ?? hook.GetString("command") ?? "a command";
    }

    private static string Describe(JsonObject server) =>
        server.GetString("command") is { } command
            ? string.Join(' ', [command, .. server.GetStringList("args")])
            : server.GetString("url") is { } url ? $"connects to {url}" : "a server";
}
