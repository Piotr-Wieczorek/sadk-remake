using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Rendering.Selection;
using Core.Game.Sacrifices;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// The military's acceptance mods (the accessibility pass, round 1), each loaded as a player's mod after core.game on the
/// converted installation and played in a match on MP_2P_ladybird_isle (player 0 a Bavarian with god mode's instant build):
/// the archery tower (idea 1, <c>src/Mods/Archery</c>: a building's shot kills an enemy carrier through the dying
/// path), the garrison slots (idea 7, <c>src/Mods/GarrisonSlots</c>: a garrison policy named by the types and a
/// component), the Doctrine of the Human Wave (idea 13, <c>src/Mods/HumanWave</c>: the group superiority as a rule
/// that knows the striker's owner). Each uses only <c>[ModApi]</c> members and no Harmony. Skipped without a conversion.
/// </summary>
[Collection("harmony")]
public sealed class MilitaryModTests : IDisposable
{
    const string Map = "MP_2P_ladybird_isle";

    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet? Load(string folder, string id)
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return null;
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", folder);
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, id, Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target, true);
        }
        var catalog = ModCatalog.Scan(new[] { ModTestKit.CoreGame() }, kit.ModsFolder, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { id });
        Assert.Empty(errors);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        return ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add }, order);
    }

    static World Match(ModSet set, string tribe = "bavarians")
    {
        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        int bavarians = set.Registry.Get("tribe", tribe).Id;
        var setup = MatchKit.Setup(map, (i, s) => i == 0 ? s with { Tribe = bavarians }
            : s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s) with { GodPlayers = new[] { 0 } };
        var world = new World(set.Simulation!, setup, new WorldInputs(set.Registry, map.Map));
        world.TakeEvents();
        return world;
    }

    // a building of the type for player 0 near its castle, with a street to the castle's flag when one is asked for; by the
    // place command, or (byMenu false: a type play reaches by an upgrade, which the command refuses as the build menu does
    // not offer it) as map scripts place buildings
    static Building Place(World world, RegistryEntry type, bool street, bool byMenu = true)
    {
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var q = world.System<MapSystem>().Query;
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!.Cell;
        foreach (var c in HexGrid.Spiral(castle.Cell, 16))
        {
            if (HexGrid.Distance(c, castle.Cell) < 4 || !q.CanPlaceBuildingTypeAt(type.As<BuildingDef>(), c, 0)) continue;
            var path = new List<MapPos>();
            if (street && (!((IStreetNetQueries)net).PreviewStreet(0, StreetType.Land, new[] { castleFlag }, HexGrid.Step(c, 1), path) || path.Count < 2)) continue;
            if (byMenu) Assert.True(world.Execute(new PlaceBuilding(type.Id, c.X, c.Y), 0).Accepted);
            else village.PlaceBuilding(world.System<PlayerTable>()[0], type, c);
            if (street) Assert.NotNull(net.BuildStreet(0, new[] { castleFlag }.Concat(path).ToList(), StreetType.Land));
            return village.BuildingAt(c)!;
        }
        throw new InvalidOperationException("no site");
    }

    [Heavy]
    [Fact]
    public void AnArcheryTowerShootsAnEnemyCarrierThatDiesWithItsSkeleton()
    {
        if (Load("ArcheryMod", "archery") is not { } set) return;
        PlayArchery(set);
        Assert.True(set.Unload().Clean);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlayArchery(ModSet set)
    {
        // the upgrade is data: each tribe's watchtower names its tower, which costs what the idea says
        var tower = set.Registry.Get("building", "archery.towerBav");
        Assert.Same(tower, set.Registry.Get("building", "watchTowerBav").As<BuildingDef>().Military.Upgrade?.Entry);
        Assert.Equal(new[] { ("plank", 2), ("coinBav", 1), ("crossbow", 1) },
            tower.As<BuildingDef>().Construction.Cost.Select(c => (c.Good!.Entry!.Key, c.Amount)));
        Assert.Equal("archery.towerScots", set.Registry.Get("building", "watchTower").As<BuildingDef>().Military.Upgrade?.Entry?.Key);

        var world = Match(set);
        var b = Place(world, tower, false, byMenu: false);
        Assert.True(b.Finished);
        // an enemy carrier three cells away
        var carrierGood = set.Registry.Entries(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Carrier });
        var cell = HexGrid.Spiral(b.Cell, 4).First(c => HexGrid.Distance(c, b.Cell) == 3 && world.System<MapSystem>().InMap(c));
        var carrier = world.System<SettlerSystem>().CreateSettler(1, cell, carrierGood, false)!;
        Assert.NotNull(carrier);
        var host = MatchKit.Host(world);
        var events = new List<SimEvent>();
        // the first wound is the carrier's component: a save holds it, and the loaded match runs on in step
        for (int i = 0; i < 3000 && WoundsOf(world, carrier.Id) == 0; i++) events.AddRange(host.Step(1).Records.SelectMany(r => r.Events.ToArray()));
        int wounded = WoundsOf(world, carrier.Id);
        Assert.True(wounded > 0 && !carrier.IsDying, $"wounded {wounded}");
        var bytes = host.Save();
        var loaded = World.Load(set.Simulation!, set.Registry, SaveGame.Parse(bytes, set.Registry));
        Assert.Empty(loaded.BuildWarnings);
        Assert.Equal(wounded, WoundsOf(loaded, carrier.Id));
        var loadedHost = MatchKit.Host(loaded);
        loadedHost.Flush();
        Assert.Equal(bytes, loadedHost.Save());
        for (int i = 0; i < 20; i++)
        {
            events.AddRange(host.Step(1).Records.SelectMany(r => r.Events.ToArray()));
            loadedHost.Step(1);
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        }
        for (int i = 0; i < 3000 && !carrier.IsDying; i++) events.AddRange(host.Step(1).Records.SelectMany(r => r.Events.ToArray()));
        Assert.True(carrier.IsDying, "the carrier was not killed");
        // 30 life points and the bow's damage: several arrows, some of them misses by the bow roll and the distance
        var shots = events.OfType<ProjectileAdded>().Where(e => e.Source == b.Id).ToList();
        Assert.All(shots, s => Assert.Equal(carrier.Id, s.Target));
        Assert.True(shots.Count >= 3, $"{shots.Count} arrows");
        Assert.Equal(shots.Count, ShotsOf(b));
        // the arrow that kills is the last; the tower rests after it
        Assert.Contains(events.OfType<StrikeLanded>(), e => e.Target == carrier.Id && e.Damage > 0);
        Assert.True(CooldownOf(b) > 200, $"the tower rests {CooldownOf(b)} ticks");
        // the dying path: the skeleton doodad 14 ticks in, the settler erased as died
        var dying = new List<SimEvent>();
        for (int i = 0; i < 200 && world.System<SettlerSystem>().ById(carrier.Id) is not null; i++)
            dying.AddRange(host.Step(1).Records.SelectMany(r => r.Events.ToArray()));
        Assert.Contains(dying.OfType<EntityRemoved>(), e => e.Id == carrier.Id && e.Reason == RemoveReason.Died);
        Assert.Empty(world.Components.All("archery.wounds"));   // the wounds went with the carrier
        if (world.System<SettlerSystem>().SkeletonDoodad is not null)
            Assert.Contains(dying.OfType<EntityAdded>(), e => e.Kind == EntityKind.Doodad && e.Reason == AddReason.Spawned);
    }

    /// <summary>
    /// The tower's range is the Bavarian crossbowman's of its level (7 cells at level 1, <c>rangeOf="bavarians"</c>) plus the
    /// bonus setting (2): a carrier placed 9 cells away is shot at on the first tick; one placed 10 cells away is never shot
    /// while it stands farther than 9 (it may walk closer).
    /// </summary>
    [Heavy]
    [Fact]
    public void AnArcheryTowerReachesTwoCellsBeyondTheCrossbowman()
    {
        if (Load("ArcheryMod", "archery") is not { } set) return;
        PlayArcheryRange(set);
        Assert.True(set.Unload().Clean);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlayArcheryRange(ModSet set)
    {
        var crossbow = set.Registry.Get("good", "good_bowSoldierCrossBow1").As<GoodDef>().Soldier!.BowRange;
        Assert.Equal(7, crossbow);
        foreach (int distance in new[] { 9, 10 })
        {
            var world = Match(set);
            var b = Place(world, set.Registry.Get("building", "archery.towerBav"), false, byMenu: false);
            var carrierGood = set.Registry.Entries(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Carrier });
            var map = world.System<MapSystem>();
            var cell = HexGrid.Spiral(b.Cell, distance + 1).First(c => HexGrid.Distance(c, b.Cell) == distance && map.InMap(c)
                && !map.HasBits(c, GridBits.Blocked | GridBits.Building | GridBits.Water));
            var carrier = world.System<SettlerSystem>().CreateSettler(1, cell, carrierGood, false)!;
            var host = MatchKit.Host(world);
            // the carrier's distance on every tick an arrow leaves at it
            var shotAt = new List<int>();
            for (int i = 0; i < 200 && !carrier.IsDying; i++)
            {
                int d = HexGrid.Distance(carrier.Cell, b.Cell);
                if (host.Step(1).Records.SelectMany(r => r.Events.ToArray()).OfType<ProjectileAdded>().Any(s => s.Source == b.Id && s.Target == carrier.Id))
                    shotAt.Add(d);
            }
            Assert.All(shotAt, d => Assert.True(d <= 9, $"shot at {d} cells"));
            if (distance == 9) Assert.Equal(9, shotAt.FirstOrDefault());
        }
    }

    /// <summary>
    /// The watchtower is no territory building, so the original's menu for it has no upgrade; with the archery mod its type has
    /// one, and the selection offers it on the first free button (<see cref="SelectionRules.OffersUpgrade"/>); its block reason is
    /// 0 and the command turns it into the archery tower.
    /// </summary>
    [Heavy]
    [Fact]
    public void TheWatchtowerOffersItsUpgradeInItsMenu()
    {
        if (Load("ArcheryMod", "archery") is not { } set) return;
        PlayWatchtowerMenu(set);
        Assert.True(set.Unload().Clean);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlayWatchtowerMenu(ModSet set)
    {
        var world = Match(set);
        var b = Place(world, set.Registry.Get("building", "watchTowerBav"), false);
        Assert.True(b.Finished);
        Assert.True(world.TryGet<IBuildingView>(b.Id, out var view));
        var kind = SelectionRules.BuildingKind(world, 0, view);
        var original = SelectionRules.Actions(kind, true);
        Assert.Equal(GameActions.BuildingDestroy, original[0]);
        Assert.DoesNotContain(GameActions.BuildingUpgrade, original);
        var target = new Core.Game.ReadModel.Queries.UpgradeTargetOf(b.Id).Answer(world);
        Assert.Equal("archery.towerBav", target?.Key);
        Assert.True(SelectionRules.OffersUpgrade(kind, original, target));
        Assert.Equal(0, world.View<IUpgradeQueries>()!.GetUpgradeBlockReason(b.Id));
        // an enemy's menu (attack) never gets it, nor does a building without an upgrade target
        Assert.False(SelectionRules.OffersUpgrade(SelectionKind.Attack, SelectionRules.Actions(SelectionKind.Attack, true), target));
        var castle = world.System<VillageSystem>().Buildings.First(c => c.Owner == 0);
        Assert.False(SelectionRules.OffersUpgrade(SelectionKind.Depot, SelectionRules.Actions(SelectionKind.Depot, true),
            new Core.Game.ReadModel.Queries.UpgradeTargetOf(castle.Id).Answer(world)));
        Assert.True(world.Execute(new StartUpgrade(b.Id.Value), 0).Accepted);
        Assert.True(b.Upgrade.Active);
        Assert.Equal("archery.towerBav", b.Upgrade.Target?.Key);
    }

    // the mod's state type is the mod's; the test reads it through reflection, as the mod is loaded in its own context
    // the mod is loaded from its folder, so its state is read by name
    static int WoundsOf(World world, EntityId settler) =>
        world.Components.Get<ComponentState>(settler, "archery.wounds") is { } w ? (int)w.GetType().GetProperty("Taken")!.GetValue(w)! : 0;

    static int ShotsOf(Building b) => (int)b.Component("archery.shooter")!.State.GetType().GetProperty("Shots")!.GetValue(b.Component("archery.shooter")!.State)!;

    static int CooldownOf(Building b) => (int)b.Component("archery.shooter")!.State.GetType().GetProperty("Cooldown")!.GetValue(b.Component("archery.shooter")!.State)!;

    [Heavy]
    [Fact]
    public void AGarrisonPolicyKeepsSlotsByLevel()
    {
        if (Load("GarrisonSlotsMod", "garrisonslots") is not { } set) return;
        PlaySlots(set);
        Assert.True(set.Unload().Clean);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlaySlots(ModSet set)
    {
        var guardHouse = set.Registry.Get("building", "guardHouseBav");
        Assert.Equal("garrisonslots.slots", guardHouse.As<BuildingDef>().Military.Garrison.Use);
        Assert.NotNull(set.Simulation!.Named.Record);
        var world = Match(set);
        var military = world.System<MilitarySystem>();
        // every zone keeps its full garrison (the far and medium zones' default fractions 0.1 and 0.3 keep one or none)
        Assert.True(world.Execute(new SetFarAllocationFactor(1f), 0).Accepted);
        Assert.True(world.Execute(new SetMediumAllocationFactor(1f), 0).Accepted);
        var b = Place(world, guardHouse, true);
        Assert.Equal("garrisonslots.slots", military.Garrisons.PolicyOf(b.Definition).GetType().GetCustomAttribute<SlotImplementationAttribute>()!.Name);
        int limit = b.Definition.Military.SoldierLimit;
        // the default slots are the original's garrison: one soldier each
        Assert.Equal(Garrisons.Capacity(b), military.Garrisons.CapacityOf(b));
        int wantedBefore = military.Garrisons.WantedGarrison(b);
        // slot 0 set by hand to level index 0 holds four
        int setSlot0 = 0 * 8 + 0 + 1;
        Assert.Equal(CommandResult.Refused("not-owner"), world.Execute(new ComponentAction(b.Id.Value, "garrisonslots.slots", setSlot0), 1));
        Assert.True(world.Execute(new ComponentAction(b.Id.Value, "garrisonslots.slots", setSlot0), 0).Accepted);
        Assert.Equal(limit - 1 + 4, military.Garrisons.CapacityOf(b));
        int wanted = military.Garrisons.WantedGarrison(b);
        Assert.True(wanted > wantedBefore, $"wanted {wanted}, before {wantedBefore}");
        var host = MatchKit.Host(world);
        host.Step(30 * (military.Config.Limits.GarrisonAllocationPeriod + 1));
        Assert.Equal(wanted, b.Military.Garrison.Count + b.Orders.Count);
        var tribe = military.Garrisons.TribeOf(0)!;
        int levelZero = b.Military.Garrison.Count(id => military.SoldierById(id) is { } s && military.LevelOf(s) == 0)
            + b.Orders.Count(o => SoldierTable.FindSoldierLevel(military.Config, tribe, o.Good) == 0)
            + b.Military.Slots[2].Orders.Count(o => SoldierTable.FindSoldierLevel(military.Config, tribe, o.Good) == 0);
        int waiting = b.Military.Slots[2].Waiting.Count(id => military.SoldierById(id) is { } s && military.LevelOf(s) == 0);
        Assert.True(levelZero + waiting >= 4, $"{levelZero} of level 0, {waiting} on their way");
        // the exchanges complete: the newcomers enter, the strong soldiers walk back
        for (int i = 0; i < 3000 && b.Military.Garrison.Count(id => military.SoldierById(id) is { } s && military.LevelOf(s) == 0) < 4; i++) host.Step(1);
        Assert.Equal(4, b.Military.Garrison.Count(id => military.SoldierById(id) is { } s && military.LevelOf(s) == 0));
        Assert.Equal(wanted, b.Military.Garrison.Count);
        // the slots are the building's state: a save loads with them
        var loaded = World.Load(set.Simulation, set.Registry, SaveGame.Parse(host.Save(), set.Registry));
        Assert.Equal(limit - 1 + 4, loaded.System<MilitarySystem>().Garrisons.CapacityOf(loaded.System<VillageSystem>().ById(b.Id)!));
    }

    /// <summary>
    /// The Egyptians' swordsmen have one level (military.lua names level 0 alone), so their first level is also their
    /// strongest: every slot of a guard house of theirs holds four, a default slot as one set by hand to that level (the
    /// maintainer's report of 2026-11-05 and decision of 2026-11-09); switched to bowmen, who have three levels, a default
    /// slot holds one again.
    /// </summary>
    [Heavy]
    [Fact]
    public void AnEgyptianSwordSlotHoldsFourAlsoByDefault()
    {
        if (Load("GarrisonSlotsMod", "garrisonslots") is not { } set) return;
        PlayEgyptianSlots(set);
        Assert.True(set.Unload().Clean);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlayEgyptianSlots(ModSet set)
    {
        var world = Match(set, "egyptians");
        var military = world.System<MilitarySystem>();
        Assert.True(world.Execute(new SetFarAllocationFactor(1f), 0).Accepted);
        Assert.True(world.Execute(new SetMediumAllocationFactor(1f), 0).Accepted);
        var b = Place(world, set.Registry.Get("building", "guardHouseClay"), true);
        var tribe = military.Garrisons.TribeOf(0)!;
        Assert.Equal(0, b.SoldierKind);
        Assert.Equal(0, SoldierTable.GetMaxSoldierLevel(military.Config, tribe, 0));
        int limit = b.Definition.Military.SoldierLimit;
        Assert.Equal(4 * limit, military.Garrisons.CapacityOf(b));
        Assert.Equal(4 * limit, military.Garrisons.WantedGarrison(b));
        // set by hand to the only level: the same four
        Assert.True(world.Execute(new ComponentAction(b.Id.Value, "garrisonslots.slots", 0 * 8 + 0 + 1), 0).Accepted);
        Assert.Equal(4 * limit, military.Garrisons.CapacityOf(b));
        var host = MatchKit.Host(world);
        int Present() => b.Military.Garrison.Count(id => military.SoldierById(id) is { } s && military.Garrisons.IsPresentInBuilding(s, true));
        for (int i = 0; i < 8000 && Present() < 4 * limit; i++) host.Step(1);
        Assert.Equal(4 * limit, Present());
        Assert.Equal(4 * limit, b.Military.Garrison.Count);
        // bowmen have three levels: the default slots hold one each, the hand-set slot its four
        Assert.True(world.Execute(new ToggleSoldierKind(b.Id.Value), 0).Accepted);
        Assert.Equal(limit - 1 + 4, military.Garrisons.CapacityOf(b));
    }

    [Heavy]
    [Fact]
    public void HandSetSlotsOfTwoLevelsAreSuppliedAtTheirLevels()
    {
        if (Load("GarrisonSlotsMod", "garrisonslots") is not { } set) return;
        PlayMixedSlots(set);
        Assert.True(set.Unload().Clean);
    }

    // slot 0 set to the top level, slot 1 to four of level 0, right after placing: the supply sends each order its level, so no
    // more top soldiers come than the top slot and the default slots take, and slot 1 fills with level 0 (the maintainer saw
    // the strongest come first)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlayMixedSlots(ModSet set)
    {
        var world = Match(set);
        var military = world.System<MilitarySystem>();
        Assert.True(world.Execute(new SetFarAllocationFactor(1f), 0).Accepted);
        Assert.True(world.Execute(new SetMediumAllocationFactor(1f), 0).Accepted);
        var b = Place(world, set.Registry.Get("building", "guardHouseBav"), true);
        var tribe = military.Garrisons.TribeOf(0)!;
        int top = SoldierTable.GetMaxSoldierLevel(military.Config, tribe, b.SoldierKind);
        Assert.True(top > 0);
        int TopNow() => b.Military.Garrison.Count(id => military.SoldierById(id) is { } s && military.LevelOf(s) == top)
            + b.Orders.Count(o => SoldierTable.FindSoldierLevel(military.Config, tribe, o.Good) == top);
        int topBefore = TopNow();
        Assert.True(world.Execute(new ComponentAction(b.Id.Value, "garrisonslots.slots", 0 * 8 + top + 1), 0).Accepted);
        Assert.True(world.Execute(new ComponentAction(b.Id.Value, "garrisonslots.slots", 1 * 8 + 0 + 1), 0).Accepted);
        var host = MatchKit.Host(world);
        int most = 0;
        string when = "";
        for (int i = 0; i < 4000 && b.Military.Garrison.Count(id => military.SoldierById(id) is { } s && military.LevelOf(s) == 0) < 4; i++)
        {
            host.Step(1);
            if (TopNow() > most)
            {
                most = TopNow();
                when = $"tick {i}: garrison [{string.Join(", ", b.Military.Garrison.Select(id => military.SoldierById(id) is { } s ? $"{military.LevelOf(s)}{(military.Garrisons.IsPresentInBuilding(s, true) ? "" : " on the way")}" : "?"))}], orders [{string.Join(", ", b.Orders.Select(o => $"{SoldierTable.FindSoldierLevel(military.Config, tribe, o.Good)} slot {o.SoldierSlot}"))}]";
            }
        }
        // the top slot's one, and one in each default slot (a default slot takes the strongest available)
        int allowed = topBefore + 1 + (Garrisons.Capacity(b) - 2);
        Assert.True(most <= allowed, $"{most} top-level soldiers at once ({allowed} allowed); {when}");
        Assert.Equal(4, b.Military.Garrison.Count(id => military.SoldierById(id) is { } s && military.LevelOf(s) == 0));
    }

    [Heavy]
    [Fact]
    public void ASwitchOfTheSoldiersKindBringsTheHandSetLevels()
    {
        if (Load("GarrisonSlotsMod", "garrisonslots") is not { } set) return;
        PlayKindSwitch(set);
        Assert.True(set.Unload().Clean);
    }

    // every slot set by hand to level index 1 and filled with swordsmen, then the building switched to bowmen: the kind
    // exchange brings bowmen of level index 1 only (the maintainer saw the strongest come first and be exchanged again)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlayKindSwitch(ModSet set)
    {
        var world = Match(set);
        var military = world.System<MilitarySystem>();
        Assert.True(world.Execute(new SetFarAllocationFactor(1f), 0).Accepted);
        Assert.True(world.Execute(new SetMediumAllocationFactor(1f), 0).Accepted);
        var b = Place(world, set.Registry.Get("building", "guardHouseBav"), true);
        int slots = Garrisons.Capacity(b);
        for (int i = 0; i < slots; i++)
            Assert.True(world.Execute(new ComponentAction(b.Id.Value, "garrisonslots.slots", i * 8 + 1 + 1), 0).Accepted);
        var host = MatchKit.Host(world);
        int places = 2 * slots;
        bool Holds(int kind) => b.Military.Garrison.Count(id => military.SoldierById(id) is { } s && s.SoldierKind == kind
            && military.LevelOf(s) == 1 && military.Garrisons.IsPresentInBuilding(s, true)) == places;
        for (int i = 0; i < 6000 && !Holds(0); i++) host.Step(1);
        Assert.True(Holds(0), "the swordsmen of level index 1 did not fill the slots");

        Assert.True(world.Execute(new ToggleSoldierKind(b.Id.Value), 0).Accepted);
        var others = new SortedSet<string>();
        for (int i = 0; i < 8000 && !Holds(1); i++)
        {
            host.Step(1);
            foreach (var id in b.Military.Garrison)
                if (military.SoldierById(id) is { SoldierKind: 1 } s && military.LevelOf(s) != 1) others.Add($"bowman {id.Value} of level {military.LevelOf(s)}");
        }
        Assert.Empty(others);
        Assert.True(Holds(1), "the bowmen of level index 1 did not fill the slots");
    }

    /// <summary>
    /// The slots' client part (<c>src/Mods/GarrisonSlots/Client</c>), an extension of core.game's military box: the
    /// settler list shows one button per slot, a slot's places its soldiers, orders and empty places; the ring's choice sends
    /// the slot's command, after which the slot shows its four places, set by hand. Taken away with the mod.
    /// </summary>
    [Fact]
    public void TheMilitaryBoxShowsTheSlotsAndTheRingSetsOne()
    {
        if (Load("GarrisonSlotsMod", "garrisonslots") is not { } set) return;
        RegisterSlotsBox(set);
        PlaySlotsBox(set);
        // the extension is the mod's entry: unloading takes it away, no handle kept
        Assert.True(set.Unload().Clean);
        // no selected building: the box reads nothing of the world
        Renderer.BaseSelection.Ensure();
        Assert.Empty(InfoBoxes.Read(null!, SelectionKind.TerritoryBuilding, new SelectionTarget(GameSelection.None, EntityId.None))!.Extensions);
    }

    // the client part into the mod's context, its extension registered as its client entry does (core.game's client entry
    // needs a running Godot, so the test loads no client code through the mod set)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RegisterSlotsBox(ModSet set)
    {
        var sim = set.Mods.Single(m => m.Id == "garrisonslots").Code.Single(a => a.GetName().Name == "GarrisonSlotsMod");
        var client = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(sim)!
            .LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "testmods", "GarrisonSlotsMod.Client", "bin", "GarrisonSlotsMod.Client.dll"));
        client.GetType("GarrisonSlotsMod.SlotsBox")!.GetMethod("Register")!.Invoke(null, new object[] { set.Registries.For("garrisonslots") });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlaySlotsBox(ModSet set)
    {
        var world = Match(set);
        var b = Place(world, set.Registry.Get("building", "guardHouseBav"), true);
        var s = Renderer.BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => world.Execute(c, 0).Accepted);
        var host = MatchKit.Host(world);
        host.Step(world.System<MilitarySystem>().Config.Limits.GarrisonAllocationPeriod + 1);
        Assert.True(s.SelectAt(b.Cell));
        Assert.Equal(SelectionKind.TerritoryBuilding, s.Kind);
        MilitaryBoxPart Read() =>
            Assert.IsType<MilitaryBoxPart>(InfoBoxes.Read(world, s.Kind, s.Target, "", 0, s));
        var part = Read();
        // the mod's types live in its own load context: read through reflection
        var extension = Assert.Single(part.Extensions);
        Assert.Equal("SlotsBox", extension.GetType().Name);
        IReadOnlyList<object> Groups(object e) => ((System.Collections.IEnumerable)e.GetType().GetProperty("Groups")!.GetValue(e)!).Cast<object>().ToList();
        T Get<T>(object o, string name) => (T)o.GetType().GetProperty(name)!.GetValue(o)!;
        int slots = Garrisons.Capacity(b);
        var groups = Groups(extension);
        Assert.Equal(slots, groups.Count);
        Assert.Equal(slots, part.Content!.Capacity);
        Assert.Equal(slots, part.Content.Soldiers.Count);
        // the default slots: one place each, the soldier, its order, or empty; no unit to focus (the click is the ring)
        Assert.All(groups, g => Assert.Equal(-1, Get<int>(g, "Level")));
        Assert.All(groups, g => Assert.Single(Get<IReadOnlyList<Sadk.Presentation.Ui.GoodSlot>>(g, "Places")));
        Assert.All(part.Content.Soldiers, e => Assert.Null(e.Unit));
        int filled = b.Military.Garrison.Count + b.Orders.Count;
        Assert.Equal(Math.Min(slots, filled), groups.Count(g => Get<IReadOnlyList<Sadk.Presentation.Ui.GoodSlot>>(g, "Places")[0].Good is not null));
        // the ring of slot 0: the default (in force) and the tribe's levels of the building's kind
        var military = world.System<MilitarySystem>();
        int levels = SoldierTable.LevelRange(military.Config, military.Garrisons.TribeOf(0)!, b.SoldierKind, true).Count();
        var choices = ((System.Collections.IEnumerable)extension.GetType().GetMethod("Choices")!
            .Invoke(extension, new object[] { -1, new Func<RegistryEntry, Godot.Texture2D?>(_ => null) })!).Cast<object>().ToList();
        Assert.Equal(1 + levels, choices.Count);
        // a choice sends the slot's command: slot 0 to level index 0, which holds four
        extension.GetType().GetMethod("Choose")!.Invoke(extension, new object[] { 0, 0 });
        Assert.Equal(new ComponentAction(b.Id.Value, "garrisonslots.slots", 0 * 8 + 0 + 1), s.Sent[^1]);
        part = Read();
        var first = Groups(Assert.Single(part.Extensions))[0];
        Assert.Equal(0, Get<int>(first, "Level"));
        Assert.True(Get<bool>(first, "HandSet"));
        Assert.Equal(4, Get<IReadOnlyList<Sadk.Presentation.Ui.GoodSlot>>(first, "Places").Count);
        Assert.Equal(slots, part.Content!.Soldiers.Count);
        // another player's building: no ring, no command
        var sent = s.Sent.Count;
        var foreign = InfoBoxes.Read(world, s.Kind, s.Target, "", 1, s)!.Extensions.Single();
        foreign.GetType().GetMethod("Choose")!.Invoke(foreign, new object[] { 0, -1 });
        Assert.Equal(sent, s.Sent.Count);
    }

    [Heavy]
    [Fact]
    public void TheHumanWaveRaisesTheGroupSuperiorityOfItsOwnerOnly()
    {
        if (Load("HumanWaveMod", "humanwave") is not { } set) return;
        PlayHumanWave(set);
        Assert.True(set.Unload().Clean);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlayHumanWave(ModSet set)
    {
        // one definition per tribe, paid in the tribe's tools, bread and fish: goods its carriers transport (a rank above 0;
        // the original's hammer is only the picture a worker carries, rank 0 for every tribe)
        foreach (var (key, tribe) in new[] { ("humanwave.doctrineBav", "bavarians"), ("humanwave.doctrineScots", "scots"), ("humanwave.doctrineEgypt", "egyptians") })
        {
            var costs = set.Registry.Get(BaseKinds.Sacrifice, key).As<SacrificeDef>().Costs;
            Assert.Equal(3, costs.Count);
            foreach (var cost in costs)
                Assert.True(((GoodDef)cost.Good!.Definition).TransportPriority.Any(p => p.Key.Entry?.Key == tribe && p.Value > 0),
                    $"{key}: {cost.Good.Entry?.Key} is not transported by the {tribe}");
        }
        var world = Match(set);
        var strikes = world.System<MilitarySystem>().StrikeRules;
        // nothing runs: the original's 0.2 for everyone
        Assert.Equal(StrikeRules.Superiority, strikes.SuperiorityOf(0, 3));
        // while the doctrine runs for player 0 (the sacrifices' view as the query passes it): 0.5 for player 0 only
        var running = new RunningSacrificeInfo(new EntityId(1), new EntityId(2), 0, 0, set.Registry.Get(BaseKinds.Sacrifice, "humanwave.doctrineBav"), 0, 0f, 100);
        var view = SacrificesRunning.For(0, running);
        Assert.Equal(0.5, strikes.SuperiorityRule.Superiority(new GroupSuperiorityQuery(0, 3, view)));
        Assert.Equal(StrikeRules.Superiority, strikes.SuperiorityRule.Superiority(new GroupSuperiorityQuery(1, 3, view)));
        // three standing swordsmen deal twice one soldier's net damage (armour 0), with the original's 0.2 1.4 times
        Assert.Equal(2.0, 3 * StrikeRules.StrikeMultiplier(false, 3, 10, 0, true, 0.5), 5);
        Assert.Equal(1.4, 3 * StrikeRules.StrikeMultiplier(false, 3, 10, 0, true), 5);
    }

    [Heavy]
    [Fact]
    public void TheHumanWaveStartedInAMatchRaisesItsOwnersSuperiorityOnly()
    {
        if (Load("HumanWaveMod", "humanwave") is not { } set) return;
        PlayHumanWaveInMatch(set);
        Assert.True(set.Unload().Clean);
    }

    // the doctrine as a player gets it: offered by the tribe's data, researched and ordered at a temple, its costs delivered,
    // started; the combat rule then reads the running sacrifice through the match's own sacrifices view
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlayHumanWaveInMatch(ModSet set)
    {
        var world = Match(set);
        var def = set.Registry.Get(BaseKinds.Sacrifice, "humanwave.doctrineBav");
        var sacrifices = world.System<SacrificeSystem>();
        Assert.Contains(def.Id, sacrifices.OfferedTo(0));
        var temple = Place(world, set.Registry.Get(BaseKinds.Building, "sacrificeBav"), street: false);
        if (sacrifices.CheckCanOrder(temple, def.Id) == 4)
        {
            Assert.True(world.Execute(new StartSacrificeResearch(temple.Id.Value, def.Id), 0).Accepted);
            Run(world, def.As<SacrificeDef>().ResearchDuration + 50);
        }
        Assert.Equal(0, sacrifices.CheckCanOrder(temple, def.Id));
        sacrifices.Order(temple, def.Id);
        foreach (var cost in def.As<SacrificeDef>().Costs) temple.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        Assert.Equal(0, sacrifices.CheckCanStart(temple));
        sacrifices.StartOrdered(temple);
        Run(world, 1);
        var strikes = world.System<MilitarySystem>().StrikeRules;
        Assert.Equal(0.5, strikes.SuperiorityOf(0, 3), 6);
        Assert.Equal(StrikeRules.Superiority, strikes.SuperiorityOf(1, 3), 6);
    }

    static void Run(World world, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }

    /// <summary>
    /// A sacrifices view in which one sacrifice runs for one player.
    /// </summary>
    public class SacrificesRunning : DispatchProxy
    {
        int player;
        RunningSacrificeInfo? running;

        public static ISacrificesView For(int player, RunningSacrificeInfo running)
        {
            var view = Create<ISacrificesView, SacrificesRunning>();
            var proxy = (SacrificesRunning)(object)view;
            proxy.player = player;
            proxy.running = running;
            return view;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(ISacrificesView.RunningOf)
                ? (IReadOnlyList<RunningSacrificeInfo>)((int)args![0]! == player ? new[] { running! } : Array.Empty<RunningSacrificeInfo>())
                : throw new NotSupportedException(method?.Name);
    }
}
