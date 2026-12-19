using Core.Game;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The world's component store (<see cref="ComponentStore"/>, mods.md §14.2): components on every kind of entity, on the
/// players and on the world; attached by kind and by operation; ticked in the holders' order after the last system; saved,
/// loaded and hashed by the store; dropped with their holder; and nothing written while there is none. The engine's rules
/// on a world of one test system, the entities' on a match of the base game.
/// </summary>
public sealed class ComponentStoreTests
{
    static readonly Type[] Types =
    [
        typeof(MarkType), typeof(LooseAge), typeof(WorldAge), typeof(PlayerAge), typeof(SettlerAge), typeof(FlagAge), typeof(StreetAge),
        typeof(PackageAge), typeof(DepositAge), typeof(AnimalAge), typeof(ShipAge), typeof(ThingAge),
    ];

    static World Small(params Type[] types) =>
        new(SimulationCatalog.Build(new[] { SimulationSource.Of("test", [typeof(TickLog), .. types]) }), new MatchSetup { Players = new[] { 0, 1 } });

    static void Tick(World w)
    {
        w.BeginTick();
        w.UpdateSystems();
    }

    static readonly EntityKind Thing = new("thing");

    static EntityAdded Added(long id) => new(new EntityId(id), Thing, null, 0, default, default, AddReason.Spawned);
    static EntityRemoved Removed(long id, RemoveReason reason = RemoveReason.Removed) => new(new EntityId(id), Thing, null, 0, default, default, reason);

    [Fact]
    public void AWorldWithoutComponentTypesDoesNothing()
    {
        var w = Small();
        Assert.False(w.Components.Active);
        Assert.Equal(0, w.Components.Count);
        Assert.Null(w.Components.Of(new EntityId(5)));
        Assert.Null(w.Components.OfWorld);
        Assert.Throws<ArgumentException>(() => w.Components.Attach(ComponentHolder.World, MarkType.Name));
    }

    [Fact]
    public void TheWorldAndThePlayersGetTheComponentsOfTheirKindAndTickAfterTheLastSystemInTheHoldersOrder()
    {
        var w = Small(typeof(WorldAge), typeof(PlayerAge), typeof(LooseAge), typeof(MarkType));
        w.TakeEvents();
        var store = w.Components;
        Assert.Equal(new[] { "test.age.world" }, store.OfWorld!.Select(c => c.Name));
        Assert.Equal(ComponentOrigin.Kind, store.OfWorld![0].Origin);
        // an operation attaches to holders of any kind; a mark does not tick
        store.Attach(ComponentHolder.Entity(new EntityKind("zeta"), new EntityId(1)), LooseAge.Name);
        store.Attach(ComponentHolder.Entity(new EntityKind("alpha"), new EntityId(5)), LooseAge.Name);
        store.Attach(ComponentHolder.Entity(new EntityKind("alpha"), new EntityId(2)), LooseAge.Name);
        store.Attach(ComponentHolder.Player(1), LooseAge.Name);
        store.Attach(ComponentHolder.Player(0), MarkType.Name);
        store.Attach(ComponentHolder.World, LooseAge.Name);
        // a player gets the components of its kind when it joins (core.game's player table announces it)
        var log = w.System<TickLog>();
        log.Emit.Add(new PlayerAdded(1, "b", false, default, null, 1, -1));
        log.Emit.Add(new PlayerAdded(0, "a", false, default, null, 0, -1));
        Tick(w);
        Assert.Equal(new[] { "test.age.loose", "test.age.player" }, store.OfPlayer(1)!.Select(c => c.Name));
        log.Log.Clear();
        Tick(w);
        string[] order =
        [
            "system", "the world test.age.loose", "the world test.age.world",
            "player 0 test.age.player", "player 1 test.age.loose", "player 1 test.age.player",
            "alpha 2 test.age.loose", "alpha 5 test.age.loose", "zeta 1 test.age.loose",
        ];
        Assert.Equal(order, w.System<TickLog>().Log);
        Assert.Equal((2, 2), (store.Get<AgeState>(ComponentHolder.Player(1), LooseAge.Name)!.Age, store.Get<AgeState>(ComponentHolder.Player(1), "test.age.player")!.Age));
        // the table of one type, in the holders' order
        Assert.Equal(new[] { "the world", "player 1", "alpha 2", "alpha 5", "zeta 1" }, store.All(LooseAge.Name).Select(c => c.Holder.ToString()));
        // what came is announced
        var attached = w.TakeEvents().OfType<ComponentAttached>().Select(e => $"{e.Holder} {e.Component}").ToArray();
        Assert.Contains("player 0 test.mark", attached);
        Assert.Equal(8, attached.Length);
    }

    [Fact]
    public void AnOperationsComponentIsDetachedAgainAndOneOfTheKindStays()
    {
        var w = Small(typeof(WorldAge), typeof(MarkType));
        var store = w.Components;
        var mark = store.Attach(ComponentHolder.World, MarkType.Name);
        Assert.Same(mark, store.Attach(ComponentHolder.World, MarkType.Name));
        Assert.Equal(ComponentOrigin.Attached, mark.Origin);
        Assert.False(store.Detach(ComponentHolder.World, "test.age.world"));
        w.TakeEvents();
        Assert.True(store.Detach(ComponentHolder.World, MarkType.Name));
        Assert.False(mark.Live);
        Assert.False(store.Detach(ComponentHolder.World, MarkType.Name));
        Assert.Equal(new SimEvent[] { new ComponentDetached(ComponentHolder.World, MarkType.Name) }, w.TakeEvents());
        Assert.Equal(1, store.Count);
        // a holder without components is no longer in the store
        store.Attach(ComponentHolder.Player(0), MarkType.Name);
        store.Detach(ComponentHolder.Player(0), MarkType.Name);
        Assert.Null(store.OfPlayer(0));
    }

    [Fact]
    public void AnEntitysComponentsComeBeforeItsHandlersAndGoAfterThemAndStayThroughAChangeOfType()
    {
        var w = Small(typeof(ThingAge), typeof(MarkType));
        var store = w.Components;
        var log = w.System<TickLog>();
        var seen = new List<string>();
        w.On<EntityAdded>(log, e => seen.Add($"added {e.Id.Value}: {store.Of(e.Id)?.Count ?? 0}"));
        w.On<EntityRemoved>(log, e => seen.Add($"removed {e.Id.Value} {e.Reason}: {store.Of(e.Id)?.Count ?? 0}"));
        log.Emit.Add(Added(7));
        log.Emit.Add(Added(8));
        Tick(w);
        Assert.Equal(new[] { "added 7: 1", "added 8: 1" }, seen);
        var age = store.Get<AgeState>(new EntityId(7), "test.age.thing")!;
        Assert.Equal(1, age.Age);   // made when the event was delivered, ticked after the system
        store.Attach(ComponentHolder.Entity(Thing, new EntityId(7)), MarkType.Name).State.ToString();
        seen.Clear();
        log.Emit.Add(Removed(7, RemoveReason.TypeChanged));
        log.Emit.Add(new EntityAdded(new EntityId(7), Thing, null, 0, default, default, AddReason.TypeChanged));
        log.Emit.Add(Removed(8));
        Tick(w);
        Assert.Equal(new[] { "removed 7 TypeChanged: 2", "added 7: 2", "removed 8 Removed: 1" }, seen);
        Assert.Same(age, store.Get<AgeState>(new EntityId(7), "test.age.thing"));
        Assert.Equal(2, age.Age);
        Assert.Null(store.Of(new EntityId(8)));
        Assert.Equal(2, store.Count);
        // taken off and put back (the map editor's undo), announced again: the same states
        log.Emit.Add(Removed(7, RemoveReason.Detached));
        log.Emit.Add(new EntityAdded(new EntityId(7), Thing, null, 0, default, default, AddReason.Reattached));
        log.Emit.Add(Removed(7, RemoveReason.Reannounced));
        log.Emit.Add(new EntityAdded(new EntityId(7), Thing, null, 0, default, default, AddReason.Reannounced));
        Tick(w);
        Assert.Same(age, store.Get<AgeState>(new EntityId(7), "test.age.thing"));
        Assert.Equal(2, store.Count);
        log.Emit.Add(Removed(7));
        Tick(w);
        Assert.Equal(0, store.Count);
        Assert.Empty(store.All("test.age.thing"));
    }

    /// <summary>
    /// The store's bytes exist only while a component does: a world whose only component was detached again has the state
    /// hash, the lockstep check and the save of one that never had one, and the save has no section of the store.
    /// </summary>
    [Fact]
    public void WithNoComponentNothingIsWritten()
    {
        var plain = Small(typeof(MarkType), typeof(LooseAge));
        var used = Small(typeof(MarkType), typeof(LooseAge));
        byte[] before = plain.Save(default);
        used.Components.Attach(ComponentHolder.Player(1), LooseAge.Name);
        used.Components.Attach(ComponentHolder.World, MarkType.Name);
        Assert.NotEqual(plain.ComputeStateHash(), used.ComputeStateHash());
        Assert.NotEqual(plain.ComputePartHash(0), used.ComputePartHash(0));
        Assert.True(used.Save(default).Length > before.Length);
        used.Components.Detach(ComponentHolder.Player(1), LooseAge.Name);
        used.Components.Detach(ComponentHolder.World, MarkType.Name);
        Assert.Equal(plain.ComputeStateHash(), used.ComputeStateHash());
        Assert.Equal(plain.ComputeStateHashes(), used.ComputeStateHashes());
        Assert.Equal(plain.ComputePartHash(0), used.ComputePartHash(0));
        Assert.Equal(before, used.Save(default));
        for (int i = 0; i < 3; i++)
        {
            Tick(plain);
            Tick(used);
            Assert.Equal(plain.ComputeStateHash(), used.ComputeStateHash());
            Assert.Equal(plain.TakeEvents().Where(e => e is not (ComponentAttached or ComponentDetached)),
                used.TakeEvents().Where(e => e is not (ComponentAttached or ComponentDetached)));
        }
    }

    /// <summary>
    /// The hot paths (mod-api §4.5): asking for the components of an entity that has none, and a tick over states that
    /// tick, allocate nothing in steady state.
    /// </summary>
    [Fact]
    public void LookupsAndTheTickAllocateNothing()
    {
        var w = new World(SimulationCatalog.Build(new[] { SimulationSource.Of("test", typeof(QuietAge), typeof(MarkType)) }),
            new MatchSetup { Players = new[] { 0, 1 } });
        var store = w.Components;
        for (int i = 1; i <= 500; i++) store.Attach(ComponentHolder.Entity(Thing, new EntityId(i)), QuietAge.Name);
        store.Attach(ComponentHolder.Entity(Thing, new EntityId(1)), MarkType.Name);
        for (int i = 0; i < 3; i++) Tick(w);
        w.TakeEvents();
        long sum = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int t = 0; t < 100; t++)
        {
            Tick(w);
            for (int i = 400; i < 1400; i++)
                if (store.Of(new EntityId(i)) is { } set) sum += set.Count;
            sum += store.Get<MarkState>(new EntityId(1), MarkType.Name)!.Value;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(100 * 101, sum);
        Assert.Equal(103, store.Get<QuietState>(new EntityId(500), QuietAge.Name)!.Age);
    }

    // ── on a match of the base game ────────────────────────────────────────────────────────────────────────────────────

    static readonly string[] Kinds = ["settler", "flag", "street", "package", "deposit", "animal", "ship"];

    sealed record Match(World World, Sadk.Session.SimHost Host, Dictionary<string, SortedSet<long>> Live);

    /// <summary>
    /// MP_2P_steinfjord with its computer players and every test type; the living entities of the kinds, by the events.
    /// </summary>
    static Match? Open()
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, catalog: MatchKit.Catalog(SimulationSource.Of("comptest", Types)));
        var live = Kinds.ToDictionary(k => k, _ => new SortedSet<long>());
        void Follow(SimEvent e)
        {
            if (e is EntityAdded a && live.TryGetValue(a.Kind.Name, out var ids)) ids.Add(a.Id.Value);
            else if (e is EntityRemoved r && r.Reason != RemoveReason.TypeChanged && live.TryGetValue(r.Kind.Name, out ids)) ids.Remove(r.Id.Value);
        }
        foreach (var e in world.TakeEvents()) Follow(e);
        world.On<SimEvent>(world.System<VillageSystem>(), Follow);
        return new Match(world, MatchKit.GameSpeedHost(world), live);
    }

    /// <summary>
    /// Every flag, street, package, deposit, animal, ship and settler of a running match has the component of its kind, from
    /// the map's own entities on, and none is left behind by an entity that went: the store's holders are the living
    /// entities by the events, each still found in the world, and the settlers' and the flags' are the systems' own lists.
    /// </summary>
    [Fact]
    public void EveryEntityOfAKindHasItsComponentAndTakesItAlong()
    {
        if (Open() is not { } m) return;
        var store = m.World.Components;
        void Check()
        {
            foreach (string kind in Kinds)
            {
                var holders = store.All($"test.age.{kind}").Select(c => c.Holder).ToList();
                Assert.All(holders, h => Assert.Equal(kind, h.Kind));
                Assert.Equal(m.Live[kind], holders.Select(h => h.Id));
                Assert.All(holders, h => Assert.True(m.World.TryGet<IEntityView>(h.EntityId, out _), $"{h} is not in the world"));
            }
            Assert.Equal(m.World.System<SettlerSystem>().All.Select(s => s.Id.Value).Order(), store.All("test.age.settler").Select(c => c.Holder.Id));
            Assert.Equal(m.World.System<StreetNetSystem>().Flags.Select(f => f.Id.Value).Order(), store.All("test.age.flag").Select(c => c.Holder.Id));
        }
        Check();
        Assert.NotEmpty(m.Live["flag"]);
        Assert.NotEmpty(m.Live["deposit"]);
        for (int i = 0; i < 6; i++)
        {
            m.Host.Step(250);
            Check();
        }
        Assert.NotEmpty(m.Live["settler"]);
        Assert.NotEmpty(m.Live["street"]);
        Assert.NotEmpty(m.Live["package"]);
        // a state made with its entity has ticked since
        var first = store.All("test.age.flag")[0];
        Assert.True(((AgeState)first.State).Age > 0);
        Assert.Equal(1500, store.Get<AgeState>(ComponentHolder.World, "test.age.world")!.Age);
        Assert.Equal(1500, store.Get<AgeState>(ComponentHolder.Player(0), "test.age.player")!.Age);
    }

    /// <summary>
    /// The save round trip (mods.md §14.2's proof): a match with components of every kind, by kind and by operation, is
    /// saved with the store's section, loads without a warning into the same states, saves to the same bytes again, and
    /// the loaded match stays in step with the uninterrupted one; a state enters the state hash and the lockstep check.
    /// </summary>
    [Fact]
    public void AMatchWithComponentsIsSavedAndLoadedAndStaysInStep()
    {
        if (Open() is not { } m) return;
        var store = m.World.Components;
        m.Host.Step(400);
        var settler = m.World.System<SettlerSystem>().All.First();
        store.Ensure<MarkState>(settler.Id, MarkType.Name)!.Value = 7;
        ((MarkState)store.Attach(ComponentHolder.Player(1), MarkType.Name).State).Value = 8;
        ((MarkState)store.Attach(ComponentHolder.World, MarkType.Name).State).Value = 9;
        var flag = m.World.System<StreetNetSystem>().Flags.OrderBy(f => f.Id.Value).First();
        Assert.Equal("flag", store.Attach(flag.Id, LooseAge.Name)!.Holder.Kind);
        Assert.Null(store.Attach(new EntityId(long.MaxValue - 1), MarkType.Name));   // no such entity
        m.Host.Step(100);
        byte[] save = m.Host.Save();
        var parsed = SaveGame.Parse(save, m.World.Registry!);
        Assert.True(parsed.Extensions.ContainsKey(ComponentStore.SectionId));
        var loaded = World.Load(m.World.Catalog, m.World.Registry!, parsed);
        Assert.Empty(loaded.BuildWarnings);
        var other = loaded.Components;
        Assert.Equal(store.Count, other.Count);
        Assert.Equal(7, other.Get<MarkState>(settler.Id, MarkType.Name)!.Value);
        Assert.Equal(8, other.Get<MarkState>(ComponentHolder.Player(1), MarkType.Name)!.Value);
        Assert.Equal(9, other.Get<MarkState>(ComponentHolder.World, MarkType.Name)!.Value);
        Assert.Equal(ComponentOrigin.Attached, other.Of(settler.Id)!.Get(MarkType.Name)!.Origin);
        Assert.Equal(ComponentOrigin.Kind, other.Of(settler.Id)!.Get("test.age.settler")!.Origin);
        Assert.Equal(100, other.Get<AgeState>(flag.Id, LooseAge.Name)!.Age);
        foreach (string kind in Kinds)
            Assert.Equal(store.All($"test.age.{kind}").Select(c => (c.Holder, ((AgeState)c.State).Age)),
                other.All($"test.age.{kind}").Select(c => (c.Holder, ((AgeState)c.State).Age)));
        var host = MatchKit.GameSpeedHost(loaded);
        host.Flush();
        Assert.Equal(save, host.Save());
        Assert.Equal(m.World.ComputeStateHashes(), loaded.ComputeStateHashes());
        // 80 ticks: the base game's settler orders part some 140 ticks after a load (AiSaveTests; the original's post-load)
        for (int i = 0; i < 80; i++)
        {
            m.Host.Step(1);
            host.Step(1);
            Assert.Equal(m.World.ComputeStateHashes(), loaded.ComputeStateHashes());
            Assert.Equal(m.World.ComputeStateHash(), loaded.ComputeStateHash());
            Assert.Equal(m.World.ComputeNetTickCheck(0), loaded.ComputeNetTickCheck(0));
        }
        Assert.Equal(m.Host.Save(), host.Save());
        // a state is part of the state hash and of the lockstep check's first part
        uint hash = m.World.ComputeStateHash(), part = m.World.ComputePartHash(0);
        store.Get<MarkState>(ComponentHolder.Player(1), MarkType.Name)!.Value++;
        Assert.NotEqual(hash, m.World.ComputeStateHash());
        Assert.NotEqual(part, m.World.ComputePartHash(0));
    }

    /// <summary>
    /// A save made with components loads in a mod set without their types: the match goes on without them, with a warning
    /// per component.
    /// </summary>
    [Fact]
    public void ASaveLoadsWithoutTheComponentsMod()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), MatchKit.Catalog(SimulationSource.Of("comptest", typeof(MarkType))));
        var host = MatchKit.Host(world);
        host.Step(3);
        ((MarkState)world.Components.Attach(ComponentHolder.World, MarkType.Name).State).Value = 3;
        var without = World.Load(MatchKit.Catalog(SimulationSource.Of("comptest", typeof(LooseAge))), world.Registry!, SaveGame.Parse(host.Save(), world.Registry!));
        Assert.Contains(without.BuildWarnings, x => x.Contains("the world had the component test.mark"));
        Assert.Equal(0, without.Components.Count);
    }
}
