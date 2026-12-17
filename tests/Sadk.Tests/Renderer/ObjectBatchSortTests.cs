using Core.Game.Rendering.Objects;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The order of a blended batch (<see cref="ObjectBatch.BackToFront"/>): the largest depth along the view direction first, equal
/// depths in slot order, as a stable sort by depth gives it.
/// </summary>
public class ObjectBatchSortTests
{
    const int Stride = 20;

    [Fact]
    public void TheOrderIsThatOfAStableSortByDepth()
    {
        var random = new Random(7);
        foreach (int n in new[] { 2, 3, 17, 400 })
        {
            var instances = new float[n * Stride];
            // few distinct places, so many depths are equal
            for (int s = 0; s < n; s++) (instances[s * Stride + 3], instances[s * Stride + 11]) = (random.Next(6), random.Next(6));
            var direction = new Vector2(0.6f, -0.8f);
            var order = new (float Depth, int Slot)[n];
            ObjectBatch.BackToFront(instances, direction, order);
            var expected = Enumerable.Range(0, n)
                .OrderByDescending(s => instances[s * Stride + 3] * direction.X + instances[s * Stride + 11] * direction.Y);
            Assert.Equal(expected, order.Select(o => o.Slot));
        }
    }
}
