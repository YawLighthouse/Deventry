using System.Text.Json.Nodes;
using Deventry.Agents.Codex;

namespace Deventry.Core.Tests.Codex;

/// <summary>
/// Codex's session files for the session library (DESIGN.md §18, "The session library"): found by their id in Codex's
/// folder, and a conflict copy taken in as a thread of its own.
/// </summary>
public sealed class CodexSessionStoreTests : IDisposable
{
    private const string Thread = "01a1eb89-43e5-71e3-8bc3-b1e0d1c53852";

    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("deventry-codex-store").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_copy_becomes_a_thread_of_its_own_in_codexs_folder_and_the_rest_stays_as_it_was()
    {
        var home = Path.Combine(_root, "codex-home");
        var meta = new JsonObject
        {
            ["timestamp"] = "2026-11-17T09:30:00.000Z",
            ["type"] = "session_meta",
            ["payload"] = new JsonObject { ["id"] = Thread, ["cwd"] = @"C:\Demo\café", ["cli_version"] = "0.169.0" },
        }.ToJsonString();
        const string Reply = """{"type":"response_item","payload":{"type":"message","role":"assistant","content":[]}}""";
        var copy = Path.Combine(_root, "copy.jsonl");
        await File.WriteAllLinesAsync(copy, [meta, Reply], Token);
        var store = new CodexSessionStore(() => home);

        var (id, file) = await store.TakeInAsCopyAsync(copy, Now, Token);

        Assert.NotEqual(Thread, id);
        Assert.Equal(file, store.Find(id));
        Assert.Null(store.Find(Thread));
        var text = await File.ReadAllTextAsync(file, Token);
        // As Codex writes its files: a line feed after each line.
        Assert.DoesNotContain('\r', text);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var payload = JsonNode.Parse(lines[0])!["payload"]!;
        Assert.Equal((id, @"C:\Demo\café"), (payload["id"]!.GetValue<string>(), payload["cwd"]!.GetValue<string>()));
        Assert.Equal(Reply, lines[1]);
    }

    [Fact]
    public async Task A_file_that_doesnt_say_its_session_isnt_taken_in()
    {
        var copy = Path.Combine(_root, "copy.jsonl");
        await File.WriteAllLinesAsync(copy, ["""{"type":"response_item"}"""], Token);

        await Assert.ThrowsAsync<InvalidDataException>(() => new CodexSessionStore(() => Path.Combine(_root, "codex-home")).TakeInAsCopyAsync(copy, Now, Token));
    }

    [Fact]
    public void Without_codexs_folder_nothing_is_found_and_nothing_can_be_placed()
    {
        var store = new CodexSessionStore(() => null);

        Assert.Null(store.Find(Thread));
        Assert.Throws<InvalidOperationException>(() => store.PlaceFor(Thread, Now));
    }
}
