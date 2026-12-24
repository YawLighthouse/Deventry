using System.Text;

namespace Deventry.Core.Processes;

/// <summary>
/// Arguments the user writes as one line, such as an agent's extra arguments in Settings (DESIGN.md §14): split on spaces,
/// keeping text in double quotes together, so <c>--add-dir "C:\My projects\shared"</c> passes the folder whole.
/// </summary>
public static class CommandLineArguments
{
    /// <summary>
    /// The arguments in <paramref name="line"/>. A double quote starts or ends quoted text and isn't kept; quoted text and
    /// what's beside it without a space make one argument (<c>--name="a b"</c> is <c>--name=a b</c>); a quote left open
    /// runs to the end, and <c>""</c> is an empty argument. Without quotes it splits exactly on whitespace.
    /// Inside a value in braces or brackets the quotes are the value's own and stay: JSON, as in
    /// <c>--settings {"model":"opus"}</c>, and Codex's lists, as in <c>-c writable_roots=["../shared"]</c>.
    /// </summary>
    public static IReadOnlyList<string> Split(string? line)
    {
        var arguments = new List<string>();
        if (string.IsNullOrWhiteSpace(line))
        {
            return arguments;
        }
        var current = new StringBuilder();
        var inQuotes = false;
        var started = false;
        var isStructured = false;
        foreach (var c in line)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                started = true;
                if (isStructured)
                {
                    current.Append(c);
                }
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (started)
                {
                    arguments.Add(current.ToString());
                    current.Clear();
                    started = false;
                    isStructured = false;
                }
            }
            else
            {
                current.Append(c);
                started = true;
                isStructured |= !inQuotes && c is '{' or '[';
            }
        }
        if (started)
        {
            arguments.Add(current.ToString());
        }
        return arguments;
    }
}
