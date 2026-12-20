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

    /// <summary>
    /// core.game's AI profile per slot (<c>core.game.aiProfile</c>): a list of its default (the level's profile) and every AI
    /// profile the data offers, by their titles (a level's text, else the profile's name), in a computer's row alone; the host
    /// takes none from a player, whose own slot is a human's.
    /// </summary>
    [Fact]
    public void TheBaseGamesProfileListsTheDatasProfilesInAComputersRow()
    {
        if (!MatchKit.Available) return;
        var settings = new ModSettings();
        settings.DeclareMod("core.game", new[] { typeof(Core.Game.PlayerTable).Assembly });
        var column = new SlotColumn(settings, key => key is "!core.game.aiProfile" or "!core.game.aiProfile.default", MatchKit.Registry);
        var item = column.Items.Single(i => i.Descriptor.Name == "core.game.aiProfile");
        Assert.Equal("!core.game.aiProfile", item.Label);
        Assert.False(item.FreeText);
        var expected = new[] { ("", "!core.game.aiProfile.default") }
            .Concat(MatchKit.Registry.Entries(Sadk.Engine.Content.BaseKinds.AiProfile).Select(e => (e.Key, ((Sadk.Engine.Content.AiProfileDef)e.Definition) is { LevelText.Length: > 0 } p ? p.LevelText : ((Sadk.Engine.Content.AiProfileDef)e.Definition).Name)));
        Assert.Equal(expected, item.Choices!.Select(c => ((string)c.Value, c.Text)));
        Assert.Contains(("ai_strong", "!CPU Hard"), item.Choices!.Select(c => ((string)c.Value, c.Text)));
        Assert.Contains(("ai_c5_pirates", "Pirates"), item.Choices!.Select(c => ((string)c.Value, c.Text)));
        var built = column.Into(Layout())!.Root!.Element(SlotColumn.RowTemplate)!.Element(SlotColumn.ContainerName)!.Elements().ToList();
        Assert.Equal("comboboxnew", (string?)built.Single(e => e.Name.LocalName == "slotcore_game_aiProfile").Attribute("controltype"));
        Assert.True(SlotColumn.Shows(item.Descriptor, computer: true));
        Assert.False(SlotColumn.Shows(item.Descriptor, computer: false));
        Assert.False(SlotColumn.Accepts(settings, MatchKit.Registry)("core.game.aiProfile", "ai_strong"));
        // without a registry it is a free text, and the world's check refuses a key no profile has
        Assert.True(new SlotColumn(settings, _ => false).Items.Single(i => i.Descriptor.Name == "core.game.aiProfile").FreeText);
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
        // four controls, a step apart, and for a row that shows more than the column's three places the opener of the rest and
        // its panel (SlotColumnRow places them: the opener in the third place, the third and fourth control in the panel)
        Assert.Equal("0 57", (string?)built[3].Element("deployment")!.Attribute("offset"));
        Assert.Equal(["PictureButton", "Picture"], built.Skip(4).Select(e => (string?)e.Attribute("controltype")));
        Assert.Equal([SlotColumn.MoreName, SlotColumn.PanelName], built.Skip(4).Select(e => e.Name.LocalName));
        Assert.Equal(SlotColumnPlace.MoreTemplate, (string?)built[4].Attribute("template"));
        Assert.Equal(3, SlotColumn.Places(57, 19));
        Assert.Equal(2, SlotColumn.InColumn(4, 3, canOpen: true));
        Assert.Equal(3, SlotColumn.InColumn(3, 3, canOpen: true));
        Assert.Equal(4, SlotColumn.InColumn(4, 3, canOpen: false));
        // three settings fit: no opener
        var three = new ModSettings();
        three.DeclareMod("t", new[] { typeof(Three) });
        var fitting = new SlotColumn(three, _ => false).Into(Layout())!.Root!.Element(SlotColumn.RowTemplate)!.Element(SlotColumn.ContainerName)!;
        Assert.Equal(3, fitting.Elements().Count());
        // the switch offers off and on
        Assert.Equal(["!Off", "!On"], new[] { 0, 1 }.Select(i => (string?)built.Single(e => e.Name.LocalName == "slott_flag").Attribute($"string{i}")));
    }

    sealed class Three
    {
        [SlotSetting("a", Default = false)] public IReadOnlyList<bool> A { get; set; } = [];
        [SlotSetting("b", Default = false)] public IReadOnlyList<bool> B { get; set; } = [];
        [SlotSetting("c", Default = false)] public IReadOnlyList<bool> C { get; set; } = [];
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

    /// <summary>
    /// A computer's setting goes with the computer (<c>FreeGameSetup.SlotSetting</c>, <see cref="MatchSlot.Applicable"/>): a row
    /// whose computer had a chosen profile and that turns human or closed holds no value, back to a computer it shows the default,
    /// and the start's set-up and the match's identity are the plain ones byte for byte.
    /// </summary>
    [Fact]
    public void AComputersValueGoesWhenItsRowStopsBeingAComputers()
    {
        if (!MatchKit.Available) return;
        const string profile = "core.game.aiProfile";
        var declared = new ModSettings();
        declared.DeclareMod("core.game", new[] { typeof(Core.Game.PlayerTable).Assembly });
        var setup = new FreeGameSetup(MatchKit.Registry) { SlotSetting = declared.Find };
        var map = MatchKit.Map("MP_4P_icicles");
        setup.SetMap(map.Ref.Path, map.Map);
        MatchSetup Built() => new() { Map = map.Ref, Slots = setup.Slots(activeOnly: true) };
        var plain = Built();
        int level = setup.TypeEntry(1);
        Assert.Equal(SlotKind.Computer, setup.Slot(1).Kind);
        // row 0 a computer this machine watches, with a profile; row 1's computer with one
        setup.SetType(0, 1);
        setup.SetValue(0, profile, "ai_strong");
        setup.SetValue(1, profile, "ai_c5_pirates");
        Assert.Equal("ai_strong", Built().Slots[0].Values[profile]);
        // the player's row again, row 1 closed: no value; row 1 a computer again: the default
        setup.SetType(0, 0);
        setup.SetType(1, 0);
        Assert.Empty(setup.Slot(0).Values);
        Assert.Empty(setup.Slot(1).Values);
        setup.SetType(1, level);
        Assert.Empty(setup.Slot(1).Values);
        var after = Built();
        Assert.Equal(Bytes(plain.Write), Bytes(after.Write));
        var catalog = MatchKit.Catalog();
        Assert.Equal(Bytes(MatchKit.Build(map, plain, catalog).Identity.Write), Bytes(MatchKit.Build(map, after, catalog).Identity.Write));
        // a value whose setting is no computer's alone (here one this set does not declare) stays with the row
        setup.SetValue(1, "m.handicap", "150");
        setup.SetType(1, 0);
        Assert.Equal("150", setup.Slot(1).Values["m.handicap"]);
    }

    static byte[] Bytes(Action<SimBinaryWriter> write)
    {
        var w = new SimBinaryWriter();
        write(w);
        return w.ToArray();
    }
}
