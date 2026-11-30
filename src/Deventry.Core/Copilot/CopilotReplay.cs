using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Transcripts;

namespace Deventry.Core.Copilot;

/// <summary>ACP replays messages as chunks. Join each message before giving it to the transcript view.</summary>
internal static class CopilotReplay
{
    public static IReadOnlyList<TranscriptItem> Read(ConcurrentQueue<JsonObject> updates, string? model)
    {
        var items = new List<TranscriptItem>();
        var text = new StringBuilder();
        var images = new List<MessageImage>();
        string? kind = null, id = null;
        while (updates.TryDequeue(out var update))
        {
            var next = update.GetString("sessionUpdate");
            if (next is "user_message_chunk" or "agent_message_chunk" or "agent_thought_chunk")
            {
                var nextId = update.GetString("messageId");
                if (next != kind || nextId != id)
                {
                    Flush();
                    kind = next;
                    id = nextId;
                }
                var content = update.GetObject("content");
                if (content?.GetString("type") == "text")
                {
                    text.Append(content.GetString("text"));
                }
                else if (kind == "user_message_chunk" && content?.GetString("type") == "image"
                    && MessageImage.FromBase64(content.GetString("mimeType"), content.GetString("data")) is { } image)
                {
                    images.Add(image);
                }
            }
            else if (next == "tool_call")
            {
                Flush();
                items.Add(new TranscriptMessage(CopilotSession.ToolUse(update, model)));
            }
            else if (next == "tool_call_update" && CopilotSession.ToolResult(update) is { } result)
            {
                Flush();
                items.Add(new TranscriptMessage(result));
            }
        }
        Flush();
        return items;

        void Flush()
        {
            if (text.Length == 0 && images.Count == 0)
            {
                return;
            }
            var message = text.ToString();
            if (kind == "user_message_chunk")
            {
                items.Add(new TranscriptPrompt(message) { Uuid = id, Images = [.. images] });
            }
            else
            {
                ContentBlock block = kind == "agent_thought_chunk" ? new ThinkingBlock(message, new JsonObject()) : new TextBlock(message, new JsonObject());
                items.Add(new TranscriptMessage(new AssistantMessage(id, model, [block], null, null, new JsonObject())));
            }
            text.Clear();
            images.Clear();
        }
    }
}
