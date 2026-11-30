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

    public AgentFeatures Features => AgentFeatures.None;
}
