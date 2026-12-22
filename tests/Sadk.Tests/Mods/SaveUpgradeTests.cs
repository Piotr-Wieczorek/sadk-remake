using System.Runtime.Loader;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using NavalCombatFix;
using NavalCombatFix.Combat;
using NavalCombatFix.Invasion;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// Saves made with the shipped mods of 0.3.3 (<see cref="ISaveUpgrade"/>, docs/remake/mods.md §10): what those mods kept in the
/// sections of their systems, and their states numbered from 0x100, are read into the components and named states of 0.4; a
/// section nobody reads is named as dropped. The old form is written by systems with the ids, members and record of 0.3.3's code
/// (<see cref="Old"/>). Skipped without a conversion.
/// </summary>
public sealed class SaveUpgradeTests
{
    /// <summary>
    /// The systems as 0.3.3 saved them.
    /// </summary>
    static class Old
    {
        [SimSystem("warehouseban.bans")]
        public sealed class Bans : SimSystem, ISaveSection
        {
            public readonly List<(long Depot, int Good)> All = [];

            public void Save(SaveWriter w)
            {
                w.Int32(All.Count);
                foreach (var (depot, good) in All) { w.Int64(depot); w.Int32(good); }
            }

            public void Load(SaveReader r, SaveLoad load) => throw new NotSupportedException();
        }

        [SimSystem("archery.wounds")]
        public sealed class Wounds : SimSystem, ISaveSection
        {
            public readonly SortedDictionary<long, int> Taken = new();

            public void Save(SaveWriter w)
            {
                w.Int32(Taken.Count);
                foreach (var (id, damage) in Taken) { w.Int64(id); w.Int32(damage); }
            }

            public void Load(SaveReader r, SaveLoad load) => throw new NotSupportedException();
        }

        [SimSystem("hill.state")]
        public sealed class HillState : SimSystem
        {
            [Saved] public int[] HeldTicks = new int[8];
        }

        [SimSystem("guild.ledger")]
        public sealed class Ledger : SimSystem
        {
            [Saved] public Dictionary<long, int> Planks = new();
            [Saved] public int CornBakes;
            [Saved] public int WorkshopOrdersServed = 1;
        }

        public sealed class Hold
        {
            [Saved] public EntityId Landing { get; set; } = EntityId.None;
            [Saved] public EntityId Fight { get; set; } = EntityId.None;
            [Saved] public int TakenSince { get; set; } = -1;
        }

        [SimSystem("navalcombatfix.combat")]
        public sealed class Combat : SimSystem
        {
            [Saved] public Dictionary<EntityId, EntityId> LentShips { get; set; } = new();
            [Saved] public Dictionary<EntityId, Hold> Holds { get; set; } = new();
            [Saved] public Dictionary<EntityId, int> WaitSince { get; set; } = new();
        }

        [SimSystem("navalcombatfix.invasion")]
        public sealed class Invasion : SimSystem
        {
            [Saved] public Dictionary<EntityId, int> WaitStarts { get; set; } = new();
        }
    }

    static World? Match(string map, params SimulationSource[] old)
    {
        if (!MatchKit.Available) return null;
        var loaded = MatchKit.Map(map);
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded), MatchKit.Catalog(old));
        world.TakeEvents();
        return world;
    }

    static World Load(World old, params SimulationSource[] mods) => Load(old.Save(old.CurrentClock), mods);

    static World Load(byte[] save, params SimulationSource[] mods) =>
        World.Load(MatchKit.Catalog(mods), MatchKit.Registry, SaveGame.Parse(save, MatchKit.Registry));

    // a shipped mod's simulation code the tests do not reference
    static SimulationSource Shipped(string id, string assembly) =>
        new(id, [new AssemblyLoadContext(assembly).LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "testmods", assembly, "bin", assembly + ".dll"))]);

    static object Member(object state, string name) => state.GetType().GetProperty(name)!.GetValue(state)!;

    [Fact]
    public void TheWarehouseBansOf033AreReadOntoTheDepots()
    {
        if (Match("MP_2P_steinfjord", SimulationSource.Of("warehouseban", typeof(Old.Bans))) is not { } old) return;
        var depot = old.System<VillageSystem>().DepotBuildings.First(b => b.Owner == 0).Id;
        old.System<Old.Bans>().All.AddRange([(depot.Value, 3), (depot.Value, 7), (999999, 3)]);      // the last: a depot that is gone
        var mod = new SimulationSource("warehouseban", [typeof(WarehouseBanMod.Bans).Assembly]);
        var now = Load(old, mod);
        Assert.Equal([(depot.Value, 3), (depot.Value, 7)], now.System<WarehouseBanMod.Bans>().All);
        Assert.Empty(now.DroppedMods);
        Assert.DoesNotContain(now.BuildWarnings, w => w.Contains("skipped"));
        // saved again it is a save of the present form, and the same match
        var again = Load(now, mod);
        Assert.Equal(now.ComputeStateHash(), again.ComputeStateHash());
        Assert.Equal(now.System<WarehouseBanMod.Bans>().All, again.System<WarehouseBanMod.Bans>().All);
    }

    [Fact]
    public void ASectionNobodyReadsIsNamedAsDropped()
    {
        if (Match("MP_2P_steinfjord", SimulationSource.Of("hill", typeof(Old.HillState))) is not { } old) return;
        var now = Load(old);
        Assert.Equal(["hill"], now.DroppedMods);
        Assert.Contains(now.BuildWarnings, w => w.Contains("hill.state"));
    }

    [Fact]
    public void TheGuildsPlanksOf033AreReadOntoTheBuildings()
    {
        if (Match("MP_2P_steinfjord", SimulationSource.Of("guild", typeof(Old.Ledger))) is not { } old) return;
        var building = old.System<VillageSystem>().Buildings.First(b => b.Owner == 0).Id;
        var ledger = old.System<Old.Ledger>();
        ledger.Planks[building.Value] = 2;
        ledger.CornBakes = 5;
        var now = Load(old, new SimulationSource("guild", [typeof(GuildMod.GuildLedger).Assembly]));
        Assert.Equal(2, now.Components.Get<GuildMod.Planks>(building, GuildMod.PlanksType.Name)!.Count);
        Assert.Equal(5, now.System<GuildMod.GuildLedger>().CornBakes);
        Assert.Empty(now.DroppedMods);
    }

    [Fact]
    public void TheHeldTicksAndTheWoundsOf033AreRead()
    {
        if (Match("MP_2P_steinfjord", SimulationSource.Of("hill", typeof(Old.HillState)), SimulationSource.Of("archery", typeof(Old.Wounds))) is not { } old)
            return;
        var settler = old.System<SettlerSystem>().CreateSettler(0, old.System<VillageSystem>().Buildings.First(b => b.Owner == 0).Cell,
            MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Soldier }), false)!.Id;
        old.System<Old.HillState>().HeldTicks[1] = 120;
        old.System<Old.Wounds>().Taken[settler.Value] = 40;
        var now = Load(old, Shipped("hill", "HillMod"), Shipped("archery", "ArcheryMod"));
        Assert.Equal(120, Member(now.Components.Of(ComponentHolder.Player(1))!.Get("hill.held")!.State, "Ticks"));
        Assert.Null(now.Components.Of(ComponentHolder.Player(0))?.Get("hill.held"));
        Assert.Equal(40, Member(now.Components.Of(settler)!.Get("archery.wounds")!.State, "Taken"));
        Assert.Empty(now.DroppedMods);
    }

    [Fact]
    public void TheShipsOf033KeepTheirInvasionsPickupsAndDocks()
    {
        if (Match("MP_6P_ship_ahoi", SimulationSource.Of("navalcombatfix", typeof(Old.Combat), typeof(Old.Invasion))) is not { } old) return;
        var navy = old.System<NavySystem>();
        var home = navy.HarbourById(new EntityId(155019))!;
        var route = new EntityId(175082);
        var invading = navy.CreateShip(0, home.Exits[0].Cell);
        var pickup = navy.CreateShip(0, home.Exits[0].Cell);
        var docked = navy.CreateShip(0, home.Exits[0].Cell);
        new ExpeditionContext(navy, invading).Enter(0x100 + 6);
        new MissionContext(navy, pickup).Enter(0x100);
        new FerryContext(navy, docked).Enter(0x100);
        var combat = old.System<Old.Combat>();
        combat.LentShips[invading.Id] = route;
        combat.Holds[pickup.Id] = new Old.Hold { Landing = home.Id, Fight = new EntityId(77), TakenSince = 9 };
        combat.WaitSince[pickup.Id] = 11;
        old.System<Old.Invasion>().WaitStarts[invading.Id] = 13;

        var now = Load(old, new SimulationSource("navalcombatfix", [typeof(CombatBook).Assembly]), Shipped("fleet", "FleetMod"));
        var ships = now.System<NavySystem>();
        Assert.Equal<int>(InvasionStates.Battle, ships.ShipById(invading.Id)!.ExpeditionState);
        Assert.Equal<int>(NavalMission.Pickup, ships.ShipById(pickup.Id)!.MilitaryState);
        Assert.Equal(ModStates.IdOf("fleet.docked"), ships.ShipById(docked.Id)!.State);
        var book = now.System<CombatBook>();
        Assert.Equal(route, Assert.Single(book.LentShips).Value);
        var hold = Assert.Single(book.Holds);
        Assert.Equal((pickup.Id, home.Id, new EntityId(77), 9), (hold.Key, hold.Value.Landing, hold.Value.Fight, hold.Value.TakenSince));
        Assert.Equal(11, book.WaitSince[pickup.Id]);
        Assert.Equal(13, now.System<InvasionSystem>().WaitStarts[invading.Id]);
        Assert.Empty(now.DroppedMods);
    }
}
