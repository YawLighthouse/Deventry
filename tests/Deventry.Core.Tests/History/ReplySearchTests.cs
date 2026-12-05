using Deventry.Agents.Codex;
using Deventry.Core.History;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.History;

/// <summary>History's search through Claude's replies (DESIGN.md §9, "History").</summary>
public class ReplySearchTests
{
    private static string Line(string type, string text, bool sidechain = false) =>
        new System.Text.Json.Nodes.JsonObject
        {
            ["type"] = type,
            ["isSidechain"] = sidechain,
            ["timestamp"] = "2026-09-20T10:00:00Z",
            ["message"] = new System.Text.Json.Nodes.JsonObject
            {
                ["role"] = type,
                ["content"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["type"] = "text", ["text"] = text }),
            },
        }.ToJsonString();

    private static string Write(TempFolder temp, params string[] lines)
    {
        var path = temp.Combine("s1.jsonl");
        File.WriteAllLines(path, lines);
        return path;
    }

    [Fact]
    public void Every_word_the_prompts_lack_has_to_be_in_a_reply_and_the_first_gives_the_snippet()
    {
        using var temp = new TempFolder();
        var path = Write(temp,
            Line("user", "Why does the build fail?"),
            Line("assistant", "The linker can't find " + new string('x', 100) + " the Vulkan SDK, so set VULKAN_SDK first."),
            Line("assistant", "Then rebuild with the Shipping configuration."));

        var snippet = ReplySearch.Find(path, ["build", "vulkan", "shipping"], "Why does the build fail?", TestContext.Current.CancellationToken);

        Assert.NotNull(snippet);
        Assert.StartsWith("…", snippet, StringComparison.Ordinal);
        Assert.Contains("the Vulkan SDK", snippet, StringComparison.Ordinal);
        Assert.Null(ReplySearch.Find(path, ["vulkan", "android"], "", TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Prompts_subagents_and_tool_input_dont_count_as_replies()
    {
        using var temp = new TempFolder();
        var path = Write(temp,
            Line("user", "mention vulkan here"),
            Line("assistant", "vulkan in a subagent", sidechain: true),
            """{"type":"assistant","message":{"content":[{"type":"tool_use","name":"Bash","input":{"command":"echo vulkan"}},{"type":"text","text":"Done."}]}}""");

        Assert.Null(ReplySearch.Find(path, ["vulkan"], "", TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Words_search_already_found_need_nothing_from_the_replies()
    {
        using var temp = new TempFolder();
        var path = Write(temp, Line("assistant", "nothing relevant"));

        Assert.Null(ReplySearch.Find(path, ["build"], "the build", TestContext.Current.CancellationToken));
        Assert.Null(ReplySearch.Find(temp.Combine("missing.jsonl"), ["build"], "", TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_snippet_is_one_line_cut_around_the_match()
    {
        var text = "first line\n\n" + new string('a', 80) + " MATCH " + new string('b', 80);

        var snippet = ReplySearch.Snippet(text, text.IndexOf("MATCH", StringComparison.Ordinal), 5);

        Assert.Equal($"…{new string('a', 59)} MATCH {new string('b', 59)}…", snippet);
    }

    [Fact]
    public void A_Codex_session_files_replies_are_its_assistant_messages_output_text()
    {
        using var temp = new TempFolder();
        static string Item(string role, string type, string text) => new System.Text.Json.Nodes.JsonObject
        {
            ["type"] = "response_item",
            ["payload"] = new System.Text.Json.Nodes.JsonObject
            {
                ["type"] = "message",
                ["role"] = role,
                ["content"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["type"] = type, ["text"] = text }),
            },
        }.ToJsonString();
        var path = Write(temp,
            Item("user", "input_text", "Where does the cache live?"),
            Item("assistant", "output_text", "It's kept in the Redis cluster the deploy script names."));

        Assert.NotNull(ReplySearch.Find(path, ["redis"], "", TestContext.Current.CancellationToken, CodexHistory.Replies));
        // Claude Code's format finds nothing in it, and Codex's nothing in a prompt.
        Assert.Null(ReplySearch.Find(path, ["redis"], "", TestContext.Current.CancellationToken));
        Assert.Null(ReplySearch.Find(path, ["cache"], "", TestContext.Current.CancellationToken, CodexHistory.Replies));
    }

    [Fact]
    public void The_last_reply_is_read_from_the_end_however_far_back_it_is_and_never_a_subagents()
    {
        using var temp = new TempFolder();
        var filler = new string('x', 2_000);
        // A reply, then far more than the first window of prompts and a subagent's replies after it.
        var lines = new List<string> { Line("user", "Why does the build fail?"), Line("assistant", "Set VULKAN_SDK first."), Line("assistant", "Then rebuild.") };
        for (var i = 0; i < 400; i++)
        {
            lines.Add(Line("user", filler));
            lines.Add(Line("assistant", "A subagent's answer", sidechain: true));
        }
        var path = Write(temp, [.. lines]);
        Assert.True(new FileInfo(path).Length > ReplySearch.TailWindow);

        Assert.Equal("Then rebuild.", ReplySearch.Last(path, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(ReplySearch.Last(Write(temp, Line("user", "Only a prompt")), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(ReplySearch.Last(temp.Combine("gone.jsonl"), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_long_last_reply_is_cut_short()
    {
        using var temp = new TempFolder();
        var path = Write(temp, Line("assistant", new string('a', ReplySearch.LastReplyLength + 500)));

        var reply = ReplySearch.Last(path, cancellationToken: TestContext.Current.CancellationToken)!;

        Assert.Equal(ReplySearch.LastReplyLength + 1, reply.Length);
        Assert.EndsWith("…", reply, StringComparison.Ordinal);
    }
}
