using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;

namespace Deventry.Agents.Codex;

/// <summary>
/// Codex's session files, for the session library (DESIGN.md §18, "The session library"): Codex finds a thread by its id
/// among the files in <c>sessions/&lt;year&gt;/&lt;month&gt;/&lt;day&gt;</c> of its folder, so a session from the library
/// goes there, and a conflict copy goes there as a thread of its own, its <c>session_meta</c> naming a new id.
/// </summary>
/// <param name="home">Codex's own folder (<c>CODEX_HOME</c>); null while Deventry doesn't know it.</param>
public sealed class CodexSessionStore(Func<string?> home) : IAgentSessionStore
{
    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string? Find(string sessionId) => home() is { } folder ? CodexHistory.Find(folder, sessionId) : null;

    public string PlaceFor(string sessionId, DateTimeOffset now) => CodexHistory.PlaceFor(Home, sessionId, now);

    public async Task<(string SessionId, string File)> TakeInAsCopyAsync(string file, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var folder = Home;
        var lines = await File.ReadAllLinesAsync(file, cancellationToken).ConfigureAwait(false);
        // A version 7 id, as Codex gives its threads, from the time it's taken in.
        var id = Guid.CreateVersion7(now).ToString();
        var renamed = false;
        for (var i = 0; i < lines.Length && !renamed; i++)
        {
            if (Parse(lines[i]) is { } entry && entry.GetString("type") == "session_meta" && entry.GetObject("payload") is { } payload)
            {
                payload["id"] = id;
                lines[i] = entry.ToJsonString(Unescaped);
                renamed = true;
            }
        }
        if (!renamed)
        {
            throw new InvalidDataException("The copy doesn't say which Codex session it is (it has no session_meta line).");
        }
        var target = CodexHistory.PlaceFor(folder, id, now);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        // As Codex writes its files: a line each, ending in a line feed, whatever the system.
        await File.WriteAllTextAsync(target, string.Concat(lines.Select(line => line + "\n")), cancellationToken).ConfigureAwait(false);
        return (id, target);
    }

    private string Home => home() ?? throw new InvalidOperationException("Deventry doesn't know where Codex keeps its sessions.");

    private static JsonObject? Parse(string line)
    {
        try
        {
            return JsonNode.Parse(line) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
