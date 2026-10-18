using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Formats.Container;
using Sadk.Formats.Settings;
using Sadk.Tests.Lua;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The wheat field's cluster (<c>S2CG::ExtendedMeshData</c>, <see cref="ExtendedMesh"/>): 300 copies of the model's
/// subsets, each a variant drawn from the generator S 0088e118 (seeded 0x5432ACE0 at program start, S 007cb190) and moved
/// by <c>NextUnitFloat · 3.0</c> in a direction <c>NextUnitFloat · 2π</c> (S 006dd8e0), with its indices rebased per copy
/// (S 006ddce0).
/// </summary>
public sealed class ExtendedMeshTests
{
    // six variants of one triangle each, told apart by their x (0, 10, 20, ...) and their uv
    static ExtendedVariant[] Variants(int n = 6) => Enumerable.Range(0, n).Select(k => new ExtendedVariant(
        new[] { new Vector3(10 * k, 0, 0), new Vector3(10 * k, 1, 0), new Vector3(10 * k, 0, 1) }, new[] { 0, 2, 1 },
        Uvs: new[] { new Vector2(k, 0), new Vector2(k, 1), new Vector2(k, 2) })).ToArray();

    [Fact]
    public void TheVariantsAreTheGeneratorsFirstDrawsAfterProgramStart()
    {
        var layout = ExtendedMesh.Layout(6, 300, 3f, 0x5432ACE0, 0);
        var g = new ParkMiller(0x5432ACE0);
        Assert.Equal(300, layout.Length);
        foreach (var (variant, _) in layout) Assert.Equal((int)(g.Next() % 6), variant);
        // all six tufts are used
        Assert.Equal(6, layout.Select(l => l.Variant).Distinct().Count());
    }

    [Fact]
    public void TheSeedBaseGivesEverySubInstanceAGeneratorOfItsOwn()
    {
        // SetSeed S 006ec2a0 balances seeds with fewer than 8 or more than 24 set bits: base 0 merges 23 of the 300 seeds,
        // the heap-like base none
        Assert.Equal(277, Enumerable.Range(0, 300).Select(i => Sadk.Engine.Simulation.SimRandom.BalanceSeed((uint)i)).Distinct().Count());
        Assert.Equal(300, Enumerable.Range(0, 300)
            .Select(i => Sadk.Engine.Simulation.SimRandom.BalanceSeed(ExtendedMesh.PositionSeedBase + (uint)i)).Distinct().Count());
        Assert.All(Enumerable.Range(0, 300), i =>
            Assert.InRange(System.Numerics.BitOperations.PopCount((ExtendedMesh.PositionSeedBase + (uint)i) & 0x7FFFFFFF), 8, 24));
    }

    [Fact]
    public void EachCopyIsMovedWithinTheScatterRadiusByItsOwnSeed()
    {
        var layout = ExtendedMesh.Layout(6, 300, 3f, 0x5432ACE0, 0);
        for (int i = 0; i < layout.Length; i++)
        {
            var s = new ParkMiller((uint)i);
            float r = (float)((s.Next() % 1000001) / 1000000.0) * 3f;
            float a = (float)((s.Next() % 1000001) / 1000000.0) * 6.2831855f;
            var o = layout[i].Offset;
            Assert.Equal(r, o.Length(), 4);
            // the original's (cos a, sin a) · r on its x and z; Godot's z is the negation
            Assert.Equal(MathF.Cos(a) * r, o.X, 4);
            Assert.Equal(-MathF.Sin(a) * r, o.Y, 4);
        }
        // spread over the disc, not on one spot: the copies reach out to nearly the radius on every side
        Assert.True(layout.Max(l => l.Offset.X) > 2.5f && layout.Min(l => l.Offset.X) < -2.5f);
        Assert.True(layout.Max(l => l.Offset.Y) > 2.5f && layout.Min(l => l.Offset.Y) < -2.5f);
    }

    [Fact]
    public void TheClusterCopiesEachChosenVariantMovedWithItsIndicesRebased()
    {
        var c = ExtendedMesh.Build(Variants(), 300, 3f, Vector3.One, 0x5432ACE0, 0)!;
        var layout = ExtendedMesh.Layout(6, 300, 3f, 0x5432ACE0, 0);
        Assert.Equal(900, c.Positions.Length);
        Assert.Equal(900, c.Indices.Length);
        Assert.Equal(900, c.Uvs!.Length);
        Assert.Null(c.Normals);
        for (int i = 0; i < 300; i++)
        {
            var (variant, offset) = layout[i];
            for (int v = 0; v < 3; v++)
            {
                var p = c.Positions[3 * i + v];
                Assert.Equal(10 * variant + offset.X, p.X, 4);
                Assert.Equal(v == 1 ? 1 : 0, p.Y);
                Assert.Equal((v == 2 ? 1 : 0) + offset.Y, p.Z, 4);
                Assert.Equal(variant, c.Uvs[3 * i + v].X);
            }
            // the variant's local indices plus the copy's block (i · verticesPerVariant)
            Assert.Equal(new[] { 3 * i, 3 * i + 2, 3 * i + 1 }, c.Indices.Skip(3 * i).Take(3));
        }
    }

    [Fact]
    public void TheScaleAppliesBeforeTheOffset()
    {
        var c = ExtendedMesh.Build(Variants(1), 2, 3f, new Vector3(1, 2, 1), 7, 0)!;
        Assert.Equal(2, c.Positions[1].Y);
        Assert.Equal(2, c.Positions[4].Y);
    }

    [Fact]
    public void NoVariantsGiveNoCluster() => Assert.Null(ExtendedMesh.Build(Array.Empty<ExtendedVariant>()));

    [InstallationFact]
    public void TheWheatFieldIsTheInstallsOnlyExtendedElement()
    {
        var settings = GameSettings.Load(Path.Combine(InstallationFactAttribute.Root, "data"));
        var extended = settings.Elements.Values.Where(e => e.MeshExtended).Select(e => e.Name).ToArray();
        Assert.Equal(new[] { "Wheatfield" }, extended);
        Assert.Equal("wheatField", settings.Elements["Wheatfield"].Type);
        Assert.False(settings.Elements["Wheatfield"].MeshNone);
    }
}
