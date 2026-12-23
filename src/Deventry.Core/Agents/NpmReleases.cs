using System.Text.Json;
using Deventry.Core.Json;
using Deventry.Core.Protocol;

namespace Deventry.Core.Agents;

/// <summary>
/// An agent's newest release, from the tags npm's registry keeps for its package (DESIGN.md §12, "Detecting an update"):
/// <c>GET &lt;registry&gt;/-/package/&lt;package&gt;/dist-tags</c>, a small object of tag and version such as
/// <c>{"stable":"2.1.352","latest":"2.1.354"}</c>. The agents publish every release there, so it says what's out when
/// their own installers can't say so without installing it. Read without signing in; nothing is ever sent.
/// </summary>
public sealed class NpmReleases(HttpClient http, string userAgent, TimeProvider time, string registry = NpmReleases.DefaultRegistry)
{
    public const string DefaultRegistry = "https://registry.npmjs.org";

    /// <summary>How long the registry has to answer.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The version <paramref name="package"/>'s <paramref name="tag"/> names, or null when the registry couldn't be reached
    /// or read, has no such tag, or names a pre-release: a check that can't say leaves things as they were.
    /// </summary>
    public async Task<Version?> GetAsync(string package, string tag, CancellationToken cancellationToken = default)
    {
        using var deadline = new CancellationTokenSource(RequestTimeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{registry.TrimEnd('/')}/-/package/{package}/dist-tags");
            request.Headers.UserAgent.ParseAdd(userAgent);
            using var response = await http.SendAsync(request, linked.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? Parse(await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false), tag)
                : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return null;
        }
    }

    /// <summary>Reads the dist-tags answer: <paramref name="tag"/>'s version, if it's a release (<c>2.1.354</c>, not <c>1.0.130-2</c>).</summary>
    public static Version? Parse(string json, string tag)
    {
        try
        {
            return JsonTree.ParseObject(json) is { } tags && tags.GetString(tag) is { } text
                && !text.Contains('-', StringComparison.Ordinal) && Version.TryParse(text, out var version)
                    ? version
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
