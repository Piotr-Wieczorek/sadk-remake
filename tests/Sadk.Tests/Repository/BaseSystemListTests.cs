using Sadk.Tests.Simulation;

namespace Sadk.Tests.Repository;

/// <summary>
/// The SDK's reference names the base game's systems in their tick order, so a mod author knows what to anchor a system on
/// (<c>src/Sdk/surface.md</c>, "Systems", the list after <c>&lt;!-- base systems: kept by BaseSystemListTests --&gt;</c>): one
/// line per system, <c>- `id` (`Type`)</c>, the engine's and core.game's as the catalog orders them.
/// </summary>
public sealed class BaseSystemListTests
{
    [Fact]
    public void TheGuideListsTheBaseSystemsInTheirOrder()
    {
        var expected = SurfaceReference.BaseSystemLines(SimKit.Catalog(SimKit.CoreGame)).ToList();
        var reference = SurfaceReference.Kept();
        Assert.True(Array.IndexOf(reference, SurfaceReference.SystemsMarker) >= 0,
            "src/Sdk/surface.md has no base systems marker: write it with SADK_API_WRITE=1");
        var listed = SurfaceReference.ListAfter(reference, SurfaceReference.SystemsMarker);
        Assert.True(listed.SequenceEqual(expected),
            "src/Sdk/surface.md's base systems should read (SADK_API_WRITE=1 writes the file):\n" + string.Join("\n", expected));
    }
}
