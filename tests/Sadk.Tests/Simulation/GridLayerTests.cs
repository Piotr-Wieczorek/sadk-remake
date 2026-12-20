using System.Diagnostics;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using Sadk.Session.Net;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Declared grid layers (docs/remake/mod-api.md M7, api-15; <see cref="GridLayerStore"/>): a test mod's layer of the map, one
/// per player and one on the vertices, written in its ticks (<see cref="GridWriter"/>), sized to the map, read by name in the
/// simulation and from the grid mirror, through save and load with every state hash part equal, through the threaded host's
/// mirror, and in a lockstep pair over the loopback. A match of the base game declares none and writes nothing of them.
/// </summary>
public sealed class GridLayerTests
{
    const string MapName = "MP_2P_steinfjord";

    static SimulationSource Layers => SimulationSource.Of("gridtest", typeof(HeatLayer), typeof(ScentLayer), typeof(WetLayer), typeof(CartObjects), typeof(GridWriter));

    static SimulationCatalog Catalog() => MatchKit.Catalog(Layers);

    static World Build(LoadedMap map, SimulationCatalog? catalog = null) => MatchKit.Build(map, MatchKit.Setup(map), catalog ?? Catalog());

    // every declared plane of the live world against the mirror's copy, and the reads by name on both sides
    static void AssertMirrored(World world, IMapView shown)
    {
        foreach (var layer in world.GridLayers.Declared)
            for (int p = 0; p < layer.PlaneCount; p++)
            {
                int player = layer.PerPlayer ? p : -1;
                if (!Read(shown, layer, player).SequenceEqual(layer.Bytes(player)))
                    Assert.Fail($"{layer.Layer} (player {player}) differs from the live layer after tick {world.Tick}");
            }
    }

    static ReadOnlySpan<byte> Read(IMapView map, GridLayer layer, int player) => layer.ElementBytes switch
    {
        1 => map.Layer<byte>(layer.Layer, player),
        2 => System.Runtime.InteropServices.MemoryMarshal.AsBytes(map.Layer<ushort>(layer.Layer, player)),
        8 => System.Runtime.InteropServices.MemoryMarshal.AsBytes(map.Layer<long>(layer.Layer, player)),
        _ => System.Runtime.InteropServices.MemoryMarshal.AsBytes(map.Layer<int>(layer.Layer, player)),
    };

    [Fact]
    public void TheCatalogRefusesALayerOfAMapGridsNameOrOfAManagedType()
    {
        var named = SimulationCatalog.Build(new[] { SimulationSource.Of("gridtest", typeof(HeightsAgain), typeof(ManagedLayer), typeof(BadObjects)) });
        Assert.Contains(named.Diagnostics.Errors, d => d.Message.Contains("heights") && d.Message.Contains("name of a grid of the map"));
        Assert.Contains(named.Diagnostics.Errors, d => d.Message.Contains("gridtest.managed") && d.Message.Contains("no unmanaged type"));
        Assert.Contains(named.Diagnostics.Errors, d => d.Message.Contains("objects.gridtest.bad") && d.Message.Contains("not EntityId"));
        Assert.Empty(SimulationCatalog.Build(new[] { Layers }).Diagnostics.Errors);
    }

    [Fact]
    public void ABaseMatchDeclaresNoLayerAndWritesNothingOfThem()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var world = MatchKit.Build(map);
        Assert.False(world.GridLayers.Active);
        Assert.Empty(world.GridLayers.Declared);
        Assert.DoesNotContain(world.CheckParts, p => p.StartsWith(GridLayerStore.CheckPart, StringComparison.Ordinal));
        Assert.Equal(world.Systems.Count + 1, world.ComputeStateHashes().Count);
        // the published grids are the catalog's, the map's own
        Assert.Equal(world.Catalog.Grids.Count, world.GridLayers.Published.Count);
        var host = MatchKit.Host(world);
        host.Step(20);
        var save = SaveGame.Parse(host.Save(), MatchKit.Registry);
        Assert.False(save.Extensions.ContainsKey(GridLayerStore.SectionId));
    }

    [Fact]
    public void DeclaredLayersAreSizedToTheMapAndReadByNameAsTheMapsOwn()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var world = Build(map);
        var grids = world.GridLayers;
        Assert.True(grids.Active);
        Assert.Equal(new[] { HeatLayer.Name, ScentLayer.Name, WetLayer.Name, CartObjects.Name }.Order(StringComparer.Ordinal), grids.Declared.Select(l => l.Layer.Name));
        var heat = grids.Layer<int>(HeatLayer.Name);
        var scent = grids.Layer<ushort>(ScentLayer.Name);
        var wet = grids.Layer<byte>(new MapLayer(WetLayer.Name));
        var live = world.Map!;
        Assert.Equal((live.Width, live.Height), (heat.Width, heat.Height));
        Assert.Equal((live.VertexWidth, live.VertexHeight), (wet.Width, wet.Height));
        Assert.Equal(MatchSetup.SlotCount, scent.PlaneCount);
        Assert.Throws<ArgumentException>(() => grids.Layer<long>(HeatLayer.Name));
        Assert.Throws<KeyNotFoundException>(() => grids.Layer<int>("gridtest.none"));
        Assert.Throws<ArgumentOutOfRangeException>(() => scent.Set(1, 1, 3, player: MatchSetup.SlotCount));
        // nothing written: no plane held, reads give zeros
        Assert.False(heat.Holds());
        Assert.Equal(0, heat.At(3, 4));
        Assert.True(heat.Values().ToArray().All(v => v == 0));
        MatchKit.Host(world).Step(60);
        Assert.True(heat.Holds());
        Assert.True(scent.Holds(0) && scent.Holds(1));
        Assert.False(scent.Holds(2) || wet.Holds());
        // by name on the live map: a declared layer and one of the map's own
        Assert.True(live.Layer<int>(new MapLayer(HeatLayer.Name)).SequenceEqual(heat.Values()));
        Assert.True(live.Layer<ushort>(new MapLayer(ScentLayer.Name), 1).SequenceEqual(scent.Values(1)));
        Assert.True(live.Layer<int>(MapLayer.Heights).SequenceEqual(live.Heights));
        Assert.True(live.Layer<uint>(MapLayer.ConstructionFlags, 0).Length == live.Width * live.Height);
        Assert.True(live.Layer<int>(new MapLayer("gridtest.none")).IsEmpty);
        Assert.Throws<ArgumentException>(() => live.Layer<long>(MapLayer.Heights).Length);
        // the object layers by entity kind: a mod's kind its declared layer, the map's own kinds their CellLayer
        Assert.Equal(MapLayer.Objects(CellLayer.Building), MapLayer.ObjectsOf(EntityKind.Building));
        Assert.Equal(new MapLayer(CartObjects.Name), MapLayer.ObjectsOf(CartObjects.Kind));
        Assert.Same(grids.Layer<EntityId>(CartObjects.Name), grids.ObjectsOf(CartObjects.Kind));
        Assert.Null(grids.ObjectsOf(new EntityKind("gridtest.none")));
        Assert.Equal(new EntityId(1000 + 55), live.ObjectAt(new MapPos(55 * 3 % live.Width, 2), CartObjects.Kind));
        Assert.Equal(EntityId.None, live.ObjectAt(new MapPos(1, 1), new EntityKind("gridtest.none")));
        for (int y = 0; y < live.Height; y += 9)
            for (int x = 0; x < live.Width; x += 4)
                foreach (var (kind, layer) in new[] { (EntityKind.Flag, CellLayer.Flag), (EntityKind.Building, CellLayer.Building), (EntityKind.Street, CellLayer.Street), (EntityKind.Deposit, CellLayer.Deposit) })
                    Assert.Equal(live.ObjectAt(new MapPos(x, y), layer), live.ObjectAt(new MapPos(x, y), kind));
        // in the check's parts and the state hashes, after the world's own values
        Assert.Equal(GridLayerStore.CheckPart, world.CheckParts[1]);
        Assert.Equal(GridLayerStore.CheckPart, world.ComputeStateHashes()[^1].Id);
        Assert.Contains(world.Identity.Named!, n => n.Name == $"{GridLayerTypes.Registry}:{HeatLayer.Name}");
    }

    /// <summary>
    /// The map's object layers by entity kind (core.game's readers ask by the kind): a base kind's reads, rows and writes are its
    /// <see cref="CellLayer"/>'s; a mod's kind's go to its declared layer, marked for the patches and kept by a save; a kind
    /// without a layer reads as empty and refuses a write.
    /// </summary>
    [Fact]
    public void TheMapsObjectsAreReadAndWrittenByKind()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var world = Build(map);
        var host = MatchKit.Host(world);
        host.Step(30);
        var live = world.System<Core.Game.Map.MapSystem>();
        var kinds = new[] { (EntityKind.Flag, CellLayer.Flag), (EntityKind.Building, CellLayer.Building), (EntityKind.Street, CellLayer.Street), (EntityKind.Deposit, CellLayer.Deposit) };
        for (int y = 0; y < live.Height; y++)
            foreach (var (kind, layer) in kinds)
                Assert.True(live.ObjectsInRow(y, kind).SequenceEqual(live.ObjectsInRow(y, layer)), $"{kind}, row {y}");
        // a base kind's write is its layer's
        var cell = new MapPos(3, 4);
        var before = live.ObjectAt(cell, CellLayer.Deposit);
        live.SetObject(cell, EntityKind.Deposit, new EntityId(77));
        Assert.Equal(new EntityId(77), live.ObjectAt(cell, CellLayer.Deposit));
        live.ClearObject(cell, EntityKind.Deposit);
        Assert.Equal(EntityId.None, live.ObjectAt(cell, CellLayer.Deposit));
        live.SetObject(cell, CellLayer.Deposit, before);
        // a mod's kind's: its declared layer, a row of it, kept by the save
        var carts = world.GridLayers.ObjectsOf(CartObjects.Kind)!;
        live.SetObject(new MapPos(7, 9), CartObjects.Kind, new EntityId(4242));
        Assert.Equal(new EntityId(4242), carts.At(7, 9));
        Assert.Equal(new EntityId(4242), live.ObjectsInRow(9, CartObjects.Kind)[7]);
        var none = new EntityKind("gridtest.none");
        Assert.True(live.ObjectsInRow(9, none).IsEmpty);
        Assert.Throws<InvalidOperationException>(() => live.SetObject(cell, none, new EntityId(1)));
        var loaded = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(host.Save(), MatchKit.Registry));
        Assert.Equal(new EntityId(4242), loaded.System<Core.Game.Map.MapSystem>().ObjectAt(new MapPos(7, 9), CartObjects.Kind));
        live.ClearObject(new MapPos(7, 9), CartObjects.Kind);
        Assert.Equal(EntityId.None, live.ObjectAt(new MapPos(7, 9), CartObjects.Kind));
    }

    /// <summary>
    /// A save in the middle of the writes loads to the same world, part by part of the state hash, the layers' planes as they
    /// were (the planes not held still not held); both run on alike. A mod set without the layers loads the save with a warning
    /// per plane.
    /// </summary>
    [Fact]
    public void DeclaredLayersGoThroughSaveAndLoad()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var world = Build(map);
        var host = MatchKit.GameSpeedHost(world);
        host.Step(150);
        var bytes = host.Save();
        var save = SaveGame.Parse(bytes, MatchKit.Registry);
        Assert.True(save.Extensions.ContainsKey(GridLayerStore.SectionId));
        var loaded = World.Load(world.Catalog, MatchKit.Registry, save);
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        foreach (var layer in world.GridLayers.Declared)
        {
            var other = loaded.GridLayers.Declared.Single(l => l.Layer == layer.Layer);
            for (int p = 0; p < layer.PlaneCount; p++)
            {
                int player = layer.PerPlayer ? p : -1;
                Assert.Equal(layer.Holds(player), other.Holds(player));
                Assert.True(layer.Bytes(player).SequenceEqual(other.Bytes(player)), $"{layer.Layer} of {player}");
            }
        }
        Assert.DoesNotContain(loaded.BuildWarnings, w => w.Contains("grid layer"));
        var loadedHost = MatchKit.GameSpeedHost(loaded);
        host.Step(120);
        loadedHost.Step(120);
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        // resaved, the loaded world's save is the uninterrupted one's
        Assert.Equal(host.Save(), loadedHost.Save());
        // a mod set without the layers: the planes are skipped with a warning, the rest loads
        var without = World.Load(MatchKit.Catalog(SimulationSource.Of("gridtest", typeof(WetLayer))), MatchKit.Registry, save);
        Assert.Contains(without.BuildWarnings, w => w.Contains(HeatLayer.Name) && w.Contains("skipped"));
        Assert.False(without.GridLayers.Layer<byte>(WetLayer.Name).Holds());
    }

    /// <summary>
    /// The synchronous host's grid mirror holds the declared layers as the map's own grids: after every record its copy equals
    /// the live layers, read by name through the shown world's map; mirroring changes nothing of the game.
    /// </summary>
    [Fact]
    public void TheMirrorFollowsTheDeclaredLayersRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var world = Build(map);
        var host = MatchKit.Host(world);
        var mirror = host.MirrorGrids();
        Assert.True(mirror.Mirrors(new MapLayer(HeatLayer.Name)) && mirror.Mirrors(new MapLayer(ScentLayer.Name)) && mirror.Mirrors(new MapLayer(WetLayer.Name)));
        AssertMirrored(world, mirror);
        long patches = 0;
        for (int t = 0; t < 130; t++)
        {
            foreach (var r in host.Step(1).Records)
                foreach (var patch in r.Grids.Span)
                    if (patch.Layer.Name.StartsWith("gridtest.", StringComparison.Ordinal)) patches++;
            AssertMirrored(world, host.Shown.Map!);
        }
        // the object layers by entity kind on the mirror, the map's own kinds and the carts'
        var live = world.Map!;
        for (int y = 0; y < live.Height; y += 5)
            for (int x = 0; x < live.Width; x += 3)
            {
                var c = new MapPos(x, y);
                Assert.Equal(live.ObjectAt(c, CartObjects.Kind), mirror.ObjectAt(c, CartObjects.Kind));
                Assert.Equal(live.ObjectAt(c, EntityKind.Building), mirror.ObjectAt(c, EntityKind.Building));
                Assert.Equal(live.ObjectAt(c, EntityKind.Flag), ((IMapView)mirror).ObjectAt(c, EntityKind.Flag));
            }
        Assert.Contains(Enumerable.Range(0, live.Width), x => mirror.ObjectAt(new MapPos(x, 2), CartObjects.Kind).IsValid);
        Assert.True(patches >= 130, $"{patches} patches of the declared layers");
        var plain = Build(map);
        MatchKit.Host(plain).Step(130);
        Assert.Equal(plain.ComputeStateHash(), world.ComputeStateHash());
    }

    /// <summary>
    /// On the simulation thread, against a main thread that takes the records at random moments: the mirror, fed the taken
    /// records' patches, is the declared layers of the world at the last taken record (the replay's: the stop discards the
    /// records not taken).
    /// </summary>
    [Heavy]
    [Fact]
    public void TheThreadedHostsMirrorIsTheLayersAtTheLastTakenRecord()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var world = Build(map);
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options(world.System<VillageSystem>().GameConfig.GameSpeed) with
        {
            Timestamp = () => Stopwatch.GetTimestamp() * 400, LongestSleepMilliseconds = 1,
        });
        var mirror = host.MirrorGrids();
        host.StartThread();
        var r = new Random(5);
        int end = -1;
        var watch = Stopwatch.StartNew();
        try
        {
            while (host.Clock.Tick < 600)
            {
                Assert.True(watch.Elapsed.TotalMinutes < 5, $"tick {host.Clock.Tick} after five minutes");
                if (r.Next(3) == 0) Thread.Sleep(r.Next(0, 4));
                foreach (var record in host.Advance(0, 0).Records)
                    if (!record.BetweenTicks) end = record.Tick;
            }
        }
        finally
        {
            host.StopThread();
        }
        var again = Build(map);
        var sync = MatchKit.GameSpeedHost(again);
        while (again.Tick < end) sync.Step();
        Assert.Equal(end, again.Tick);
        AssertMirrored(again, mirror);
    }

    /// <summary>
    /// Two peers over the loopback, each with its world and driver on the map, the layers written in every tick: the same
    /// checks at every net tick, the declared layers' parts among them, and no desync.
    /// </summary>
    [Fact]
    public void ALockstepPairWithDeclaredLayersStaysEqual()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var catalog = Catalog();
        var setup = MatchKit.Setup(map, (i, s) => i switch
        {
            0 => s with { Kind = SlotKind.LocalHuman },
            1 => s with { Kind = SlotKind.RemoteHuman },
            _ => s,
        });
        var hub = new LoopbackHub();
        var options = new NetSessionOptions { Name = "host", PingSeconds = null, ReconnectSeconds = 0, Resyncs = 0 };
        var hostSession = NetSession.Host(hub.Host(), catalog.Commands, options, setup, Array.Empty<(string, string)>());
        // the joiner has the map under the host's name
        var clientSession = NetSession.Join(hub.Join(), catalog.Commands, options with { Name = "c1", Guid = NetGuid.New(), FindMap = (_, name) => name });
        var sessions = new[] { hostSession, clientSession };
        void Pump(Func<bool> done)
        {
            for (int i = 0; i < 400 && !done(); i++)
                foreach (var s in sessions) s.Pump();
            Assert.True(done(), $"the session did not reach the expected state: {clientSession.Failure}");
        }
        Pump(() => clientSession.LocalSlot >= 0);
        Assert.True(hostSession.StartLoading());
        Pump(() => sessions.All(s => s.LoadingRequested));
        var worlds = sessions.Select(s => new World(catalog, s.LocalSetup, new WorldInputs(MatchKit.Registry, map.Map) { MatchSettings = s.MatchSettings })).ToArray();
        var hosts = sessions.Select((s, i) =>
        {
            var h = new SimHost(worlds[i], s, SimKit.Options() with { LocalPlayer = s.LocalPlayer, LongestSleepMilliseconds = 50 });
            s.StateHashes = worlds[i].ComputeStateHashes;
            s.CheckParts = worlds[i].CheckParts;
            return h;
        }).ToArray();
        Pump(() => sessions.All(s => s.State == NetSessionState.GameRunning));
        Assert.Contains(GridLayerStore.CheckPart, worlds[0].CheckParts);
        for (int round = 0; round < 100_000 && worlds.Any(w => w.Tick < 300); round++)
            for (int i = 0; i < 2; i++)
                if (worlds[i].Tick < 300) hosts[i].Step(1);
        Assert.All(worlds, w => Assert.True(w.Tick >= 300, $"stopped at tick {w.Tick}"));
        Assert.True(worlds[0].GridLayers.Layer<int>(HeatLayer.Name).Holds());
        Assert.Equal(hosts[0].Log.Checksums, hosts[1].Log.Checksums);
        Assert.Equal(worlds[0].ComputeStateHashes(), worlds[1].ComputeStateHashes());
        Assert.True(sessions.All(s => s.InSync), hostSession.ChecksumReport);
        Assert.DoesNotContain(sessions.SelectMany(s => s.Notices), n => n.Kind is SessionNoticeKind.Desync or SessionNoticeKind.Error);
    }

    /// <summary>
    /// A difference in a declared layer is seen in its own part of the state hashes and of the check, and nowhere else.
    /// </summary>
    [Fact]
    public void ALayersDifferenceIsSeenInItsOwnPart()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var a = Build(map);
        var b = Build(map);
        MatchKit.Host(a).Step(10);
        MatchKit.Host(b).Step(10);
        Assert.Equal(a.ComputeStateHashes(), b.ComputeStateHashes());
        var heat = b.GridLayers.Layer<int>(HeatLayer.Name);
        heat.Set(5, 5, heat.At(5, 5) + 1);
        var differ = a.ComputeStateHashes().Zip(b.ComputeStateHashes()).Where(p => p.First != p.Second).Select(p => p.First.Id).ToList();
        Assert.Equal(new[] { GridLayerStore.CheckPart }, differ);
        int part = Enumerable.Range(0, a.CheckParts.Count).Single(i => a.ComputePartHash(i) != b.ComputePartHash(i));
        Assert.StartsWith(GridLayerStore.CheckPart, a.CheckParts[part], StringComparison.Ordinal);
    }

    /// <summary>
    /// Writing, reading (by handle, by name, by entity kind), the dirty tracking's hand-over and the check's pieces allocate nothing
    /// once the planes are made and a kind's layer was looked up.
    /// </summary>
    [Fact]
    public void TheLayersSteadyWritesAndHashesAllocateNothing()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var world = Build(map);
        var heat = world.GridLayers.Layer<int>(HeatLayer.Name);
        var scent = world.GridLayers.Layer<ushort>(ScentLayer.Name);
        var live = world.Map!;
        var grids = world.GridLayers.Published.Where(g => g.Layer.Name.StartsWith("gridtest.", StringComparison.Ordinal)).ToList();
        var changes = new List<GridChange>(4096);
        long total = 0;
        var parts = Enumerable.Range(0, world.CheckParts.Count).Where(k => world.CheckParts[k].StartsWith(GridLayerStore.CheckPart, StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(parts);
        void Round(int t)
        {
            heat.Set(t % heat.Width, t % heat.Height, t);
            scent.Set(t % heat.Width, 3, (ushort)t, player: t & 1);
            heat.Fill(new GridRect(t % 20, 4, t % 20 + 3, 9), t);
            long sum = heat.At(4, 4) + heat.Values()[t] + scent.Values(1)[t] + live.ObjectAt(new MapPos(t % heat.Width, 2), CartObjects.Kind).Value
                + live.ObjectAt(new MapPos(t % heat.Width, 2), EntityKind.Building).Value + live.Layer<int>(MapLayer.Territory)[t];
            changes.Clear();
            foreach (var g in grids) g.TakeChanges(world, changes);
            total += sum;
            foreach (int k in parts) world.ComputePartHash(k);
        }
        for (int t = 0; t < 50; t++) Round(t);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int t = 50; t < 250; t++) Round(t);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.NotEqual(0, total);
    }
}
