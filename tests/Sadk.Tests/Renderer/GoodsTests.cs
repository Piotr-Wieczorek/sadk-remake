using System.Xml.Linq;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Goods;
using Godot;
using Sadk.Convert;
using Sadk.Engine.Content;
using Sadk.Formats.Gltf;
using Sadk.Tests.Gltf;
using Xunit.Abstractions;
using N = System.Numerics;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The parts of core.game's goods renderer without a scene tree (docs/remake/renderer.md §14; world-objects-rendering.md §3):
/// the items document, the pile's slot transforms against the original's row-vector formula, the add, remove and merge
/// order, the building site's layout, and the attachment bone's pose against the baked frames.
/// </summary>
public sealed class GoodsTests(ITestOutputHelper output)
{
    static XDocument Doc(string layouts) => XDocument.Parse($"""
        <Items>
          <ItemDefinitions>
            <Item name="Wood" mesh="w.KEX"/>
            <Item name="Plank" mesh="p.KEX"/>
            <Item name="Wood" mesh="second.KEX"/>
          </ItemDefinitions>
          <AnimatedItems><!-- comment --></AnimatedItems>
          <DonkeyItems><Item references="Wood" mesh="d.KEX"/></DonkeyItems>
          {layouts}
        </Items>
        """);

    [Fact]
    public void TheItemsDocumentGivesTypesByExactNameAndLayoutsByGood()
    {
        var s = ItemSettings.Parse(Doc("""
            <StackLayouts count="2" distance="0.5">
              <!-- a comment is no layout -->
              <Layout offset0="-1 0 0" offset1="0 0 0" offset2="1 0 0" offset3="-0.5 1 0" offset4="0.5 1 0" offset5="0 2 0" good0="Wood" good1="Stone"/>
              <Other offset0="-0.5 0 -1" good0="Water" good1="Stone"/>
            </StackLayouts>
            """));
        Assert.Empty(s.Problems);
        Assert.Equal(0.5f, s.Distance);
        // the first type of the exact name; the comparison is case-sensitive
        Assert.Equal("w.KEX", s.TypeOf("Wood")!.Mesh);
        Assert.Null(s.TypeOf("wood"));
        Assert.Null(s.TypeOf("Weapons"));
        // layout 0 is the vertical stack; a later binding replaces an earlier one; missing offsets are zero
        Assert.Equal(3, s.Layouts.Count);
        Assert.Equal(new[] { 0f, 1, 2, 3, 4, 5 }, s.LayoutOf("Plank").Select(o => o.Y));
        Assert.Equal(new Vector3(0, 2, 0), s.LayoutOf("Wood")[5]);
        Assert.Equal(new Vector3(-0.5f, 0, -1), s.LayoutOf("Stone")[0]);
        Assert.Equal(Vector3.Zero, s.LayoutOf("Water")[3]);
        // the donkey items come from <AnimatedItems> in the original, which holds only a comment
        Assert.Empty(s.DonkeyMeshes);
    }

    [Fact]
    public void WhatTheOriginalWouldReadPastItsTablesIsReported()
    {
        var s = ItemSettings.Parse(Doc("""
            <StackLayouts count="1" distance="0.5">
              <Layout offset0="0 0 0" offset1="0 0 0" offset2="0 0 0" offset3="0 0 0" offset4="0 0 0" offset5="0 0 0" offset6="9 9 9"/>
              <Layout good0="Wood"/>
            </StackLayouts>
            """));
        Assert.Equal(2, s.Problems.Count);
        Assert.Equal(2, s.Layouts.Count);
        Assert.Equal(new[] { 0f, 1, 2, 3, 4, 5 }, s.LayoutOf("Wood").Select(o => o.Y));
        var none = ItemSettings.Parse(null);
        Assert.Null(none.Distance);
        Assert.Single(none.Problems);
    }

    // the original's slot matrices (ComputeStackTransforms S 006ce9c0) in its own axes with System.Numerics' row vectors,
    // CreateRotationY being D3DXMatrixRotationY, then into Godot's axes (z negated)
    static Vector3 OriginalSlot(Vector3 cellGodot, float ground, int stack, Vector3 size, float distance, Vector3 offset)
    {
        var r = N.Matrix4x4.CreateRotationY(stack * 60 * 0.017453292f);
        var cell = new N.Vector3(cellGodot.X, cellGodot.Y, -cellGodot.Z);
        var b = cell + N.Vector3.Transform(new N.Vector3(0, 0, distance + size.Z), r);
        b.Y = ground;
        var p = b + N.Vector3.Transform(new N.Vector3(offset.X * size.X, offset.Y * size.Y, offset.Z * size.Z), r);
        return new Vector3(p.X, p.Y, -p.Z);
    }

    static bool Near(Vector3 a, Vector3 b, float eps = 1e-4f) => (a - b).Length() < eps;

    [Fact]
    public void SlotTransformsFollowTheOriginalsFormulaInEveryDirection()
    {
        var size = new Vector3(0.8f, 0.3f, 1.2f);
        var offsets = new[] { new Vector3(-1, 0, 0), new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(-0.5f, 1, 0), new Vector3(0.5f, 1, 0), new Vector3(0, 2, 0.5f) };
        var cell = new Vector3(40, 3, -60);
        var pile = new ItemPile(cell, (x, z) => 2.5f);
        for (int d = 0; d < ItemPile.Stacks; d++)
        {
            pile.ComputeStackTransforms(d, new PileShape(size, offsets, 0.5f));
            for (int i = 0; i < ItemPile.Slots; i++)
            {
                var t = pile.SlotTransform(d, i);
                var expected = OriginalSlot(cell, 2.5f, d, size, 0.5f, offsets[i]);
                Assert.True(Near(t.Origin, expected), $"stack {d} slot {i}: {t.Origin} against {expected}");
                // the item turned as the stack: its model x axis along the original's R row 0, z negated
                float a = d * 60 * 0.017453292f;
                Assert.True(Near(t.Basis.X, new Vector3(MathF.Cos(a), 0, MathF.Sin(a))), $"stack {d}: {t.Basis.X}");
            }
        }
        // stack 0 lies straight ahead of the flag in the original's +z, Godot's -z: distance plus the item's depth
        Assert.True(Near(pile.SlotTransform(0, 1).Origin, new Vector3(40, 2.5f, -60 - 1.7f)));
    }

    [InstallFact]
    public void EveryShippedLayoutPlacesItsSlotsAsTheOriginalInEveryDirection()
    {
        var install = Installation.Open(InstallFactAttribute.Root);
        var s = ItemSettings.Parse(XDocument.Load(new MemoryStream(install.Read(ItemSettings.Path))));
        var size = new Vector3(0.62f, 0.27f, 1.43f);
        var cell = new Vector3(-12, 4, 30);
        float Ground(float x, float z) => 1.25f + 0.01f * x - 0.02f * z;
        // the three layouts through a good of each: Plank (layout 0, vertical), Stone (1, the pyramid), Water (2, two rows)
        foreach (var good in new[] { "Plank", "Stone", "Water" })
        {
            var offsets = s.LayoutOf(good);
            var pile = new ItemPile(cell, Ground);
            for (int d = 0; d < ItemPile.Stacks; d++)
            {
                pile.ComputeStackTransforms(d, new PileShape(size, offsets, s.Distance!.Value));
                // the stack's base on the ground under it (SampleHeightAndNormal S 00687e60 replaces y)
                var r = N.Matrix4x4.CreateRotationY(d * 60 * 0.017453292f);
                var b = N.Vector3.Transform(new N.Vector3(0, 0, s.Distance.Value + size.Z), r);
                float ground = Ground(cell.X + b.X, cell.Z - b.Z);
                for (int i = 0; i < ItemPile.Slots; i++)
                {
                    var expected = OriginalSlot(cell, ground, d, size, s.Distance.Value, offsets[i]);
                    Assert.True(Near(pile.SlotTransform(d, i).Origin, expected), $"{good} stack {d} slot {i}: {pile.SlotTransform(d, i).Origin} against {expected}");
                }
            }
        }
    }

    [Fact]
    public void ACarrierFacingTheHandedDirectionFacesTheStack()
    {
        // the direction AddItem returns (d × 1.0471976) is the yaw CCharacter::UpdateLogic S 006909f0 gives the carrier; a
        // figure with that heading faces the stack's base (CharacterPose: forward is the original's +z)
        var cell = new Vector3(5, 0, -7);
        var pile = new ItemPile(cell, (x, z) => 0);
        for (int d = 0; d < ItemPile.Stacks; d++)
        {
            float angle = pile.Add(d + 1, 100 + d, () => Shape);
            Assert.Equal(d * ItemPile.DirectionStep, angle);
            // the stack's middle slot of the vertical layout lies on the line from the flag through the base
            var slot = pile.SlotTransform(d, 0).Origin;
            float facing = CharacterPose.HeadingTowards(cell, slot);
            Assert.True(MathF.Abs(Mathf.AngleDifference(facing, angle)) < 1e-4f, $"stack {d}: facing {facing} against {angle}");
        }
        // a seventh good finds no stack: no direction (0), counted all the same
        Assert.Equal(0f, pile.Add(99, 999, () => Shape));
        Assert.Equal(7, pile.ItemCount);
    }

    static PileShape Shape => new(Vector3.One, Enumerable.Range(0, 6).Select(i => new Vector3(0, i, 0)).ToArray(), 0.5f);

    [Fact]
    public void ItemsFillTheirGoodsStackThenOpenTheNextFreeOne()
    {
        var pile = new ItemPile(Vector3.Zero, (x, z) => 0);
        for (long i = 1; i <= 7; i++) pile.Add(i, 10, () => Shape);
        float dirB = pile.Add(100, 20, () => Shape);
        Assert.Equal(10, pile.KeyOf(0));
        Assert.Equal(10, pile.KeyOf(1));
        Assert.Equal(20, pile.KeyOf(2));
        Assert.Equal(2 * ItemPile.DirectionStep, dirB);
        Assert.Equal(new long?[] { 1, 2, 3, 4, 5, 6 }, Enumerable.Range(0, 6).Select(s => pile.ItemAt(0, s)));
        Assert.Equal(7, pile.ItemAt(1, 0));
        Assert.Equal(8, pile.ItemCount);
        // a removal from the full stack: the items above move down a slot and take its transform, the removed item takes the
        // transform of the highest occupied slot (the carrier seems to take the top item)
        var before = Enumerable.Range(0, 6).Select(s => pile.SlotTransform(0, s)).ToArray();
        float dir = pile.Remove(3, 10, before[2]);
        Assert.Equal(0, dir);
        Assert.Equal(new long?[] { 1, 2, 4, 5, 6, null }, Enumerable.Range(0, 6).Select(s => pile.ItemAt(0, s)));
        Assert.Equal(before[2], pile.Written[4]);
        Assert.Equal(before[4], pile.Written[6]);
        Assert.Equal(before[5], pile.Written[3]);
        Assert.False(pile.Written.ContainsKey(1));
        pile.ClearWritten();
        // the top item keeps its own transform; the next item of the good fills the first stack with room again
        var own = new Transform3D(Basis.Identity, new Vector3(9, 9, 9));
        pile.Remove(6, 10, own);
        Assert.Equal(own, pile.Written[6]);
        pile.Add(8, 10, () => Shape);
        Assert.Equal(8, pile.ItemAt(0, 4));
        // a stack that empties is free again; an unknown item still counts down
        pile.Remove(7, 10, own);
        Assert.Equal(-1, pile.KeyOf(1));
        int count = pile.ItemCount;
        Assert.Equal(0, pile.Remove(999, 10, own));
        Assert.Equal(count - 1, pile.ItemCount);
    }

    [Fact]
    public void WithoutAFreeStackTheStacksMergeAndTheMovedItemKeepsTheLaterStacksPlace()
    {
        foreach (bool refined in new[] { false, true })
        {
            var pile = new ItemPile(Vector3.Zero, (x, z) => 0) { PlaceMergedItems = refined };
            for (long i = 1; i <= 7; i++) pile.Add(i, 10, () => Shape);            // stack 0 full, stack 1 holds 7
            for (int k = 0; k < 4; k++) pile.Add(100 + k, 20 + k, () => Shape);    // stacks 2..5
            pile.Remove(2, 10, pile.SlotTransform(0, 1));
            pile.Remove(4, 10, pile.SlotTransform(0, 2));                          // stack 0 holds 1, 3, 5, 6
            pile.ClearWritten();
            var donorSlot = pile.SlotTransform(1, 0);
            float d = pile.Add(200, 30, () => Shape);                               // no free stack: merge, then retry
            Assert.Equal(new long?[] { 1, 3, 5, 6, 7, null }, Enumerable.Range(0, 6).Select(s => pile.ItemAt(0, s)));
            Assert.Equal(30, pile.KeyOf(1));
            Assert.Equal(200, pile.ItemAt(1, 0));
            Assert.Equal(ItemPile.DirectionStep, d);
            // the original leaves the moved item where the later stack's top was; the refined look moves it into its slot
            Assert.Equal(refined ? pile.SlotTransform(0, 4) : donorSlot, pile.Written[7]);
        }
    }

    [Fact]
    public void TheSitesPileRisesInColumnsOfEightAndTheNextColumnStartsAtTheTop()
    {
        var size = new Vector3(1, 0.5f, 1);
        float Ground(float x, float z) => x * 0.1f;
        var layout = ScaffoldLayout.Layout(new Vector3(10, 0, 5), new[] { (size, 10), (size * 2, 2) }, Ground);
        var a = layout[0];
        Assert.Equal(10, a.Length);
        Assert.Equal(new Vector3(10, 1, 5), a[0]);
        Assert.Equal(1 + 7 * 0.525f, a[7].Y, 4);
        // the ninth item: x moved back by 1.05, y where the eighth was (not on the ground)
        Assert.Equal(10 - 1.05f, a[8].X, 4);
        Assert.Equal(a[7].Y, a[8].Y, 4);
        Assert.Equal(a[7].Y + 0.525f, a[9].Y, 4);
        // the next good starts on the ground one step further back
        var b = layout[1];
        Assert.Equal(10 - 1.05f - 1.05f, b[0].X, 4);
        Assert.Equal(Ground(b[0].X, 5), b[0].Y, 4);
        Assert.Equal(b[0].Y + 1.05f, b[1].Y, 4);
        // the pile's origin: the anchor's x, between anchor and flag in z
        Assert.Equal(new Vector3(4, 1.5f, -7), ScaffoldLayout.Origin(new Vector3(4, 1, -6), new Vector3(6, 2, -8)));
    }

    // ── the attachment bone ─────────────────────────────────────────────────────────────────────────────────────────────

    static BakedSkeleton Baked(out int clip)
    {
        var s = new SadkSkeleton { Name = "Bip01" };
        s.Bones.Add(new SadkBone { Name = "root", Parent = -1 });
        s.Bones.Add(new SadkBone { Name = "hand", Parent = 0, Translation = new N.Vector3(0, 1, 0) });
        s.Bones.Add(new SadkBone { Name = "SLOT_HandR", Parent = 1, Translation = new N.Vector3(0.5f, 0, 0) });
        foreach (var b in s.Bones.Zip(s.RestWorld()))
        {
            N.Matrix4x4.Invert(b.Second, out var inv);
            b.First.InverseBind = inv;
        }
        var a = new SadkAnimation { Name = "Bip01", KeyCount = 4, Length = 1f };
        var t = new SadkTrack { Bone = "hand", Translations = new N.Vector3[4], Rotations = new N.Quaternion[4] };
        for (int k = 0; k < 4; k++)
        {
            t.Translations[k] = new N.Vector3(0, 1 + 0.1f * k, 0);
            t.Rotations[k] = N.Quaternion.CreateFromAxisAngle(N.Vector3.UnitY, k * MathF.PI / 2);
        }
        a.Tracks.Add(t);
        var baked = new BakedSkeleton(s);
        clip = baked.Add("carry.glb", new[] { a });
        return baked;
    }

    static bool Near(N.Matrix4x4 a, N.Matrix4x4 b)
    {
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 4; c++)
                if (MathF.Abs(a[r, c] - b[r, c]) > 1e-5f) return false;
        return true;
    }

    [Fact]
    public void TheAttachmentBonesPoseIsTheBakedFramesBoneWorldAtKeyTimesAndTheirBlendBetween()
    {
        var baked = Baked(out int clip);
        int bone = baked.Skeleton.FindBone("SLOT_HandR");
        int first = baked.Clips[clip].FirstFrame;
        for (int k = 0; k < 4; k++)
            Assert.True(Near(CharacterAttachment.BonePose(baked, clip, false, k * 0.25f, bone), baked.BoneWorld(first + k, bone)), $"key {k}");
        // between keys 1 and 2, a quarter of the way: the linear blend the vertex shader makes of the skin matrices
        var mid = CharacterAttachment.BonePose(baked, clip, false, 0.25f + 0.0625f, bone);
        Assert.True(Near(mid, N.Matrix4x4.Lerp(baked.BoneWorld(first + 1, bone), baked.BoneWorld(first + 2, bone), 0.25f)));
        // looping: after the last key it blends back to key 0; played once it holds the last key
        var wrap = CharacterAttachment.BonePose(baked, clip, false, 0.875f, bone);
        Assert.True(Near(wrap, N.Matrix4x4.Lerp(baked.BoneWorld(first + 3, bone), baked.BoneWorld(first, bone), 0.5f)));
        Assert.True(Near(CharacterAttachment.BonePose(baked, clip, true, 5f, bone), baked.BoneWorld(first + 3, bone)));
        // the hand slot on the turned hand: key 1 turns a quarter about y, so (0.5, 0, 0) on the hand goes to (0, 1.1, -0.5)
        var p = CharacterAttachment.BonePose(baked, clip, false, 0.25f, bone).Translation;
        Assert.True(N.Vector3.Distance(p, new N.Vector3(0, 1.1f, -0.5f)) < 1e-5f, p.ToString());
        // no clip: the rest pose
        Assert.True(Near(CharacterAttachment.BonePose(baked, -1, false, 0.3f, bone), baked.BoneWorld(0, bone)));
    }

    [Fact]
    public void AnAttachmentFollowsTheScaledSkeletonButKeepsItsSize()
    {
        var character = new Transform3D(new Basis(Vector3.Up, 0.7f).Scaled(new Vector3(1.2f, 1.2f, 1.2f)), new Vector3(5, 1, -3));
        var bone = new Transform3D(new Basis(Vector3.Right, 0.3f), new Vector3(0.5f, 1, 0));
        var w = CharacterAttachment.World(character, 1.2f, bone);
        Assert.True(Near(w.Origin, character * bone.Origin));
        Assert.Equal(1f, w.Basis.X.Length(), 4);
        Assert.Equal(1f, w.Basis.Z.Length(), 4);
        Assert.True(Near(w.Basis.Y, (new Basis(Vector3.Up, 0.7f) * new Basis(Vector3.Right, 0.3f)).Y));
        // the row-vector matrix as a Godot transform: v' = v × M is t * v
        var m = N.Matrix4x4.CreateRotationY(0.4f) * N.Matrix4x4.CreateTranslation(1, 2, 3);
        var v = N.Vector3.Transform(new N.Vector3(0.3f, -0.2f, 0.9f), m);
        var g = CharacterAttachment.ToTransform(m) * new Vector3(0.3f, -0.2f, 0.9f);
        Assert.True(Near(g, new Vector3(v.X, v.Y, v.Z)));
    }

    // ── the shipped data ────────────────────────────────────────────────────────────────────────────────────────────────

    [InstallFact]
    public void TheShippedItemsDocumentAndTheGoodsWithoutAnItem()
    {
        var install = Installation.Open(InstallFactAttribute.Root);
        var s = ItemSettings.Parse(XDocument.Load(new MemoryStream(install.Read(ItemSettings.Path))));
        Assert.Empty(s.Problems);
        Assert.Equal(54, s.Types.Count);
        Assert.Equal(0.5f, s.Distance);
        Assert.Equal(3, s.Layouts.Count);
        Assert.Equal(new Vector3(-0.5f, 1, 0), s.LayoutOf("Wood")[3]);
        Assert.Equal(new Vector3(0.5f, 0, 1), s.LayoutOf("Water")[5]);
        // the plank's binding is commented out: it stacks vertically
        Assert.Equal(new Vector3(0, 5, 0), s.LayoutOf("Plank")[5]);
        Assert.Empty(s.DonkeyMeshes);
        if (!Simulation.MatchKit.Available) return;
        var goods = Simulation.MatchKit.Registry.Entries(BaseKinds.Good).Select(e => e.Definition).OfType<GoodDef>().ToList();
        var without = goods.Where(g => s.TypeOf(g.Name) is null).ToList();
        output.WriteLine($"{goods.Count} goods, {without.Count} without an item: " + string.Join(", ", without.Select(g => $"{g.Name} ({g.Type})")));
        // every ware has an item; the goods without one are groups (world-objects-rendering.md §3.1) or settlers
        Assert.All(without, g => Assert.NotEqual(GoodType.Ware, g.Type));
        Assert.Equal(27, without.Count(g => g.Type is GoodType.WareGroup or GoodType.EitherGroup));
    }
}
