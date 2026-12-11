using System.Globalization;

namespace Deventry.Core.Composer;

/// <summary>
/// The project's <c>.deventry/attachments</c> folder (DESIGN.md §14, "Storage"): what Deventry saves for Claude to read in
/// the project, where Claude Code reads it without asking. The files a remote client sends a tab (DESIGN.md §18, "Remote
/// clients", "Attachments from a client") and a folder of frames for each video dropped on the composer (DESIGN.md §18,
/// "Videos as frames"). Git ignores it by a <c>.gitignore</c> of its own, and what's older than Settings → Attachments →
/// <b>Keep attachments</b> is deleted.
/// </summary>
public static class ProjectAttachments
{
    /// <summary>Deventry's folder in a project, beside <c>deventry.json</c>.</summary>
    public const string DeventryFolder = ".deventry";

    public const string Subfolder = "attachments";

    /// <summary>Where a project's attachments are saved.</summary>
    public static string FolderOf(string projectFolder) => Path.Combine(projectFolder, DeventryFolder, Subfolder);

    /// <summary>
    /// Makes the project's attachments folder, git ignoring <c>.deventry</c> by a <c>.gitignore</c> of its own, so the
    /// project's ignore files are left alone, and returns it.
    /// </summary>
    public static string Create(string projectFolder)
    {
        var folder = FolderOf(projectFolder);
        Directory.CreateDirectory(folder);
        var ignore = Path.Combine(projectFolder, DeventryFolder, ".gitignore");
        if (!File.Exists(ignore))
        {
            File.WriteAllText(ignore, "# Deventry's own files for this project, kept out of git.\n*\n");
        }
        return folder;
    }

    /// <summary>
    /// A name for something saved at <paramref name="now"/> that nothing in the folder has yet, from
    /// <paramref name="name"/> made safe for a mention: <c>20261116-143205-report.pdf</c>, then <c>…-report-2.pdf</c>.
    /// </summary>
    public static string NewName(string projectFolder, string name, DateTimeOffset now)
    {
        var folder = FolderOf(projectFolder);
        var stem = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + SafeName(name);
        var unique = stem;
        for (var n = 2; File.Exists(Path.Combine(folder, unique)) || Directory.Exists(Path.Combine(folder, unique)); n++)
        {
            unique = $"{Path.GetFileNameWithoutExtension(stem)}-{n.ToString(CultureInfo.InvariantCulture)}{Path.GetExtension(stem)}";
        }
        return unique;
    }

    /// <summary>The <c>@path</c> from the project of something in its attachments folder: <c>@.deventry/attachments/20261116-143205-report.pdf</c>.</summary>
    public static string Mention(string relativePath) => $"@{DeventryFolder}/{Subfolder}/{relativePath.Replace('\\', '/')}";

    /// <summary>
    /// Deletes a project's attachments older than <paramref name="keepFor"/>, files and folders, by when they were last
    /// written; null keeps them all. One that can't be deleted now is left for next time.
    /// </summary>
    public static void Prune(string projectFolder, TimeSpan? keepFor, DateTimeOffset now)
    {
        var folder = FolderOf(projectFolder);
        if (keepFor is not { } keep || !Directory.Exists(folder))
        {
            return;
        }
        var before = (now - keep).UtcDateTime;
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < before)
                    {
                        File.Delete(file);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Open in something, or read-only: next time.
                }
            }
            foreach (var directory in Directory.EnumerateDirectories(folder))
            {
                try
                {
                    // A video's frames: by when they were made, which is when the folder last changed.
                    if (Directory.GetLastWriteTimeUtc(directory) < before)
                    {
                        Directory.Delete(directory, recursive: true);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A frame open in something: next time.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder went, or can't be listed: nothing to do now.
        }
    }

    /// <summary>A file's name as a mention takes it: no spaces, nothing a file system refuses.</summary>
    public static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|', '@']).ToHashSet();
        var safe = new string([.. Path.GetFileName(name).Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '-' : c)]).Trim('-', '.');
        return safe.Length > 0 ? safe : "file";
    }
}
