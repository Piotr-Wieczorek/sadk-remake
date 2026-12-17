using System.Xml.Linq;
using Core.Game.Rendering.Characters;
using Godot;
using Sadk.Convert;
using Sadk.Formats.Gltf;
using Sadk.Formats.Kex;
using Sadk.Formats.Settings;
using Sadk.Tests.Gltf;
using Xunit.Abstractions;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The street evasion of the characters (<see cref="CharacterEvasion"/>): the pair rule of
/// <c>CCharacter::ResolveStreetAvoidance</c> S 006912e0 with the shipped <c>evadeStart</c> 2.0 and <c>evadeRadiusScale</c>
/// 1.0, the pair order of <c>ResolveStreetCollisions</c> S 006925f0, the offset's decay of
/// <c>CharacterMovement::UpdateLogic</c> S 006c4f40, the bounding radius and the side the figures step to.
/// </summary>
public sealed class CharacterEvasionTests
{
    readonly ITestOutputHelper output;
    public CharacterEvasionTests(ITestOutputHelper output) => this.output = output;

    // settler_config.xml <Characters evadeRadiusScale="1.0" evadeStart="2.0"> (checked against the data below)
    const float G = 1f, Start = 2f;

    static CharacterEvasion.Body Body(float x, float z, float heading, float radius, bool moving, float lateral = 0f) =>
        new(new Vector3(x, 0, z), CharacterPose.Forward(heading), radius, moving, lateral);

    [Fact]
    public void TwoFiguresMeetingHeadOnBothStepHalfThePushToTheirRight()
    {
        // a walks toward -z (heading 0), b comes the other way 1.5 ahead; R 1.25: r = 2.5, d² = 2.25, push = (1 - 0.36) × 1.25
        var a = Body(0, 0, 0, 1.25f, true);
        var b = Body(0, -1.5f, MathF.PI, 1.25f, true);
        Assert.True(CharacterEvasion.Resolve(a, b, false, G, Start, out float la, out float lb));
        Assert.Equal(0.4f, la, 5);
        Assert.Equal(0.4f, lb, 5);
        // each to its own right: a (facing -z) to +x, b (facing +z) to -x; they pass apart
        var drawnA = new CharacterPose(a.Position, 0, la).Drawn;
        var drawnB = new CharacterPose(b.Position, MathF.PI, lb).Drawn;
        Assert.Equal(0.4f, drawnA.X, 5);
        Assert.Equal(-0.4f, drawnB.X, 5);
    }

    [Fact]
    public void TheSideIsTheFiguresRightAsTheOriginalTurnsIt()
    {
        // Direct3D RotationY(yaw) · UnitX = (cos, 0, -sin), forward (sin, 0, cos); Godot negates z
        foreach (float yaw in new[] { 0f, 0.5f, 2f, -1.2f })
        {
            var side = CharacterPose.Side(yaw);
            var forward = CharacterPose.Forward(yaw);
            Assert.Equal(MathF.Cos(yaw), side.X, 5);
            Assert.Equal(MathF.Sin(yaw), side.Z, 5);
            Assert.Equal(MathF.Sin(yaw), forward.X, 5);
            Assert.Equal(-MathF.Cos(yaw), forward.Z, 5);
            // the instance basis turns the model's +x onto the side (CharacterLayer.TransformOf)
            var basisX = new Basis(Vector3.Up, -yaw) * Vector3.Right;
            Assert.True(basisX.IsEqualApprox(side));
            // right of the walk in Godot's right-handed view from above: forward × up points along the side
            Assert.True(forward.Cross(Vector3.Up).IsEqualApprox(side));
        }
    }

    [Fact]
    public void TheSumOfTheOffsetsKeepsTheSideTheyAlreadyTook()
    {
        var a = Body(0, 0, 0, 1f, true, lateral: -0.3f);
        var b = Body(0, -1f, MathF.PI, 1f, true, lateral: 0.1f);
        // r 2, d² 1, push 0.75, the sum -0.2 < 0: both -0.375
        Assert.True(CharacterEvasion.Resolve(a, b, false, G, Start, out float la, out float lb));
        Assert.Equal(-0.375f, la, 5);
        Assert.Equal(-0.375f, lb, 5);
    }

    [Fact]
    public void OnlyTheMovingFigureStepsAsideAndTheStandingOneIsSetBack()
    {
        // b stands (its old offset 0.3 is reset to 0), a walks: the whole push with the sign of a's own offset
        var a = Body(0, 0, 0, 1f, true, lateral: -0.1f);
        var b = Body(0, -1f, 0, 1f, false, lateral: 0.3f);
        Assert.True(CharacterEvasion.Resolve(a, b, false, G, Start, out float la, out float lb));
        Assert.Equal(-0.75f, la, 5);
        Assert.Equal(0f, lb);
        // the second one walking: the first gets 0, the second the push of the FIRST one's radius, clamped to its own
        var c = Body(0, 0, 0, 1f, false);
        var ox = Body(0, -1f, 0, 0.5f, true);
        Assert.True(CharacterEvasion.Resolve(c, ox, false, G, Start, out float lc, out float lo));
        Assert.Equal(0f, lc);
        Assert.Equal(0.5f, lo, 5);
    }

    [Fact]
    public void NothingHappensOutOfRangeAlongTheSameWayOrWhenBothStand()
    {
        // exactly at r: the test is d² < r²
        Assert.False(CharacterEvasion.Resolve(Body(0, 0, 0, 1f, true), Body(0, -2f, MathF.PI, 1f, true), false, G, Start, out _, out _));
        // both walking the same way, unforced
        Assert.False(CharacterEvasion.Resolve(Body(0, 0, 0, 1f, true), Body(0, -1f, 0, 1f, true), false, G, Start, out _, out _));
        // both standing, unforced
        Assert.False(CharacterEvasion.Resolve(Body(0, 0, 0, 1f, false), Body(0, -1f, MathF.PI, 1f, false), false, G, Start, out float la, out float lb));
        Assert.Equal((0f, 0f), (la, lb));
        // the range is the FIRST figure's radius: a small first one misses what a large one would reach
        Assert.False(CharacterEvasion.Resolve(Body(0, 0, 0, 0.5f, true), Body(0, -1.5f, MathF.PI, 1f, true), false, G, Start, out _, out _));
        Assert.True(CharacterEvasion.Resolve(Body(0, 0, 0, 1f, true), Body(0, -1.5f, MathF.PI, 0.5f, true), false, G, Start, out _, out _));
    }

    [Fact]
    public void AForcedPairFacingTheSameWayGoesToBothSides()
    {
        // both stand facing the same way (forced: a figure came into view); push 0.75, half each, then the one with the
        // smaller offset takes the other side
        var a = Body(0, 0, 0, 1f, false, lateral: 0.1f);
        var b = Body(0, -1f, 0, 1f, false, lateral: 0.3f);
        Assert.True(CharacterEvasion.Resolve(a, b, true, G, Start, out float la, out float lb));
        Assert.Equal(-0.375f, la, 5);
        Assert.Equal(0.375f, lb, 5);
        // on a tie the second one turns
        Assert.True(CharacterEvasion.Resolve(Body(0, 0, 0, 1f, false), Body(0, -1f, 0, 1f, false), true, G, Start, out la, out lb));
        Assert.Equal((0.375f, -0.375f), (la, lb));
        // facing each other, forced: no turn (each to its own right)
        Assert.True(CharacterEvasion.Resolve(Body(0, 0, 0, 1f, false), Body(0, -1f, MathF.PI, 1f, false), true, G, Start, out la, out lb));
        Assert.Equal((0.375f, 0.375f), (la, lb));
    }

    [Fact]
    public void EachOffsetIsClampedToItsOwnRadius()
    {
        // evadeRadiusScale 3 makes the push exceed the second figure's radius × g (the original's numbers are 1.0, where the
        // push never exceeds R × g of the first; the clamp matters for a smaller second figure)
        var a = Body(0, 0, 0, 1f, true);
        var b = Body(0, -0.2f, MathF.PI, 0.25f, true);
        Assert.True(CharacterEvasion.Resolve(a, b, false, 3f, Start, out float la, out float lb));
        float push = (1f - 0.04f / 4f) * 1f * 3f;
        Assert.Equal(push * 0.5f, la, 5);
        Assert.Equal(0.75f, lb, 5);
    }

    [Theory]
    [InlineData(new[] { true, true, true }, "0-1 0-2 1-2")]
    [InlineData(new[] { true, false, true, true }, "0-2 0-3")]
    [InlineData(new[] { true, false, false, true, true }, "0-3 0-4")]
    [InlineData(new[] { false, true, true }, "1-2")]
    [InlineData(new[] { true, true, false, true }, "0-1 0-3 1-3")]
    [InlineData(new[] { true }, "")]
    public void PairsFollowTheOriginalsLoopWithItsSkipAfterAnInactiveRun(bool[] active, string expected)
    {
        var pairs = new List<(int First, int Second)> { (7, 7) };       // what an earlier street left goes
        CharacterEvasion.Pairs(active, pairs);
        Assert.Equal(expected, string.Join(" ", pairs.Select(p => $"{p.First}-{p.Second}")));
    }

    [Fact]
    public void TheOffsetShrinksBySeventyFiveHundredthsPerSecondAndStopsBelowATenthFive()
    {
        // 0.1 s per tick (GameConfig gameSpeed): 0.075 a tick
        Assert.Equal(0.425f, CharacterEvasion.NextLateral(0.5f, 0.1f, out bool offset), 6);
        Assert.True(offset);
        Assert.Equal(-0.225f, CharacterEvasion.NextLateral(-0.3f, 0.1f, out offset), 6);
        Assert.True(offset);
        Assert.Equal(0.125f, CharacterEvasion.NextLateral(0.2f, 0.1f, out offset), 6);
        Assert.True(offset);
        Assert.Equal(0f, CharacterEvasion.NextLateral(0.19f, 0.1f, out offset));
        Assert.False(offset);
        Assert.Equal(0f, CharacterEvasion.NextLateral(-0.19f, 0.1f, out offset));
        Assert.False(offset);
        // 0.45 is gone after five ticks: 0.375, 0.3, 0.225, 0.15, then 0
        float l = 0.45f;
        int ticks = 0;
        while (l != 0f) { l = CharacterEvasion.NextLateral(l, 0.1f, out _); ticks++; }
        Assert.Equal(5, ticks);
    }

    [Fact]
    public void TheRadiusIsTheFarthestVertexFromTheCentroidAndTheOxsIsTwoThirds()
    {
        var points = new[] { new System.Numerics.Vector3(0, 0, 0), new System.Numerics.Vector3(2, 0, 0), new System.Numerics.Vector3(1, 3, 0) };
        // centroid (1, 1, 0): distances 1.414, 1.414, 2
        Assert.Equal(2f, CharacterEvasion.BoundingRadius(points, 1f), 5);
        Assert.Equal(2.4f, CharacterEvasion.BoundingRadius(points, 1.2f), 5);
        Assert.Equal((float)(2.0 * 0.66), CharacterEvasion.RadiusOf(2f, donkey: true));
        Assert.Equal(2f, CharacterEvasion.RadiusOf(2f, donkey: false));
    }

    [Fact]
    public void AStreetIsSkippedOnlyWhenItsBoxIsOutsideAPlane()
    {
        // a frustum of one plane x <= 0 (Godot planes point outward)
        var planes = new[] { new Plane(Vector3.Right, 0f) };
        Assert.True(CharacterEvasion.InFrustum(new Aabb(new Vector3(-2, 0, 0), Vector3.One), planes));
        Assert.True(CharacterEvasion.InFrustum(new Aabb(new Vector3(-0.5f, 0, 0), Vector3.One), planes));
        Assert.False(CharacterEvasion.InFrustum(new Aabb(new Vector3(0.5f, 0, 0), Vector3.One), planes));
    }

    // ── the shipped data ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The evade attributes of <c>settler_config.xml</c> and the radii of the carrier, the Egyptians' helper and the ox as
    /// <c>CCharacter::Init</c> S 00690760 computes them (printed for the record).
    /// </summary>
    [InstallFact]
    public void TheShippedEvadeSettingsAndRadii()
    {
        var install = Installation.Open(InstallFactAttribute.Root);
        var settings = CharacterSettings.Load(p => p.StartsWith("game/character/", StringComparison.Ordinal)
            ? XDocument.Parse(System.Text.Encoding.Latin1.GetString(install.Read(p)).TrimStart('﻿')) : null);
        Assert.Equal(1f, settings.EvadeRadiusScale);
        Assert.Equal(2f, settings.EvadeStart);
        string Logical(string reference) => "game/" + reference.Replace("[data]\\", "").Replace('\\', '/');
        // the file names of the data differ in case from the references (oxTransport.KEX is OxTransport.KEX)
        byte[] Bytes(string logical) =>
            File.ReadAllBytes(Directory.GetFiles(Path.GetDirectoryName(install.FullPath(logical))!)
                .First(f => string.Equals(Path.GetFileName(f), Path.GetFileName(logical), StringComparison.OrdinalIgnoreCase)));
        float Radius(string mesh, float scale) =>
            CharacterEvasion.BoundingRadius(KexToModel.Convert(KexReader.Parse(Bytes(Logical(mesh)), bake: true)).Meshes
                .First(m => m.VertexCount > 0).Positions, scale);
        foreach (var name in new[] { "Bavarian_Carrier", "Bavarian_Helper", "Egyptian_Carrier", "Egyptian_Helper", "Scots_Carrier", "Scots_Helper" })
            if (settings.Settler(name) is { } def)
            {
                float r = Radius(def.Meshes[0], settings.Scale!.Value);
                output.WriteLine($"{name}: radius {r:0.0000}, evasion range {r * settings.EvadeStart:0.0000}");
                Assert.InRange(r, 0.3f, 3f);
            }
        var ox = settings.Donkey!;
        float oxMesh = Radius(ox.Meshes[0], ox.Scale);
        float oxRadius = CharacterEvasion.RadiusOf(oxMesh, donkey: true);
        output.WriteLine($"ox: mesh radius {oxMesh:0.0000}, × 0.66 = {oxRadius:0.0000}, evasion range {oxRadius * settings.EvadeStart:0.0000}");
        Assert.InRange(oxRadius, 0.3f, 3f);
    }
}
