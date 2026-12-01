namespace Deventry.Core.Agents;

/// <summary>GitHub Copilot CLI, driven through its ACP endpoint.</summary>
public sealed class CopilotAgent : IAgentType
{
    public static CopilotAgent Instance { get; } = new();

    private CopilotAgent()
    {
    }

    public string Kind => AgentKinds.Copilot;

    public string Name => "GitHub Copilot";

    public string ShortName => "Copilot";

    // Deventry's own output styles, through the instructions it writes for the tab (CopilotOutputStyles).
    public AgentFeatures Features => AgentFeatures.OutputStyles;
}
