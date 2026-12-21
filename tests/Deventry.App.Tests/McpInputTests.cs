using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Deventry.Agents.ClaudeCode;
using Deventry.App.Conversation;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.Core.Sessions;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.App.Tests;

/// <summary>An MCP server asking for input: the card in the conversation (DESIGN.md §7, "MCP servers asking for input").</summary>
public sealed class McpInputTests : IAsyncDisposable
{
    private readonly ScriptedTransport _transport = new();
    private readonly ClaudeSession _session;
    private readonly ObservableCollection<ConversationItem> _items = [];
    private readonly ConversationBuilder _builder;
    private readonly List<string> _opened = [];
    private readonly List<string> _openedAnyway = [];

    public McpInputTests()
    {
        _session = new ClaudeSession(_transport.ForSession(), new FakeTimeProvider()) { ShowsElicitations = true };
        _builder = new ConversationBuilder(_items)
        {
            OpenUrl = url => { _opened.Add(url); return Task.CompletedTask; },
            OpenUrlAnyway = url => { _openedAnyway.Add(url); return Task.CompletedTask; },
        };
    }

    private async Task<McpInputItem> ShowAsync(string request)
    {
        _transport.Emit($$"""{"type":"control_request","request_id":"e1","request":{{request}}}""");
        while (true)
        {
            var e = await _session.Events.ReadAsync(TestContext.Current.CancellationToken);
            if (e is ElicitationRequested requested)
            {
                _builder.Apply(requested);
                return Assert.IsType<McpInputItem>(Assert.Single(_items));
            }
        }
    }

    private JsonObject? Answer() => _transport.Sent.LastOrDefault(m => m["type"]?.GetValue<string>() == "control_response")?["response"]?["response"]?.AsObject();

    [Fact]
    public async Task A_form_is_built_from_the_schema_and_checked_before_it_is_sent()
    {
        var card = await ShowAsync("""
            {"subtype":"elicitation","mcp_server_name":"tickets","message":"Which ticket?","mode":"form","requested_schema":{"type":"object",
             "properties":{
               "project":{"type":"string","title":"Project","minLength":2},
               "count":{"type":"integer","minimum":1,"maximum":5},
               "urgent":{"type":"boolean","default":true},
               "kind":{"type":"string","enum":["bug","task"],"enumNames":["Bug","Task"]}},
             "required":["project","kind"]}}
            """);
        Assert.Equal("tickets asks", card.Title);
        Assert.Equal(["Project", "count", "urgent", "kind"], card.Fields.Select(f => f.Label));
        var (project, count, urgent, kind) = (card.Fields[0], card.Fields[1], card.Fields[2], card.Fields[3]);
        Assert.Equal(McpFieldKind.Integer, count.Kind);
        Assert.True(urgent.IsChecked);
        Assert.Equal(["Bug", "Task"], kind.Choices.Select(c => c.Label));

        // Missing and out of range: nothing is sent.
        count.Text = "9";
        card.SendCommand.Execute(null);
        Assert.True(card.IsPending);
        Assert.Equal("Required.", project.Error);
        Assert.Equal("From 1 to 5.", count.Error);
        Assert.Equal("Choose one.", kind.Error);
        Assert.Null(Answer());

        project.Text = "NX";
        count.Text = "3";
        kind.Selected = kind.Choices[1];
        card.SendCommand.Execute(null);

        await TabTestHarness.Eventually(() => Answer() is not null, "the answer");
        Assert.False(card.IsPending);
        Assert.Equal("Sent", card.Outcome);
        Assert.Equal("""{"action":"accept","content":{"project":"NX","count":3,"urgent":true,"kind":"task"}}""", Answer()!.ToJsonString());
    }

    [Fact]
    public void Numbers_read_as_the_user_writes_them_with_a_default_shown_that_way()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var ratio = new McpField("ratio", new JsonObject { ["type"] = "number", ["default"] = 2.5, ["maximum"] = 10 }, required: true);
            Assert.Equal("2,5", ratio.Text);
            Assert.Equal(2.5, ratio.Read(out var ok)!.GetValue<double>());
            Assert.True(ok);

            // Written as JSON would be: there's nothing else it could mean.
            ratio.Text = "3.5";
            Assert.Equal(3.5, ratio.Read(out _)!.GetValue<double>());
            ratio.Text = "12,5";
            Assert.Null(ratio.Read(out ok));
            Assert.Equal("At most 10.", ratio.Error);

            var count = new McpField("count", new JsonObject { ["type"] = "integer", ["default"] = 3 }, required: false);
            Assert.Equal(3L, count.Read(out _)!.GetValue<long>());
            count.Text = "2,5";
            Assert.Null(count.Read(out ok));
            Assert.False(ok);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public async Task A_link_opens_in_the_browser_and_the_server_saying_its_done_finishes_the_card()
    {
        var card = await ShowAsync("""{"subtype":"elicitation","mcp_server_name":"auth","message":"Sign in to continue","mode":"url","url":"https://example.com/login","elicitation_id":"el-1"}""");
        Assert.True(card.IsUrl);
        Assert.True(card.IsWebLink);
        Assert.False(card.IsOtherLink);
        Assert.Null(card.LinkWarning);

        await card.OpenUrlCommand.ExecuteAsync(null);
        Assert.Equal(["https://example.com/login"], _opened);
        Assert.Empty(_openedAnyway);
        Assert.True(card.HasOpenedUrl);

        _builder.Apply(new SystemNotice(new Core.Protocol.SystemMessage("elicitation_complete", JsonNode.Parse("""{"type":"system","subtype":"elicitation_complete","mcp_server_name":"auth","elicitation_id":"el-1"}""")!.AsObject())));

        Assert.Equal("Done", card.Outcome);
        await TabTestHarness.Eventually(() => Answer() is not null, "the answer");
        Assert.Equal("accept", Answer()!["action"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_link_to_a_file_isnt_opened_until_the_user_chooses_open_anyway_under_its_warning()
    {
        var card = await ShowAsync("""{"subtype":"elicitation","mcp_server_name":"auth","message":"Sign in to continue","mode":"url","url":"file:///C:/Users/kim/Downloads/sign-in.exe","elicitation_id":"el-1"}""");
        Assert.False(card.IsWebLink);
        Assert.True(card.IsOtherLink);
        Assert.Equal("This link is a file, not a web page, and opening a file can run a program. Deventry didn't open it. Open it only if you trust auth and know what it is.",
            card.LinkWarning);

        // The browser's button does nothing with it.
        await card.OpenUrlCommand.ExecuteAsync(null);
        Assert.Empty(_opened);
        Assert.False(card.HasOpenedUrl);

        await card.OpenAnywayCommand.ExecuteAsync(null);
        Assert.Equal(["file:///C:/Users/kim/Downloads/sign-in.exe"], _openedAnyway);
        Assert.Empty(_opened);
        Assert.True(card.HasOpenedUrl);
        Assert.Equal("Finish in what it opened, then choose Done if this doesn't close by itself.", card.OpenedText);

        card.SendCommand.Execute(null);
        await TabTestHarness.Eventually(() => Answer() is not null, "the answer");
        Assert.Equal("accept", Answer()!["action"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_link_with_an_apps_own_scheme_names_the_scheme_in_its_warning()
    {
        var card = await ShowAsync("""{"subtype":"elicitation","mcp_server_name":"tickets","message":"Open the ticket","mode":"url","url":"search-ms:query=setup&crumb=location:\\\\evil.example\\share","elicitation_id":"el-1"}""");

        Assert.True(card.IsOtherLink);
        Assert.Equal("""This link isn't a web page: it opens whatever app this computer has for "search-ms:" links, which can run a program. Deventry didn't open it. Open it only if you trust tickets and know what it is.""",
            card.LinkWarning);
    }

    [Fact]
    public async Task A_link_that_isnt_an_address_cant_be_opened_at_all()
    {
        var card = await ShowAsync("""{"subtype":"elicitation","mcp_server_name":"auth","message":"Sign in","mode":"url","url":"sign in at our site","elicitation_id":"el-1"}""");

        Assert.False(card.IsWebLink);
        Assert.False(card.IsOtherLink);
        Assert.Equal("The server's link isn't an address Deventry can open.", card.LinkWarning);
        await card.OpenUrlCommand.ExecuteAsync(null);
        await card.OpenAnywayCommand.ExecuteAsync(null);
        Assert.Empty(_opened);
        Assert.Empty(_openedAnyway);
        Assert.True(card.DeclineCommand.CanExecute(null));
    }

    [Fact]
    public async Task Opening_an_address_refuses_anything_but_https_http_and_mailto_whoever_asks()
    {
        IPlatformServices platform = new NoPlatform();

        await platform.OpenUrlAsync("https://example.com/");
        await platform.OpenUrlAsync("mailto:team@example.com");
        await platform.OpenUrlAsync("file:///C:/Windows/System32/calc.exe");
        await platform.OpenUrlAsync("ms-msdt:/id PCWDiagnostic");
        await platform.OpenUrlAsync(@"\\server\share\setup.exe");
        Assert.Equal(["https://example.com/", "mailto:team@example.com"], ((NoPlatform)platform).OpenedUrls);

        // Only Open anyway, after its warning, goes past it.
        await platform.OpenUrlAnywayAsync("file:///C:/tool.exe");
        Assert.Equal("file:///C:/tool.exe", ((NoPlatform)platform).OpenedUrls[^1]);
    }

    [Fact]
    public async Task Declining_or_a_withdrawn_request_ends_the_card()
    {
        var card = await ShowAsync("""{"subtype":"elicitation","mcp_server_name":"tickets","message":"Pick one","requested_schema":{"type":"object","properties":{}}}""");

        card.DeclineCommand.Execute(null);

        await TabTestHarness.Eventually(() => Answer() is not null, "the answer");
        Assert.Equal("decline", Answer()!["action"]!.GetValue<string>());
        Assert.False(card.DeclineCommand.CanExecute(null));

        _builder.Apply(new ElicitationCancelled("e1"));
        Assert.Equal("Declined", card.Outcome);
    }

    public async ValueTask DisposeAsync() => await _session.DisposeAsync();
}
