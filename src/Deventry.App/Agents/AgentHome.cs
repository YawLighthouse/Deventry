using Deventry.App.Services;

namespace Deventry.App.Agents;

/// <summary>
/// An agent's own folder, which a variable of the user's environment can name (<c>CODEX_HOME</c>, <c>COPILOT_HOME</c>):
/// History reads its sessions there, and its hook and the session library put them there. Taken from the environment
/// the agent's own processes start with, the login shell's on macOS and Linux (DESIGN.md §13, "Login shell
/// environment"), not only Deventry's, which a Deventry started from the Dock has without the shell's variables.
/// </summary>
internal static class AgentHome
{
    /// <summary>
    /// Gives <paramref name="use"/> the variable's value from Deventry's own environment at once, so History lists the
    /// agent's sessions straight away, then, once the login shell is read and when it's used, the shell's, on the UI thread.
    /// </summary>
    public static void Follow(AppServices services, string variable, Action<string?> use)
    {
        use(Environment.GetEnvironmentVariable(variable));
        _ = FromLoginShellAsync();

        async Task FromLoginShellAsync()
        {
            try
            {
                if (await services.UserEnvironment.GetAsync().ConfigureAwait(false) is { } environment)
                {
                    var value = environment.GetValueOrDefault(variable);
                    services.Dispatcher.Post(() => use(value));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The shell couldn't be read: Deventry's own environment says it, as for the agent's processes.
            }
        }
    }
}
