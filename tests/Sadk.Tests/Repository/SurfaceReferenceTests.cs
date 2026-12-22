namespace Sadk.Tests.Repository;

/// <summary>
/// The SDK's reference of the marked surface by mechanism (<c>src/Sdk/surface.md</c>, docs/remake/mod-api.md M14) is what the
/// code gives (<see cref="SurfaceReference"/>): a new rule, piece, service, event, command, setting or registry, a new mark
/// or a moved type shows here as a difference until the file is written again with <c>SADK_API_WRITE=1</c> (as
/// <c>api/modapi.txt</c> is).
/// </summary>
public sealed class SurfaceReferenceTests
{
    [Fact]
    public void TheSurfaceReferenceIsWhatTheCodeGives()
    {
        var kept = SurfaceReference.Kept();
        var now = SurfaceReference.Text.TrimEnd('\n').Split('\n');
        Assert.True(kept.Length > 0, "src/Sdk/surface.md is missing: write it with SADK_API_WRITE=1");
        for (int i = 0; i < Math.Min(kept.Length, now.Length); i++)
            Assert.True(kept[i] == now[i],
                $"src/Sdk/surface.md line {i + 1} differs (SADK_API_WRITE=1 writes the file):\n  kept: {kept[i]}\n  now:  {now[i]}");
        Assert.True(kept.Length == now.Length,
            $"src/Sdk/surface.md has {kept.Length} lines, the code gives {now.Length} (SADK_API_WRITE=1 writes the file)");
    }

    /// <summary>
    /// The guide links the reference and its parts, and the export ships it (<c>sdk/surface.md</c> beside the guide).
    /// </summary>
    [Fact]
    public void TheGuideAndTheExportCarryTheReference()
    {
        var repo = SurfaceReference.Repo();
        var guide = File.ReadAllText(Path.Combine(repo, "src", "Sdk", "README.md"));
        Assert.Contains("(surface.md)", guide);
        var export = File.ReadAllText(Path.Combine(repo, "src", "Sadk.Game", "addons", "sadk_export", "game_folders.gd"));
        Assert.Contains("\"surface.md\"", export);
    }
}
