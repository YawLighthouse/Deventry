using Deventry.Core.Diffs;

namespace Deventry.Core.Agents;

/// <summary>Where a file is in an agent's own folder, for what History may delete there (DESIGN.md §9, "History").</summary>
public static class AgentFolders
{
    /// <summary>
    /// Whether <paramref name="path"/> is <paramref name="depth"/> levels inside <paramref name="root"/>: a session's
    /// transcript where its agent keeps them, never a path that climbs out with <c>..</c> or one somewhere else.
    /// </summary>
    public static bool IsDirectlyIn(string path, string root, int depth)
    {
        if (!Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(root) || path.IndexOf('\0') >= 0 || root.IndexOf('\0') >= 0)
        {
            return false;
        }
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));
        if (Path.IsPathFullyQualified(relative))
        {
            return false;
        }
        var parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == depth && parts.All(p => p is not "." and not "..")
            // GetRelativePath matches case as the system's paths do; the comparer says the same for the start.
            && ChangedFiles.PlatformPathComparer.Equals(Path.GetFullPath(Path.Combine(root, relative)), Path.GetFullPath(path));
    }
}
