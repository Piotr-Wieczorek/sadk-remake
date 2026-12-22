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

    [Fact]
    public void AConstructionStepsStateKeepsTheHealthFlagAndShotOfTheOneBefore()
    {
        var before = BuildingState.Placed with { Health = 0.4f, CatapultFiring = true, Selected = true };
        foreach (var (a, b) in new[] { (1f, 1f), (0.25f, 0f), (1e-8f, 0f), (0f, 0f), (-0.01f, 0f) })
        {
            var expected = BuildingState.FromRemaining(a, b) with
            {
                Health = before.Health, Flag = before.Flag, CatapultFiring = before.CatapultFiring,
            };
            Assert.Equal(expected, BuildingState.FromRemaining(a, b, before));
        }
    }

    [Theory]
    [InlineData(true, 0, 0, false, 0, 1, 0)]
    [InlineData(true, 3, 0, true, 2, 4, 2)]
    [InlineData(true, 3, 1, true, -1, 15, 0)]
    [InlineData(true, 14, 1, false, 1, 22, 0)]     // soldiers capped at 10
    [InlineData(false, 5, 1, true, 1, 0, 1)]
    [InlineData(true, 3, 7, true, 0, 4, 0)]        // a kind without a flag of its own: the default kind's (0)
    public void TheFlagsMeshAndTextureFollowItsState(bool active, int soldiers, int kind, bool military, int zone, int mesh, int texture)
    {
        var flag = new MilitaryFlagState(active, soldiers, kind, military, zone);
        Assert.Equal(mesh, BuildingRules.FlagMesh(flag, TestPaths.BaseBuildingLooks));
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
    public void AClipIsEveryChildWithAFileByItsNameOnTheDoorOrTheWorkSlot()
    {
        // the original's three, a mod's own work clip with an event of its own kind, a door clip of a mod's by its slot, a clip
        // with an unknown slot; children without a file (Production, Sacrifice) are no clips
        var d = BuildingDescriptors.Parse(XDocument.Parse("""
            <Buildings>
              <Building name="Bavarian_Sawmill" mesh="a.KEX">
                <DoorOpen file="open.KEX"/>
                <DoorClose file="close.KEX"/>
                <Working file="work.KEX"><Sound start="4" name="sawmill blades"/></Working>
                <Celebrate file="celebrate.KEX"><Flash start="0.5" duration="1" colour="gold"/></Celebrate>
                <Knock file="knock.KEX" slot="door"/>
                <Spin file="spin.KEX" slot="sideways"/>
                <Sacrifice name="x"/>
                <Celebrate file="again.KEX"/>
              </Building>
            </Buildings>
            """));
        var saw = d.Find("Bavarian_Sawmill")!;
        Assert.Equal(new[] { "DoorOpen", "DoorClose", "Working", "Celebrate", "Knock", "Spin" }, saw.Clips.Keys);
        Assert.Equal(new[] { true, true, false, false, true, false }, saw.Clips.Values.Select(c => c.Door));
        Assert.Same(saw.Clips["Working"], saw.Working);
        Assert.Equal("celebrate.KEX", saw.Clip("Celebrate")!.File);           // the first of a name
        var flash = Assert.Single(saw.Clip("Celebrate")!.Events);
        Assert.Equal(("Flash", 0.5f, 1f), (flash.Kind, flash.Start, flash.Duration));
        Assert.Equal("gold", flash.Attributes["colour"]);
        Assert.Contains(d.Problems, p => p.Contains("<Spin slot=\"sideways\">", StringComparison.Ordinal));
        Assert.Contains(d.Problems, p => p.Contains("<Celebrate> twice", StringComparison.Ordinal));
        Assert.Null(saw.Clip("Sacrifice"));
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
        foreach (var path in new[] { looks.HouseShader, looks.CutShader, looks.FrameShader, looks.FlagShader })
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
