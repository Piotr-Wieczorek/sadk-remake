using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Core.Game.Rendering.FreeGame;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Engine.Simulation;
using Sadk.Tests.Mods;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Ui;

/// <summary>
/// The match set-ups' slot column (docs/remake/mods.md §6.2, the slot scope; <see cref="SlotColumn"/>), through the slot column
/// test mod (<c>tests/TestMods/SlotColumnMod</c>): its listed slot settings in their order, each a control of its kind in the row
/// template of a copy of the layout, its unlisted one left out, its own control kind tried before the base kinds and gone with the
/// mod, which unloads clean; a set without slot settings leaves the layouts as they are; the host takes a sent value only as a
/// declaration accepts it; a free-game row's value goes with the row to its start position and into the match's slot list. The
/// controls are Godot nodes, which the Godot runs build and bind (docs/development.md "--script").
/// </summary>
public sealed class SlotColumnTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    const string Id = "slotcolumnmod";

    static XDocument Layout() => XDocument.Parse("""
        <menufreegame>
          <SlotSettingsTemplate spacing="19"><deployment alignx="center" aligny="top" offset="0 41" size="106 57" /></SlotSettingsTemplate>
          <PlayerSetupTemplate template="containerBlack"><PlayerType controltype="comboboxnew" /></PlayerSetupTemplate>
        </menufreegame>
        """);

    [Fact]
    public void AModsListedSlotSettingsStandInEveryRowAndGoWithTheMod()
    {
        var dir = kit.Mod(Id, extra: "<Assemblies><Client>bin/SlotColumnMod.dll</Client></Assemblies>");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "testmods", "SlotColumnMod", "bin", "SlotColumnMod.dll"), Path.Combine(dir, "bin", "SlotColumnMod.dll"));
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        var set = Load(scope);
        Column(set.Settings);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        // without the mod its kind is gone: a list setting is the base list's again
        Assert.Empty(scope.Get(SlotControlKinds.Registry).Entries);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Load(RegistrySet scope)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { Id });
        Assert.Empty(errors);
        var set = ModSet.Load(new ModHost { Vfs = new VirtualFileSystem(), AssetLoaders = new AssetLoaders(), Log = kit.Log.Add, LoadClientCode = true, Registries = scope }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        Assert.Equal(Id, scope.Get(SlotControlKinds.Registry).Find("slotcolumnmod.stance")!.Owner);
        return set;
    }

    // the mod's column, in a frame of its own so that nothing of the mod stays referenced by the test's
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Column(ModSettings settings)
    {
        Assert.True(settings.IsListed("slotcolumnmod.handicap"));
        Assert.False(settings.IsListed("slotcolumnmod.note"));
        Assert.False(settings.IsListed("slotcolumnmod.nothing"));
        var column = new SlotColumn(settings, _ => false);
        // the listed ones in the mod's order, the unlisted note left out
        Assert.Equal(["slotcolumnmod.handicap", "slotcolumnmod.stance", "slotcolumnmod.motto"], column.Items.Select(i => i.Descriptor.Name));
        Assert.Equal(["Production in percent", "Stance", "Motto"], column.Items.Select(i => i.Label));
        var layout = Layout();
        var built = column.Into(layout)!;
        Assert.NotSame(layout, built);
        Assert.Null(layout.Root!.Element(SlotColumn.RowTemplate)!.Element(SlotColumn.ContainerName));
        var container = built.Root!.Element(SlotColumn.RowTemplate)!.Element(SlotColumn.ContainerName)!;
        Assert.Equal(SlotColumn.Template, (string?)container.Attribute("template"));
        var controls = container.Elements().ToList();
        Assert.Equal(["slotslotcolumnmod_handicap", "slotslotcolumnmod_stance", "slotslotcolumnmod_motto"], controls.Select(e => e.Name.LocalName));
        // one under the other in the template's spacing
        Assert.Equal(["0 0", "0 19", "0 38"], controls.Select(e => (string?)e.Element("deployment")!.Attribute("offset")));
        // the range as a combo of its steps (the ends and the default among them), the stance by the mod's kind, the motto an edit
        Assert.Equal(("comboboxnew", SlotColumnPlace.ComboTemplate), ((string?)controls[0].Attribute("controltype"), (string?)controls[0].Attribute("template")));
        Assert.Equal("25", (string?)controls[0].Attribute("string0"));
        Assert.Contains(controls[0].Attributes(), a => a.Name.LocalName.StartsWith("string") && a.Value == "100");
        Assert.Equal(["Def", "Bal", "Agg"], new[] { 0, 1, 2 }.Select(i => (string?)controls[1].Attribute($"string{i}")));
        Assert.Equal(("editex", SlotColumnPlace.EditTemplate), ((string?)controls[2].Attribute("controltype"), (string?)controls[2].Attribute("template")));
        // the host takes what a declaration accepts
        var accepts = SlotColumn.Accepts(settings);
        Assert.True(accepts("slotcolumnmod.handicap", "150"));
        Assert.False(accepts("slotcolumnmod.handicap", "300"));
        Assert.False(accepts("slotcolumnmod.handicap", "many"));
        Assert.True(accepts("slotcolumnmod.stance", "aggressive"));
        Assert.False(accepts("slotcolumnmod.stance", "sleepy"));
        Assert.False(accepts("slotcolumnmod.unknown", "1"));
    }

    [Fact]
    public void ASetWithoutSlotSettingsLeavesTheLayoutsAsTheyAre()
    {
        var settings = new ModSettings();
        settings.Int("x.level", 1, 0, 3, SettingScope.Match);
        var column = new SlotColumn(settings, _ => false);
        Assert.False(column.Any);
        var layout = Layout();
        Assert.Same(layout, column.Into(layout));
        Assert.Null(column.Into(null));
    }

    [Fact]
    public void TheBaseKindsShowASwitchAListARangeAndAText()
    {
        var settings = new ModSettings();
        settings.DeclareMod("t", new[] { typeof(Kinds) });
        var column = new SlotColumn(settings, key => key == "!t.flag");
        Assert.Equal("!t.flag", column.Items.Single(i => i.Descriptor.Name == "t.flag").Label);
        var built = column.Into(Layout())!.Root!.Element(SlotColumn.RowTemplate)!.Element(SlotColumn.ContainerName)!.Elements().ToList();
        string Of(string name) => (string?)built.Single(e => e.Name.LocalName == "slott_" + name).Attribute("controltype") ?? "";
        Assert.Equal("comboboxnew", Of("flag"));
        Assert.Equal("comboboxnew", Of("pick"));
        Assert.Equal("comboboxnew", Of("share"));
        Assert.Equal("editex", Of("name"));
        // four controls: the fourth stands below the original row's room, in the same step
        Assert.Equal("0 57", (string?)built[3].Element("deployment")!.Attribute("offset"));
        // the switch offers off and on
        Assert.Equal(["!Off", "!On"], new[] { 0, 1 }.Select(i => (string?)built.Single(e => e.Name.LocalName == "slott_flag").Attribute($"string{i}")));
    }

    sealed class Kinds
    {
        [SlotSetting("flag", Default = false)]
        public IReadOnlyList<bool> Flag { get; set; } = [];

        [SlotSetting("pick", Default = "a", Choices = new[] { "a", "b" })]
        public IReadOnlyList<string> Pick { get; set; } = [];

        [SlotSetting("share", Default = 0.5, Min = 0.0, Max = 1.0)]
        public IReadOnlyList<double> Share { get; set; } = [];

        [SlotSetting("name", Default = "")]
        public IReadOnlyList<string> Name { get; set; } = [];
    }

    /// <summary>
    /// A range's steps: the declaration's offered numbers, else a nice step that makes at most 16, the ends and the default
    /// always among them.
    /// </summary>
    [Fact]
    public void ARangesStepsAreNiceAndHoldItsEndsAndDefault()
    {
        var handicap = new SettingDescriptor("m", "m.h", SettingScope.Slot, 100, "", null, 25, 200);
        var steps = SlotControlKinds.Steps(handicap);
        Assert.Equal(25, steps[0]);
        Assert.Equal(200, steps[^1]);
        Assert.Contains(100.0, steps);
        Assert.True(steps.Count <= 18, $"{steps.Count} steps");
        Assert.Equal([25.0, 40, 60, 80, 100, 120, 140, 160, 180, 200], steps);
        var share = new SettingDescriptor("m", "m.s", SettingScope.Slot, 0.3, "", null, 0, 1);
        Assert.Equal([0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1], SlotControlKinds.Steps(share));
        var small = new SettingDescriptor("m", "m.n", SettingScope.Slot, 2, "", null, 1, 5);
        Assert.Equal([1.0, 2, 3, 4, 5], SlotControlKinds.Steps(small));
        var offered = new SettingDescriptor("m", "m.o", SettingScope.Slot, 3, "", null, 1, 9) { Offered = [1, 3, 9] };
        Assert.Equal([1.0, 3, 9], SlotControlKinds.Steps(offered));
    }

    /// <summary>
    /// A free-game row's value goes with the row to its start position and into <c>core.game.match</c>'s slot list; the default
    /// leaves the slot without one, so a set-up of the defaults keeps its bytes.
    /// </summary>
    [Fact]
    public void AFreeGameRowsValueGoesWithTheRow()
    {
        if (!MatchKit.Available) return;
        var setup = new FreeGameSetup(MatchKit.Registry);
        var map = MatchKit.Map("MP_4P_icicles");
        setup.SetMap(map.Ref.Path, map.Map);
        string before = setup.SlotSpec(activeOnly: true);
        // the last row on the first start position (written after row 0's, as StartFreeGame S 005e7350 writes them in order)
        setup.SetType(3, 1);
        setup.SetValue(3, "m.handicap", "150");
        setup.CycleStart(3);
        int at = setup.StartOf(3);
        Assert.Equal(0, at);
        Assert.Equal("150", setup.Slots(activeOnly: true)[at].Values["m.handicap"]);
        Assert.Contains(";m.handicap=150", setup.SlotSpec(activeOnly: true));
        Assert.Equal("150", MatchSetups.ParseSlots(setup.SlotSpec(activeOnly: true), MatchKit.Registry, MatchSetup.DefaultSlots)[at].Values["m.handicap"]);
        setup.SetValue(3, "m.handicap", null);
        Assert.Empty(setup.Slot(3).Values);
        Assert.DoesNotContain(";m.handicap", setup.SlotSpec(activeOnly: true));
        Assert.NotEqual(before, setup.SlotSpec(activeOnly: true));
    }
}
