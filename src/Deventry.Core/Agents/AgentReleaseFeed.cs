using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Deventry.Core.Json;

namespace Deventry.Core.Agents;

/// <summary>
/// The newest version of an agent's CLI where its program doesn't say itself (DESIGN.md §12, "Detecting an update"):
/// a channel on npm or the latest published release on GitHub. One request per check, through Deventry's own client;
/// never in a demo, which is offline (DESIGN.md §11, "Demo mode").
/// </summary>
public static partial class AgentReleaseFeed
{
    public const string Registry = "https://registry.npmjs.org";

    /// <summary>The answer for <paramref name="package"/>, such as <c>{"stable":"2.1.352","latest":"2.1.356"}</c>.</summary>
    public static string DistTagsUrl(string package) => $"{Registry}/-/package/{package}/dist-tags";

    /// <summary>
    /// The version npm's <paramref name="tag"/> names for <paramref name="package"/>; null when there's no client, it's a
    /// demo, the registry can't be reached or doesn't say. Never throws but for cancellation.
    /// </summary>
    public static async Task<Version?> NpmVersionAsync(AgentContext context, string package, string tag, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, DistTagsUrl(package));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        var json = await ReadAsync(context, request, cancellationToken).ConfigureAwait(false);
        return json is null ? null : ParseDistTag(json, tag);
    }

    /// <summary>The latest stable release, with the agent's tag prefix removed. Don't mistake a prerelease for a stable version.</summary>
    public static async Task<Version?> GitHubVersionAsync(AgentContext context, string repository, string tagPrefix, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd(context.UserAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        var json = await ReadAsync(context, request, cancellationToken).ConfigureAwait(false);
        if (json is null || ParseObject(json) is not { } release
            || release["draft"]?.GetValueKind() is not (null or JsonValueKind.False)
            || release["prerelease"]?.GetValueKind() is not (null or JsonValueKind.False)
            || release["tag_name"] is not JsonValue value || !value.TryGetValue<string>(out var tag)
            || !tag.StartsWith(tagPrefix, StringComparison.Ordinal))
        {
            return null;
        }
        return ParseReleaseVersion(tag.AsSpan(tagPrefix.Length));
    }

    private static async Task<string?> ReadAsync(AgentContext context, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (context.Http is not { } http || context.IsDemo)
        {
            return null;
        }
        try
        {
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>The version under <paramref name="tag"/> in a <c>dist-tags</c> answer; null when it isn't there or isn't one.</summary>
    public static Version? ParseDistTag(string json, string tag) =>
        ParseObject(json)?[tag] is JsonValue value && value.TryGetValue<string>(out var text)
            ? ParseReleaseVersion(text)
            : null;

    // A feed names a release exactly. Don't extract a version from an error message or prerelease tag as for CLI output.
    private static Version? ParseReleaseVersion(ReadOnlySpan<char> number) =>
        Version.TryParse(number, out var version) && version is { Build: >= 0, Revision: -1 } && number.SequenceEqual(version.ToString()) ? version : null;

    private static JsonObject? ParseObject(string json)
    {
        try
        {
            return JsonTree.ParseObject(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The first version in <paramref name="text"/>, such as <c>0.172.0</c> in <c>codex-cli 0.172.0</c> or <c>1.0.130</c> in
    /// <c>1.0.130-4</c>: what's after it, a prerelease's number or the program's name, isn't part of it.
    /// </summary>
    public static bool TryParseVersion(string? text, out Version version)
    {
        var match = text is null ? Match.Empty : VersionPattern().Match(text);
        if (match.Success && Version.TryParse(match.Value, out var parsed))
        {
            version = parsed;
            return true;
        }
        version = new Version();
        return false;
    }

    [GeneratedRegex(@"\d+\.\d+(\.\d+){0,2}")]
    private static partial Regex VersionPattern();
}
