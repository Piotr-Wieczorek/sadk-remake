using Core.Game.Rendering;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The refined water's shore field (<see cref="ShoreField"/>): its distance transform against a brute-force minimum.
/// </summary>
public sealed class ShoreFieldTests
{
    const float Far = 1e20f;

    [Fact]
    public void TheTransformIsTheSquaredDistanceToTheNearestSample()
    {
        var o = ShoreField.Transform(new[] { Far, 0f, Far, Far, 0f, Far, Far, Far });
        Assert.Equal(new[] { 1f, 0f, 1f, 1f, 0f, 1f, 4f, 9f }, o);
    }

    [Fact]
    public void ALineWithoutSamplesStaysEmpty()
    {
        Assert.All(ShoreField.Transform(new[] { Far, Far, Far }), v => Assert.True(v >= Far));
    }

    [Fact]
    public void TheTransformMatchesTheBruteForceMinimum()
    {
        var rng = new Random(7);
        for (int round = 0; round < 200; round++)
        {
            int n = rng.Next(1, 40);
            var f = new float[n];
            for (int i = 0; i < n; i++) f[i] = rng.NextDouble() < 0.6 ? Far : rng.Next(0, 30);
            var o = ShoreField.Transform(f);
            for (int q = 0; q < n; q++)
            {
                float best = Far;
                for (int p = 0; p < n; p++)
                    if (f[p] < Far) best = MathF.Min(best, (q - p) * (q - p) + f[p]);
                if (best >= Far) Assert.True(o[q] >= Far);
                else Assert.Equal(best, o[q]);
            }
        }
    }
}
