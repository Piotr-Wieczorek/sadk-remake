using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Construction;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Rules;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Core.Game.Work;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Mods;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The Salzfeld (docs/remake/mods.md §14, the acceptance scenario) as the game loads it: the shipped mod package (its
/// worker runs core.game's step list <c>work.steps</c>, written as data), from the game's <c>mods/</c> folder (built and
/// copied there by src/Mods/Salzfeld/Salzfeld.csproj) through the mod loader after the built-in core.game, on the converted
/// installation. Placed only near water; a whole cycle in a match on MP_2P_ladybird_isle (player 0 a Bavarian with god mode's
/// instant build), and the same cycle from the coded behaviour as a source mod; a save in the work phase that loads and
/// finishes the cycle in step with the uninterrupted match; the computer player's site test; and the base game without the
/// mod: nothing recorded, no job written or hashed. Skipped without a conversion.
/// </summary>
[Collection("harmony")]
public sealed class SalzfeldTests
{
    const string Map = "MP_2P_ladybird_isle";
    const string Key = "salzfeld.saltworks";
    const string LandlockedKey = "salzfeld.saltworksLandlocked";

    static string GameMods([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src", "Sadk.Game", "mods"));

    static VirtualFileSystem Install(string conversion)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        return vfs;
    }

    /// <summary>
    /// core.game and the mods the game's mods folder holds, <paramref name="enabled"/> switched on.
    /// </summary>
    static ModSet? Load(params string[] enabled) => Load(GameMods(), null, enabled);

    /// <summary>
    /// core.game and the mods of <paramref name="mods"/>, <paramref name="enabled"/> switched on; source mods compiled into
    /// <paramref name="cache"/> (the user data's cache when null).
    /// </summary>
    static ModSet? Load(string mods, string? cache, params string[] enabled)
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return null;
        var catalog = ModCatalog.Scan(new[] { ModTestKit.CoreGame() }, mods, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, enabled);
        Assert.Empty(errors);
        var host = new ModHost { Vfs = Install(conversion), AssetLoaders = new AssetLoaders(), Log = _ => { } };
        return ModSet.Load(cache is null ? host : new ModHost { Vfs = host.Vfs, AssetLoaders = host.AssetLoaders, Log = host.Log, Sources = new SourceCompiler(cache) }, order);
    }

    /// <summary>
    /// A match of the set on the map: player 0 a Bavarian with god mode (instant build, infinite goods), every computer slot
    /// a remote human, so nothing else places buildings.
    /// </summary>
    static World Match(ModSet set)
    {
        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        int bavarians = set.Registry.Get("tribe", "bavarians").Id;
        var setup = MatchKit.Setup(map, (i, s) => i == 0 ? s with { Tribe = bavarians }
            : s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s) with { GodPlayers = new[] { 0 } };
        var world = new World(set.Simulation!, setup, new WorldInputs(set.Registry, map.Map));
        world.TakeEvents();
        return world;
    }

    /// <summary>
    /// The first site in the spiral around player 0's castle (at least 4 cells away) that the original's tests allow, with a
    /// street from its flag to the castle's that the planner accepts, where the rules allow (<paramref name="nearWater"/>) or
    /// refuse the Salt Works.
    /// </summary>
    static (MapPos Cell, List<MapPos> Street) Site(World world, BuildingDef saltworks, bool nearWater)
    {
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var q = world.System<MapSystem>().Query;
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!.Cell;
        foreach (var c in HexGrid.Spiral(castle.Cell, 16))
        {
            if (HexGrid.Distance(c, castle.Cell) < 4 || !q.CanPlaceBuildingAt(saltworks.Size, c, 0)) continue;
            if (q.CanPlaceBuildingTypeAt(saltworks, c, 0) != nearWater) continue;
            var path = new List<MapPos>();
            if (((IStreetNetQueries)net).PreviewStreet(0, StreetType.Land, new[] { castleFlag }, HexGrid.Step(c, 1), path) && path.Count >= 2)
                return (c, new[] { castleFlag }.Concat(path).ToList());
        }
        throw new InvalidOperationException($"no site {(nearWater ? "near" : "far from")} water around player 0's castle on {Map}");
    }

    /// <summary>
    /// One tick through the tick driver; its events.
    /// </summary>
    static List<SimEvent> Tick(Sadk.Session.SimHost host) =>
        host.Step(1).Records.SelectMany(r => r.Events.ToArray()).ToList();

    [Heavy]
    [Fact]
    public void TheShippedModDefinesTheSaltWorksAndItsBehaviour()
    {
        if (Load("salzfeld") is not { } set) return;
        try
        {
            var entry = set.Registry.Get("building", Key);
            Assert.Equal("salzfeld", entry.Owner);
            var d = entry.As<BuildingDef>();
            var ox = set.Registry.Get<BuildingDef>("building", "oxenBreeding");
            Assert.Equal((ox.Size, "Saltworks", false), (d.Size, d.GfxName, d.GfxBreeding));
            Assert.Equal(StepListWork.Name, d.Production.Behaviour.Use);
            Assert.Equal(new[]
            {
                "<Find shore=\"radius\"/>", "<WalkTo target=\"found\"/>", "<Act kind=\"handlingFirstHalf\" ticks=\"4\"/>",
                "<Carry good=\"water\"/>", "<Act kind=\"handling\" ticks=\"4\"/>", "<WalkTo target=\"door\"/>", "<Consume/>",
                "<Act kind=\"work\" ticks=\"3500\"/>", "<Produce/>", "<Otherwise/>", "<Rest ticks=\"rest\"/>",
            }, d.Production.Behaviour.Children.Select(c => c.ToElement()));
            Assert.Equal(("saltBav", 1), (d.Production.Product.Good!.Key, d.Production.Product.Amount));
            Assert.Null(d.Production.ProducedSettler);
            Assert.Equal((-1, 400, 8, true, BuildingWorkingMode.Producing),
                (d.Production.StockLimit, d.Production.RestTime, d.Production.WorkingRadius, d.Production.IgnoreGoodCosts, d.Production.WorkingMode));
            Assert.Equal(ox.Production.Worker!.Entry, d.Production.Worker!.Entry);
            var rule = Assert.Single(d.Placement.Rules);
            Assert.Equal((NearWater.Name, 6), (rule.Use, rule.Int("distance", 0)));
            // the build menu offers the landlocked Salt Works, not this one (a landlocked one by the water becomes it)
            var landlocked = set.Registry.Get("building", LandlockedKey);
            var tribe = set.Registry.Get<TribeDef>("tribe", "bavarians").Buildings;
            Assert.Contains(tribe, b => b.Entry == landlocked);
            Assert.DoesNotContain(tribe, b => b.Entry == entry);
            // the landlocked one: no placement rule, its own recipe (water, not the salt's fish), its water from the stock
            var l = landlocked.As<BuildingDef>();
            Assert.Empty(l.Placement.Rules);
            Assert.Equal(new[] { ("water", 1) }, l.Production.Inputs().Select(c => (c.Good!.Entry!.Key, c.Amount)));
            Assert.Equal(new[] { ("fishBav", 1) }, d.Production.Inputs().Select(c => (c.Good!.Entry!.Key, c.Amount)));   // the salt's own costs
            Assert.Equal((6, false, ox.Size), (l.Production.StockLimit, l.Production.IgnoreGoodCosts, l.Size));
            Assert.Equal(new[] { "<Take good=\"water\"/>", "<Act kind=\"work\" ticks=\"3500\"/>", "<Produce/>", "<Otherwise/>", "<Rest ticks=\"rest\"/>" },
                l.Production.Behaviour.Children.Select(c => c.ToElement()));
            // the presentation patch: the descriptor Bavarian_<GfxName> with the Oxen Breeding's model, and the menu icon
            var buildings = set.Documents!.Get("game/settings/buildings.xml")!;
            var descriptor = buildings.Root!.Elements("Building").Single(b => (string?)b.Attribute("name") == "Bavarian_Saltworks");
            Assert.Equal(@"[data]\buildings\PB_B_Cowbreeder01.KEX", (string?)descriptor.Attribute("mesh"));
            Assert.Null(descriptor.Element("Production"));
            Assert.NotNull(set.Documents.Get("game/ui/layout/iconconfig.xml")!.Root!.Element("Buildings")!.Element(Key));
            // its assembly loads; its building's behaviour and rule are core.game's, so the match records no named
            // implementation (its registry checksum tells it from the base game)
            var salzfeld = set.Mods.Single(m => m.Id == "salzfeld");
            Assert.Equal("Salzfeld", Assert.Single(salzfeld.Code).GetName().Name);
            var named = set.Simulation!.Named;
            Assert.True(named.TryGet<IWorkBehaviour>(WorkBehaviourNames.Registry, StepListWork.Name, out var work));
            Assert.IsType<StepListWork>(work);
            Assert.Null(named.Record);
            Assert.True(salzfeld.ChangesSimulation);
        }
        finally { set.Unload(); }
    }

    [Heavy]
    [Fact]
    public void TheCoastalWorksIsNotOnTheMenuAndItsRulesWantASiteNearWater()
    {
        if (Load("salzfeld") is not { } set) return;
        try
        {
            var world = Match(set);
            var entry = set.Registry.Get("building", Key);
            var d = entry.As<BuildingDef>();
            var (far, _) = Site(world, d, nearWater: false);
            var (near, _) = Site(world, d, nearWater: true);
            // the mod turns a landlocked works into the coastal one (ChooseSaltWorks): the build menu does not offer the coastal
            // one, so a command for it is refused anywhere
            Assert.False(world.Execute(new PlaceBuilding(entry.Id, near.X, near.Y), 0).Accepted);
            Assert.Null(world.System<VillageSystem>().BuildingAt(near));
            // its placement rules take a site near water and refuse one far from it
            Assert.True(d.RulesAllowAt(world, near, 0));
            Assert.False(d.RulesAllowAt(world, far, 0));
        }
        finally { set.Unload(); }
    }

    /// <summary>
    /// The mod's code (<c>Salzfeld.cs</c>, a system reacting to <see cref="BuildingAdded"/> through <see cref="World.On{T}"/>):
    /// a landlocked Salt Works placed where the coastal one's rules allow it becomes the coastal one in the tick it was
    /// placed (<see cref="VillageSystem.ChangeType"/>: the same id, removed then added again with the reason TypeChanged);
    /// one placed inland stays landlocked.
    /// </summary>
    [Heavy]
    [Fact]
    public void ALandlockedOneByTheWaterBecomesTheCoastalOneInTheTickItIsPlaced()
    {
        if (Load("salzfeld") is not { } set) return;
        try
        {
            var world = Match(set);
            var host = MatchKit.Host(world);
            var coastal = set.Registry.Get("building", Key);
            var landlocked = set.Registry.Get("building", LandlockedKey);
            var (near, _) = Site(world, coastal.As<BuildingDef>(), nearWater: true);
            var (far, _) = Site(world, coastal.As<BuildingDef>(), nearWater: false);
            host.Submit(new PlaceBuilding(landlocked.Id, near.X, near.Y), force: true);
            host.Submit(new PlaceBuilding(landlocked.Id, far.X, far.Y), force: true);
            var events = Tick(host);
            var village = world.System<VillageSystem>();
            var byTheWater = village.BuildingAt(near)!;
            Assert.Equal(coastal, byTheWater.Type);
            Assert.Equal(landlocked, village.BuildingAt(far)!.Type);
            // the presentation saw it placed as the landlocked one, then the same building as the coastal one
            var added = events.OfType<BuildingAdded>().Where(e => e.Id == byTheWater.Id).ToList();
            Assert.Equal(new[] { (landlocked, AddReason.Placed), (coastal, AddReason.TypeChanged) }, added.Select(e => (e.Type!, e.Reason)));
            Assert.Contains(events.OfType<BuildingRemoved>(), e => e.Id == byTheWater.Id && e.Reason == RemoveReason.TypeChanged);
        }
        finally { set.Unload(); }
    }

    /// <summary>
    /// A landlocked Salt Works inland: once its worker is in, it asks the carriers for water (its own recipe), not for the
    /// salt's fish; with a bucket in its input stock its worker takes it (Take; one that finds none goes to the rest instead of
    /// the work), works the 3500 ticks inside and makes one salt.
    /// </summary>
    [Heavy]
    [Fact]
    public void ALandlockedOneWorksFromTheWaterInItsStock()
    {
        if (Load("salzfeld") is not { } set) return;
        try
        {
            var world = Match(set);
            var coastal = set.Registry.Get("building", Key);
            var landlocked = set.Registry.Get("building", LandlockedKey);
            var water = set.Registry.Get("good", "water");
            var salt = set.Registry.Get("good", "saltBav");
            var (far, street) = Site(world, coastal.As<BuildingDef>(), nearWater: false);
            Assert.True(world.Execute(new PlaceBuilding(landlocked.Id, far.X, far.Y), 0).Accepted);
            Assert.NotNull(world.System<StreetNetSystem>().BuildStreet(0, street, StreetType.Land));
            var b = world.System<VillageSystem>().BuildingAt(far)!;
            var host = MatchKit.Host(world);
            // the inputs are asked for once its worker first occupies it (LatchFirstOccupancy, RequestAllInputs)
            for (int i = 0; i < 4000 && !b.NeedGoods.Contains(water); i++) Tick(host);
            Assert.Equal(landlocked, b.Type);
            Assert.Contains(water, b.NeedGoods);
            Assert.DoesNotContain(set.Registry.Get("good", "fishBav"), b.NeedGoods);
            b.InputStock.AddEntry(water, 1);
            world.Emit(new BuildingStockChanged(b.Id));
            // the work action can only start after a Take that found water (one that finds none goes to the rest)
            var settlers = world.System<SettlerSystem>();
            int work = -1, produced = -1, before = b.OutputStock.GetCount(salt);
            for (int t = 0; t < 8000 && produced < 0; t++)
            {
                var events = Tick(host);
                var worker = b.WorkerSlots.Select(id => settlers.ById(id)).OfType<Worker>().FirstOrDefault();
                if (work < 0 && worker is not null
                    && events.OfType<ActionTimerStarted>().Any(a => a.Entity == worker.Id && a.Kind == ActionKinds.Work)) work = world.Tick;
                if (work >= 0 && (b.OutputStock.GetCount(salt) > before || worker?.CarriedGood == salt)) produced = world.Tick;
            }
            Assert.True(work >= 0, "the worker never started the work (no water taken)");
            Assert.Equal(work + 3500, produced);
        }
        finally { set.Unload(); }
    }

    /// <summary>
    /// The Salt Works placed near water and connected, and its worker's first cycle: a find of the nearest shore cell, the walk
    /// there, the pick-up of a bucket of water (the handling actions, kinds 2 and 3, for handlingTicks each, the water in hand
    /// between them), the walk home with it, the water used up at the door, the work action (kind 4) for workTicks inside,
    /// then one saltBav delivered.
    /// </summary>
    sealed class Cycle
    {
        public required World World { get; init; }
        public required Sadk.Session.SimHost Host { get; init; }
        public required Building Building { get; init; }
        public Worker? Worker;
        public MapPos Shore = MapPos.None;
        public int FetchStart = -1, WorkStart = -1, Produced = -1;
        public MapPos FetchCell = MapPos.None, WorkCell = MapPos.None;
        public int WaterTicks;
        public Sadk.Engine.Registry.RegistryEntry? CarriedAtWork;
        public readonly List<ActionTimerStarted> Actions = new();
        public readonly List<string> Order = new();

        public static Cycle Start(ModSet set)
        {
            var world = Match(set);
            var entry = set.Registry.Get("building", Key);
            var (cell, street) = Site(world, entry.As<BuildingDef>(), nearWater: true);
            // the build menu offers the landlocked works; placed near water, the mod turns it into the coastal one at once
            Assert.True(world.Execute(new PlaceBuilding(set.Registry.Get("building", LandlockedKey).Id, cell.X, cell.Y), 0).Accepted);
            Assert.NotNull(world.System<StreetNetSystem>().BuildStreet(0, street, StreetType.Land));
            var b = world.System<VillageSystem>().BuildingAt(cell)!;
            Assert.Equal(entry, b.Definition.Entry);
            return new Cycle { World = world, Host = MatchKit.Host(world), Building = b };
        }

        int OutputSalt => Building.OutputStock.GetCount(World.Registry!.Get("good", "saltBav"));

        /// <summary>
        /// One tick, watched: the worker's action timers and where it stood, the job's target, the salt.
        /// </summary>
        public void Step()
        {
            var events = Tick(Host);
            var settlers = World.System<SettlerSystem>();
            Worker ??= Building.WorkerSlots.Select(id => settlers.ById(id)).OfType<Worker>().FirstOrDefault();
            if (Worker is null) return;
            if (Worker.StepJob is { } job && job.Targets[0] != MapPos.None) Shore = job.Targets[0];
            foreach (var a in events.OfType<ActionTimerStarted>().Where(a => a.Entity == Worker.Id))
            {
                Actions.Add(a);
                if (a.Kind == ActionKinds.HandlingSecondHalf && FetchStart < 0) (FetchStart, FetchCell) = ((int)World.Tick, Worker.Cell);
                if (a.Kind == ActionKinds.Work && WorkStart < 0) (WorkStart, WorkCell, CarriedAtWork) = ((int)World.Tick, Worker.Cell, Worker.CarriedGood);
            }
            if (WorkStart < 0 && Worker.CarriedGood?.Key == "water") WaterTicks++;
            if (Produced < 0 && events.OfType<BuildingStockChanged>().Any(e => e.Id == Building.Id) && WorkStart >= 0)
                Produced = (int)World.Tick;
        }

        public void RunUntil(Func<Cycle, bool> done, int ticks)
        {
            for (int i = 0; i < ticks && !done(this); i++) Step();
            Assert.True(done(this), $"not reached in {ticks} ticks: fetch {FetchStart}, work {WorkStart}, produced {Produced}, worker {Worker?.Id}");
        }
    }

    [Heavy]
    [Fact]
    public void ItsWorkerFetchesWaterAtTheShoreWorksInsideAndProducesOneSalt()
    {
        if (Load("salzfeld") is not { } set) return;
        try { WholeCycle(set); }
        finally { set.Unload(); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void WholeCycle(ModSet set)
    {
        var c = Cycle.Start(set);
        var salt = set.Registry.Get("good", "saltBav");
        var map = c.World.System<MapSystem>();
        int before = c.Building.OutputStock.GetCount(salt);
        c.RunUntil(x => x.Produced >= 0, 12000);
        // the measured cycle, the same from the step list and from the coded behaviour
        Assert.Equal((92, 190, 3690), (c.FetchStart, c.WorkStart, c.Produced));
        // the walk to the nearest shore cell within the working radius, the pick-up there: kind 2, the water, kind 3
        Assert.NotEqual(MapPos.None, c.Shore);
        Assert.Equal(map.NearestShoreCell(HexGrid.Step(c.Building.Cell, 1), 8), c.Shore);
        Assert.Equal(c.Shore, c.FetchCell);
        Assert.Equal(new[] { (ActionKinds.HandlingFirstHalf, 4f), (ActionKinds.HandlingSecondHalf, 4f) },
            c.Actions.Take(2).Select(a => (a.Kind, a.TotalTicks)));
        // the water in hand from the pick-up to the door (the walk home plays the carriers' WalkWater), used up there
        Assert.True(c.WaterTicks >= c.WorkStart - c.FetchStart - 1, $"water carried {c.WaterTicks} ticks");
        Assert.Null(c.CarriedAtWork);
        // home, the work inside for workTicks, then the salt: the act's ticks exactly
        Assert.Equal(c.Building.Entrance, c.WorkCell);
        var work = c.Actions.First(a => a.Kind == ActionKinds.Work);
        Assert.Equal(3500f, work.TotalTicks);
        Assert.True(c.WorkStart > c.FetchStart + 4, "the walk home lies between the pick-up and the work");
        Assert.Equal(c.WorkStart + 3500, c.Produced);
        Assert.Equal(new[] { ActionKinds.HandlingFirstHalf, ActionKinds.HandlingSecondHalf, ActionKinds.Work },
            c.Actions.Select(a => a.Kind).Distinct());
        // the productivity: the 3508 ticks of acting count as five production events (one per 600-tick decay period), so the
        // long cycle reads full where a single event (+0.25 against six decays of 0.05) would have sunk it
        Assert.True(c.World.View<IStatisticsView>()!.TryGetProductivity(c.Building.Id, out var productivity));
        Assert.Equal(1f, productivity);
        // one unit in the output stock (or already on its way out with the worker's BringGoodOut)
        Assert.True(c.Building.OutputStock.GetCount(salt) == before + 1 || c.Worker!.CarriedGood == salt,
            $"stock {c.Building.OutputStock.GetCount(salt)}, carried {c.Worker!.CarriedGood}");
        Assert.Null(c.Worker!.StepJob);
        Assert.Equal(1f, c.World.System<VillageSystem>().WorkOf(c.Building).Progress(new WorkContext(c.World.System<VillageSystem>(), c.Worker, c.Building)));
    }

    /// <summary>
    /// The coded form of the Salt Works' job (<c>SalzfeldSource/SaltWork.cs</c>, a <see cref="StepBehaviour"/> named
    /// <c>salzfeld.saltWork</c>), beside this file and not part of the test assembly.
    /// </summary>
    static string SaltWorkSource([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "SalzfeldSource", "SaltWork.cs");

    static string ShippedSource([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src", "Mods", "Salzfeld", "Salzfeld.cs"));

    /// <summary>
    /// The Salzfeld as a source mod (mods.md §7.5) with the job as code: the shipped package, <c>SaltWork.cs</c> and the
    /// shipped <c>Salzfeld.cs</c> under <c>src/</c>, the manifest naming that folder as simulation sources and the definition naming
    /// <c>salzfeld.saltWork</c> with its ticks in place of the step list. The game compiles it, and its worker runs the same
    /// cycle; the set unloads and its code is collected.
    /// </summary>
    [Heavy]
    [Fact]
    public void AsASourceModItsWorkerRunsTheSameCycle()
    {
        if (!MatchKit.Available) return;
        var scratch = Path.Combine(Path.GetTempPath(), "sadk-salzfeld-sources-" + Guid.NewGuid().ToString("N"));
        try
        {
            var shipped = Path.Combine(GameMods(), "salzfeld");
            var mod = Path.Combine(scratch, "mods", "salzfeld");
            foreach (var file in Directory.EnumerateFiles(shipped, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(shipped, file);
                if (relative.StartsWith("bin", StringComparison.Ordinal)) continue;   // the shipped assembly: the sources replace it
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(mod, relative))!);
                File.Copy(file, Path.Combine(mod, relative));
            }
            Directory.CreateDirectory(Path.Combine(mod, "src"));
            File.Copy(SaltWorkSource(), Path.Combine(mod, "src", "SaltWork.cs"));
            // the shipped mod's own code too: its system turns a landlocked works placed near water into the coastal one
            File.Copy(ShippedSource(), Path.Combine(mod, "src", "Salzfeld.cs"));
            var manifest = File.ReadAllText(Path.Combine(mod, "mod.xml"));
            var assemblies = new Regex("<Assemblies>.*?</Assemblies>", RegexOptions.Singleline);
            Assert.Matches(assemblies, manifest);
            File.WriteAllText(Path.Combine(mod, "mod.xml"), assemblies.Replace(manifest,
                "<Assemblies><SimulationSources name=\"Salzfeld\">src/</SimulationSources></Assemblies>"));
            var defs = Path.Combine(mod, "defs", "salzfeld.xml");
            var steps = new Regex("<Behaviour use=\"work\\.steps\">.*?</Behaviour>", RegexOptions.Singleline);
            Assert.Matches(steps, File.ReadAllText(defs));
            File.WriteAllText(defs, steps.Replace(File.ReadAllText(defs), "<Behaviour use=\"salzfeld.saltWork\" handlingTicks=\"4\" workTicks=\"3500\"/>"));
            if (Load(Path.Combine(scratch, "mods"), Path.Combine(scratch, "cache"), "salzfeld") is not { } set) return;
            UnloadResult unloaded;
            try { SourceModCycle(set); }
            finally { unloaded = set.Unload(); }
            Assert.True(unloaded.Clean, $"still loaded: {string.Join(", ", unloaded.StillLoaded)}");
        }
        finally { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void SourceModCycle(ModSet set)
    {
        var code = Assert.Single(set.Mods.Single(m => m.Id == "salzfeld").Code);
        Assert.Equal(("Salzfeld", ""), (code.GetName().Name, code.Location));   // compiled and loaded from memory, not bin/
        Assert.Contains(set.Simulation!.Named.Record!, p => p == ("workBehaviour:salzfeld.saltWork", "salzfeld:Salzfeld.SaltWork"));
        WholeCycle(set);
    }

    [Heavy]
    [Fact]
    public void ASaveInTheWorkPhaseLoadsAndFinishesTheCycleInStep()
    {
        if (Load("salzfeld") is not { } set) return;
        try { SaveInTheWorkPhase(set); }
        finally { set.Unload(); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void SaveInTheWorkPhase(ModSet set)
    {
        var c = Cycle.Start(set);
        c.RunUntil(x => x.WorkStart >= 0 && x.World.Tick >= x.WorkStart + 500, 9000);
        var job = c.Worker!.StepJob!;
        var work = c.World.System<VillageSystem>().WorkOf(c.Building);
        float progress = work.Progress(new WorkContext(c.World.System<VillageSystem>(), c.Worker, c.Building));
        Assert.InRange(progress, 0.1f, 0.95f);
        var bytes = c.Host.Save();
        var loaded = World.Load(set.Simulation!, set.Registry, SaveGame.Parse(bytes, set.Registry));
        Assert.DoesNotContain(loaded.BuildWarnings, w => w.Contains("work job"));
        Assert.Equal(c.World.ComputeStateHash(), loaded.ComputeStateHash());
        Assert.Equal(c.World.ComputeStateHash(), loaded.ComputeStateHash());
        var lw = (Worker)loaded.System<SettlerSystem>().ById(c.Worker.Id)!;
        var lj = lw.StepJob!;
        Assert.Equal((job.Behaviour, job.InOtherwise, job.Step, job.Phase, job.Timer, job.Done, job.Cost),
            (lj.Behaviour, lj.InOtherwise, lj.Step, lj.Phase, lj.Timer, lj.Done, lj.Cost));
        Assert.Equal(job.Targets, lj.Targets);
        var lb = loaded.System<VillageSystem>().ById(c.Building.Id)!;
        var loadedHost = MatchKit.Host(loaded);
        Assert.Equal(progress, loaded.System<VillageSystem>().WorkOf(lb).Progress(new WorkContext(loaded.System<VillageSystem>(), lw, lb)));
        var salt = set.Registry.Get("good", "saltBav");
        int before = lb.OutputStock.GetCount(salt);
        // both matches on, tick by tick in step, until the loaded one has its salt
        int produced = -1;
        for (int i = 0; i < 3200 && produced < 0; i++)
        {
            c.Step();
            var events = Tick(loadedHost);
            Assert.Equal(c.World.ComputeStateHash(), loaded.ComputeStateHash());
            if (events.OfType<BuildingStockChanged>().Any(e => e.Id == lb.Id)) produced = (int)loaded.Tick;
        }
        Assert.Equal(c.Produced, produced);
        Assert.Equal(c.WorkStart + 3500, produced);
        Assert.True(lb.OutputStock.GetCount(salt) == before + 1 || lw.CarriedGood == salt);
        Assert.Equal(c.World.ComputeStateHash(), loaded.ComputeStateHash());
    }

    /// <summary>
    /// The computer player's site test (<c>SearchConstructionPlace.FitsCellFlags</c> S 0052eab0, which both its candidate scan
    /// and its re-check before placing ask) refuses a site whose flags fit but whose rules refuse, as the place command does.
    /// </summary>
    [Heavy]
    [Fact]
    public void TheComputerPlayersSiteTestAsksThePlacementRules()
    {
        if (Load("salzfeld") is not { } set) return;
        try { ComputerSiteTest(set); }
        finally { set.Unload(); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ComputerSiteTest(ModSet set)
    {
        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        int bavarians = set.Registry.Get("tribe", "bavarians").Id;
        // player 0 a Bavarian computer
        var setup = MatchKit.Setup(map, (i, s) => i == 0 ? s with { Kind = SlotKind.Computer, Tribe = bavarians, AiLevel = Math.Max(1, s.AiLevel) } : s);
        var world = new World(set.Simulation!, setup, new WorldInputs(set.Registry, map.Map));
        var ai = world.System<ComputerPlayerSystem>().AiPlayers.First(p => p.GamePlayer.Index == 0);
        var entry = set.Registry.Get("building", Key);
        var d = entry.As<BuildingDef>();
        var q = world.System<MapSystem>().Query;
        var near = HexGrid.Spiral(world.System<VillageSystem>().Buildings.First(b => b.Owner == 0).Cell, 16)
            .First(c => q.CanPlaceBuildingTypeAt(d, c, 0));
        var far = HexGrid.Spiral(world.System<VillageSystem>().Buildings.First(b => b.Owner == 0).Cell, 16)
            .First(c => q.CanPlaceBuildingAt(d.Size, c, 0) && !q.CanPlaceBuildingTypeAt(d, c, 0));
        Assert.True(SearchConstructionPlace.FitsCellFlags(ai, entry.Id, near));
        Assert.False(SearchConstructionPlace.FitsCellFlags(ai, entry.Id, far));
        // the far site's flags fit: the Oxen Breeding, of the same size and without rules, passes the original's test there
        var ox = set.Registry.Get("building", "oxenBreeding");
        Assert.Equal(d.Size, ox.As<BuildingDef>().Size);
        Assert.True(SearchConstructionPlace.FitsCellFlags(ai, ox.Id, far));
    }

    /// <summary>
    /// The base game with the shipped mods present but off: the registry checksum is the original data's, nothing is recorded
    /// of the named implementations, and a match writes no job record and hashes nothing of the village's remake state.
    /// </summary>
    [Heavy]
    [Fact]
    public void WithoutTheModTheBaseGameRecordsWritesAndHashesNothingNew()
    {
        if (Load() is not { } set) return;
        try
        {
            Assert.DoesNotContain(set.Mods, m => m.Id == "salzfeld");
            Assert.Equal(MatchKit.Registry.Checksum, set.Registry.Checksum);
            Assert.Null(set.Simulation!.Named.Record);
            var map = MatchKit.Map(Map);
            var world = MatchKit.Build(map, MatchKit.Setup(map) with { GodPlayers = new[] { 0 } });
            var host = MatchKit.Host(world);
            host.Step(300);
            var remake = world.System<VillageRemakeStateSystem>();
            var w = new ChecksumWriter();
            remake.WriteChecksum(w);
            Assert.Equal(new ChecksumWriter().Value, w.Value);
            var save = new SaveWriter(0x400);
            remake.Save(save);
            Assert.DoesNotContain("Remake Work Jobs", System.Text.Encoding.ASCII.GetString(save.ToArray()));
            var loaded = World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(host.Save(), MatchKit.Registry));
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        }
        finally { set.Unload(); }
    }
}
