using Godot;
using Sadk.Presentation.Rendering;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The looks drawn ahead of their use (docs/remake/renderer.md §8.7), as far as it runs without Godot's rendering server:
/// what counts as waiting. That a look drawn ahead builds no pipeline when it first appears is measured in the game
/// (<c>LONG FRAME</c> with <c>--stats</c>).
/// </summary>
public sealed class PipelineWarmupTests
{
    [Fact]
    public void NothingWaitsWithoutAMesh()
    {
        var warmup = new PipelineWarmup();
        Assert.False(warmup.Pending);
        // a look that was not built (no mesh) is not waited for: the loading panel would stay for nothing
        warmup.Add(default(Rid), RenderLayers.Objects, batched: true);
        Assert.False(warmup.Pending);
        warmup.Clear();
        Assert.False(warmup.Pending);
        Assert.Equal(0, warmup.Drawn);
    }
}
