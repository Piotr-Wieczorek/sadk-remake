using System.Numerics;
using System.Xml.Linq;
using Core.Game.Rendering.Characters;
using Sadk.Convert;
using Sadk.Formats.Gltf;
using Sadk.Formats.Kex;
using Sadk.Formats.Settings;
using Sadk.Tests.Gltf;
using Xunit.Abstractions;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The parts of core.game's character renderer without a scene tree (docs/remake/renderer.md §9): the bake and its clip
/// table, the keys a clip shows (the original's sampling rule and the pose pools' phase), the instance data's survival
/// of the Compatibility renderer's half floats, the levels of detail, the palette blocks, the animation choice and the
/// character documents.
/// </summary>
public sealed class CharacterTests
{
    readonly ITestOutputHelper output;
    public CharacterTests(ITestOutputHelper output) => this.output = output;

    // ── a synthetic skeleton: root at the origin, a child one unit up, turning about y ─────────────────────────────

    static SadkSkeleton TwoBones(string name = "Bip01")
    {
        var s = new SadkSkeleton { Name = name };
        s.Bones.Add(new SadkBone { Name = "root", Parent = -1 });
        s.Bones.Add(new SadkBone { Name = "child", Parent = 0, Translation = new Vector3(0, 1, 0) });
        foreach (var b in s.Bones.Zip(s.RestWorld()))
        {
            Matrix4x4.Invert(b.Second, out var inv);
            b.First.InverseBind = inv;
        }
        return s;
    }

    static SadkAnimation Turn(string name, int keys, float length)
    {
        var a = new SadkAnimation { Name = name, KeyCount = keys, Length = length };
        var t = new SadkTrack { Bone = "child", Translations = new Vector3[keys], Rotations = new Quaternion[keys] };
        for (int k = 0; k < keys; k++)
        {
            t.Translations[k] = new Vector3(0, 1, 0);
            t.Rotations[k] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, k * MathF.PI / 2);
        }
        a.Tracks.Add(t);
        return a;
    }

    [Fact]
    public void TheBakeHoldsTheRestPoseFirstThenEachClipsKeysInOrder()
    {
        var b = new BakedSkeleton(TwoBones());
        Assert.Equal(1, b.FrameCount);
        Assert.Equal(new BakedClip("", 0, 1, 0), b.Clips[BakedSkeleton.RestClip]);
        int walk = b.Add("walk.glb", new[] { Turn("Bip01", 4, 1f) });
        int again = b.Add("WALK.glb", new[] { Turn("Bip01", 4, 1f) });
        int stand = b.Add("stand.glb", new[] { Turn("Other", 3, 2f) });
        Assert.Equal(walk, again);
        Assert.Equal(new BakedClip("walk.glb", 1, 4, 1f), b.Clips[walk]);
        Assert.Equal(new BakedClip("stand.glb", 5, 3, 2f), b.Clips[stand]);
        Assert.Equal(8, b.FrameCount);
        Assert.Contains(b.Log, l => l.Contains("stand.glb") && l.Contains("Other"));
        Assert.Equal(-1, b.Add("empty.glb", Array.Empty<SadkAnimation>()));
        Assert.Equal(-1, b.ClipOf("empty.glb"));
        // the clip table texels: first frame, key count, length
        var table = b.ClipTableData();
        Assert.Equal(new[] { 1f, 4f, 1f, 0f }, table[(walk * 4)..(walk * 4 + 4)]);
    }

    static bool Near(Matrix4x4 a, Matrix4x4 b)
    {
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 4; c++)
                if (MathF.Abs(a[r, c] - b[r, c]) > 1e-5f) return false;
        return true;
    }

    [Fact]
    public void SkinMatricesAreInverseBindTimesWorld()
    {
        var b = new BakedSkeleton(TwoBones());
        int clip = b.Add("walk.glb", new[] { Turn("Bip01", 4, 1f) });
        // the rest frame: inverseBind × restWorld is the identity for both bones
        for (int bone = 0; bone < 2; bone++) Assert.True(Near(b.Skin(0, bone), Matrix4x4.Identity));
        // key 1: the child turned a quarter about y; a vertex at (1, 1, 0) on the child goes to (0, 1, -1)
        int frame = b.Clips[clip].FirstFrame + 1;
        var p = Vector3.Transform(new Vector3(1, 1, 0), b.Skin(frame, 1));
        Assert.True(Vector3.Distance(p, new Vector3(0, 1, -1)) < 1e-5f, p.ToString());
        // the bone's world matrix for attachments: inverse(inverseBind) × skin
        Assert.True(Vector3.Distance(b.BoneWorld(frame, 1).Translation, new Vector3(0, 1, 0)) < 1e-5f);
    }

    [Fact]
    public void TheTextureLayoutPutsThreeColumnsPerBoneAndFramesSideBySide()
    {
        var b = new BakedSkeleton(TwoBones());
        b.Add("walk.glb", new[] { Turn("Bip01", 4, 1f) });
        Assert.Equal(6, b.Width / b.FramesPerRow);
        Assert.Equal(Math.Min(BakedSkeleton.MaxWidth / 6, 5), b.FramesPerRow);
        var data = b.TextureData();
        var skin = b.Skin(2, 1);
        var (x, y) = BakedSkeleton.Texel(2, 1, 0, b.FramesPerRow, 2);
        int o = (y * b.Width + x) * 4;
        // column 0 = (M11, M21, M31, M41): x' = dot(column0, (x, y, z, 1))
        Assert.Equal(new[] { skin.M11, skin.M21, skin.M31, skin.M41 }, data[o..(o + 4)]);
        var (x2, y2) = BakedSkeleton.Texel(2, 1, 2, b.FramesPerRow, 2);
        Assert.Equal((x + 2, y), (x2, y2));
        // a skeleton too wide for one row of many frames wraps onto further rows
        var wide = new SadkSkeleton { Name = "W" };
        for (int i = 0; i < 700; i++) wide.Bones.Add(new SadkBone { Name = $"b{i}", Parent = i - 1 });
        var bw = new BakedSkeleton(wide);
        var a = new SadkAnimation { Name = "W", KeyCount = 3, Length = 1 };
        bw.Add("a", new[] { a });
        Assert.Equal(1, bw.FramesPerRow);
        Assert.Equal(4, bw.Height);
        Assert.True(bw.Width <= BakedSkeleton.MaxWidth);
    }

    // ── the keys a clip shows (animation-models.md §3.4, §3.5) ─────────────────────────────────────────────────────────

    [Fact]
    public void ALoopingClipBlendsItsLastKeyBackToTheFirst()
    {
        // 18 keys over 1 s (settler_walk.KEX): key i at i / 18 s
        Assert.Equal(new ClipKeys(0, 1, 0), BakedSkeleton.Keys(0, 18, 1, false));
        var k = BakedSkeleton.Keys(0.5f / 18, 18, 1, false);
        Assert.Equal((0, 1), (k.Key0, k.Key1));
        Assert.Equal(0.5f, k.T, 4);
        k = BakedSkeleton.Keys(17.25f / 18, 18, 1, false);
        Assert.Equal((17, 0), (k.Key0, k.Key1));
        Assert.Equal(0.25f, k.T, 3);
        // the next loop starts over
        k = BakedSkeleton.Keys(1 + 2.5f / 18, 18, 1, false);
        Assert.Equal((2, 3), (k.Key0, k.Key1));
    }

    [Fact]
    public void AClipPlayedOnceHoldsItsLastKey()
    {
        Assert.Equal(new ClipKeys(0, 0, 0), BakedSkeleton.Keys(-0.3f, 10, 2, true));
        var k = BakedSkeleton.Keys(0.3f, 10, 2, true);
        Assert.Equal((1, 2), (k.Key0, k.Key1));
        Assert.Equal(0.5f, k.T, 4);
        // from the last key on it shows unblended (the final length / keyCount seconds), and holds after the length
        Assert.Equal(new ClipKeys(9, 9, 0), BakedSkeleton.Keys(1.85f, 10, 2, true));
        Assert.Equal(new ClipKeys(9, 9, 0), BakedSkeleton.Keys(2f, 10, 2, true));
        Assert.Equal(new ClipKeys(9, 9, 0), BakedSkeleton.Keys(50f, 10, 2, true));
        // one key or no length: that key
        Assert.Equal(new ClipKeys(0, 0, 0), BakedSkeleton.Keys(0.7f, 1, 0, false));
    }

    [Fact]
    public void LoopingClipsOfTheSharedPoolAreInPhaseWhateverTheirStart()
    {
        // faithful: a looping clip's time is the global clock (the shared pose pool, §3.8), so two walkers that started at
        // different times show the same keys; the refined phase runs each from its own start
        double now = 123.4;
        double startA = 100.05, startB = 117.3;
        ClipKeys Shown(double start, bool ownPhase) =>
            BakedSkeleton.Keys((float)CharacterInstance.ClipTime(now, start, false, ownPhase, 1.8f), 18, 1, false);
        Assert.Equal(Shown(startA, false), Shown(startB, false));
        Assert.NotEqual(Shown(startA, true), Shown(startB, true));
        // a clip played once runs from its start, whatever the phase setting; before its start it shows its first key, also
        // across the clock's hourly wrap
        Assert.Equal(1.8 * 2.5, CharacterInstance.ClipTime(now, now - 2.5, true, false, 1.8f), 6);
        Assert.Equal(new ClipKeys(0, 0, 0), BakedSkeleton.Keys((float)CharacterInstance.ClipTime(3599.0, 1.0, true, false, 1.8f), 10, 2, true));
        Assert.Equal(1.8 * 2.0, CharacterInstance.ClipTime(1.0, 3599.0, true, false, 1.8f), 6);
        // the soldiers' slot speed scales it
        Assert.Equal(1.8 * 1.5 * 2.5, CharacterInstance.ClipTime(now, now - 2.5, true, false, 1.8f, 1.5f), 6);
    }

    // ── instance data (renderer.md §7.4 as built) ─────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.9995)]
    [InlineData(733.217)]
    [InlineData(3599.4)]
    [InlineData(3603.5)]
    [InlineData(-2.25)]
    public void TheClipStartSurvivesHalfFloats(double start)
    {
        var c = CharacterInstance.Custom(12, true, start);
        // the Compatibility renderer: unpackHalf2x16
        float y = (float)(Half)c.G, z = (float)(Half)c.B, x = (float)(Half)c.R;
        double expected = (start % 3600 + 3600) % 3600;
        Assert.Equal(expected, CharacterInstance.Start(y, z), 3);
        Assert.Equal(-13f, x);
        Assert.Equal(7f, (float)(Half)CharacterInstance.Custom(7, false, start).R);
    }

    [Fact]
    public void OwnerPaletteAndSpeedSurviveHalfFloats()
    {
        var c = CharacterInstance.Colour(5, (63, 62), 1.25f);
        Assert.Equal(new[] { 5f, 63f, 62f, 1.25f }, new[] { c.R, c.G, c.B, c.A }.Select(v => (float)(Half)v));
        var none = CharacterInstance.Colour(-1, null, 1);
        Assert.Equal(new[] { -1f, -1f, -1f, 1f }, new[] { none.R, none.G, none.B, none.A });
        // a colour index past the original's eight passes (the remake's palette has twelve); the shader shows one past the
        // palette's texture white
        Assert.Equal(8f, CharacterInstance.Colour(8, null, 1).R);
        Assert.Equal(11f, (float)(Half)CharacterInstance.Colour(11, null, 1).R);
        Assert.Equal(-1f, CharacterInstance.Colour(-3, null, 1).R);
    }

    // ── levels of detail (animation-models.md §3.14) ──────────────────────────────────────────────────────────────────

    [Fact]
    public void LevelsSwitchAtTheRangesWithoutHysteresisAndClampToTheSet()
    {
        var ranges = new[] { 30f, 40f, 60f };
        Assert.Equal(0, CharacterLod.Band(29.99f * 29.99f, ranges, 4));
        Assert.Equal(1, CharacterLod.Band(30f * 30f, ranges, 4));
        Assert.Equal(2, CharacterLod.Band(40f * 40f, ranges, 4));
        Assert.Equal(3, CharacterLod.Band(60f * 60f, ranges, 4));
        Assert.Equal(3, CharacterLod.Band(1e6f, ranges, 4));
        // a set of three keeps its last; one mesh is always level 0; no ranges: level 0
        Assert.Equal(2, CharacterLod.Band(1e6f, ranges, 3));
        Assert.Equal(0, CharacterLod.Band(1e6f, ranges, 1));
        Assert.Equal(0, CharacterLod.Band(1e6f, null, 4));
        // the forced level (Character/ForceLOD) wins and is clamped
        Assert.Equal(2, CharacterLod.Band(0, ranges, 3, forced: 3));
    }

    // ── palettes (animation-models.md §3.15 part 5) ───────────────────────────────────────────────────────────────────

    [Fact]
    public void PalettesArePackedAsTheOriginalsBinarySplitAndReused()
    {
        var order = PaletteBlocks.PackingOrder(64);
        Assert.Equal(4096, order.Count);
        Assert.Equal(4096, order.Distinct().Count());
        // the top row left to right, then a column down from (0, 1), then a row right from (1, 1)
        Assert.Equal(Enumerable.Range(0, 64).Select(x => (x, 0)), order.Take(64));
        Assert.Equal((0, 1), order[64]);
        Assert.Equal((0, 63), order[126]);
        Assert.Equal((1, 1), order[127]);
        Assert.Equal((2, 1), order[128]);

        var blocks = new PaletteBlocks(2);
        var a = blocks.Take();
        var b = blocks.Take();
        var c = blocks.Take();
        var d = blocks.Take();
        Assert.Null(blocks.Take());
        Assert.Equal(new (int, int)?[] { (0, 0), (1, 0), (0, 1), (1, 1) }, new[] { a, b, c, d });
        blocks.Give(b!.Value);
        Assert.Equal(3, blocks.Used);
        Assert.Equal(b, blocks.Take());
        Assert.Throws<ArgumentException>(() => blocks.Give((5, 5)));
    }

    // ── the animation choice (animation-models.md §3.9) ───────────────────────────────────────────────────────────────

    static AnimationList Set(params (string Name, int Tribes)[] names)
    {
        var l = new AnimationList();
        foreach (var (n, t) in names) l.Add(new CharacterAnimation(n, n + ".KEX", t, Array.Empty<AnimationEvent>()));
        return l;
    }

    [Fact]
    public void TheChoiceTriesBuildingProfessionItemThenTheDefault()
    {
        var set = Set(("WorkLoop0", 0), ("WorkLoop0Stone Pit", 0), ("WorkLoop0Forester", 0), ("WorkLoop0Scythe", 0), ("Walk", 0),
            ("WalkWood", 0), ("WorkLoop0Smithy", 5), ("WorkLoop0Miller", 3));
        var slots = CharacterSettings.SettlerSlots;
        Assert.Equal("WorkLoop0Stone Pit", AnimationChoice.Resolve(set, slots, 4, "Stone Pit", "Forester", "Scythe")!.Name);
        Assert.Equal("WorkLoop0Forester", AnimationChoice.Resolve(set, slots, 4, "Sawmill", "Forester", "Scythe")!.Name);
        Assert.Equal("WorkLoop0Scythe", AnimationChoice.Resolve(set, slots, 4, null, "Carrier", "Scythe")!.Name);
        Assert.Equal("WorkLoop0", AnimationChoice.Resolve(set, slots, 4)!.Name);
        Assert.Equal("WalkWood", AnimationChoice.Resolve(set, slots, 1, item: "Wood")!.Name);
        Assert.Null(AnimationChoice.Resolve(set, slots, 9));
        // the per-tribe tables test bit (tribeId & 31) of a mask: the Bavarians' 0xb0d378a3 is bit 3, never in the data's 3
        // and 5, so those animations fall through (to the default here); a mask with the bit is found
        int bavarians = unchecked((int)0xb0d378a3);
        Assert.Equal("WorkLoop0", AnimationChoice.Resolve(set, slots, 4, "Smithy", null, null, bavarians)!.Name);
        Assert.Equal("WorkLoop0", AnimationChoice.Resolve(set, slots, 4, null, "Miller", null, bavarians)!.Name);
        var withBit = Set(("WorkLoop0", 0), ("WorkLoop0Miller", 1 << 3));
        Assert.Equal("WorkLoop0Miller", AnimationChoice.Resolve(withBit, slots, 4, null, "Miller", null, bavarians)!.Name);
    }

    [Fact]
    public void TheFirstRecordOfANameDecides()
    {
        var set = Set(("Stand", 0));
        set.Add(new CharacterAnimation("Stand", "second.KEX", 0, Array.Empty<AnimationEvent>()));
        Assert.Equal("Stand.KEX", set.Find("Stand")!.File);
        Assert.Equal(2, set.Files.Count());
    }

    [Fact]
    public void ANameFoundInTwoPartsIsTheJoinedName()
    {
        string longKey = new('x', 300);
        var set = Set(("WorkLoop0Smithy", 0), ("Walk" + longKey, 0));
        Assert.Equal("WorkLoop0Smithy", set.Find("WorkLoop0", "Smithy")!.Name);
        Assert.Null(set.Find("WorkLoop0", "Smith"));
        Assert.Null(set.Find("WorkLoop", "0smithy"));
        // a name longer than the stack's room
        Assert.Equal("Walk" + longKey, set.Find("Walk", longKey)!.Name);
    }

    [Fact]
    public void TimerKindsAndMovementGiveTheSlotTypes()
    {
        Assert.Equal(new[] { -1, -1, 8, 7, 4, 5, 6, 9, -1 }, Enumerable.Range(0, 9).Select(AnimationChoice.TypeOfActionTimer));
        Assert.Equal(0, AnimationChoice.MovementType(false, false));
        Assert.Equal(1, AnimationChoice.MovementType(true, false));
        Assert.Equal(3, AnimationChoice.MovementType(true, true));
        Assert.False(AnimationChoice.PlaysOnce(3));
        Assert.True(AnimationChoice.PlaysOnce(4));
    }

    [Fact]
    public void CharacterSpecsTakeTheProfessionAndGroundFollowingFromTheirFamilysClass()
    {
        // the base game's render classes: the settler's profession after the tribe, the ship off the ground, the ox's share
        Assert.Equal("Pig Farmer", new CoreGameSettlerClass().ProfessionOf("Bavarian_Pig Farmer"));
        Assert.True(new CoreGameSettlerClass().FollowsGround);
        Assert.Null(new CoreGameAnimalClass().ProfessionOf("Deer"));
        Assert.False(new CoreGameShipClass().FollowsGround);
        Assert.Equal(CharacterPick.Sphere, new CoreGameOxClass().Pick);
        Assert.Equal(CharacterPick.Hull, new CoreGameShipClass().Pick);
        Assert.Equal(CharacterPick.None, new CoreGameAnimalClass().Pick);
        Assert.Equal(0.66, new CoreGameOxClass().RadiusShare);
        Assert.Equal(CharacterEvasion.RadiusOf(10f, donkey: true), CharacterEvasion.RadiusOf(10f, new CoreGameOxClass().RadiusShare));
        // a spec leaves both to its class unless it sets them
        var s = new CharacterSpec(CharacterFamily.Settler, "Bavarian_Pig Farmer", 2);
        Assert.Null(s.Profession);
        Assert.Null(s.FollowGround);
        // the four registered under their family names, in the order core.game gives them
        using var scope = new Sadk.Engine.Mods.RegistrySet("test");
        using var used = Sadk.Engine.Mods.RegistrySet.Use(scope);
        CharacterLibrary.RegisterOriginalFamilies(scope.For("core.game"));
        Assert.Equal(new[] { CharacterFamily.Settler, CharacterFamily.Ox, CharacterFamily.Animal, CharacterFamily.Ship },
            CharacterFamilies.Registry.Current.Entries.Select(e => e.Name));
        Assert.IsType<CoreGameShipClass>(CharacterFamilies.ClassOf(CharacterFamily.Ship));
        Assert.Null(CharacterFamilies.ClassOf("mymod.dragon"));
    }

    [Fact]
    public void HeadingsFaceTheStepAndInterpolateOnTheShorterArc()
    {
        // Direct3D's RotationY(h) turns +z (Godot -z) toward +x
        Assert.Equal(0f, CharacterPose.HeadingTowards(new Godot.Vector3(0, 0, 0), new Godot.Vector3(0, 0, -1)), 5);
        Assert.Equal(MathF.PI / 2, CharacterPose.HeadingTowards(new Godot.Vector3(0, 0, 0), new Godot.Vector3(1, 0, 0)), 5);
        var a = new CharacterPose(new Godot.Vector3(0, 0, 0), 3f);
        var b = new CharacterPose(new Godot.Vector3(2, 0, 0), -3f);
        var m = CharacterPose.Lerp(a, b, 0.5f);
        Assert.Equal(1f, m.Position.X, 5);
        // 3 and -3 rad are 0.28 apart across π: the middle is at ±π, not at 0
        Assert.True(MathF.Abs(MathF.Abs(m.Heading) - MathF.PI) < 1e-4f, m.Heading.ToString());
    }

    // ── the character documents (animation-models.md §6) ───────────────────────────────────────────────────────────────

    [Fact]
    public void TheDocumentsGiveDefinitionsSetsAndTunables()
    {
        var docs = new Dictionary<string, XDocument>
        {
            ["game/character/settler_config.xml"] = XDocument.Parse("""
                <settler_config>
                  <Characters scale="1.2" lod0Range="30.0" lod1Range="40.0" lod2Range="60.0" goodOffset="-0.5  0.4">
                    <Character name="Bavarian_Carrier" mesh="m0.KEX" mesh1="m1.KEX" mesh3="m3.KEX" color="c.dds" slotMap="bavarian_carrier"/>
                    <Character name="NoColor" mesh="x.KEX"/>
                  </Characters>
                  <Models><Model file="settler_model.KEX"/></Models>
                  <!-- <Donkey scale="1.0" mesh="donkey.KEX"/> -->
                  <Donkey scale=".01" mesh="ox.KEX" model="ox_model.KEX" link="SLOT_Goods">
                    <Animations><Animation name="Walk" filename="ox_run.KEX"/></Animations>
                  </Donkey>
                </settler_config>
                """),
            ["game/character/settler_animations.xml"] = XDocument.Parse("""
                <settler_animations>
                  <Animations>
                    <Animation name="Stand" filename="idle.KEX"/>
                    <Animation name="WorkLoop2" filename="fall.KEX"><Sound start="0.3" name="fall down"/></Animation>
                    <Animation name="WorkLoop0Smithy" filename="smith.KEX" tribes="5"/>
                    <Other name="X" filename="y.KEX"/>
                  </Animations>
                  <RandomAnimations>
                    <Random minDelay="5.0" maxDelay="8"><Animation src="a.KEX" probability="0.1"/><Animation src="b.KEX"/></Random>
                  </RandomAnimations>
                </settler_animations>
                """),
            ["game/settings/animals.xml"] = XDocument.Parse("""
                <Animals><Deer model="deer_model.KEX" mesh="deer.KEX" scale="1.5"><Animations><Animation name="Walk" filename="deer_run.KEX"/></Animations></Deer>
                <Hare model="h.KEX" mesh="h_mesh.KEX"/></Animals>
                """),
            ["game/settings/ships.xml"] = XDocument.Parse("""
                <Ships><Freight mesh="freight.KEX"/><Ship tribe="Bavarian" scale="1.0" mesh="s.KEX" model="sm.KEX" idle="i.KEX" move="m.KEX" sink="k.KEX"/></Ships>
                """),
        };
        var s = CharacterSettings.Load(p => docs.GetValueOrDefault(p));
        Assert.Empty(s.Missing);
        Assert.Empty(s.Problems);
        Assert.Equal(1.2f, s.Scale);
        Assert.Equal(new[] { 30f, 40f, 60f }, s.LodRanges);
        Assert.Equal(new[] { -0.5f, 0.4f }, s.GoodOffset);
        // the mesh list stops at the first missing level; a definition without color is skipped; defaults of S 00694c00
        var c = Assert.Single(s.Settlers);
        Assert.Equal(new[] { "m0.KEX", "m1.KEX" }, c.Meshes);
        Assert.Equal(("SLOT_HandR", 0), (c.Link, c.Model));
        Assert.Equal("settler_model.KEX", Assert.Single(s.Models));
        // the commented donkey is not read
        Assert.Equal(0.01f, s.Donkey!.Scale, 5);
        Assert.Equal("ox_run.KEX", s.Donkey.Animations.Find("Walk")!.File);
        Assert.Equal(3, s.SettlerAnimations.Animations.Count);
        Assert.Equal(5, s.SettlerAnimations.Find("WorkLoop0Smithy")!.Tribes);
        var ev = Assert.Single(s.SettlerAnimations.Find("WorkLoop2")!.Events);
        Assert.Equal(("Sound", 0.3f, "fall down"), (ev.Kind, ev.Start, ev.Name));
        var g = Assert.Single(s.SettlerAnimations.RandomGroups);
        Assert.Equal((5f, 8f), (g.MinDelay, g.MaxDelay));
        Assert.Equal(1f, g.Animations[1].Probability);
        Assert.Contains("a.KEX", s.SettlerAnimations.Files);
        // animals: a type without scale has 1.0 (S 0069b7c0)
        Assert.Equal(new[] { 1.5f, 1f }, s.Animals.Select(a => a.Scale));
        Assert.Equal("freight.KEX", s.ShipStatusMeshes["Freight"]);
        Assert.Equal(("Bavarian", "i.KEX", "k.KEX"), (s.Ships[0].Tribe, s.Ships[0].Idle, s.Ships[0].Sink));
    }

    [Fact]
    public void MissingDocumentsAndRangesAreReportedNotInvented()
    {
        var s = CharacterSettings.Load(p => p.EndsWith("settler_config.xml") ? XDocument.Parse("<settler_config><Characters/></settler_config>") : null);
        Assert.Null(s.Scale);
        Assert.Null(s.LodRanges);
        Assert.Equal(2, s.Problems.Count);
        Assert.Equal(3, s.Missing.Count);
    }

    // ── the shipped data ──────────────────────────────────────────────────────────────────────────────────────────────

    static SadkModel Kex(Installation install, string path) => KexToModel.Convert(KexReader.Parse(install.Read(path), bake: true));

    [InstallFact]
    public void TheSettlerSkeletonBakesItsWalkAndBindsEveryMeshByName()
    {
        var install = Installation.Open(InstallFactAttribute.Root);
        var model = Kex(install, "game/character/models/settler_model.KEX");
        var skeleton = Assert.Single(model.Skeletons);
        var b = new BakedSkeleton(skeleton);
        int walk = b.Add("settler_walk", Kex(install, "game/character/animations/settler_walk.KEX").Animations);
        Assert.Equal(46, b.BoneCount);
        // settler_walk.KEX: 1.0 s, 18 keys (animation-models.md §6.2)
        Assert.Equal((18, 1f), (b.Clips[walk].FrameCount, b.Clips[walk].Length));
        Assert.Empty(b.Log);
        var mesh = Kex(install, "game/character/meshes/bavarian_carrier_mesh.KEX").Meshes.First(m => m.VertexCount > 0);
        var bound = CharacterMeshData.Bind(mesh, b, mergeSurfaces: true);
        Assert.Empty(bound.Unbound);
        Assert.Single(bound.Surfaces);
        for (int v = 0; v < bound.Positions.Length; v++)
            Assert.Equal(1f, bound.Weights[v * 4] + bound.Weights[v * 4 + 1] + bound.Weights[v * 4 + 2] + bound.Weights[v * 4 + 3], 4);
        // the rest pose: the skin matrices are the settler skeleton's constant inverse bind (a quarter turn, §2.6)
        var rest = b.Skin(0, 0);
        output.WriteLine($"rest skin of bone 0: {rest}");
        float reach = bound.Reach(skeleton);
        var (min, max) = b.BoneBounds;
        output.WriteLine($"bone bounds {min} .. {max}, reach {reach:0.00}, carrier bounds {bound.Bounds.Min} .. {bound.Bounds.Max}");
        Assert.InRange(reach, 0.1f, 2f);
        // the settler faces the model's -z in Godot's axes at heading 0 when its nose (the mesh's extreme toward it at head
        // height) lies there; printed for the record
        var head = bound.Positions.Where(p => p.Y > bound.Bounds.Max.Y - 0.3f).ToList();
        output.WriteLine($"head points: x {head.Min(p => p.X):0.00}..{head.Max(p => p.X):0.00}, z {head.Min(p => p.Z):0.00}..{head.Max(p => p.Z):0.00}");
    }

    /// <summary>
    /// The settler skeleton baked with every clip of <c>settler_animations.xml</c>, and the carrier skinned the way the shader
    /// skins it (clip table, keys, texels of the animation texture, two keys blended, four influences): no edge of the mesh
    /// grows by more than a third of a unit (what bending joints do; a wrong bone or texel tears far more) in any pose
    /// sampled, so bones, weights, frames and texels fit together.
    /// </summary>
    [InstallFact]
    public void TheShippedSettlerBakeSkinsAsTheShaderDoesWithoutTearing()
    {
        var install = Installation.Open(InstallFactAttribute.Root);
        var settings = CharacterSettings.Load(p => p.StartsWith("game/character/", StringComparison.Ordinal)
            ? XDocument.Parse(System.Text.Encoding.Latin1.GetString(install.Read(p)).TrimStart('\uFEFF')) : null);
        var skeleton = Kex(install, "game/character/models/settler_model.KEX").Skeletons[0];
        var b = new BakedSkeleton(skeleton);
        string Logical(string reference) => "game/" + reference.Replace("[data]\\", "").Replace('\\', '/');
        string? Exact(string logical) =>
            Directory.GetFiles(Path.GetDirectoryName(install.FullPath(logical))!)
                .FirstOrDefault(f => string.Equals(Path.GetFileName(f), Path.GetFileName(logical), StringComparison.OrdinalIgnoreCase));
        foreach (var file in settings.SettlerAnimations.Files)
            if (Exact(Logical(file)) is { } full) b.Add(file, KexToModel.Convert(KexReader.Parse(File.ReadAllBytes(full), bake: true)).Animations);
        output.WriteLine($"{b.Clips.Count} clips, {b.FrameCount} frames, texture {b.Width} × {b.Height}, {b.Width * b.Height * 16 / 1048576.0:0.0} MB");
        Assert.True(b.Clips.Count > 50);
        Assert.True(b.Width <= BakedSkeleton.MaxWidth);
        var data = b.TextureData();
        var table = b.ClipTableData();
        var mesh = Kex(install, "game/character/meshes/bavarian_carrier_mesh.KEX").Meshes.First(m => m.VertexCount > 0);
        var bound = CharacterMeshData.Bind(mesh, b, mergeSurfaces: true);
        Vector4 Fetch(int x, int y) { int o = (y * b.Width + x) * 4; return new Vector4(data[o], data[o + 1], data[o + 2], data[o + 3]); }
        float worst = 0;
        foreach (var name in new[] { "Stand", "Walk", "WorkLoop2", "WalkWood" })
        {
            int clip = b.ClipOf(settings.SettlerAnimations.Find(name)!.File);
            int first = (int)table[clip * 4], keys = (int)table[clip * 4 + 1];
            float len = table[clip * 4 + 2];
            for (float time = 0; time < len; time += len / 7.3f)
            {
                var k = BakedSkeleton.Keys(time, keys, len, false);
                var skinned = new Vector3[bound.Positions.Length];
                for (int v = 0; v < skinned.Length; v++)
                {
                    var p = new Vector4(bound.Positions[v], 1);
                    for (int q = 0; q < 4; q++)
                    {
                        float w = bound.Weights[v * 4 + q];
                        if (w <= 0) continue;
                        var (x0, y0) = BakedSkeleton.Texel(first + k.Key0, bound.Bones[v * 4 + q], 0, b.FramesPerRow, b.BoneCount);
                        var (x1, y1) = BakedSkeleton.Texel(first + k.Key1, bound.Bones[v * 4 + q], 0, b.FramesPerRow, b.BoneCount);
                        Vector4 C(int col) => Vector4.Lerp(Fetch(x0 + col, y0), Fetch(x1 + col, y1), k.T);
                        skinned[v] += w * new Vector3(Vector4.Dot(C(0), p), Vector4.Dot(C(1), p), Vector4.Dot(C(2), p));
                    }
                }
                var idx = bound.Surfaces[0].Indices;
                for (int t = 0; t < idx.Length; t += 3)
                    for (int e = 0; e < 3; e++)
                    {
                        int a = idx[t + e], c = idx[t + (e + 1) % 3];
                        worst = MathF.Max(worst, Vector3.Distance(skinned[a], skinned[c]) - Vector3.Distance(bound.Positions[a], bound.Positions[c]));
                    }
            }
        }
        output.WriteLine($"the longest an edge grew: {worst:0.000} units");
        Assert.InRange(worst, 0, 0.35f);
    }
    [Fact]
    public void TheBavariansSecondCarrierIsDrawnAsTheOxAndEveryOtherSettlerAsItsTribesDefinition()
    {
        // CCharacterMgr::CreateCharacter S 00695490: a carrier of good_oxen (0xd4157c5f) becomes the <Donkey>, the transport ox
        if (!Simulation.MatchKit.Available) return;
        var registry = Simulation.MatchKit.Registry;
        var oxen = (Sadk.Engine.Content.GoodDef)registry.GetById(Sadk.Engine.Content.BaseKinds.Good, unchecked((int)0xd4157c5f)).Definition!;
        var helper = (Sadk.Engine.Content.GoodDef)registry.GetById(Sadk.Engine.Content.BaseKinds.Good, 0x7bff15ce).Definition!;
        Assert.True(Core.Game.Logic.GoodRulesDef.Of(oxen)?.DrawnAsDonkey);
        var tribe = registry.Entries(Sadk.Engine.Content.BaseKinds.Tribe)
            .First(t => t.Definition is Sadk.Engine.Content.TribeDef d && ReferenceEquals(d.SecondCarrier?.Entry?.Definition, oxen));
        var ox = SettlerFeed.SpecOf(oxen, tribe, 3);
        Assert.Equal(CharacterFamily.Ox, ox.Family);
        Assert.Equal("", ox.Type);
        Assert.Equal(3, ox.Owner);
        var carrier = SettlerFeed.SpecOf(helper, tribe, 3);
        Assert.Equal(CharacterFamily.Settler, carrier.Family);
        Assert.Equal($"{((Sadk.Engine.Content.TribeDef)tribe.Definition!).Name}_{helper.Name}", carrier.Type);
    }

    [Fact]
    public void ASettlerInAnotherLookIsDrawnAsItAndAnimatedAsItself()
    {
        // Settler.Look (a remake addition): the model is the look's, the profession the animation tables are keyed by stays
        // the settler's own, so a builder drawn as a woodcutter still plays the builder's clips
        if (!Simulation.MatchKit.Available) return;
        var registry = Simulation.MatchKit.Registry;
        var goods = registry.Entries(Sadk.Engine.Content.BaseKinds.Good).Select(e => e.Definition).OfType<Sadk.Engine.Content.GoodDef>().ToList();
        var builder = goods.First(g => g.SettlerType == Sadk.Engine.Content.SettlerType.Constructor);
        var worker = goods.First(g => g.SettlerType == Sadk.Engine.Content.SettlerType.Worker);
        var tribe = registry.Entries(Sadk.Engine.Content.BaseKinds.Tribe).First(t => t.Definition is Sadk.Engine.Content.TribeDef);
        string tribeName = ((Sadk.Engine.Content.TribeDef)tribe.Definition!).Name;
        var plain = SettlerFeed.SpecOf(builder, tribe, 2);
        var looked = SettlerFeed.SpecOf(builder, tribe, 2, worker);
        Assert.Equal(CharacterFamily.Settler, looked.Family);
        Assert.Equal($"{tribeName}_{worker.Name}", looked.Type);
        Assert.Equal(builder.Name, looked.Profession);
        Assert.Null(plain.Profession);
        Assert.Equal(new CoreGameSettlerClass().ProfessionOf(plain.Type), looked.Profession);
        Assert.Equal(2, looked.Owner);
    }
}
