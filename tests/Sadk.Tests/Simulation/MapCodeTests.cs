using System.Runtime.CompilerServices;
using System.Text;
using Core.Game;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Victory;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Session;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Maps' scripts in C# (docs/remake/map-editor.md §6.2): compiled, run at the places of the tick, saved with the match, and what
/// the compiler says to their authors.
/// </summary>
[Collection("harmony")]
public sealed class MapCodeTests
{
    const string MapName = "MP_2P_steinfjord";

    static MapScriptFile File(string name, string code) => new(name, Encoding.UTF8.GetBytes(code));

    /// <summary>
    /// The map with a C# script and named points.
    /// </summary>
    static LoadedMap Scripted(string code, params (string Name, int X, int Y)[] points) => Scripted(new[] { File("script/Start.cs", code) }, points);

    static LoadedMap Scripted(IReadOnlyList<MapScriptFile> files, params (string Name, int X, int Y)[] points)
    {
        var map = MatchKit.Map(MapName) with { CodeFiles = files };
        if (points.Length > 0)
            map.Map.Sections.PutAll([MapSection.Read("world/sections/core.game.points.xml", () => Encoding.UTF8.GetBytes(
                $"<Section version=\"1\">{string.Concat(points.Select(p => $"<Point name=\"{p.Name}\" x=\"{p.X}\" y=\"{p.Y}\"/>"))}</Section>"))!]);
        return map;
    }

    sealed record Run(World World, SimHost Host, MapScriptSource? Source, List<string> Log)
    {
        public MapScriptSystem Script => World.System<MapScriptSystem>();

        public List<SimEvent> Step(int ticks) => Host.Step(ticks).Records.SelectMany(r => r.Events.ToArray()).ToList();
    }

    static Run Play(LoadedMap map, MatchSetup? setup = null, bool allowed = true)
    {
        var log = new List<string>();
        var source = map.ScriptSource(MatchKit.Vfs, MatchKit.ScriptSupport, log.Add, allowed);
        var world = new World(MatchKit.Catalog(), setup ?? MatchKit.WithoutComputers(map), new WorldInputs(MatchKit.Registry, map.Map, source));
        return new Run(world, MatchKit.GameSpeedHost(world), source, log);
    }

    static string[] Problems(string code) => MatchKit.MapCode.Check("valley", [File("script/Start.cs", code)]).Select(MapScriptBuild.Line).ToArray();

    // ── Running ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AScriptRunsAtThePlacesOfTheTick()
    {
        if (!MatchKit.Available) return;
        var run = Play(Scripted("""
            public sealed class Steps : MapScript
            {
                [Saved] public List<string> Seen = new();
                protected override void OnStarted() { Seen.Add($"started {Tick}"); AfterTicks(2, Later); EveryTicks(3, Again); When(FifthTick, Fifth); }
                protected override void OnLoaded() => Seen.Add("loaded");
                protected override void OnTick() { if (Tick <= 2) Seen.Add($"tick {Tick}"); }
                void Later() => Seen.Add($"later {Tick}");
                void Again() { Seen.Add($"again {Tick}"); if (Tick == 6) Cancel(Again); }
                bool FifthTick() => Tick == 5;
                void Fifth() { Seen.Add("fifth"); AfterTicks(1, Numbered, 7); }
                void Numbered(int n) => Seen.Add($"number {n} at {Tick}");
                void AfterTicks(int ticks, Action<int> then, int n) => After(ticks / 10f, then, n);
                public override string ToString() => string.Join(", ", Seen);
            }
            """));
        Assert.True(run.Script.HasScript);
        Assert.True(run.World.Setup.RunsMapScript);
        run.Step(12);
        Assert.Empty(run.Script.Reports);
        Assert.Equal("started 0, loaded, tick 1, later 2, tick 2, again 3, fifth, again 6, number 7 at 6", run.Script.Code!.ToString());
    }

    /// <summary>
    /// The guide's script (src/Sdk/README.md, "A map's script"), which has every part of one: timers, a condition, an event, a quest with a
    /// place, messages, the match's random numbers, goods and buildings, saved members, a win.
    /// </summary>
    static readonly string Proof = GuidesScript();

    static string GuidesScript()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(Path.Combine(dir.FullName, "Sadk.sln"))) dir = dir.Parent;
        var lines = System.IO.File.ReadAllLines(Path.Combine(dir!.FullName, "src", "Sdk", "README.md"));
        int start = Array.FindIndex(lines, l => l.StartsWith("<!-- map script: run by MapCodeTests", StringComparison.Ordinal));
        Assert.True(start >= 0, "src/Sdk/README.md has no map script marker");
        return string.Join('\n', lines.Skip(start + 2).TakeWhile(l => l != "```"));
    }

    static readonly (string, int, int) Bridge = ("bridge", 60, 60);

    [Fact]
    public void AScriptWithEveryPartGivesTheSameMatchTwiceAndFromASave()
    {
        if (!MatchKit.Available) return;
        Run a = Play(Scripted(Proof, Bridge)), b = Play(Scripted(Proof, Bridge));
        var events = a.Step(500);
        b.Step(500);
        Assert.Empty(a.Script.Reports);
        Assert.Equal(a.World.ComputeStateHash(), b.World.ComputeStateHash());
        Assert.Contains(events.OfType<MessagePosted>(), m => m.MessageKey == "They are coming!" && m.Cell == new MapPos(60, 60) && m.Args.SequenceEqual(["wave 1"]));

        // saved in the middle and loaded: the same end as the match that went on
        byte[] saved = a.Host.Save();
        Assert.True(SaveGame.Parse(saved, MatchKit.Registry).Setup!.RunsMapScript);
        var loaded = Load(saved, Scripted(Proof, Bridge), allowed: true);
        Assert.Equal("2/5", loaded.Script.Code!.GetQuest("Hold the bridge").Progress);
        Assert.True(loaded.Script.Locks.IsLocked(0, PlayerLocks.Buildings, MatchKit.Registry.Get(Sadk.Engine.Content.BaseKinds.Building, "mill").Id));

        var last = new List<SimEvent>();
        for (int i = 0; i < 15; i++)
        {
            last.AddRange(a.Step(100));
            b.Step(100);
            loaded.Step(100);
            Assert.Equal((i, a.World.ComputeStateHash()), (i, b.World.ComputeStateHash()));
            Assert.Equal((i, a.World.ComputeStateHash()), (i, loaded.World.ComputeStateHash()));
        }
        foreach (var other in new[] { b, loaded })
        {
            Assert.Equal(a.World.ComputeStateHash(), other.World.ComputeStateHash());
            Assert.Equal(a.World.ComputeStateHash(), other.World.ComputeStateHash());
            Assert.Equal("5/5", other.Script.Code!.GetQuest("Hold the bridge").Progress);
            Assert.Empty(other.Script.Reports);
        }
        Assert.Equal(3, a.Script.Code!.CountBuildings(0, "woodCutter"));
        Assert.True(a.Script.Code!.GetQuest("Three woodcutters").IsFinished);
        Assert.True(a.Script.Code!.HasWon(0));
        Assert.Contains(last.OfType<MatchDecided>(), d => d.Winners.Contains(0));
        Assert.True(a.Script.Code!.GetQuest("Hold the bridge").IsFinished);
    }

    // ── The save and who runs the script ────────────────────────────────────────────────────────────────────────────

    const string Counter = """
        public sealed class Counter : MapScript
        {
            [Saved] public int Count;
            protected override void OnStarted() { AddQuest("Count"); EveryTicks(1, Up); }
            void Up() => Count++;
            public override string ToString() => $"{Count}";
        }
        """;

    static Run Load(byte[] saved, LoadedMap map, bool allowed)
    {
        var log = new List<string>();
        var source = map.ScriptSource(MatchKit.Vfs, MatchKit.ScriptSupport, log.Add, allowed);
        var save = SaveGame.Parse(saved, MatchKit.Registry);
        // the map's named points come from its package (MatchMaps.ForSave)
        save.Map.Sections.PutAll(map.Map.Sections);
        var world = World.Load(MatchKit.Catalog(), MatchKit.Registry, save, source);
        return new Run(world, MatchKit.GameSpeedHost(world), source, log);
    }

    [Fact]
    public void ASaveWhoseScriptDoesNotRunSaysSoAndGoesOnWithoutIt()
    {
        if (!MatchKit.Available) return;
        var run = Play(Scripted(Counter));
        run.Step(20);
        byte[] saved = run.Host.Save();

        var without = Load(saved, Scripted(Counter), allowed: false);
        Assert.False(without.Script.HasScript);
        Assert.False(without.World.Setup.RunsMapScript);
        Assert.Contains(without.World.BuildWarnings, w => w.Contains("C# script", StringComparison.Ordinal));
        Assert.Equal("Count", without.Script.Quests[1].Id);
        without.Step(20);

        // let in again later, the script goes on from where it stood, and makes up for nothing
        var again = Load(without.Host.Save(), Scripted(Counter), allowed: true);
        Assert.True(again.World.Setup.RunsMapScript);
        Assert.Equal("20", again.Script.Code!.ToString());
        again.Step(5);
        Assert.Equal("25", again.Script.Code!.ToString());

        // a match that was started without its script stays without it
        var never = Play(Scripted(Counter), allowed: false);
        never.Step(5);
        Assert.Null(Load(never.Host.Save(), Scripted(Counter), allowed: true).Script.Code);
    }

    [Fact]
    public void AMatchStartedWithoutItsScriptIsAnotherMatch()
    {
        if (!MatchKit.Available) return;
        var with = Play(Scripted(Counter));
        var without = Play(Scripted(Counter), allowed: false);
        Assert.True(with.World.Setup.RunsMapScript);
        Assert.False(without.World.Setup.RunsMapScript);
        Assert.NotNull(with.World.Identity.MapScript);
        Assert.Null(without.World.Identity.MapScript);
        with.Step(5);
        without.Step(5);
        Assert.NotEqual(with.World.ComputeStateHash(), without.World.ComputeStateHash());
        Assert.True(Logged(with).RunsMapScript);
        Assert.False(Logged(without).RunsMapScript);

        static MatchSetup Logged(Run run)
        {
            var bytes = new MemoryStream();
            run.Host.Log.Write(bytes, run.World.Catalog.Commands);
            return CommandLog.ReadHeader(bytes.ToArray()).Setup;
        }
    }

    [Fact]
    public void ASaveOfAnotherScriptSaysWhatItCannotGoOnWith()
    {
        if (!MatchKit.Available) return;
        var run = Play(Scripted(Counter));
        run.Step(10);
        var changed = Load(run.Host.Save(), Scripted(Counter.Replace("Up", "Forward", StringComparison.Ordinal)), allowed: true);
        Assert.Contains(changed.World.BuildWarnings, w => w.Contains("script", StringComparison.Ordinal));
        changed.Step(3);
        Assert.Contains(changed.Script.Reports, r => r.Contains("Up", StringComparison.Ordinal));
        Assert.Equal("10", changed.Script.Code!.ToString());
    }

    // ── Errors ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AnErrorEndsItsCallbackAndIsReportedOnceWithItsLine()
    {
        if (!MatchKit.Available) return;
        var run = Play(Scripted("""
            public sealed class Wrong : MapScript
            {
                [Saved] int ticks;
                protected override void OnStarted() { EveryTicks(1, Break); After(0.5f, NoSuchBuilding); }
                void Break()
                {
                    var none = Quests;
                    ticks += none[3].Place.X;
                }
                protected override void OnTick() => ticks++;
                void NoSuchBuilding() => CountBuildings(0, "woodcuter");
                public override string ToString() => $"{ticks}";
            }
            """));
        run.Step(10);
        Assert.Equal("10", run.Script.Code!.ToString());
        Assert.Equal(11, run.Script.ErrorCount);
        Assert.Equal(2, run.Script.Reports.Count);
        Assert.Contains("script/Start.cs(8): Break: ArgumentOutOfRangeException", run.Script.Reports[0], StringComparison.Ordinal);
        Assert.Contains("there is no building \"woodcuter\", did you mean \"woodCutter\"?", run.Script.Reports[1], StringComparison.Ordinal);
        Assert.Contains("script/Start.cs(11)", run.Script.Reports[1], StringComparison.Ordinal);
    }

    [Fact]
    public void AScriptThatDoesNotCompileStartsNoMatch()
    {
        if (!MatchKit.Available) return;
        var e = Assert.Throws<MapScriptException>(() => Play(Scripted("""
            public sealed class Wrong : MapScript
            {
                protected override void OnStarted() => Tell(0, 5);
            }
            """)));
        Assert.Contains("script/Start.cs(3,", e.Message, StringComparison.Ordinal);
        Assert.Contains("CS1503", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("class A { }", "no class that derives from MapScript")]
    [InlineData("class A : MapScript { } class B : MapScript { }", "a map has one script class")]
    [InlineData("class A : MapScript { } [SimSystem(\"x\")] class S : SimSystem { }", "put it into a mod the map carries")]
    [InlineData("class A : MapScript { } [GameCommand(\"a.b.c\")] record C : IGameCommand { public CommandResult Validate(CommandContext c) => default!; public void Execute(CommandContext c) { } }", "put it into a mod the map carries")]
    [InlineData("class A : MapScript { protected override void OnStarted() => After(5, () => Log(\"x\")); }", "takes a method of the script by its name")]
    [InlineData("class A : MapScript { [Saved] readonly List<int> x = new(); }", "take readonly away from x")]
    [InlineData("class A : MapScript { [Saved] System.Text.StringBuilder x = new(); }", "cannot hold a StringBuilder")]
    public void WhatAMapsScriptCannotBeIsSaid(string code, string said)
    {
        if (!MatchKit.Available) return;
        Assert.Contains(Problems(code), p => p.Contains("error", StringComparison.Ordinal) && p.Contains(said, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("int x = new Random().Next(5);", "use RandomNumber")]
    [InlineData("var now = DateTime.Now;", "this machine's clock")]
    [InlineData("count = 5;", "write [Saved] before it")]
    [InlineData("list.Add(5);", "write [Saved] before it")]
    [InlineData("foreach (var (k, v) in new Dictionary<int, int>()) Log($\"{k}{v}\");", "may differ after a load")]
    [InlineData("foreach (var v in new HashSet<int>()) Log($\"{v}\");", "may differ after a load")]
    [InlineData("fixedOne = 3;", "static")]
    [InlineData("float f = MathF.Sin(3);", "may round otherwise")]
    public void WhatWouldPartTheMachinesIsWarnedOf(string statement, string said)
    {
        if (!MatchKit.Available) return;
        var found = Problems($"class A : MapScript {{ static int fixedOne; int count; List<int> list = new(); protected override void OnStarted() {{ {statement} }} string All => $\"{{count}}{{fixedOne}}\"; }}");
        Assert.DoesNotContain(found, p => p.Contains("error", StringComparison.Ordinal));
        Assert.Contains(found, p => p.Contains("warning", StringComparison.Ordinal) && p.Contains(said, StringComparison.Ordinal));
    }

    [Fact]
    public void AnAsyncMethodIsWarnedOf()
    {
        if (!MatchKit.Available) return;
        Assert.Contains(Problems("class A : MapScript { protected override void OnStarted() => Later(); async void Later() { await Task.Delay(5); } }"),
            p => p.Contains("async method Later", StringComparison.Ordinal));
    }

    /// <summary>
    /// What a script is compiled with is what the set's mods registered (<see cref="MapScriptSurface"/>): without core.game's
    /// registration a script does not see its namespaces; a type a mod adds to the mods' own is refused as the engine's are.
    /// </summary>
    [Fact]
    public void AScriptIsCheckedAgainstWhatTheModsRegistered()
    {
        if (!MatchKit.Available) return;
        var cache = Path.Combine(Path.GetTempPath(), $"sadk-map-surface-{Guid.NewGuid():N}");
        try
        {
            var compiler = new SourceCompiler(cache);
            string[] Check(MapScriptSurface surface, string code) =>
                new MapScriptBuild(compiler, surface).Check("valley", [File("script/Start.cs", code)]).Select(MapScriptBuild.Line).ToArray();
            Assert.Contains(Check(new MapScriptSurface(), "class A : MapScript { }"), p => p.Contains("CS0246", StringComparison.Ordinal));
            var surface = MatchKit.CoreGameMapScripts();
            surface.AddModsOwn(typeof(InvalidOperationException), "a failure of a mod's own");
            Assert.Empty(Check(surface, "class A : MapScript { }"));
            Assert.Contains(Check(surface, "class A : MapScript { } class Boom : InvalidOperationException { }"),
                p => p.Contains("error: Boom is a failure of a mod's own, which is fixed before a match starts", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(cache)) Directory.Delete(cache, true);
        }
    }

    [Fact]
    public void TheProofScriptHasNoWarnings()
    {
        if (!MatchKit.Available) return;
        Assert.Empty(Problems(Proof));
    }

    // ── The end ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheScriptsAssemblyGoesWithTheMatch()
    {
        if (!MatchKit.Available) return;
        RunAndEnd();
        Assert.DoesNotContain(MapName, MapScriptCode.StillLoaded());

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void RunAndEnd()
        {
            var run = Play(Scripted(Proof, Bridge));
            run.Step(300);
            _ = run.Host.Save();
            run.Source!.Dispose();
        }
    }

    /// <summary>
    /// docs/remake/lua.md §5.4 names every function of the original's <c>logic</c> and <c>menu</c> tables, and the C# names it gives exist.
    /// </summary>
    [Fact]
    public void TheDesignNamesEveryLuaFunctionsCSharpWay()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(Path.Combine(dir.FullName, "Sadk.sln"))) dir = dir.Parent;
        string text = System.IO.File.ReadAllText(Path.Combine(dir!.FullName, "docs", "remake", "lua.md"));
        text = text[text.IndexOf("### 5.4 ", StringComparison.Ordinal)..text.IndexOf("\n## 6. ", StringComparison.Ordinal)];
        var names = typeof(LogicLibrary).GetMethods().Concat(typeof(MenuLibrary).GetMethods().Where(m => m.Name is not null))
            .Select(m => (Attribute: m.GetCustomAttributes(false).OfType<Sadk.Engine.Lua.LuaFunctionAttribute>().FirstOrDefault(), m.DeclaringType))
            .Where(f => f.Attribute is { Class: not Sadk.Engine.Lua.BindingClass.Ui }).Select(f => f.Attribute!.Name).ToList();
        Assert.True(names.Count > 90);
        Assert.Equal([], names.FindAll(n => !text.Contains($"`{n}`", StringComparison.Ordinal) && !text.Contains($"`menu.{n}`", StringComparison.Ordinal)));

        var members = new[] { typeof(Core.Game.MapScript.MapScript), typeof(MapQuest), typeof(MapComputer) }.SelectMany(t => t.GetMembers(System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)).Select(m => m.Name).ToHashSet();
        var cells = text.Split('\n').Where(l => l.StartsWith("| `", StringComparison.Ordinal)).Select(l => l.Split('|')[2]);
        var given = cells.SelectMany(c => System.Text.RegularExpressions.Regex.Matches(c, @"`(?:quest|computer)?\.?([A-Z][A-Za-z]+)").Select(m => m.Groups[1].Value)).ToList();
        Assert.True(given.Count > 100);
        Assert.Equal([], given.Except(members).Except(["Cell", "Npc"]));
    }
}
