using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Sadk.Engine.Updates;

/// <summary>
/// One archive of a release.
/// </summary>
/// <param name="Name">its file name (<c>sadk-remake-0.3.1-1f1b0c94-windows-x86_64.zip</c>)</param>
/// <param name="Url">where it is downloaded</param>
/// <param name="Size">its size in bytes</param>
/// <param name="Sha256">its SHA-256 as lower-case hex digits, when the host gives it (GitHub's <c>digest</c>)</param>
public sealed record ReleaseAsset(string Name, Uri Url, long Size, string? Sha256);

/// <summary>
/// A release on GitHub, as its REST API describes it (<c>GET /repos/{owner}/{name}/releases/latest</c>).
/// <para>
/// Trust: the archives' SHA-256 come from the same answer as their addresses, so they protect against a broken download, not
/// against a replaced archive; the updater trusts GitHub and the repository's account (docs/development.md "Updates",
/// trust model). Fetching from anywhere else needs a signed manifest first.
/// </para>
/// </summary>
/// <param name="Tag">its tag</param>
/// <param name="Published">when it was published</param>
/// <param name="Notes">its notes (the release workflow's: the commit's message, then how to install)</param>
/// <param name="Page">its page on GitHub</param>
/// <param name="Assets">its archives</param>
public sealed record GameRelease(string Tag, DateTimeOffset Published, string Notes, Uri Page, IReadOnlyList<ReleaseAsset> Assets)
{
    /// <summary>
    /// The archive for the platform of a game folder's release (the one whose name ends in <c>-</c> and the build's
    /// <see cref="GameBuild.Asset"/>), or null when the release has none for it.
    /// </summary>
    public ReleaseAsset? AssetFor(GameBuild build) =>
        Assets.FirstOrDefault(a => a.Name.EndsWith("-" + build.Asset, StringComparison.Ordinal));

    /// <summary>
    /// Whether this release replaces the build: another tag, published after the build was packed (a game never goes back to
    /// an older release that is still the latest, as when a newer one was withdrawn).
    /// </summary>
    public bool IsNewerThan(GameBuild build) => Tag != build.Tag && Published > build.Built;

    /// <summary>
    /// The notes' first line (the release workflow's: the commit's subject), for the question whether to update.
    /// </summary>
    public string Summary => Notes.Split('\n', 2)[0].Trim();

    /// <summary>
    /// The release a GitHub release object describes, or null when a field it needs is missing.
    /// </summary>
    public static GameRelease? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (Text(root, "tag_name") is not { Length: > 0 } tag
                || !DateTimeOffset.TryParse(Text(root, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var published)
                || !Uri.TryCreate(Text(root, "html_url"), UriKind.Absolute, out var page))
                return null;
            var assets = new List<ReleaseAsset>();
            if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var a in list.EnumerateArray())
                {
                    if (Text(a, "name") is not { Length: > 0 } name || !Uri.TryCreate(Text(a, "browser_download_url"), UriKind.Absolute, out var url)
                        || url.Scheme != Uri.UriSchemeHttps)
                        continue;
                    long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                    var digest = Text(a, "digest");
                    var sha = digest is not null && digest.StartsWith("sha256:", StringComparison.Ordinal) ? digest["sha256:".Length..].ToLowerInvariant() : null;
                    assets.Add(new ReleaseAsset(name, url, size, sha));
                }
            return new GameRelease(tag, published, Text(root, "body") ?? "", page, assets);
        }
        catch (JsonException) { return null; }
    }

    static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>
/// Asks GitHub for a repository's latest release and downloads its archives.
/// </summary>
public static class GameReleases
{
    /// <summary>
    /// How long the question for the latest release may take.
    /// </summary>
    public static TimeSpan AskTimeout { get; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// A client for GitHub: it names the game as GitHub asks every client to, and has no overall timeout (a download of a
    /// release takes as long as the line needs; <see cref="LatestAsync"/> sets its own).
    /// </summary>
    public static HttpClient NewClient(string gameVersion)
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SAdK-Remake", gameVersion));
        return http;
    }

    /// <summary>
    /// The repository's latest release (GitHub's: the newest that is neither a draft nor a pre-release), or null when it has
    /// none.
    /// </summary>
    public static async Task<GameRelease?> LatestAsync(HttpClient http, string repository, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(AskTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repository}/releases/latest");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return GameRelease.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
    }

    /// <summary>
    /// Downloads an archive into a file, reporting the bytes so far (at each MiB and at the end); checks its size and, when
    /// the release gives it, its SHA-256 (a file that fails either is deleted and the download throws
    /// <see cref="InvalidDataException"/>).
    /// </summary>
    public static async Task DownloadAsync(HttpClient http, ReleaseAsset asset, string file, IProgress<long>? progress, CancellationToken cancel)
    {
        using var response = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        long done = 0;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var from = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
        await using (var to = File.Create(file))
        {
            var buffer = new byte[1 << 16];
            int n;
            while ((n = await from.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
            {
                await to.WriteAsync(buffer.AsMemory(0, n), cancel).ConfigureAwait(false);
                sha.AppendData(buffer, 0, n);
                if ((done + n) >> 20 != done >> 20) progress?.Report(done + n);
                done += n;
            }
        }
        progress?.Report(done);
        string? problem = asset.Size > 0 && done != asset.Size ? $"{asset.Name}: {done} bytes downloaded, the release has {asset.Size}"
            : asset.Sha256 is { } want && Convert.ToHexStringLower(sha.GetHashAndReset()) != want ? $"{asset.Name}: its SHA-256 is not the release's"
            : null;
        if (problem is null) return;
        File.Delete(file);
        throw new InvalidDataException(problem);
    }
}
