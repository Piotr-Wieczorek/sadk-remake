using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Settings;
using Sadk.Tests.Mods;

namespace Sadk.Tests.Settings;

/// <summary>
/// What <c>settings.xml</c> keeps (docs/remake/mod-api.md M10, the maintainer's decision of 2026-12-21): the settings the
/// player chose, an explicit choice equal to today's default included, and no untouched one, so a default a later version
/// changes reaches it; a file of before, which wrote every value, keeps all as chosen. A mod's own settings section is kept under
/// its <c>&lt;Mod id&gt;</c> by a key of its owner's, placed in the options where it declares, read again when its mod loads
/// again or the game starts again, and kept in the file while the mod is not loaded.
/// </summary>
public sealed class SettingsChoiceTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "sadk-settings-choice-" + Guid.NewGuid().ToString("N"));

    public SettingsChoiceTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    string FilePath => Path.Combine(dir, GameFolderSettings.FileName);

    XElement Saved(string element) => XDocument.Load(FilePath).Root!.Element(element)!;

    // a section of this version, and the same section as a later version declares it: other defaults, the same places
    [SettingsSection("Look", "!test.look")]
    sealed class Look : SettingsSection
    {
        [Setting("level", Min = 0, Max = 9)] public int Level { get; set; } = 3;
        [Setting("Detail", "far")] public bool Far { get; set; } = true;
        [Setting("Detail", "scale", Min = 0, Max = 4)] public float Scale { get; set; } = 1;
    }

    [SettingsSection("Look", "!test.look")]
    sealed class LaterLook : SettingsSection
    {
        [Setting("level", Min = 0, Max = 9)] public int Level { get; set; } = 5;
        [Setting("Detail", "far")] public bool Far { get; set; }
        [Setting("Detail", "scale", Min = 0, Max = 4)] public float Scale { get; set; } = 2;
    }

    static SettingInfo Of<T>(string property) where T : SettingsSection => SettingsSchema.Of<T>().Find(property)!;

    [Fact]
    public void AnUntouchedSettingFollowsAChangedDefaultAndAChosenOneStays()
    {
        var file = GameFolderSettings.Load(dir);
        var look = new Look();
        file.Bind(look);
        // the player chooses the level as it is today (3), and the far detail; the scale stays untouched
        Of<Look>(nameof(Look.Level)).Set(look, 3);
        Of<Look>(nameof(Look.Far)).Set(look, false);
        Assert.True(file.TrySave());
        var saved = Saved("Look");
        Assert.Equal("3", (string?)saved.Attribute("level"));
        Assert.Equal("false", (string?)saved.Element("Detail")!.Attribute("far"));
        Assert.Null(saved.Element("Detail")!.Attribute("scale"));

        // a later version with other defaults: the chosen level and far detail stay, the scale follows the new default
        var later = new LaterLook();
        GameFolderSettings.Load(dir).Bind(later);
        Assert.Equal(3, later.Level);
        Assert.False(later.Far);
        Assert.Equal(2f, later.Scale);
        Assert.True(later.IsChosen(nameof(LaterLook.Level)));
        Assert.False(later.IsChosen(nameof(LaterLook.Scale)));
    }

    [Fact]
    public void AFileThatHoldsEveryValueKeepsThemAllAsChosen()
    {
        // a file of 0.3, which wrote every setting at its value: which the player chose cannot be told
        File.WriteAllText(FilePath, """<Settings><Look level="3"><Detail far="true" scale="1"/></Look></Settings>""");
        var file = GameFolderSettings.Load(dir);
        var later = new LaterLook();
        file.Bind(later);
        Assert.Empty(file.Problems);
        Assert.Equal((3, true, 1f), (later.Level, later.Far, later.Scale));
        Assert.All(SettingsSchema.Of<LaterLook>().Settings, s => Assert.True(later.IsChosen(s.Name)));
        Assert.True(file.TrySave());
        Assert.Equal("""<Look level="3"><Detail far="true" scale="1" /></Look>""", Saved("Look").ToString(SaveOptions.DisableFormatting));
    }

    [Fact]
    public void ClosingWithoutAChoiceStoresNothingAndAChangeByCodeIsAChoice()
    {
        var file = GameFolderSettings.Load(dir);
        var look = new Look();
        file.Bind(look);
        // the options opened and closed (Esc): the game writes the file, the section's element holds no setting
        Assert.True(file.TrySave());
        Assert.False(Saved("Look").HasAttributes);
        Assert.False(Saved("Look").HasElements);
        Assert.True(GameFolderSettings.Load(dir).Holds(typeof(Look)));
        // code sets a property away from its default (the window's size as the window is dragged): chosen when written; set back
        // to the default by code before a write, it was never written and stays untouched
        look.Level = 7;
        look.Scale = 3;
        look.Scale = 1;
        Assert.True(file.TrySave());
        Assert.Equal("7", (string?)Saved("Look").Attribute("level"));
        Assert.Null(Saved("Look").Element("Detail"));
        Assert.True(look.IsChosen(nameof(Look.Level)));
        Assert.False(look.IsChosen(nameof(Look.Scale)));
        // a property set by code on a player's choice, marked so (the window's size from a list): kept at its default too
        look.Far = true;
        look.Choose(nameof(Look.Far));
        Assert.True(file.TrySave());
        Assert.Equal("true", (string?)Saved("Look").Element("Detail")!.Attribute("far"));
    }

    [Fact]
    public void PuttingASettingBackTakesItOutOfTheFile()
    {
        File.WriteAllText(FilePath, """<Settings><Look level="8" future="1"><Detail far="false" scale="2" other="x"/></Look></Settings>""");
        var file = GameFolderSettings.Load(dir);
        var look = new Look();
        file.Bind(look);
        // one setting put back (the engine screen's Defaults): its attribute goes, the unknown attributes stay
        Of<Look>(nameof(Look.Level)).Reset(look);
        Assert.Equal(3, look.Level);
        Assert.True(file.TrySave());
        var saved = Saved("Look");
        Assert.Null(saved.Attribute("level"));
        Assert.Equal("1", (string?)saved.Attribute("future"));
        Assert.Equal("2", (string?)saved.Element("Detail")!.Attribute("scale"));
        // every setting put back: the child element keeps what this version does not know, and only that
        SettingsSchema.Of<Look>().Reset(look);
        Assert.True(file.TrySave());
        saved = Saved("Look");
        Assert.Equal("""<Look future="1"><Detail other="x" /></Look>""", saved.ToString(SaveOptions.DisableFormatting));
        Assert.All(SettingsSchema.Of<Look>().Settings, s => Assert.False(look.IsChosen(s.Name)));
    }

    [Fact]
    public void AWrongValueRunsAtItsDefaultAndLeavesTheFileAtTheNextSave()
    {
        File.WriteAllText(FilePath, """<Settings><Look level="12"><Detail far="maybe" scale="2"/></Look></Settings>""");
        var file = GameFolderSettings.Load(dir);
        var look = new Look();
        file.Bind(look);
        Assert.Equal(2, file.Problems.Count);
        Assert.Equal((3, true, 2f), (look.Level, look.Far, look.Scale));
        Assert.False(look.IsChosen(nameof(Look.Level)));
        Assert.False(look.IsChosen(nameof(Look.Far)));
        Assert.True(file.TrySave());
        // reported once: the next start reads a file without them, the right value kept
        Assert.Equal("""<Look><Detail scale="2" /></Look>""", Saved("Look").ToString(SaveOptions.DisableFormatting));
        var again = GameFolderSettings.Load(dir);
        again.Bind(new Look());
        Assert.Empty(again.Problems);
    }

    [Fact]
    public void OnlyTheBindingsThePlayerChoseAreKept()
    {
        var file = GameFolderSettings.Load(dir);
        var input = new InputSettings();
        file.Bind(input);
        // two actions at their declarations' defaults, one rebound, one rebound to what its default is
        input.SetDefault("engine.camera.forward", new[] { InputBinding.OfKey(Godot.Key.W) });
        input.SetDefault("engine.camera.back", new[] { InputBinding.OfKey(Godot.Key.S) });
        input.Set("engine.camera.left", new[] { InputBinding.OfKey(Godot.Key.Q) });
        input.Set("engine.camera.right", new[] { InputBinding.OfKey(Godot.Key.D) });
        Assert.True(file.TrySave());
        Assert.Equal(new[] { "engine.camera.left", "engine.camera.right" },
            Saved("Input").Elements("Action").Select(a => (string?)a.Attribute("name")));
        // the next start reads the rebound ones as the player's; an action put back to its defaults leaves the file
        var again = GameFolderSettings.Load(dir);
        var read = new InputSettings();
        again.Bind(read);
        Assert.True(read.IsBound("engine.camera.left"));
        Assert.Null(read.Of("engine.camera.forward"));
        read.SetDefault("engine.camera.left", new[] { InputBinding.OfKey(Godot.Key.A) });
        Assert.True(again.TrySave());
        Assert.Equal(new[] { "engine.camera.right" }, Saved("Input").Elements("Action").Select(a => (string?)a.Attribute("name")));
    }

    // ── a mod's own sections ──

    sealed class OwnerA
    {
        [SettingsSection("Mist", "!a.mist", Tab = "graphics")]
        public sealed class MistSettings : SettingsSection
        {
            [Setting("density", Min = 0, Max = 1)] public float Density { get; set; } = 0.5f;
        }
    }

    sealed class OwnerB
    {
        [SettingsSection("Mist", "!b.mist")]
        public sealed class MistSettings : SettingsSection
        {
            [Setting("density", Min = 0, Max = 1)] public float Density { get; set; } = 0.5f;
            [Setting("colour")] public string Colour { get; set; } = "grey";
        }
    }

    [Fact]
    public void TwoOwnersSectionsOfOneNameHaveKeysPlacesAndElementsOfTheirOwn()
    {
        var sections = new SettingsSections();
        var file = GameFolderSettings.Load(dir);
        int changes = 0;
        file.Follow(sections, () => changes++);
        var a = sections.Register(new OwnerA.MistSettings(), "a");
        var b = sections.Register(new OwnerB.MistSettings(), "b");
        Assert.Equal(("a/Mist", "b/Mist"), (a.Key, b.Key));
        Assert.Equal("MistSettings", a.Name);
        Assert.Equal(a.Name, b.Name);
        Assert.Equal(("seca_Mist_", "secb_Mist_"), (a.ControlPrefix, b.ControlPrefix));
        Assert.Equal("a/Mist.Density", a.Item(nameof(OwnerA.MistSettings.Density)));
        Assert.Same(b, sections.SettingOf("b/Mist.Density")!.Value.Section);
        Assert.Null(sections.SettingOf("MistSettings.Density"));
        // a section's descriptor is its owner's, by its item: a preference of the player's, never a match's value
        var d = b.Descriptor(b.Schema.Find(nameof(OwnerB.MistSettings.Colour))!);
        Assert.Equal(("b", "b/Mist.Colour", SettingScope.User), (d.Owner, d.Name, d.Scope));
        // a second section of an owner's key, or of a type registered already, is refused
        Assert.Throws<InvalidOperationException>(() => sections.Register(new OwnerB.MistSettings(), "c"));

        // the options: a's on the tab it names, b's on a tab of its own (none named), each with all its settings
        var options = new OptionsRegistry();
        options.AddTab("graphics", "!engine.options.tab.graphics");
        options.AddSections(sections.Entries, id => $"Mod {id}");
        Assert.Equal(new[] { ("a/Mist", "graphics", "!a.mist"), ("b/Mist", "b", "!b.mist") },
            options.Sections.Select(s => (s.Id, s.Tab, s.TitleKey)));
        Assert.Equal(new[] { "b/Mist.Density", "b/Mist.Colour" }, options.Sections[1].Items);
        Assert.Equal("Mod b", options.Tab("b")!.TitleKey);

        // each kept under its owner
        b.Schema.Find(nameof(OwnerB.MistSettings.Density))!.Set(b.Section, 0.25f);
        a.Section.NotifyChanged();
        Assert.Equal(1, changes);
        Assert.True(file.TrySave());
        var root = XDocument.Load(FilePath).Root!;
        Assert.Equal(new[] { "a", "b" }, root.Elements("Mod").Select(m => (string?)m.Attribute("id")));
        Assert.False(root.Elements("Mod").Single(m => (string?)m.Attribute("id") == "a").Element("Mist")!.HasAttributes);
        Assert.Equal("0.25", (string?)root.Elements("Mod").Single(m => (string?)m.Attribute("id") == "b").Element("Mist")!.Attribute("density"));
        Assert.Null(root.Element("Mist"));
    }

    // a mod of the test, compiled from source: it registers a settings section of its own, of the element Mist
    static string MistMod(string ns, string tab) => $$"""
        using Sadk.Engine.Mods;
        using Sadk.Engine.Settings;

        namespace {{ns}};

        [SettingsSection("Mist", "!{{ns}}.mist", Tab = "{{tab}}")]
        public sealed class MistSettings : SettingsSection
        {
            [Setting("density", Min = 0, Max = 1)] public float Density { get; set; } = 0.5f;
        }

        public sealed class Entry : IMod
        {
            public void OnLoad(ModContext ctx) => ctx.AddSettingsSection(new MistSettings());

            public void OnReady(ModContext ctx) { }
        }
        """;

    [Fact]
    public void AModsSectionGoesWithItsModAndComesBackWithItsValues()
    {
        using var kit = new ModTestKit();
        foreach (var (id, ns) in new[] { ("alpha", "Alpha"), ("beta", "Beta") })
        {
            var mod = kit.Mod(id, extra: "<Assemblies><SimulationSources>src/</SimulationSources></Assemblies>");
            kit.File(mod, "src/Entry.cs", MistMod(ns, "graphics"));
        }
        var sections = new SettingsSections();
        var file = GameFolderSettings.Load(dir);
        file.Follow(sections);
        ModHost Host(SettingsSections into) => new()
        {
            Vfs = new VirtualFileSystem(), AssetLoaders = new AssetLoaders(), Log = line => { lock (kit.Log) kit.Log.Add(line); },
            Sources = new SourceCompiler(Path.Combine(kit.Root, "cache")), SettingsSections = into,
        };
        IReadOnlyList<ModSource> Order(params string[] ids)
        {
            var (order, errors) = LoadOrder.Resolve(kit.Catalog(), ids);
            Assert.Empty(errors);
            return order;
        }

        // both loaded: each registers its section, the player chooses alpha's density
        var set = ModSet.Load(Host(sections), Order("alpha", "beta"));
        Assert.Equal(new[] { "alpha/Mist", "beta/Mist" }, sections.Entries.Select(e => e.Key));
        Choose(sections, "alpha/Mist", 0.75f);
        Assert.True(file.TrySave());
        // disabled: the sections go with their mods, the file holds no object of theirs (the set unloads clean) and keeps the values
        Assert.True(set.Unload().Clean);
        Assert.Empty(sections.Entries);
        Assert.True(file.TrySave());
        Assert.Equal("0.75", MistDensity("alpha"));

        // alpha enabled again: its new section reads the kept value as the player's choice; beta's element stays while beta is away
        set = ModSet.Load(Host(sections), Order("alpha"));
        Assert.Equal((0.75f, true), Read(sections, "alpha/Mist"));
        Assert.True(file.TrySave());
        Assert.True(set.Unload().Clean);
        Assert.NotNull(XDocument.Load(FilePath).Root!.Elements("Mod").SingleOrDefault(m => (string?)m.Attribute("id") == "beta"));

        // the next start: a new file object over the same file finds the value when the mod loads
        var restarted = GameFolderSettings.Load(dir);
        var after = new SettingsSections();
        restarted.Follow(after);
        set = ModSet.Load(Host(after), Order("alpha", "beta"));
        try
        {
            Assert.Equal((0.75f, true), Read(after, "alpha/Mist"));
            Assert.Equal((0.5f, false), Read(after, "beta/Mist"));
        }
        finally { Assert.True(set.Unload().Clean); }
    }

    // in frames of their own: no local of the test may hold a mod's object when its set is unloaded
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Choose(SettingsSections sections, string key, float density)
    {
        var e = sections.Named(key)!;
        e.Schema.Find("Density")!.Set(e.Section, density);
        e.Section.NotifyChanged();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (float, bool) Read(SettingsSections sections, string key)
    {
        var e = sections.Named(key)!;
        return ((float)e.Schema.Find("Density")!.Get(e.Section), e.Section.IsChosen("Density"));
    }

    string? MistDensity(string mod) =>
        (string?)XDocument.Load(FilePath).Root!.Elements("Mod").Single(m => (string?)m.Attribute("id") == mod).Element("Mist")!.Attribute("density");
}
