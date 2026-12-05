namespace Deventry.Agents.Copilot;

/// <summary>Copilot CLI's session modes, as ACP names them, which it advertises as a session starts.</summary>
public static class CopilotModes
{
    public const string Agent = "https://agentclientprotocol.com/protocol/session-modes#agent";

    public const string Plan = "https://agentclientprotocol.com/protocol/session-modes#plan";

    public const string Autopilot = "https://agentclientprotocol.com/protocol/session-modes#autopilot";

    /// <summary>
    /// <paramref name="mode"/> as Copilot takes it. Another agent's mode becomes its nearest: Claude Code's bypass is
    /// Autopilot, its plan mode Plan, and anything else, none included, Agent, which asks.
    /// </summary>
    public static string Normalize(string? mode) => mode switch
    {
        Plan or "plan" => Plan,
        Autopilot or "bypassPermissions" or "full-access" => Autopilot,
        _ => Agent,
    };
}
