using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// The mods and the code a map package brings (docs/remake/map-editor.md §6.1, §6.3): read from the package, loaded for the map
/// alone, taken away after it, and the question before its code runs.
/// </summary>
[Collection("harmony")]
public sealed class MapModTests : IDisposable
{
    const string MapPath = "maps/valley.sadkmap";

    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    string Maps => Path.Combine(kit.Root, "assets", "maps");

    static string Manifest(string id, string version = "1.0.0", string extra = "") =>
        $"<Mod id=\"{id}\" version=\"{version}\"><Title>The {id}</Title>{extra}</Mod>";

    const string Source = "<Assemblies><SimulationSources>src/</SimulationSources></Assemblies>";

    static string Entry(string name) =>
        $"namespace {name};\npublic sealed class Entry : Sadk.Engine.Mods.IMod {{ public void OnLoad(Sadk.Engine.Mods.ModContext ctx) {{ }} }}\n";

    // a package without a map: the gate reads no world part
    void Map(string required, params (string Path, string Text)[] files)
    {
        Directory.CreateDirectory(Maps);
        using var zip = new ZipArchive(File.Create(Path.Combine(Maps, "valley.sadkmap")), ZipArchiveMode.Create);
        void Add(string path, byte[] bytes)
        {
            using var s = zip.CreateEntry(path).Open();
            s.Write(bytes);
        }
        Add("map.xml", Encoding.UTF8.GetBytes($"<Map name=\"valley\"><RequiredMods>{required}</RequiredMods></Map>"));
        foreach (var (path, text) in files) Add(path, Encoding.UTF8.GetBytes(text));
    }

    static byte[] Zip(params (string Path, string Text)[] files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, text) in files)
            {
                using var s = zip.CreateEntry(path).Open();
                s.Write(Encoding.UTF8.GetBytes(text));
            }
        return ms.ToArray();
    }

    VirtualFileSystem Files()
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("maps", Path.Combine(kit.Root, "assets")));
        return vfs;
    }

    ModHost Host(VirtualFileSystem vfs)
    {
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        return new ModHost { Vfs = vfs, AssetLoaders = loaders, Log = line => kit.Log.Add(line), Sources = new SourceCompiler(Path.Combine(kit.Root, "cache")) };
    }

    MapModSet SetFor(VirtualFileSystem vfs, bool withCode = true, params string[] enabled) =>
        MapModSet.For(MapBrings.Of(vfs, MapPath), kit.Catalog(), enabled, withCode);

    static List<string> OrderOf(MapModSet set)
    {
        var (order, errors) = LoadOrder.Resolve(set.Catalog, set.Enabled);
        Assert.Empty(errors);
        return order.Select(m => $"{m.Id} {m.Manifest.Version} {m.Origin}").ToList();
    }

    // ── What a map brings ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ThePackageNamesItsModsItsScriptsAndWhatItRequires()
    {
        Map("<Mod id=\"alchemy\" version=\"^1.0\"/><Mod id=\"well\" version=\"^2.0\" contentHash=\"ab\"/>",
            ("mods/well/mod.xml", Manifest("well", "2.1.0", Source)), ("mods/well/src/Entry.cs", Entry("Well")),
            ("mods/trees/mod.xml", Manifest("trees")), ("script/valley.lua", "x = 1"), ("script/Rules/Win.cs", "class Win { }"), ("script/Start.cs", "class Start { }"));
        var brings = MapBrings.Of(Files(), "valley");
        Assert.Empty(brings.Problems);
        Assert.Equal((MapPath, "valley"), (brings.Path, brings.Name));
        Assert.Equal(new[] { "trees False 1.0.0", "well True 2.1.0" }, brings.Mods.Select(m => $"{m.Source.Id} {m.Source.HasCode} {m.Source.Manifest.Version}"));
        // the range RequiredMods names for a carried mod says which installed versions do as well; without one only the same version does
        Assert.True(brings.Mods[1].Accepts.Contains(SemVer.Parse("2.5.0")));
        Assert.False(brings.Mods[0].Accepts.Contains(SemVer.Parse("1.0.1")));
        var required = Assert.Single(brings.Required);
        Assert.Equal(("alchemy", "^1.0", ""), (required.Id, required.Range.Text, required.ContentHash));
        Assert.Equal(new[] { "script/Rules/Win.cs", "script/Start.cs" }, brings.Scripts.Select(s => s.Name));
        Assert.Same(MapBrings.None, MapBrings.Of(Files(), "nowhere"));
    }

    [Fact]
    public void AModOfThePackageThatDoesNotReadIsAProblemOfTheMap()
    {
        Map("<Mod id=\"Not An Id\"/>", ("mods/broken/readme.txt", "no manifest here"));
        Assert.Equal(new[] { "map.xml: <RequiredMods> names \"Not An Id\", which is no mod id", $"{MapPath}/mods/broken: no mod.xml" },
            MapBrings.Of(Files(), MapPath).Problems.Select(p => p.Message));
    }

    // ── The set for a map ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A mod in the package loads after the player's mods, with its assets, its code and its place in the match set, and is gone
    /// after the unload, its code collected.
    /// </summary>
    [Fact]
    public void AMapsModLoadsAfterThePlayersAndLeavesWithTheMap()
    {
        kit.Mod("zebra");
        Map("", ("mods/alps/mod.xml", Manifest("alps", extra: Source)), ("mods/alps/src/Entry.cs", Entry("Alps")), ("mods/alps/assets/textures/snow.txt", "white"));
        var vfs = Files();
        for (int round = 0; round < 2; round++)
        {
            var set = SetFor(vfs, true, "zebra");
            Assert.Equal(new[] { "zebra 1.0.0 Player", "alps 1.0.0 Map" }, OrderOf(set));
            Assert.Equal("alps", Assert.Single(set.Code).Id);
            var loaded = LoadAndLook(vfs, set);
            var result = loaded.Unload();
            Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
            Assert.Null(vfs.Find("textures/snow.txt"));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadAndLook(VirtualFileSystem vfs, MapModSet set)
    {
        var loaded = ModSet.Load(Host(vfs), LoadOrder.Resolve(set.Catalog, set.Enabled).Order);
        Assert.Equal("white", Encoding.UTF8.GetString(vfs.ReadAllBytes(vfs.Find("textures/snow.txt")!)));
        Assert.Equal("alps.Entry", loaded.Mods[^1].Entries.Single().GetType().FullName, ignoreCase: true);
        Assert.Equal(new[] { ("alps", "1.0.0") }, loaded.MatchSet);
        return loaded;
    }

    [Fact]
    public void AZippedModLoadsAsAFolderDoes()
    {
        Directory.CreateDirectory(Maps);
        using (var zip = new ZipArchive(File.Create(Path.Combine(Maps, "valley.sadkmap")), ZipArchiveMode.Create))
        {
            using (var s = zip.CreateEntry("map.xml").Open()) s.Write("<Map name=\"valley\"/>"u8);
            using (var s = zip.CreateEntry("mods/alps.zip").Open()) s.Write(Zip(("mod.xml", Manifest("alps")), ("assets/textures/snow.txt", "white")));
        }
        var vfs = Files();
        var set = ModSet.Load(Host(vfs), LoadOrder.Resolve(SetFor(vfs).Catalog, SetFor(vfs).Enabled).Order);
        Assert.NotNull(vfs.Find("textures/snow.txt"));
        Assert.True(set.Unload().Clean);
    }

    [Fact]
    public void AnInstalledModInTheMapsRangeIsUsedInsteadOfTheCopyAndAnotherVersionIsNot()
    {
        Map("<Mod id=\"well\" version=\"^2.0\"/>", ("mods/well/mod.xml", Manifest("well", "2.1.0", Source)), ("mods/well/src/Entry.cs", Entry("Well")));
        var dir = kit.Mod("well", "2.4.0");
        var own = SetFor(Files());
        Assert.Equal(new[] { "well 2.4.0 Player" }, OrderOf(own));   // switched on for the map
        Assert.Empty(own.Code);                                     // the player's own mod is nothing to ask about
        Assert.NotEqual("", own.Key);
        Assert.Equal("", SetFor(Files(), true, "well").Key);        // on already: nothing to add
        File.WriteAllText(Path.Combine(dir, "mod.xml"), Manifest("well", "1.9.0"));
        Assert.Equal(new[] { "well 2.1.0 Map" }, OrderOf(SetFor(Files(), true, "well")));
    }

    [Fact]
    public void ARequiredModIsSwitchedOnWithWhatItRequiresAndAMissingOneRefusesTheMap()
    {
        Map("<Mod id=\"alchemy\" version=\"^1.0\"/>");
        Assert.Equal("the map needs the mod \"alchemy\" (^1.0), which is not installed", Assert.Single(SetFor(Files()).Problems).Message);
        kit.Mod("herbs");
        var dir = kit.Mod("alchemy", "0.9.0", "<Dependencies><Requires id=\"herbs\"/></Dependencies>");
        Assert.Equal("the map needs the mod \"alchemy\" in version ^1.0; 0.9.0 is installed", Assert.Single(SetFor(Files()).Problems).Message);
        File.WriteAllText(Path.Combine(dir, "mod.xml"), Manifest("alchemy", "1.2.0", "<Dependencies><Requires id=\"herbs\"/></Dependencies>"));
        var set = SetFor(Files());
        Assert.Empty(set.Problems);
        Assert.Equal(new[] { "herbs 1.0.0 Player", "alchemy 1.2.0 Player" }, OrderOf(set));
        Map("<Mod id=\"alchemy\" version=\"^1.0\" contentHash=\"00\"/>");
        Assert.Equal("the map needs another build of the mod \"alchemy\" 1.2.0 than the one installed", Assert.Single(SetFor(Files()).Problems).Message);
    }

    // ── The question ─────────────────────────────────────────────────────────────────────────────────────────────────

    static readonly MapUse Play = new(MapPath, RunsScript: true), Edit = new(MapPath, RunsScript: false);

    MapGate Gate(VirtualFileSystem vfs) => new(vfs, MapConsents.Load(kit.Root));

    MapDecision Decide(MapGate gate, MapUse? use, string loaded = "")
    {
        gate.Installed = () => new InstalledMods(kit.Catalog(), [], loaded);
        return gate.Decide(use);
    }

    [Fact]
    public void CodeIsAskedAboutOnceThenTheSetIsSwitchedAndTheMapEntered()
    {
        Map("", ("mods/well/mod.xml", Manifest("well", extra: Source)), ("mods/well/src/Entry.cs", Entry("Well")), ("mods/trees/mod.xml", Manifest("trees")),
            ("script/Win.cs", "class Win { }"));
        var gate = Gate(Files());
        Assert.Equal(MapStep.Enter, Decide(gate, null).Step);
        var asked = Decide(gate, Edit);
        Assert.Equal((MapStep.Ask, "well"), (asked.Step, Assert.Single(asked.Set.Code).Id));
        Assert.True(gate.Answer(asked, MapAnswer.Allow));
        var set = Decide(gate, Edit);
        Assert.Equal(MapStep.Switch, set.Step);
        Assert.Equal(new[] { "trees 1.0.0 Map", "well 1.0.0 Map" }, OrderOf(set.Set));
        Assert.Equal(MapStep.Enter, Decide(gate, Edit, set.Set.Key).Step);
        Assert.Equal((MapPath, true, false), (gate.Admission.Map, gate.Admission.ScriptAllowed, gate.Admission.CodeDeclined));
        Assert.Equal(MapStep.Enter, Decide(gate, Play, set.Set.Key).Step);   // the same answer holds for the script
        // out of the map: the player's own set back
        var out_ = Decide(gate, null, set.Set.Key);
        Assert.Equal((MapStep.Switch, ""), (out_.Step, out_.Set.Key));
        // another run of the game remembers it; changed code asks again
        Assert.Equal(MapStep.Switch, Decide(Gate(Files()), Play).Step);
        Map("", ("mods/well/mod.xml", Manifest("well", extra: Source)), ("mods/well/src/Entry.cs", Entry("Other")), ("script/Win.cs", "class Win { }"));
        Assert.Equal(MapStep.Ask, Decide(Gate(Files()), Play).Step);
    }

    [Fact]
    public void WithoutItsCodeAMapKeepsItsDataModsAndIsNotAskedAboutAgainWhileTheGameIsInIt()
    {
        Map("", ("mods/well/mod.xml", Manifest("well", extra: Source)), ("mods/well/src/Entry.cs", Entry("Well")), ("mods/trees/mod.xml", Manifest("trees")),
            ("script/Win.cs", "class Win { }"));
        var gate = Gate(Files());
        gate.Answer(Decide(gate, Edit), MapAnswer.Without);
        var set = Decide(gate, Edit);
        Assert.Equal(MapStep.Switch, set.Step);
        Assert.Equal(new[] { "trees 1.0.0 Map" }, OrderOf(set.Set));
        Assert.Equal(MapStep.Enter, Decide(gate, Edit, set.Set.Key).Step);
        Assert.Equal(MapStep.Enter, Decide(gate, Play, set.Set.Key).Step);   // the test play from the editor
        Assert.Equal((false, true), (gate.Admission.ScriptAllowed, gate.Admission.CodeDeclined));
        Decide(gate, null, set.Set.Key);
        Assert.Equal(MapStep.Enter, Decide(gate, null).Step);
        Assert.Equal((false, false, ""), (gate.Admission.ScriptAllowed, gate.Admission.CodeDeclined, gate.Admission.Map));
        Assert.Equal(MapStep.Ask, Decide(gate, Edit).Step);
    }

    [Fact]
    public void AScriptAloneIsAskedAboutWhereItRunsAndChangesNoSet()
    {
        Map("", ("script/Win.cs", "class Win { }"));
        var gate = Gate(Files());
        Assert.Equal(MapStep.Enter, Decide(gate, Edit).Step);
        Assert.False(gate.Admission.ScriptAllowed);
        var asked = Decide(gate, Play);
        Assert.Equal(MapStep.Ask, asked.Step);
        gate.Answer(asked, MapAnswer.Allow);
        Assert.Equal(MapStep.Enter, Decide(gate, Play).Step);
        Assert.True(gate.Admission.ScriptAllowed);
    }

    [Fact]
    public void DataModsAndLuaAreNotAskedAboutAndAnUnattendedRunAnswersForItself()
    {
        Map("", ("mods/trees/mod.xml", Manifest("trees")), ("mods/trees/data/data.lua", "x = 1"), ("script/valley.lua", "x = 1"));
        Assert.Equal(MapStep.Switch, Decide(Gate(Files()), Play).Step);
        Map("", ("mods/well/mod.xml", Manifest("well", extra: Source)), ("mods/well/src/Entry.cs", Entry("Well")));
        var gate = Gate(Files());
        gate.Always = MapAnswer.Without;
        Assert.Equal(MapStep.Enter, Decide(gate, Play).Step);
        gate.Always = MapAnswer.Allow;
        Assert.Equal(MapStep.Switch, Decide(gate, Play).Step);
        Assert.Equal(MapStep.Ask, Decide(Gate(Files()), Play).Step);   // not remembered
    }

    // ── The bus ──────────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class NoHost : IIntentHost
    {
        public List<string> Lines { get; } = new();
        public List<string> Traced { get; } = new();
        public void ShowMode(IntentView mode) => Lines.Add($"show {mode.Id}");
        public void ShowOverlay(IntentView overlay, bool modal) { }
        public void RaiseOverlay(IntentView overlay) { }
        public void Remove(IntentView view) => Lines.Add($"remove {view.Id}");
        public void Log(string line) => Traced.Add(line);
        public void LogError(string line) => Lines.Add("error: " + line);
    }

    /// <summary>
    /// The gate is asked before the running mode is left, with the map the mode names, and a mode it keeps out leaves everything as
    /// it is.
    /// </summary>
    [Fact]
    public void ASaveNamesTheModsThatAreOthersNowAndNotTheBuiltInOnes()
    {
        static MatchIdentity Of(string version, string hash, string core) => new()
        {
            Mods = [("core.game", core), ("hill", version), ("plain", "1.0.0")],
            ContentHashes = [("hill", hash), ("plain", new string('a', 64))],
        };
        var saved = Of("1.0.0", new string('b', 64), "0.3.0");
        Assert.Empty(saved.ChangedMods(Of("1.0.0", new string('b', 64), "0.4.0")));
        Assert.Equal("hill 1.0.0 → 1.1.0", Assert.Single(saved.ChangedMods(Of("1.1.0", new string('c', 64), "0.3.0"))));
        Assert.Contains("hill 1.0.0 (bbbb", Assert.Single(saved.ChangedMods(Of("1.0.0", new string('c', 64), "0.3.0"))));
        // one that is missing is another matter (World.MissingMods)
        Assert.Empty(saved.ChangedMods(new MatchIdentity { Mods = [("core.game", "0.3.0"), ("plain", "1.0.0")] }));
    }

    [Fact]
    public void TheBusAsksBeforeAModeIsEnteredAndKeepsItOut()
    {
        var dir = kit.Mod("tours", extra: Source);
        kit.File(dir, "src/Tours.cs", """
            using Sadk.Engine.Intents;
            namespace Tours;
            public sealed record TourParams(string? Map = null);
            [Mode("tours.map")]
            public sealed class MapTour : Mode<TourParams>, IMapMode
            {
                public MapUse? MapOf(Intent args) => args.String("map") is { } map ? new MapUse(map, false) : null;
                protected override object? Enter(TourParams p) => "a map";
            }
            public static class Start
            {
                [On("engine.start")] static Intent Menu() => Intent.Of("tours.menu");
                [On("engine.start")] static Intent Item() => Intent.Of("tours.additem");
                [Handler("tours.additem")] static void AddItem() { }
            }
            [Overlay("tours.room")]
            public sealed class Room : Overlay<TourParams>, IMapMode
            {
                public MapUse? MapOf(Intent args) => args.String("map") is { } map ? new MapUse(map, true, CodeRequired: true) : null;
                protected override object? Open(TourParams p) => "a room";
            }
            [Mode("tours.menu")]
            public sealed class Menu : Mode { public override object? Enter(Intent intent) => "a menu"; }
            """);
        var host = new NoHost();
        var bus = new IntentBus(host);
        var asked = new List<string>();
        bool admit = true;
        bus.Gate = (mode, use, intent) =>
        {
            asked.Add($"{mode} {use?.Map ?? "-"}");
            return admit;
        };
        var set = ModSet.Load(Host(Files()), LoadOrder.Resolve(kit.Catalog(), ["tours"]).Order);
        bus.Use(set.Intents!, set);
        void Emit(string text) { bus.Emit(Intent.Parse(text)); bus.Pump(); }
        Emit("tours.menu");
        admit = false;
        Emit("tours.map?map=valley");
        Assert.Equal("tours.menu", bus.CurrentModeId);
        Assert.Equal(new[] { "tours.menu -", "tours.map valley" }, asked);
        Assert.Equal(new[] { "show tours.menu" }, host.Lines);

        // a set loaded on the way into a map: the start's listeners run, the map's mode is entered instead of the first one
        admit = true;
        bus.Trace = true;
        bus.StartInto(Intent.Parse("tours.map?map=valley"));
        bus.Pump();
        Assert.Equal("tours.map", bus.CurrentModeId);
        Assert.Contains(host.Traced, l => l.EndsWith("handler tours.additem", StringComparison.Ordinal));
        Assert.DoesNotContain(host.Traced, l => l.Contains("mode tours.menu", StringComparison.Ordinal));
        Emit("engine.start");   // once only
        Assert.Equal("tours.menu", bus.CurrentModeId);

        // an overlay of a map waits as a mode does; after the switch for it the first mode is entered under it and keeps its map
        asked.Clear();
        admit = false;
        Emit("tours.room?map=valley");
        Assert.Empty(bus.Overlays);
        admit = true;
        bus.StartInto(Intent.Parse("tours.room?map=valley"));
        bus.Pump();
        Assert.Equal(new[] { "tours.room valley", "tours.menu valley", "tours.room valley" }, asked);
        Assert.Equal(("tours.menu", "tours.room"), (bus.CurrentModeId, Assert.Single(bus.Overlays).Id));
        Emit("tours.room");   // back to the list of rooms: the player's own set
        Emit("tours.menu");
        Assert.Equal(new[] { "tours.room -", "tours.menu -" }, asked.Skip(3));
        bus.Release();
        set.Unload();
    }
}
