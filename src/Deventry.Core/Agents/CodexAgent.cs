using Deventry.Core.Codex;
using Deventry.Core.Subagents;

namespace Deventry.Core.Agents;

/// <summary>
/// Codex, OpenAI's coding agent, Deventry's second (DESIGN.md §18, "Codex, a second agent"), driven through
/// <c>codex app-server</c>. It has none of what only Claude Code has.
/// </summary>
public sealed class CodexAgent : IAgentType
{
    public static CodexAgent Instance { get; } = new();

    private CodexAgent()
    {
    }

    public string Kind => AgentKinds.Codex;

    public string Name => "Codex";

    public string ShortName => "Codex";

    public AgentFeatures Features => AgentFeatures.None;

    public string IconKey => "IconAgentCodex";

    public string ReplyIconKey => IconKey;

    /// <summary>A Codex tab's modes, in Codex's words (DESIGN.md §18, "Codex, a second agent", "Modes").</summary>
    public AgentModes Modes { get; } = new(
        [
            new(CodexModes.ReadOnly, "Read only", "Read anything; ask before changing a file or running a command that would"),
            new(CodexModes.Auto, "Auto", "Change files and run commands in the project; ask for anything outside it or the network"),
            new(CodexModes.Plan, "Plan", "Plan, and ask its questions, before changing anything"),
            new(CodexModes.FullAccess, "Full access", "Do anything without asking, outside the sandbox") { IsBypass = true },
        ],
        Normalize: CodexModes.Normalize);

    public string SubagentTool => SubagentMessages.CodexTool;

    public string ThreadTool => CodexTools.SendMessage;

    public AgentSettings SettingsIn(AgentsSettings settings) => settings.Codex();

    public IAgentRuntime CreateRuntime(AgentContext context) => new CodexRuntime(context);
}
