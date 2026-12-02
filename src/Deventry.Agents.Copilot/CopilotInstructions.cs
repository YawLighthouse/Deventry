namespace Deventry.Agents.Copilot;

/// <summary>
/// Deventry's notes for a Copilot session (<see cref="Core.Agents.AgentLaunch.Instructions"/>), written where Copilot CLI
/// reads custom instructions without changing the project: an <c>AGENTS.md</c> in a folder of the session's own under
/// Deventry's data folder, which <c>COPILOT_CUSTOM_INSTRUCTIONS_DIRS</c> names. The folder goes with the session.
/// </summary>
internal sealed class CopilotInstructions : IAsyncDisposable
{
    /// <summary>The variable that names the folders Copilot reads instructions from, besides the project's own.</summary>
    public const string Variable = "COPILOT_CUSTOM_INSTRUCTIONS_DIRS";

    private const string FolderName = "copilot-instructions";

    private CopilotInstructions(string folder)
    {
        Folder = folder;
    }

    public string Folder { get; }

    /// <summary>Writes <paramref name="instructions"/> in a new folder of their own under <paramref name="dataDirectory"/>.</summary>
    public static async Task<CopilotInstructions> WriteAsync(string dataDirectory, string instructions, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(dataDirectory, FolderName, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "AGENTS.md"), instructions, cancellationToken).ConfigureAwait(false);
        return new CopilotInstructions(folder);
    }

    /// <summary>
    /// The variable's value with <paramref name="folder"/> first, before the folders the user's environment named
    /// (<paramref name="userValue"/>), which still count.
    /// </summary>
    public static string Folders(string folder, string? userValue) =>
        userValue is { Length: > 0 } user ? $"{folder}{Path.PathSeparator}{user}" : folder;

    /// <summary>
    /// Deletes every session's folder: called once as Deventry starts, when no session of its is running, for the folders
    /// a Deventry that ended without closing them left.
    /// </summary>
    public static void DeleteAll(string dataDirectory)
    {
        try
        {
            var root = Path.Combine(dataDirectory, FolderName);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // In use by a Copilot that outlived its Deventry: it goes the next time.
        }
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still open: DeleteAll takes it the next time Deventry starts.
        }
        return ValueTask.CompletedTask;
    }
}
