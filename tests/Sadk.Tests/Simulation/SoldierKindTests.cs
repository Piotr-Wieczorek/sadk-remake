using System.Text;
using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using SimTestTypes;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

using Registry = Sadk.Engine.Registry.Registry;

/// <summary>
/// The soldier kinds (docs/remake/mods.md §14.6): the base game's two are the original's sword and bow with their numbers; a
/// mod's third kind (<see cref="Pikemen"/>) is defined, trained by the mod (<see cref="PikeTraining"/>), garrisoned, sent to
/// attack and fights, and a match with it saves and loads in step. Skipped without a conversion.
/// </summary>
public sealed class SoldierKindTests(ITestOutputHelper output)
{
    [Fact]
    public void TheBaseKindsAreTheOriginalsSwordAndBow()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var military = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded)).System<MilitarySystem>();
        Assert.Equal(new[] { (SoldierKindNames.Sword, 0, false, 6, 2), (SoldierKindNames.Bow, 1, true, 0, 1) },
            military.Kinds.Select(k => (k.Name, k.Id, k.Ranged, k.GroupCap, k.DepotSpawnsPerRound)));
        Assert.Equal(SoldierKind.BaseCount, military.KindCount);
        Assert.Equal(new[] { SoldierKind.Sword }, military.MeleeKinds);
        Assert.Equal(new[] { SoldierKind.Sword, SoldierKind.Bow }, military.TargetOrder);
        // the base kinds' group strike is the original's formula (S 005735b0), the gathering slot S 00576b80's
        var q = new GroupStrikeQuery(0, false, 3, 10, 4, true, StrikeRules.Superiority);
        Assert.Equal(StrikeRules.StrikeMultiplier(false, 3, 10, 4, true), military.Kinds[0].Kind.StrikeMultiplier(q));
        Assert.Equal(1f, military.Kinds[1].Kind.StrikeMultiplier(q with { Ranged = true }));
        Assert.Equal((0, 1, 2, 0, 0), (military.Kinds[0].Kind.GatheringSlot(0, 0, false), military.Kinds[1].Kind.GatheringSlot(0, 0, true),
            military.Kinds[1].Kind.GatheringSlot(1, 0, true), military.Kinds[1].Kind.GatheringSlot(0, 2, true), military.Kinds[1].Kind.GatheringSlot(1, 1, true)));
    }

    [Theory]
    [InlineData(typeof(ClashingSoldierKind), "share the number 1")]
    [InlineData(typeof(GappedSoldierKind), "without a gap")]
    public void AKindUnderATakenNumberOrAfterAGapIsRefused(Type kind, string message)
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var e = Assert.ThrowsAny<Exception>(() => MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded), MatchKit.Catalog(SimulationSource.Of("pikes", kind))));
        Assert.Contains(message, Flatten(e));
    }

    [Fact]
    public void AGoodOfAKindNoModRegistersIsRefused()
    {
        if (PikeRegistry.Value is not { } registry) return;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var e = Assert.ThrowsAny<Exception>(() => new World(MatchKit.Catalog(), MatchKit.WithoutComputers(map), new WorldInputs(registry, map.Map)));
        Assert.Contains("which no mod registers", Flatten(e));
    }

    static string Flatten(Exception e) => e.InnerException is { } inner ? e.Message + " / " + Flatten(inner) : e.Message;

    /// <summary>
    /// The registry with the mod's pikemen: for every tribe a pikeman good per level of its swords (the sword's good as the
    /// parent, kind 2), and the military table's third kind holding them.
    /// </summary>
    static readonly Lazy<Registry?> PikeRegistry = new(() => MatchKit.RegistryWith(r =>
    {
        var config = (MilitaryConfigDef)r.Get(BaseKinds.Config, BaseKinds.MilitaryConfigKey).Definition!;
        var swords = new List<(RegistryEntry Tribe, int Level, RegistryEntry Good)>();
        foreach (var tribe in r.Entries(BaseKinds.Tribe))
            for (int level = 0; level <= SoldierTable.GetMaxSoldierLevel(config, tribe, SoldierKind.Sword); level++)
                if (SoldierTable.GetSoldier(config, tribe, SoldierKind.Sword, level)?.Entry is { } sword) swords.Add((tribe, level, sword));
        var xml = new StringBuilder("<Defs>");
        foreach (var key in swords.Select(s => s.Good.Key).Distinct())
            xml.Append($"""<Good key="pikes.{key}" parent="{key}"><Soldier Kind="{Pikemen.Number}"/></Good>""");
        xml.Append("</Defs>");
        Assert.Empty(XmlDefinitions.Apply(r, "pikes", DataSubStage.Definitions, new[] { ("defs/pikes.xml", Encoding.UTF8.GetBytes(xml.ToString())) }));
        config.SoldierKinds.Add(new SoldierKindTable());
        foreach (var (tribe, level, sword) in swords)
        {
            var pike = r.Get(BaseKinds.Good, "pikes." + sword.Key);
            config.SetSoldier(Ref<TribeDef>.To(tribe), Pikemen.Number, level, Ref<GoodDef>.To(pike), ((GoodDef)pike.Definition!).Soldier.Health);
        }
    }));

    static SimulationCatalog PikeCatalog => MatchKit.Catalog(SimulationSource.Of("pikes", typeof(Pikemen), typeof(PikeTraining)));

    [Heavy]
    [Fact]
    public void AModsKindIsTrainedGarrisonedSentToAttackAndFights()
    {
        if (PikeRegistry.Value is not { } registry) return;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var world = new World(PikeCatalog, MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0, 1 } }, new WorldInputs(registry, map.Map));
        var village = world.System<VillageSystem>();
        var military = world.System<MilitarySystem>();
        var training = world.System<PikeTraining>();
        Assert.Equal(3, military.KindCount);
        Assert.Equal(new[] { SoldierKind.Sword, Pikemen.Number }, military.MeleeKinds);
        Assert.Equal(new[] { SoldierKind.Sword, Pikemen.Number, SoldierKind.Bow }, military.TargetOrder);
        Assert.Equal(3, military.Kinds[Pikemen.Number].GroupCap);
        var events = new List<(int Tick, SimEvent Event)>();
        void Step(World w)
        {
            w.BeginTick();
            w.UpdateSystems();
            if (w == world)
                foreach (var e in w.TakeEvents()) events.Add((w.Tick, e));
            else w.TakeEvents();
        }
        void Run(int ticks, Func<bool>? until = null)
        {
            for (int i = 0; i < ticks; i++)
            {
                Step(world);
                if (until?.Invoke() == true) return;
            }
        }

        // player 1's guard house of swords, player 0's two of pikemen (the mod sets the kind; the base game's toggle knows two)
        var net = world.System<StreetNetSystem>();
        Building Place(int player, MapPos centre, Func<MapPos, bool>? accept = null)
        {
            var entry = registry.Get(BaseKinds.Building, "guardHouse");
            var q = world.System<MapSystem>().Query;
            foreach (var cell in Enumerable.Range(0, 5).SelectMany(d => d == 0 ? new[] { centre } : HexGrid.Ring(centre, d)))
                if ((accept is null || accept(cell)) && q.CanPlaceBuildingTypeAt((BuildingDef)entry.Definition!, cell, player)
                    && world.Execute(new PlaceBuilding(entry.OriginalId!.Value, cell.X, cell.Y), player).Accepted)
                {
                    var b = village.Buildings.Last(b => b.Owner == player);
                    var flag = net.FlagById(b.EntranceFlag)!.Cell;
                    var castle = net.FlagById(village.Buildings.First(c => c.Owner == player).EntranceFlag)!.Cell;
                    Assert.True(world.Execute(new StartStreet(flag.X, flag.Y, false), player).Accepted);
                    Assert.True(world.Execute(new ExtendStreet(castle.X, castle.Y), player).Accepted);
                    return b;
                }
            throw new InvalidOperationException($"no guard house of player {player} near {centre}");
        }
        var target = Place(1, new MapPos(62, 56));
        var own = new List<Building>();
        foreach (var centre in new[] { new MapPos(52, 56), new MapPos(53, 60) })
            own.Add(Place(0, centre, c => own.All(o => HexGrid.Distance(o.Cell, c) >= 3)));
        Run(40);
        foreach (var b in own) b.ChangeSoldierKind(Pikemen.Number);
        bool Pikes(Building b) => b.Military.Garrison.Count == military.Garrisons.WantedGarrison(b)
            && b.Military.Garrison.All(id => military.SoldierById(id) is { SoldierKind: Pikemen.Number } s && military.IsPresentInBuilding(s, true));
        bool Full(Building b) => b.Military.Garrison.Count == military.Garrisons.WantedGarrison(b)
            && b.Military.Garrison.All(id => military.SoldierById(id) is { } s && military.IsPresentInBuilding(s, true));
        Run(8000, () => own.All(Pikes) && Full(target));
        output.WriteLine($"garrisoned at {world.Tick}: trained {training.Trained}, own {string.Join(", ", own.Select(b => b.Military.Garrison.Count))}, target {target.Military.Garrison.Count}");
        Assert.True(own.All(Pikes), "the pikemen's buildings did not fill with pikemen");
        Assert.True(training.Trained > 0);

        // the attack: only pikemen can go, so the base game's counts see them (the availability counts every kind); asked with the
        // attack's own cache, which a save keeps (the menu's transient cache is in neither a save nor the state hash)
        Assert.Equal(0, military.AttackDispatch.Availability(0, target, true));
        Span<int> counts = stackalloc int[military.KindCount];
        Assert.True(military.AttackDispatch.CountAttackersByKind(0, target, 1f, true, true, counts) > 0);
        Assert.True(counts[Pikemen.Number] > 0 && counts[SoldierKind.Sword] == 0 && counts[SoldierKind.Bow] == 0, $"counts {string.Join(", ", counts.ToArray())}");
        Assert.True(world.Execute(new StartAttack(target.Id.Value, 1f), 0).Accepted);
        var fight = Assert.Single(military.Fights);
        Assert.True(fight.Sides[0].CountByKind[Pikemen.Number] > 0);
        Assert.Equal(fight.Sides[0].Soldiers.Count, fight.Sides[0].CountByKind[Pikemen.Number]);
        bool pikeGroup = false, pikeStrike = false;
        Run(3000, () =>
        {
            pikeGroup |= military.Groups.Any(g => g.Kind == Pikemen.Number && g.Side == 0);
            pikeStrike |= events.Any(e => e.Event is StrikeLanded s && military.SoldierById(s.Attacker)?.SoldierKind == Pikemen.Number);
            return pikeGroup && pikeStrike;
        });
        output.WriteLine($"first pike strike at {world.Tick}");
        Assert.True(pikeGroup, "no group of pikemen");
        Assert.True(pikeStrike, "no pikeman struck");
        Assert.True(military.Groups.Where(g => g.Kind == Pikemen.Number).All(g => g.Members.Count <= 3 || fight.Sides[1].Soldiers.Count == 0));

        // a save in the fight holds the pikemen's counts in the fight's tail, and the loaded match goes on in step
        var save = world.Save(world.CurrentClock);
        Assert.True(save.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Fight.KindsTail)) >= 0, "the fight's kinds tail is not in the save");
        var loaded = World.Load(world.Catalog, registry, SaveGame.Parse(save, registry));
        Assert.Empty(loaded.BuildWarnings);
        Assert.Equal(save, loaded.Save(loaded.CurrentClock));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        var again = loaded.System<MilitarySystem>().Fights.Single();
        Assert.Equal(fight.Sides[0].EverAddedByKind, again.Sides[0].EverAddedByKind);
        Assert.Equal(fight.Sides[0].CountByKind, again.Sides[0].CountByKind);
        for (int i = 0; i < 200; i++)
        {
            Step(world);
            Step(loaded);
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        }

        // the fight ends
        Run(12000, () => military.Fights.Count == 0);
        Assert.Empty(military.Fights);
        var ended = events.Select(e => e.Event).OfType<FightEnded>().Single(e => e.Fight == fight.Id);
        output.WriteLine($"ended at {world.Tick}: {ended.Outcome}");
    }
}
