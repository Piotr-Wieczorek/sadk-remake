using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Sadk.Formats.Settings;
using Core.Game.Rendering;
using Core.Game.Rendering.Buildings;
using Godot;
using Sadk.Formats.Container;
using Sadk.Tests.Gltf;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The parts of core.game's building layer without a scene tree (docs/remake/renderer.md §13; sadk-resurrected
/// docs/sim/rendering.md §3.9): the colour slots, the construction and LOD formulas, the descriptors of
/// <c>buildings.xml</c> and core.game's <c>visuals/buildings.xml</c>, the ground decal's clipping, and the conversion of
/// the model data's matrices and quaternions.
/// </summary>
public sealed class BuildingsTests
{
    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
    static string CoreGameAssets => Path.Combine(Repo(), "src", "Base", "core.game", "assets");

    // ── colour-map variation slots ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void SlotsAreOneBasedAndTheSlotFreedLastIsTakenFirst()
    {
        var s = new VariationSlots();
        Assert.Equal(new[] { 1, 2, 3, 4 }, Enumerable.Range(0, 4).Select(_ => s.Take()));
        s.Return(2);
        s.Return(4);
        Assert.Equal(4, s.Take());            // LIFO: the slot freed last
        Assert.Equal(2, s.Take());
        Assert.Equal(5, s.Take());            // then new slots at the end
        Assert.Equal(5, s.InUse);
        Assert.Throws<ArgumentException>(() => s.Return(9));
    }

    [Fact]
    public void AnUpgradesCompletionKeepsTheSlot()
    {
        // "building removed" and "building added" in the same tick (rendering.md §3.2, §3.9)
        var s = new VariationSlots();
        s.Take();
        int upgraded = s.Take();
        s.Take();
        s.Return(upgraded);
        Assert.Equal(upgraded, s.Take());
    }

    [Theory]
    [InlineData(1, 8, 0.125f)]
    [InlineData(7, 8, 0.875f)]
    [InlineData(8, 8, 0f)]
    [InlineData(9, 8, 0.125f)]
    [InlineData(5, 1, 0f)]
    [InlineData(5, 0, 0f)]
    public void TheOffsetIsTheSlotModuloTheVariations(int slot, int variations, float offset) =>
        Assert.Equal(offset, VariationSlots.Offset(slot, variations), 6);

    // ── construction ────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(4, 0f, 0)]
    [InlineData(4, 0.09f, 0)]            // 0.5 + 5 · 0.09 = 0.95
    [InlineData(4, 0.1f, 1)]             // 1.0
    [InlineData(4, 0.5f, 3)]             // 3.0
    [InlineData(4, 0.7f, 4)]             // the whole frame from (N − 0.5) / (N + 1) = 0.7 on
    [InlineData(4, 0.69f, 3)]
    [InlineData(4, 1f, 4)]
    [InlineData(0, 0.5f, 0)]
    [InlineData(145, 1f, 145)]
    public void TheFrameStageFollowsTheFramePhase(int stages, float built, int stage) =>
        Assert.Equal(stage, BuildingRules.Stage(stages, built));

    [Fact]
    public void TheCutReachesTheRoofAtNineTenths()
    {
        // planeY − worldPos.y = (modelHeight − 0.1) · p / 0.9 (S 006aabe0)
        Assert.Equal(0f, BuildingRules.CutHeight(12f, 0f));
        Assert.Equal(11.9f, BuildingRules.CutHeight(12f, 0.9f), 5);
        Assert.Equal(11.9f / 0.9f, BuildingRules.CutHeight(12f, 1f), 5);
        Assert.Equal(11.9f / 0.9f * 0.5f, BuildingRules.CutHeight(12f, 0.5f), 5);
    }

    [Theory]
    [InlineData(12f, 0.5f)]
    [InlineData(5.37f, 0.33f)]
    [InlineData(7.25f, 0.999f)]
    [InlineData(3.1f, 0.0123f)]
    public void TheCutIsFloatArithmeticOnTheFloatConstants(float modelHeight, float p)
    {
        // S 006aabe0: FSUB qword [007db630] (0x3FB99999A0000000 = (double)0.1f), FMUL p, FDIV qword [007ea340]
        // (0x3FECCCCCC0000000 = (double)0.9f), every step rounded to 24 bits (Fpu_SetDefaultControlWord S 0057b9b0 sets
        // _PC_24 each frame before the scene is drawn): float arithmetic with 0.1f and 0.9f
        float c01 = (float)BitConverter.Int64BitsToDouble(0x3FB99999A0000000), c09 = (float)BitConverter.Int64BitsToDouble(0x3FECCCCCC0000000);
        Assert.Equal(0.1f, c01);
        Assert.Equal(0.9f, c09);
        float step = modelHeight - c01;
        step *= p;
        step /= c09;
        Assert.Equal(step, BuildingRules.CutHeight(modelHeight, p));
    }

    [Theory]
    [InlineData(0f, 0f, false)]          // a site just placed: no house drawn
    [InlineData(0.0001f, 0f, true)]      // the first stroke of the main phase
    [InlineData(1f, 0f, true)]           // a finished building (Building::ctor S 006ac810: constrProgress 1) ...
    [InlineData(0.99f, 0f, true)]        // ... or one finished in the match (the last main-phase value stays)
    [InlineData(0f, 0.3f, true)]
    public void TheHouseIsDrawnCutOnlyWithClipProgress(float constr, float upgrade, bool clipped) =>
        Assert.Equal(clipped, BuildingRules.HasClipProgress(constr, upgrade));

    [Fact]
    public void AnUpgradesPlaneStandsAtTheBaseThroughItsFramePhase()
    {
        // upgradeProgress 0 while the target's frame grows: the old building keeps what lies above the base, the target
        // what lies below it (S 006a0380 draws both cut as soon as HasClipProgress holds, which it does for any finished
        // building)
        Assert.True(BuildingRules.HasClipProgress(1f, 0f));
        Assert.Equal(0f, BuildingRules.CutHeight(9.5f, 0f));
    }

    [Theory]
    [InlineData(12f, 0f, 0f)]
    [InlineData(12f, 0.45f, 0.4958333f)]   // (12 − 0.1) · 0.45 / 0.9 / 12
    [InlineData(12f, 0.9f, 0.9916667f)]    // the roof is reached at p = 0.9 · h / (h − 0.1)
    [InlineData(5f, 0.9f, 0.98f)]
    public void TheVisibleFractionOfTheHouseFollowsTheMainPhase(float modelHeight, float p, float fraction) =>
        Assert.Equal(fraction, BuildingRules.CutHeight(modelHeight, p) / modelHeight, 5);

    [Fact]
    public void ASiteWhoseRemainderRoundsAwayIsStillUnderConstruction()
    {
        // Building::Update S 006abcf0 tests remainingA > 0 || remainingB > 0; 1 − 1e-8f is 1f
        var s = BuildingState.FromRemaining(1e-8f, 0);
        Assert.Equal(1f, s.Build);
        Assert.True(s.UnderConstruction);
        Assert.True((s with { Health = 0.5f }).UnderConstruction);
        Assert.False(BuildingState.FromRemaining(0, 0).UnderConstruction);
    }

    [Theory]
    [InlineData(4, 0.7f, 4)]             // 5 · 0.7f = 3.49999994 rounds to 3.5 at 24 bits: 4.0 → 4 (in double it would be 3)
    [InlineData(9, 0.35f, 4)]            // 10 · 0.35f = 3.49999994 → 3.5: 4 (double: 3)
    [InlineData(9, 0.95f, 9)]            // 10 · 0.95f → 9.5: 10, held at the stage count 9
    [InlineData(19, 0.225f, 5)]          // 20 · 0.225f = 4.49999988 → 4.5: 5 (double: 4)
    public void TheStageSumIsRoundedAt24Bits(int stages, float built, int stage) =>
        Assert.Equal(stage, BuildingRules.Stage(stages, built));

    [Fact]
    public void ProgressMovesToTheNewValueOverTheTickAfterTheWrite()
    {
        Assert.Equal(0.2f, BuildingRules.Interpolate(0.2f, 0.4f, 0, 0.1), 6);
        Assert.Equal(0.3f, BuildingRules.Interpolate(0.2f, 0.4f, 0.05, 0.1), 6);
        Assert.Equal(0.4f, BuildingRules.Interpolate(0.2f, 0.4f, 0.1, 0.1), 6);
        Assert.Equal(0.4f, BuildingRules.Interpolate(0.2f, 0.4f, 0.5, 0.1), 6);     // held once the next tick is due
        Assert.Equal(0.4f, BuildingRules.Interpolate(0.2f, 0.4f, 0.05, 0), 6);
    }

    [Fact]
    public void OneProgressSplitsIntoTheTwoPhasesByMaterial()
    {
        // 2 units of frame cost, 6 of cost: the frame phase is the first quarter
        Assert.Equal((0f, 0f), BuildingRules.SplitProgress(0, 2, 6));
        Assert.Equal((0.5f, 0f), BuildingRules.SplitProgress(0.125f, 2, 6));
        Assert.Equal((1f, 0f), BuildingRules.SplitProgress(0.25f, 2, 6));
        var (f, b) = BuildingRules.SplitProgress(0.625f, 2, 6);
        Assert.Equal(1f, f);
        Assert.Equal(0.5f, b, 6);
        Assert.Equal((1f, 1f), BuildingRules.SplitProgress(1, 2, 6));
        Assert.Equal((1f, 0.3f), BuildingRules.SplitProgress(0.3f, 0, 0));
        Assert.Equal((1f, 0.5f), BuildingRules.SplitProgress(0.5f, 0, 4));
    }

    [Fact]
    public void TheStateComesFromTheSitesRemainingFractions()
    {
        var placed = BuildingState.FromRemaining(1, 1);
        Assert.Equal(BuildingState.Placed, placed);
        Assert.True(placed.UnderConstruction);
        var main = BuildingState.FromRemaining(0.25f, 0);
        Assert.Equal((1f, 0.75f), (main.Frame, main.Build));
        Assert.False(BuildingState.FromRemaining(0, 0).UnderConstruction);
        Assert.Equal(BuildingState.Finished, BuildingState.FromRemaining(-0.01f, 0));      // the last stroke overshoots
    }

    [Theory]
    [InlineData(true, 0, false, false, 0, 1, 0)]
    [InlineData(true, 3, false, true, 2, 4, 2)]
    [InlineData(true, 3, true, true, -1, 15, 0)]
    [InlineData(true, 14, true, false, 1, 22, 0)]     // soldiers capped at 10
    [InlineData(false, 5, true, true, 1, 0, 1)]
    public void TheFlagsMeshAndTextureFollowItsState(bool active, int soldiers, bool bow, bool military, int zone, int mesh, int texture)
    {
        var flag = new MilitaryFlagState(active, soldiers, bow, military, zone);
        Assert.Equal(mesh, BuildingRules.FlagMesh(flag));
        Assert.Equal(texture, BuildingRules.FlagTexture(flag));
    }

    [Theory]
    [InlineData(1f, 31, 0)]
    [InlineData(0f, 31, 31)]
    [InlineData(0.5f, 31, 16)]           // 15.5 + 0.5
    [InlineData(0.9f, 5, 1)]             // 0.5 + 0.5 = 1.0
    [InlineData(0.91f, 5, 0)]            // 0.45 + 0.5 = 0.95
    [InlineData(0.3f, 0, 0)]
    public void FiresBurnByTheLostHitPoints(float health, int points, int burning) =>
        Assert.Equal(burning, BuildingRules.BurningFires(health, points));

    [Fact]
    public void ADemolishedBuildingSinksByTheSquareOfItsProgress()
    {
        Assert.Equal(0f, BuildingRules.DemolitionDepth(10, 0));
        Assert.Equal(2.5f, BuildingRules.DemolitionDepth(10, 0.5f), 6);
        Assert.Equal(10f, BuildingRules.DemolitionDepth(10, 1));
        Assert.Equal(0.35f, BuildingRules.DemolitionRate);
    }

    // ── LOD ────────────────────────────────────────────────────────────────────────────────────────────────────

    // the original's choice of a building's part (BuildingRenderer::Update S 0069ff70)
    static int OriginalLod(float lodBias, float lodScale, float objectDetails, float d, int parts) =>
        Math.Clamp((int)(0.05f * (1 - objectDetails) * (lodBias + lodScale * d) + 0.5f), 0, parts - 1);

    [Fact]
    public void TheLodStartIsWhereTheOriginalsFormulaSwitches()
    {
        float start = BuildingRules.LodStart(-70, 1.2f, 0);
        Assert.Equal((10f + 70f) / 1.2f, start, 3);                       // 66.7 units at the lowest preset
        foreach (float od in new[] { 0f, 0.25f, 0.5f, 0.75f })
        {
            float s = BuildingRules.LodStart(-70, 1.2f, od);
            Assert.Equal(0, OriginalLod(-70, 1.2f, od, s - 0.01f, 2));
            Assert.Equal(1, OriginalLod(-70, 1.2f, od, s + 0.01f, 2));
        }
        Assert.True(float.IsPositiveInfinity(BuildingRules.LodStart(-70, 1.2f, 1)));    // top preset: part 0 always
        Assert.Equal(0f, BuildingRules.LodStart(-70, 1.2f, 0, 0));
    }

    // ── descriptors ─────────────────────────────────────────────────────────────────────────────────────────────

    const string SampleBuildings = """
        <Buildings lodBias="-70.0" lodScale="1.2" colorMap="[data]\buildings\colors.tga" numVariations="8">
          <Building name="Bavarian_Sawmill" mesh="[data]\buildings\PB_B_Sawmill01.KEX" frame="[data]\buildings\PB_B_Sawmill01ConstructionSite.KEX">
            <DoorOpen file="[data]\buildings\PB_B_Sawmill01\door_open.KEX"/>
            <DoorClose file="[data]\buildings\PB_B_Sawmill01\door_close.KEX"/>
            <Working file="[data]\buildings\PB_B_Sawmill01\working.KEX">
              <Sound start="4" duration="56" name="sawmill blades"/>
              <Particle start="9.36" duration="7.3" name="SawDust" slot="sawdust00"/>
            </Working>
          </Building>
          <Building name="Bavarian_Castle" mesh="[data]\buildings\PB_B_Castle01.KEX" enterDistance="0.2" heading="15"/>
          <Building name="Bavarian_Bakery" mesh="[data]\buildings\PB_B_Bakery01.KEX" lodBias="-60" lodScale="x"/>
          <Building name="Bavarian_Donkeybreeding" mesh="[data]\buildings\PB_B_Cowbreeder01.KEX">
            <Production mesh="[data]\animals\FarmOx.KEX" scale="0.010" numAnims="1" anim0="[data]\animals\FarmOx_idle.KEX"
                        numModels="2" boneLink0="ox1" boneLink1="ox2"/>
          </Building>
          <Building name="Bavarian_Castle" mesh="[data]\buildings\other.KEX"/>
          <Building mesh="[data]\buildings\nameless.KEX"/>
        </Buildings>
        """;

    [Fact]
    public void DescriptorsReadAsTheOriginalReadsThem()
    {
        var d = BuildingDescriptors.Parse(XDocument.Parse(SampleBuildings));
        Assert.Equal(-70f, d.LodBias);
        Assert.Equal(1.2f, d.LodScale);
        Assert.Equal(8, d.Variations);
        Assert.Equal(4, d.ByName.Count);

        var saw = d.Find("Bavarian_Sawmill")!;
        Assert.Equal("[data]\\buildings\\PB_B_Sawmill01ConstructionSite.KEX", saw.Frame);
        Assert.Equal(-30f, saw.Heading);                 // BuildingDesc::ctor
        Assert.Equal(0.3f, saw.EnterDistance);
        Assert.Equal(0f, saw.LeaveDistance);
        Assert.Equal(-70f, saw.LodBias);                 // the root's
        Assert.Equal("[data]\\buildings\\PB_B_Sawmill01\\door_open.KEX", saw.DoorOpen!.File);
        Assert.Equal(2, saw.Working!.Events.Count);
        var sawDust = saw.Working.Events[1];
        Assert.Equal(("Particle", 9.36f, 7.3f, "SawDust", "sawdust00"), (sawDust.Kind, sawDust.Start, sawDust.Duration, sawDust.Name, sawDust.Slot));
        Assert.Null(sawDust.Offset);
        Assert.Null(saw.Production);

        var castle = d.Find("Bavarian_Castle")!;
        Assert.Equal("[data]\\buildings\\PB_B_Castle01.KEX", castle.Mesh);    // the first of two wins
        Assert.Equal(0.2f, castle.EnterDistance);
        Assert.Equal(15f, castle.Heading);
        Assert.Null(castle.Frame);
        Assert.Null(castle.DoorOpen);

        var bakery = d.Find("Bavarian_Bakery")!;
        Assert.Equal(-60f, bakery.LodBias);
        Assert.Equal(1.2f, bakery.LodScale);             // "x" is no number: the root's
        var farm = d.Find("Bavarian_Donkeybreeding")!.Production!;
        Assert.Equal(new[] { "ox1", "ox2" }, farm.BoneLinks);
        Assert.Equal(new[] { "[data]\\animals\\FarmOx_idle.KEX" }, farm.Animations);
        Assert.Equal(0.01f, farm.Scale, 6);

        Assert.Contains(d.Problems, p => p.Contains("lodScale", StringComparison.Ordinal));
        Assert.Contains(d.Problems, p => p.Contains("twice", StringComparison.Ordinal));
        Assert.Contains(d.Problems, p => p.Contains("without name", StringComparison.Ordinal));
    }

    [Fact]
    public void WithoutTheRootsValuesTheDefaultsHold()
    {
        var d = BuildingDescriptors.Parse(XDocument.Parse("<Buildings><Building name=\"A\" mesh=\"a.KEX\"/></Buildings>"));
        Assert.Null(d.LodBias);
        Assert.Null(d.Find("A")!.LodScale);
        Assert.Equal(1, d.Variations);                   // S 008819d0
        Assert.Equal("[data]\\buildings\\colors.tga", d.ColorMap);
        Assert.NotEmpty(BuildingDescriptors.Parse(null).Problems);
    }

    [Fact]
    public void TheLodPartsAreTheFilesWithLodBeforeTheFirstDot()
    {
        var d = new BuildingDescriptor { Name = "x", Mesh = "[data]\\buildings\\PB_B_Mill01.KEX" };
        var files = new HashSet<string> { "[data]\\buildings\\PB_B_Mill01LOD0.KEX" };
        Assert.Equal(new[] { "[data]\\buildings\\PB_B_Mill01LOD0.KEX" }, d.LodFiles(files.Contains));
        files.Add("[data]\\buildings\\PB_B_Mill01LOD1.KEX");
        Assert.Equal(2, d.LodFiles(files.Contains).Count());
        Assert.Empty(new BuildingDescriptor { Name = "y", Mesh = "nodot" }.LodFiles(_ => true));
    }

    [Fact]
    public void TheShippedLooksNameShadersThatExistAndEveryFlag()
    {
        var looks = BuildingLooks.Parse(XDocument.Load(Path.Combine(CoreGameAssets, "visuals", "buildings.xml")));
        Assert.Empty(looks.Problems);
        foreach (var path in new[] { looks.HouseShader, looks.CutShader, looks.FrameShader, looks.DecalShader, looks.FlagShader })
            Assert.True(File.Exists(Path.Combine(CoreGameAssets, path)), path);
        Assert.Equal(23, looks.FlagMeshes.Count);        // 1 inactive + 11 sword + 11 bow
        Assert.EndsWith("MilitaryFlagInactive.KEX", looks.FlagMeshes[0]);
        Assert.EndsWith("MilitaryFlagSword00.KEX", looks.FlagMeshes[1]);
        Assert.EndsWith("MilitaryFlagBow00.KEX", looks.FlagMeshes[12]);
        Assert.EndsWith("MilitaryFlagBow10.KEX", looks.FlagMeshes[22]);
        Assert.Equal(3, looks.FlagTextures.Count);
        Assert.True(looks.LodMargin > 0);
        Assert.NotEmpty(BuildingLooks.Parse(null).Problems);
    }

    [Fact]
    public void TheAnimationSpeedComesFromGraphicsXml()
    {
        static GameSettings Of(string graphics) =>
            GameSettings.Load(name => name == "graphics.xml" ? XDocument.Parse(graphics) : null);
        Assert.Equal(1.8f, Of("<Settings><Animations globalSpeed=\"1.8\"/></Settings>").AnimationSpeed);
        // g_AnimTimeScale is 1.0 in the program image (S 00884a6c)
        Assert.Equal(1f, Of("<Settings/>").AnimationSpeed);
        var fast = Of("<Settings><Animations globalSpeed=\"fast\"/></Settings>");
        Assert.Equal(1f, fast.AnimationSpeed);
        Assert.Contains(fast.Problems, p => p.Contains("globalSpeed"));
    }

    /// <summary>
    /// The installation's <c>buildings.xml</c> against the facts of rendering.md §3.9: 112 types, 3 with a farm's animals,
    /// the root's values, the one type with its own enter distance and the one with its own LOD values; 36 of the 106
    /// distinct model files have a <c>LOD0</c> part, none a <c>LOD1</c>.
    /// </summary>
    [InstallFact]
    public void TheShippedDescriptorsHoldWhatTheReDocumentsSay()
    {
        var data = Path.Combine(InstallFactAttribute.Root, "data", "game");
        var text = System.Text.Encoding.Latin1.GetString(SadkContainer.ReadFile(Path.Combine(data, "settings", "buildings.xml")));
        if (text.StartsWith("ï»¿", StringComparison.Ordinal)) text = text[3..];
        var d = BuildingDescriptors.Parse(XDocument.Parse(text));
        Assert.Empty(d.Problems);
        Assert.Equal(112, d.ByName.Count);
        Assert.Equal(3, d.ByName.Values.Count(b => b.Production is not null));
        Assert.Equal((-70f, 1.2f, 8), (d.LodBias!.Value, d.LodScale!.Value, d.Variations));
        Assert.Equal(new[] { "Bavarian_Castle" }, d.ByName.Values.Where(b => b.EnterDistance != 0.3f).Select(b => b.Name));
        Assert.All(d.ByName.Values, b => Assert.Equal(-30f, b.Heading));

        var files = new HashSet<string>(Directory.EnumerateFiles(Path.Combine(data, "buildings"), "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(data, f).Replace('/', '\\')), StringComparer.OrdinalIgnoreCase);
        bool Exists(string reference) => files.Contains(reference.Replace("[data]\\", "", StringComparison.OrdinalIgnoreCase));
        var meshes = d.ByName.Values.Select(b => b.Mesh).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.Equal(106, meshes.Count);
        var withLod = meshes.Where(m => new BuildingDescriptor { Name = "", Mesh = m }.LodFiles(Exists).Any()).ToList();
        Assert.Equal(36, withLod.Count);
        Assert.All(meshes, m => Assert.True(new BuildingDescriptor { Name = "", Mesh = m }.LodFiles(Exists).Count() <= 1));
    }

    // ── ground decal ────────────────────────────────────────────────────────────────────────────────────────────

    // a flat ground of unit right triangles at height 2 (two per unit square), as the terrain's triangles under a box
    static DecalGround FlatGround(DecalLattice? lattice = null) => new(
        box =>
        {
            var list = new List<DecalTerrainTriangle>();
            var up = Vector3.Up;
            for (int z = (int)MathF.Floor(box.Position.Z) - 1; z <= (int)MathF.Ceiling(box.End.Z); z++)
                for (int x = (int)MathF.Floor(box.Position.X) - 1; x <= (int)MathF.Ceiling(box.End.X); x++)
                {
                    list.Add(new(new Vector3(x, 2, z), new Vector3(x + 1, 2, z), new Vector3(x, 2, z + 1), up, up, up));
                    list.Add(new(new Vector3(x + 1, 2, z), new Vector3(x + 1, 2, z + 1), new Vector3(x, 2, z + 1), up, up, up));
                }
            return list;
        },
        _ => 2f, (_, _) => Vector3.Up, lattice);

    // a grid of 16 × 16 vertices with the original's scaling (graphics.xml <Map scaling="1.5 0.001 1.2990375"/>)
    static MapGeometry Grid(Func<int, int, int> height)
    {
        var m = new Sadk.Formats.Map.S2mMap { Width = 4, Height = 4, VertexWidth = 16, VertexHeight = 16, Heights = new int[16 * 16] };
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++) m.Heights[y * 16 + x] = height(x, y);
        return new MapGeometry(m, (1.5f, 0.001f, 1.2990375f));
    }

    // CollectTrianglesInBounds S 0068a760: b · 0.0078431367874145508 (S 007f94b8) − 1
    static float Unpacked(int b) => (float)(b * 0.0078431367874145508) - 1f;

    [Fact]
    public void TheClippersTerrainNormalsAreTheOriginalsPackedBytesWithTheBorderStep()
    {
        // ComputeNormalsInRect S 00687810, PackNormalToBytes S 00687090 (truncating), unpacked without renormalising:
        // flat ground packs to (127, 255, 127), so the clipper's normal leans by 1/255 (Godot's z is the original's negated)
        var flat = Grid((_, _) => 0);
        Assert.Equal(new Vector3(Unpacked(127), Unpacked(255), -Unpacked(127)), TerrainGrid.PackedNormal(flat, 5, 5));
        // a ramp of 100 height units per vertex in x: inside (119, 254, 127); at the border the clamped neighbour keeps the
        // divisor 2 · stepX, so the slope is halved there (123)
        var ramp = Grid((x, _) => 100 * x);
        Assert.Equal(new Vector3(Unpacked(119), Unpacked(254), -Unpacked(127)), TerrainGrid.PackedNormal(ramp, 5, 5));
        Assert.Equal(new Vector3(Unpacked(123), Unpacked(254), -Unpacked(127)), TerrainGrid.PackedNormal(ramp, 0, 5));
    }

    [Fact]
    public void ADecalVertexTakesTheHeightOfTheTriangleAroundTheVertexNearestInThreeDimensions()
    {
        // SampleHeightAndNormal S 00687e60: FindNearestVertex S 00687570 measures in 3D, FindTriangleAt S 00687a70 tests only
        // the wedge of its fan; one vertex (3, 4) raised by 20 units on flat ground
        var g = Grid((x, y) => x == 3 && y == 4 ? 20000 : 0);
        var v = TerrainGrid.VertexPosition(g, 3, 4);
        // 1.2 steps beyond the raised vertex along its row: the terrain there is flat at 0
        var under = new Vector3(v.X + 1.8f, 0, -v.Z);
        Assert.Equal(0f, TerrainGrid.SampleHeight(g, under)!.Value, 5);
        // the same x, z at the raised vertex's height: that vertex is the nearest, and its triangle toward (4, 4), (3, 3)
        // extends past (4, 4) to −4
        var high = new Vector3(v.X + 1.8f, 20, -v.Z);
        Assert.Equal(-4f, TerrainGrid.SampleHeight(g, high)!.Value, 3);
        // outside the map there is no triangle, and the clipped vertex keeps its own height
        Assert.Null(TerrainGrid.SampleHeight(g, new Vector3(1000, 0, 1000)));
    }

    [Fact]
    public void OnAPlaneTheOriginalsClipTilesTheDecalAtAnyHeight()
    {
        // every vertex normal the same: the edge planes of neighbouring triangles meet in lines along it, so a decal 5 units
        // above the ground is cut without gaps or overlaps and each vertex lands on the ramp + 0.01 (GroundDecalMesh::Build
        // S 006da2a0)
        // a ramp along the rows (the odd rows' half step leaves a ramp along x zig-zagging)
        var g = Grid((_, y) => 100 * y);
        var c = TerrainGrid.VertexPosition(g, 7, 7);
        float y = 5;
        Vector3 a = new(c.X - 3, y, -c.Z - 3), b = new(c.X + 3, y, -c.Z - 3), d = new(c.X + 3, y, -c.Z + 3), e = new(c.X - 3, y, -c.Z + 3);
        var tris = new[] { a, b, d, a, d, e };
        var ground = new DecalGround(box => TerrainGrid.CollectTriangles(g, box), p => TerrainGrid.SampleHeight(g, p) ?? p.Y,
            (_, _) => Vector3.Up);
        var geo = GroundDecal.Build(tris, new Vector2[6], ground, Enumerable.Repeat(Vector3.Up, 6).ToList());
        Assert.Equal(36f, Area(geo), 2);
        Assert.All(geo.Positions, p => Assert.Equal((-p.Z - g.OriginZ) / g.StepZ * 0.1f + GroundDecal.Lift, p.Y, 3));
        // the triangles collected touch the decal's box (AppendTriangleIfOverlapsXZ S 006c0600)
        var box = new Aabb(new Vector3(c.X - 3, y, -c.Z - 3), new Vector3(6, 0, 6));
        Assert.All(TerrainGrid.CollectTriangles(g, box), t =>
            Assert.True(MathF.Max(t.A.X, MathF.Max(t.B.X, t.C.X)) >= box.Position.X && MathF.Min(t.A.X, MathF.Min(t.B.X, t.C.X)) <= box.End.X
                && MathF.Max(t.A.Z, MathF.Max(t.B.Z, t.C.Z)) >= box.Position.Z && MathF.Min(t.A.Z, MathF.Min(t.B.Z, t.C.Z)) <= box.End.Z));
    }

    // a 6 × 6 decal <above> units above a curved slope (a ramp along the rows, a ridge across them), laid with a clip mode;
    // the area of its pieces under the terrain (sampled on a barycentric grid of each piece, against the terrain triangle
    // under each sample), how far a piece's vertex strays outside the terrain triangle holding the piece's centre, and how
    // far a piece's centre is from that triangle's plane + 0.01
    static (DecalGeometry Geometry, float Hidden, float Outside, float WorstLift) OnACurvedSlope(DecalClipMode clip, float above)
    {
        var g = Grid((x, y) => 150 * y - 40 * (x - 7) * (x - 7));
        var c = TerrainGrid.VertexPosition(g, 7, 7);
        float y = c.Y + above;
        Vector3 a = new(c.X - 3, y, -c.Z - 3), b = new(c.X + 3, y, -c.Z - 3), d = new(c.X + 3, y, -c.Z + 3), e = new(c.X - 3, y, -c.Z + 3);
        var ground = new DecalGround(box => DecalMeshes.Ground(TerrainGrid.CollectTriangles(g, box), clip),
            p => TerrainGrid.SampleHeight(g, p) ?? p.Y, (_, _) => Vector3.Up);
        var geo = GroundDecal.Build(new[] { a, b, d, a, d, e }, new Vector2[6], ground, Enumerable.Repeat(Vector3.Up, 6).ToList());
        var terrain = TerrainGrid.CollectTriangles(g, new Aabb(new Vector3(c.X - 4, -100, -c.Z - 4), new Vector3(8, 200, 8)));
        static (float U, float V, float W) Bary(DecalTerrainTriangle t, float x, float z)
        {
            float d = (t.B.Z - t.C.Z) * (t.A.X - t.C.X) + (t.C.X - t.B.X) * (t.A.Z - t.C.Z);
            float u = ((t.B.Z - t.C.Z) * (x - t.C.X) + (t.C.X - t.B.X) * (z - t.C.Z)) / d;
            float v = ((t.C.Z - t.A.Z) * (x - t.C.X) + (t.A.X - t.C.X) * (z - t.C.Z)) / d;
            return (u, v, 1 - u - v);
        }
        DecalTerrainTriangle Under(Vector3 p) => terrain.First(t => Bary(t, p.X, p.Z) is var q && q.U >= -1e-5f && q.V >= -1e-5f && q.W >= -1e-5f);
        float GroundY(DecalTerrainTriangle t, Vector3 p) { var q = Bary(t, p.X, p.Z); return q.U * t.A.Y + q.V * t.B.Y + q.W * t.C.Y; }
        float hidden = 0, outside = 0, worst = 0;
        const int k = 6;
        for (int i = 0; i < geo.Positions.Length; i += 3)
        {
            var p0 = geo.Positions[i]; var p1 = geo.Positions[i + 1]; var p2 = geo.Positions[i + 2];
            var m = (p0 + p1 + p2) / 3;
            var t = Under(m);
            foreach (var p in new[] { p0, p1, p2 })
            {
                var q = Bary(t, p.X, p.Z);
                outside = MathF.Max(outside, -MathF.Min(q.U, MathF.Min(q.V, q.W)));
            }
            worst = MathF.Max(worst, MathF.Abs(m.Y - GroundY(t, m) - GroundDecal.Lift));
            float area = 0.5f * MathF.Abs((p1 - p0).Cross(p2 - p0).Y);
            int n = 0, under = 0;
            for (int u = 0; u <= k; u++)
                for (int v = 0; u + v <= k; v++)
                {
                    var p = p0 + (p1 - p0) * (u / (float)k) + (p2 - p0) * (v / (float)k);
                    n++;
                    if (p.Y < GroundY(Under(p), p) - 1e-4f) under++;
                }
            hidden += area * under / n;
        }
        return (geo, hidden, outside, worst);
    }

    [Fact]
    public void TheVerticalClipTilesTheDecalOnASlopeWithNothingUnderTheGround()
    {
        // the setting <Decals clip="Vertical">: the edge planes upright (DecalMeshes.Ground), the rest the original's
        // (GroundDecalMesh::Build S 006da2a0: heights sampled, + 0.01): a decal one unit above a curved slope (a real plot's
        // ground lies up to about 1.3 units off its mesh) is cut so that every piece lies inside its terrain triangle and 0.01
        // above its plane, and the pieces cover the decal's 36 square units once
        var vertical = OnACurvedSlope(DecalClipMode.Vertical, 1f);
        Assert.Equal(36f, Area(vertical.Geometry), 2);
        Assert.Equal(0f, vertical.Hidden);
        Assert.True(vertical.Outside < 1e-4f, $"a vertex {vertical.Outside} outside its triangle");
        Assert.True(vertical.WorstLift < 1e-3f, $"a piece {vertical.WorstLift} off the ground's plane + 0.01");
        // the original's leaning planes on the same slope: pieces stray over their triangles' edges and dip under the ground
        var original = OnACurvedSlope(DecalClipMode.Original, 1f);
        Assert.True(original.Outside > 0.01f);
        Assert.True(original.Hidden > 0.1f, $"hidden {original.Hidden}");
        // the original's triangles are taken as collected, the vertical ones only lose their normals' lean
        var g = Grid((x, y) => 150 * y);
        var box = new Aabb(new Vector3(2, -10, -8), new Vector3(4, 20, 4));
        var collected = TerrainGrid.CollectTriangles(g, box);
        Assert.Equal(collected, DecalMeshes.Ground(TerrainGrid.CollectTriangles(g, box), DecalClipMode.Original));
        Assert.Equal(collected.Select(t => t with { NA = Vector3.Up, NB = Vector3.Up, NC = Vector3.Up }),
            DecalMeshes.Ground(TerrainGrid.CollectTriangles(g, box), DecalClipMode.Vertical));
    }

    static float Area(DecalGeometry g)
    {
        float a = 0;
        for (int i = 0; i < g.Positions.Length; i += 3)
        {
            var e = (g.Positions[i + 1] - g.Positions[i]).Cross(g.Positions[i + 2] - g.Positions[i]);
            a += 0.5f * MathF.Abs(e.Y);
        }
        return a;
    }

    [Fact]
    public void ADecalIsClippedIntoTheGroundsTrianglesAndLiftedAboveThem()
    {
        // a 3 × 2 rectangle as two triangles, not on the grid's lines
        var tris = new[]
        {
            new Vector3(0.5f, 0, 0.25f), new Vector3(3.5f, 0, 0.25f), new Vector3(3.5f, 0, 2.25f),
            new Vector3(0.5f, 0, 0.25f), new Vector3(3.5f, 0, 2.25f), new Vector3(0.5f, 0, 2.25f),
        };
        var uvs = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 0), new Vector2(1, 1), new Vector2(0, 1) };
        var g = GroundDecal.Build(tris, uvs, FlatGround());
        Assert.Equal(6f, Area(g), 3);                                  // nothing lost, nothing doubled
        Assert.True(g.TriangleCount > 12);                             // cut along the ground's edges
        Assert.All(g.Positions, p => Assert.Equal(2 + GroundDecal.Lift, p.Y, 5));
        Assert.All(g.Uvs, uv => Assert.InRange(uv.X, -1e-4f, 1 + 1e-4f));
        for (int i = 0; i < g.Positions.Length; i += 3)                // every triangle faces up in Godot's front-face order
            Assert.True((g.Positions[i + 1] - g.Positions[i]).Cross(g.Positions[i + 2] - g.Positions[i]).Y <= 0);
        // the texture follows the decal: a point's u is its x across the rectangle
        for (int i = 0; i < g.Positions.Length; i++) Assert.Equal((g.Positions[i].X - 0.5f) / 3, g.Uvs[i].X, 3);
    }

    [Fact]
    public void AFinerLevelCutsTheDecalAlongItsLatticeSoEveryPartLiesInOneOfItsTriangles()
    {
        // the remake's finer terrain details: the clipped pieces are cut along the drawn level's lines (here every 0.25 across
        // z, x and x + z, the unit squares' diagonal family), nothing lost or doubled
        var tris = new[] { new Vector3(0.2f, 0, 0.2f), new Vector3(0.8f, 0, 0.2f), new Vector3(0.2f, 0, 0.8f) };
        var uvs = new Vector2[3];
        var lattice = new DecalLattice(new Vector3(0, 1, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), 0.25f);
        var one = GroundDecal.Build(tris, uvs, FlatGround());
        var cut = GroundDecal.Build(tris, uvs, FlatGround(lattice));
        Assert.True(cut.TriangleCount > one.TriangleCount);
        Assert.Equal(Area(one), Area(cut), 4);
        for (int i = 0; i < cut.Positions.Length; i += 3)
            foreach (var f in new[] { lattice.Rows, lattice.Rising, lattice.Falling })
            {
                float F(Vector3 p) => (f.X * p.X + f.Y * p.Z + f.Z) / lattice.Spacing;
                float lo = MathF.Min(F(cut.Positions[i]), MathF.Min(F(cut.Positions[i + 1]), F(cut.Positions[i + 2])));
                float hi = MathF.Max(F(cut.Positions[i]), MathF.Max(F(cut.Positions[i + 1]), F(cut.Positions[i + 2])));
                Assert.True(MathF.Floor(lo + 1e-3f) + 1 >= hi - 1e-3f, $"a part crosses a line: {lo} .. {hi}");
            }
        // a triangle wholly outside the terrain triangle's edge planes is removed (ClipByPlanes S 006ed6e0)
        var planes = new DecalPlane[3];
        GroundDecal.EdgePlanes(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1), Vector3.Up, Vector3.Up, Vector3.Up, planes);
        var none = new List<DecalTriangle> { new() { P0 = new(5, 0, 5), P1 = new(6, 0, 5), P2 = new(5, 0, 6) } };
        GroundDecal.ClipByPlanes(none, planes);
        Assert.Empty(none);
    }

    [Fact]
    public void ADecalKeepsItsMeshsNormalTurnedButNotRenormalisedAndInterpolatedByTheClip()
    {
        // GroundDecalMesh::Build S 006da2a0: the GROUND mesh's own normal (S 0076e530), not the terrain's
        var tris = new[] { new Vector3(0.25f, 0, 0.25f), new Vector3(1.75f, 0, 0.25f), new Vector3(0.25f, 0, 1.75f) };
        var uvs = new Vector2[3];
        var normals = new[] { new Vector3(0, 2, 0), new Vector3(2, 0, 0), new Vector3(0, 0, 2) };
        var g = GroundDecal.Build(tris, uvs, FlatGround(), normals);
        Assert.True(g.TriangleCount > 1);
        for (int i = 0; i < g.Positions.Length; i++)
        {
            // the barycentric weights of the vertex in the source triangle give its normal (linear along every clip)
            var p = g.Positions[i];
            float wb = (p.X - 0.25f) / 1.5f, wc = (p.Z - 0.25f) / 1.5f, wa = 1 - wb - wc;
            var expected = normals[0] * wa + normals[1] * wb + normals[2] * wc;
            Assert.Equal(expected.X, g.Normals[i].X, 4);
            Assert.Equal(expected.Y, g.Normals[i].Y, 4);
            Assert.Equal(expected.Z, g.Normals[i].Z, 4);
        }
        // without mesh normals (the selection ring) the ground's normal
        Assert.All(GroundDecal.Build(tris, uvs, FlatGround()).Normals, n => Assert.Equal(Vector3.Up, n));
    }

    [Fact]
    public void TheClipKeepsVerticesWithinItsToleranceAndClampsTheSecondFactorToZero()
    {
        // ClipByPlanes S 006ed6e0: in front when the distance is >= -1e-4 (float S 007fcd00); the plane x = 0, front x > 0
        var plane = new[] { new DecalPlane(new Vector3(1, 0, 0), 0) };
        var inside = new List<DecalTriangle> { new() { P0 = new(-0.00005f, 0, 0), P1 = new(1, 0, 0), P2 = new(1, 0, 1) } };
        GroundDecal.ClipByPlanes(inside, plane);
        Assert.Single(inside);
        Assert.Equal(-0.00005f, inside[0].P0.X);
        // one vertex just within the tolerance in front, two behind: t = d(f) / (d(f) - d(b)) < 0 gives 0 for both, so both
        // behind vertices move onto the front one
        var thin = new List<DecalTriangle> { new() { P0 = new(-0.00005f, 0, 0), P1 = new(-1, 0, 0), P2 = new(-1, 0, 1) } };
        GroundDecal.ClipByPlanes(thin, plane);
        Assert.Single(thin);
        Assert.Equal(thin[0].P0, thin[0].P1);
        Assert.Equal(thin[0].P0, thin[0].P2);
        // two in front: the triangle keeps them with the first clip point in the behind slot, and a second triangle
        // (slots f0, f1, b = f1, c1, c0) follows it
        var two = new List<DecalTriangle> { new() { P0 = new(1, 0, 0), P1 = new(1, 0, 1), P2 = new(-1, 0, 0) } };
        GroundDecal.ClipByPlanes(two, plane);
        Assert.Equal(2, two.Count);
        Assert.Equal(new Vector3(0, 0, 0), two[0].P2);
        Assert.Equal(new Vector3(1, 0, 1), two[1].P0);
        Assert.Equal(new Vector3(0, 0, 0.5f), two[1].P1);
        Assert.Equal(new Vector3(0, 0, 0), two[1].P2);
    }

    // ── model data ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ARowVectorMatrixAndItsQuaternionGiveGodotTheSameRotation()
    {
        var q = System.Numerics.Quaternion.Normalize(new System.Numerics.Quaternion(0.2f, -0.5f, 0.3f, 0.8f));
        var m = System.Numerics.Matrix4x4.CreateFromQuaternion(q);
        m.Translation = new System.Numerics.Vector3(1, 2, 3);
        var t = BuildingVisuals.ToGodot(m);
        var b = new Basis(BuildingVisuals.Q(q));
        Assert.True(t.Basis.IsEqualApprox(b), $"{t.Basis} vs {b}");
        Assert.Equal(new Vector3(1, 2, 3), t.Origin);
        // a row vector times the matrix is the transform applied to the column vector
        var v = new System.Numerics.Vector3(0.7f, -1.1f, 2.3f);
        var row = System.Numerics.Vector3.Transform(v, m);
        Assert.True((t * new Vector3(v.X, v.Y, v.Z)).IsEqualApprox(new Vector3(row.X, row.Y, row.Z)));
    }
}
