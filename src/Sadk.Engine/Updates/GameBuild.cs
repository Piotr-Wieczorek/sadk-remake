using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sadk.Engine.Updates;

/// <summary>
/// The release a game folder holds: <c>build.json</c> beside the executable (on macOS beside the app bundle), written by the
/// release workflow (<c>.github/workflows/release.yml</c>) into each platform's game folder before it is packed. A game without
/// it (run from the editor, exported by hand with <c>tools/export-game.sh</c>) is no release and never updates itself
/// (docs/development.md "Releases").
/// </summary>
/// <param name="Repository">the GitHub repository the release came from (<c>owner/name</c>), where newer releases are looked for</param>
/// <param name="Tag">the release's tag (<c>v&lt;version&gt;-&lt;commit&gt;</c>)</param>
/// <param name="Commit">the commit the release was built from</param>
/// <param name="Built">when the workflow packed it</param>
/// <param name="Asset">the end of this platform's archive name in a release (<c>windows-x86_64.zip</c>): the archive an update
/// downloads</param>
public sealed partial record GameBuild(string Repository, string Tag, string Commit, DateTimeOffset Built, string Asset)
{
    /// <summary>
    /// The commit's first eight characters, as the release's tag and its archives name it; empty when the file has none.
    /// </summary>
    public string ShortCommit => Commit[..Math.Min(8, Commit.Length)];

    /// <summary>
    /// The file's name in the game folder.
    /// </summary>
    public const string FileName = "build.json";

    /// <summary>
    /// The game folder's release, or null when it has none or the file is not one.
    /// </summary>
    public static GameBuild? Load(string gameFolder)
    {
        var path = Path.Combine(gameFolder, FileName);
        if (!File.Exists(path)) return null;
        try { return Parse(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// The release a <c>build.json</c> text names, or null when a field is missing or malformed (the repository must be
    /// <c>owner/name</c>, as it goes into the address the latest release is asked at).
    /// </summary>
    public static GameBuild? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            string? S(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (S("repository") is not { } repository || !RepositoryName().IsMatch(repository)
                || S("tag") is not { Length: > 0 } tag || S("asset") is not { Length: > 0 } asset
                || !DateTimeOffset.TryParse(S("built"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var built))
                return null;
            return new GameBuild(repository, tag, S("commit") ?? "", built, asset);
        }
        catch (JsonException) { return null; }
    }

    [GeneratedRegex("^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")]
    private static partial Regex RepositoryName();
}
