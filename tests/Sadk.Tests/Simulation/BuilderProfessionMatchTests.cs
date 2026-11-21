using Core.Game;
using Core.Game.Entities;
using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Session;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Comprehensive verification of <c>builderprofession</c> (<c>BuilderBecomesWorker</c>,
/// <see cref="VillageSystem.TakeAsWorker"/>, <see cref="SettlerSystem.ChangeProfession"/>):
/// all three tribes, zero-worker-limit fallback, full-flag spare tool fallback, upgrades with existing or empty/ordered
/// worker slots, demolition mid-construction, resource contention, save/load roundtrips, and 6000-tick multi-map/tribe
/// AI invariants enforced on every tick.
/// </summary>
public sealed class BuilderProfessionMatchTests(ITestOutputHelper output)
{
    sealed record ScriptedSession(World World, SimHost Host, Building Site, EntityId Builder, List<SimEvent> Events);

    static MatchSetup SlotsOnSteinfjord(LoadedMap map, string slot0Tribe)
    {
        var baseSetup = MatchKit.WithoutComputers(map);
        var slots = MatchSetups.ParseSlots($"human:{slot0Tribe},remote:scots", MatchKit.Registry, baseSetup.Slots);
        return baseSetup with { Slots = slots };
    }

    static ScriptedSession? OpenOnSteinfjord(string typePrefix, bool modOn, string tribe = "scots", Sadk.Engine.Registry.Registry? registry = null, bool fences = true)
    {
        if (!MatchKit.Available) return null;
        registry ??= MatchKit.Registry;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var baseSetup = MatchKit.WithoutComputers(map);
        var slots = MatchSetups.ParseSlots($"human:{tribe},remote:scots", registry, baseSetup.Slots);
        var world = new World(MatchKit.BuilderProfessionCatalog(modOn), baseSetup with { Slots = slots }, new WorldInputs(registry, map.Map));

        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var tribeDef = world.System<PlayerTable>()[0].TribeDef!;
        var type = tribeDef.Buildings.Select(r => r.Entry!)
            .First(e => e.Key.StartsWith(typePrefix, StringComparison.OrdinalIgnoreCase));
        var def = (BuildingDef)type.Definition;

        var path = new List<MapPos>();
        var cell = HexGrid.Spiral(castle.Cell, 12).First(c => HexGrid.Distance(c, castle.Cell) >= 4
            && world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)
            && ((IStreetNetQueries)net).PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path)
            && path.Count >= 2);
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
        var site = village.BuildingAt(cell)!;
        var events = new List<SimEvent>(world.TakeEvents());
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options() with { Fences = fences });
        host.Flush();
        for (int i = 0; i < 3000 && !site.Builder.IsValid; i++) StepAndCheck(world, host, events);
        Assert.True(site.Builder.IsValid, "the site got its builder");
        return new ScriptedSession(world, host, site, site.Builder, events);
    }

    static IReadOnlyList<SimEvent> StepAndCheck(World world, SimHost host, List<SimEvent> events,
        Dictionary<EntityId, (EntityId Worker, RegistryEntry Good)>? convertedSingleSlots = null,
        HashSet<EntityId>? postStep9Grace = null)
    {
        var tickEvents = host.Step(1).Records.SelectMany(r => r.Events.ToArray()).ToArray();
        events.AddRange(tickEvents);
        AssertTickInvariants(world, tickEvents, convertedSingleSlots, postStep9Grace);
        return tickEvents;
    }

    static void RunToCompletion(ScriptedSession s, Dictionary<EntityId, (EntityId Worker, RegistryEntry Good)>? convertedSingleSlots = null)
    {
        for (int i = 0; i < 8000 && (s.Site.UnderConstruction || s.Site.Builder.IsValid); i++)
            StepAndCheck(s.World, s.Host, s.Events, convertedSingleSlots);
        Assert.False(s.Site.UnderConstruction, "the site was built");
        Assert.False(s.Site.Builder.IsValid);
    }

    static RegistryEntry WorkerGood(Building b) => b.Definition.Production.Worker!.Entry!;

    /// <summary>
    /// Enforces Invariants 1, 2, and 3 strictly on the current tick across every building, living settler, and open order.
    /// </summary>
    static void AssertTickInvariants(World world, IReadOnlyList<SimEvent> tickEvents,
        Dictionary<EntityId, (EntityId Worker, RegistryEntry Good)>? convertedSingleSlots = null,
        HashSet<EntityId>? postStep9Grace = null)
    {
        var village = world.System<VillageSystem>();
        var settlers = world.System<SettlerSystem>();
        var map = world.System<MapSystem>();
        var net = world.System<StreetNetSystem>();

        // Track converted WorkerLimit == 1 buildings and enforce Invariant 3 on SettlerOrderCreated events.
        if (convertedSingleSlots is not null)
        {
            foreach (var e in tickEvents)
            {
                if (e is SettlerProfessionChanged changed)
                {
                    var convertedWorker = settlers.ById(changed.Settler) as Worker;
                    if (convertedWorker is not null && village.ById(convertedWorker.WorkplaceBuilding) is { } wb
                        && wb.Definition.Production.WorkerLimit == 1
                        && wb.Definition.Production.Worker?.Entry is { } wg)
                    {
                        convertedSingleSlots[wb.Id] = (convertedWorker.Id, wg);
                    }
                }
            }
            foreach (var (buildingId, (workerId, wg)) in convertedSingleSlots.ToArray())
            {
                var b = village.ById(buildingId);
                if (b is null || !b.WorkerSlots.Contains(workerId))
                {
                    convertedSingleSlots.Remove(buildingId);
                    continue;
                }
                foreach (var created in tickEvents.OfType<SettlerOrderCreated>())
                {
                    var matchingOrder = b.Orders.FirstOrDefault(o => o.Id == created.Order);
                    Assert.False(matchingOrder is not null && ReferenceEquals(matchingOrder.Good, wg),
                        $"tick {world.Tick}: duplicate SettlerOrderCreated for already-converted building {b.Id}");
                }
            }
        }

        var nextGrace = new HashSet<EntityId>();
        // Invariant 1 & 3: strictly WorkerCount <= WorkerLimit (including WorkerLimit == 0), valid distinct WorkerSlots, and no extra worker orders when full.
        foreach (var b in village.Buildings)
        {
            int limit = b.Definition.Production.WorkerLimit;
            Assert.True(b.WorkerCount <= limit, $"tick {world.Tick}: building {b.Id} ({b.Type?.Key}) WorkerCount {b.WorkerCount} > WorkerLimit {limit}");
            var validSlots = b.WorkerSlots.Where(id => id.IsValid).ToList();
            Assert.Equal(b.WorkerCount, validSlots.Count);
            Assert.Equal(validSlots.Count, validSlots.Distinct().Count());
            foreach (var workerId in validSlots)
            {
                Assert.True(b.Finished, $"tick {world.Tick}: unfinished building {b.Id} has worker {workerId}");
                var w = Assert.IsType<Worker>(settlers.ById(workerId));
                // A settler transitioning to Dead/Entered during Step 9 is erased and unlinked at the start of Step 9 on the next tick.
                if (w.State == SettlerStates.Entered || w.State == SettlerStates.Dead)
                {
                    Assert.True(postStep9Grace is not null && !postStep9Grace.Contains(w.Id),
                        $"tick {world.Tick}: dead/entered worker {workerId} still linked to {b.Id}");
                    nextGrace.Add(w.Id);
                }
                Assert.Equal(b.Id, w.WorkplaceBuilding);
            }
            if (b.Finished && limit > 0 && b.WorkerCount >= limit && b.Definition.Production.Worker?.Entry is { } wg)
            {
                Assert.False(b.HasOrderFor(wg), $"tick {world.Tick}: full building {b.Id} ({b.Type?.Key}) has open worker order");
                Assert.DoesNotContain(village.Orders, o => ReferenceEquals(o.Building, b) && ReferenceEquals(o.Good, wg));
            }
        }

        // Invariant 2: no living non-entered settler without valid map position, bidirectional home link, or valid per-class job state.
        // Note: AI players (Step 11) and commands run after SettlerSystem.Update (Step 9), so a settler unlinked in Step 11
        // transitions to GoingHome in Step 9 of the very next tick; any unlinked settler must resolve within 1 tick.
        foreach (var s in settlers.All)
        {
            if (s.IsDying || s.State == SettlerStates.Entered) continue;
            Assert.True(map.InMap(s.Cell), $"tick {world.Tick}: living settler {s.Id} ({s.SettlerType}) out of map at {s.Cell}");
            if (s.Home.IsValid)
            {
                var home = village.ById(s.Home);
                Assert.NotNull(home);
                Assert.Contains(s.Id, home!.HomeSettlers);
            }

            switch (s)
            {
                case Worker w:
                    if (w.WorkplaceBuilding.IsValid)
                    {
                        var wb = village.ById(w.WorkplaceBuilding);
                        Assert.NotNull(wb);
                        Assert.True(wb!.Finished, $"tick {world.Tick}: worker {w.Id} workplace {wb.Id} is unfinished");
                        Assert.Contains(w.Id, wb.WorkerSlots);
                        Assert.False(w.Home.IsValid, $"tick {world.Tick}: worker {w.Id} has both workplace and home");
                    }
                    else if (w.State != SettlerStates.GoingHome && !(w.State == SettlerStates.LeavingBuilding && w.Home.IsValid))
                    {
                        Assert.True(postStep9Grace is not null && !postStep9Grace.Contains(w.Id),
                            $"tick {world.Tick}: jobless worker {w.Id} in unexpected state 0x{w.State:x}");
                        nextGrace.Add(w.Id);
                    }
                    break;

                case Constructor c:
                    if (c.Site.IsValid)
                    {
                        var site = village.ById(c.Site);
                        Assert.NotNull(site);
                        Assert.Equal(c.Id, site!.Builder);
                    }
                    else if (c.State != SettlerStates.GoingHome && !(c.State == SettlerStates.LeavingBuilding && c.Home.IsValid))
                    {
                        Assert.True(postStep9Grace is not null && !postStep9Grace.Contains(c.Id),
                            $"tick {world.Tick}: orphaned constructor {c.Id} in unexpected state 0x{c.State:x}");
                        nextGrace.Add(c.Id);
                    }
                    break;

                case Carrier cr:
                    if (!cr.NotYetOnStreet)
                    {
                        bool onValidStreet = cr.Street.IsValid && net.FindStreet(cr.Street) is { } st && (st.Carrier == cr.Id || st.SecondCarrier == cr.Id);
                        if (!onValidStreet && cr.State != SettlerStates.GoingHome)
                        {
                            Assert.True(postStep9Grace is not null && !postStep9Grace.Contains(cr.Id),
                                $"tick {world.Tick}: unassigned carrier {cr.Id} not going home (state 0x{cr.State:x}, street {cr.Street})");
                            nextGrace.Add(cr.Id);
                        }
                    }
                    else
                    {
                        bool validPreStreet = cr.State is SettlerStates.GoingHome or SettlerStates.CarrierLeaveBuilding or SettlerStates.CarrierPutDown
                            || (cr.State == SettlerStates.Ready && (cr.Package.IsValid || cr.Home.IsValid));
                        Assert.True(validPreStreet,
                            $"tick {world.Tick}: pre-street carrier {cr.Id} in unexpected state 0x{cr.State:x}");
                    }
                    break;

                case Soldier sd:
                    bool validSoldier = sd.Building.IsValid || sd.OrderBuilding.IsValid || sd.FightState.IsInFight
                        || sd.Ship.IsValid || sd.Home.IsValid
                        || sd.State is SettlerStates.GoingHome or SettlerStates.CarrierLeaveBuilding or SettlerStates.Ready
                            or SettlerStates.SoldierLeaveToFight or MilitarySystem.States.GoHome;
                    Assert.True(validSoldier, $"tick {world.Tick}: soldier {sd.Id} without job/home in state 0x{sd.State:x}");
                    break;

                case Specialist sp:
                    bool validSpecialist = (sp.TargetFlag.IsValid && net.FlagById(sp.TargetFlag) is not null)
                        || sp.State == SettlerStates.GoingHome
                        || (sp.State == SettlerStates.LeavingBuilding && sp.Home.IsValid);
                    Assert.True(validSpecialist, $"tick {world.Tick}: specialist {sp.Id} without target/home in state 0x{sp.State:x}");
                    break;
            }
        }
        if (postStep9Grace is not null)
        {
            postStep9Grace.Clear();
            foreach (var id in nextGrace) postStep9Grace.Add(id);
        }
    }

    [Theory]
    [InlineData("bavarians")]
    [InlineData("egyptians")]
    [InlineData("scots")]
    public void EveryTribeBuilderConvertsToWorkerWithoutSecondOrder(string tribe)
    {
        if (OpenOnSteinfjord("woodCutter", modOn: true, tribe: tribe) is not { } s) return;
        var convertedSlots = new Dictionary<EntityId, (EntityId Worker, RegistryEntry Good)>();
        RunToCompletion(s, convertedSlots);

        var settlers = s.World.System<SettlerSystem>();
        var worker = Assert.IsType<Worker>(settlers.ById(s.Builder));
        Assert.Same(WorkerGood(s.Site), worker.Profession);
        Assert.Equal(s.Site.Id, worker.WorkplaceBuilding);
        Assert.Equal(1, s.Site.WorkerCount);
        Assert.Empty(s.Site.Orders);
        Assert.DoesNotContain(settlers.Of(SettlerType.Constructor), c => c.Id == s.Builder);
        Assert.Single(s.Events.OfType<SettlerProfessionChanged>());

        bool worked = false;
        for (int i = 0; i < 1500; i++)
        {
            StepAndCheck(s.World, s.Host, s.Events, convertedSlots);
            Assert.False(s.Site.HasOrderFor(WorkerGood(s.Site)));
            worked |= settlers.ById(s.Builder) is Worker { State: SettlerStates.Work or SettlerStates.SecondWork };
        }
        Assert.True(worked, $"{tribe} converted woodcutter should start working");
    }

    [Theory]
    [InlineData("bavarians")]
    [InlineData("egyptians")]
    [InlineData("scots")]
    public void ZeroWorkerLimitBuildingsNeverConvertAcrossTribes(string tribe)
    {
        if (OpenOnSteinfjord("guardHouse", modOn: true, tribe: tribe) is not { } s) return;
        Assert.Equal(0, s.Site.Definition.Production.WorkerLimit);
        RunToCompletion(s);

        var settlers = s.World.System<SettlerSystem>();
        var builder = Assert.IsType<Constructor>(settlers.ById(s.Builder));
        Assert.Equal(SettlerStates.GoingHome, builder.State);
        Assert.Equal(0, s.Site.WorkerCount);
        Assert.Empty(s.Events.OfType<SettlerProfessionChanged>());

        bool entered = false;
        for (int i = 0; i < 1500 && !entered; i++)
        {
            var tickEvents = StepAndCheck(s.World, s.Host, s.Events);
            entered |= tickEvents.OfType<EntityRemoved>().Any(r => r.Id == s.Builder && r.Reason == RemoveReason.Entered);
        }
        Assert.True(entered, $"{tribe} guardHouse builder should return and enter castle");
    }

    [Fact]
    public void SpareToolSpillFailsSafelyWhenEntranceFlagIsFull()
    {
        var registry = MatchKit.RegistryWith(r =>
        {
            foreach (var e in r.Entries(BaseKinds.Good).Where(e => e.Key.StartsWith("good_woodcutter", StringComparison.OrdinalIgnoreCase)))
            {
                var costs = e.As<GoodDef>().Costs;
                while (costs.Count > 0) costs.Remove(costs[0].Good!);
            }
        });
        if (registry is null || OpenOnSteinfjord("woodCutter", modOn: true, registry: registry, fences: false) is not { } s) return;

        var tool = GoodLists.GoodOf(((GoodDef)s.World.System<SettlerSystem>().ById(s.Builder)!.Profession.Definition).Costs[0])!;
        var stone = registry.Entries(BaseKinds.Good).First(g => !ReferenceEquals(g, tool) && g.As<GoodDef>().SettlerType == SettlerType.None);
        var flag = s.World.System<StreetNetSystem>().FlagById(s.Site.EntranceFlag)!;
        var transport = s.World.System<TransportSystem>();

        // Fill all 6 stacks on the entrance flag so IsFullForGood(tool) is true right as construction completes.
        for (int i = 0; i < 8000 && (s.Site.UnderConstruction || s.Site.Builder.IsValid); i++)
        {
            while (!flag.Stacks.IsFullForGood(tool))
                transport.PutPackageOnFlag(flag, stone);
            StepAndCheck(s.World, s.Host, s.Events);
        }

        Assert.False(s.Site.UnderConstruction);
        Assert.True(flag.Stacks.IsFullForGood(tool));
        var builder = Assert.IsType<Constructor>(s.World.System<SettlerSystem>().ById(s.Builder));
        Assert.Equal(SettlerStates.GoingHome, builder.State);
        Assert.Equal(0, s.Site.WorkerCount);
        Assert.Empty(s.Events.OfType<SettlerProfessionChanged>());
    }

    [Fact]
    public void UpgradeWithExistingWorkerDoesNotExceedWorkerLimit()
    {
        var registry = MatchKit.RegistryWith(r =>
        {
            var sawMill = r.Get(BaseKinds.Building, "sawMill");
            var woodCutter = r.Get(BaseKinds.Building, "woodCutter").As<BuildingDef>();
            woodCutter.Military.Upgrade = Ref<BuildingDef>.To(sawMill);
        });
        if (registry is null || OpenOnSteinfjord("woodCutter", modOn: true, registry: registry, fences: false) is not { } s) return;

        var convertedSlots = new Dictionary<EntityId, (EntityId Worker, RegistryEntry Good)>();
        RunToCompletion(s, convertedSlots);
        Assert.Equal(1, s.Site.WorkerCount);
        var initialWorker = s.Builder;
        Assert.Single(s.Events.OfType<SettlerProfessionChanged>());

        // Start upgrade while worker is already present; give god/construction materials at flag or deliver site stock so upgrade builds quickly.
        Assert.True(s.Site.StartUpgrade());
        Assert.True(s.Site.Upgrade.Active);
        foreach (var req in s.Site.Requests.All.ToArray())
            s.Site.EffectiveConstruction.Stock.AddEntry(req.Good, 1);

        for (int i = 0; i < 3000 && !s.Site.Upgrade.Builder.IsValid; i++)
            StepAndCheck(s.World, s.Host, s.Events, convertedSlots);
        Assert.True(s.Site.Upgrade.Builder.IsValid);
        var upgradeBuilderId = s.Site.Upgrade.Builder;
        Assert.NotEqual(initialWorker, upgradeBuilderId);

        for (int i = 0; i < 8000 && (s.Site.Upgrade.Active || s.Site.Upgrade.Builder.IsValid); i++)
            StepAndCheck(s.World, s.Host, s.Events, convertedSlots);

        Assert.False(s.Site.Upgrade.Active);
        Assert.Equal("sawMill", s.Site.Type!.Key);
        Assert.Equal(1, s.Site.WorkerCount);
        var upgradeBuilder = Assert.IsType<Constructor>(s.World.System<SettlerSystem>().ById(upgradeBuilderId));
        Assert.Equal(SettlerStates.GoingHome, upgradeBuilder.State);
        Assert.Single(s.Events.OfType<SettlerProfessionChanged>());
        Assert.False(s.Site.HasOrderFor(WorkerGood(s.Site)));
    }

    [Fact]
    public void UpgradeWithEmptySlotAndPendingOrderCancelsOrderOnConversion()
    {
        var registry = MatchKit.RegistryWith(r =>
        {
            var sawMill = r.Get(BaseKinds.Building, "sawMill");
            var woodCutter = r.Get(BaseKinds.Building, "woodCutter").As<BuildingDef>();
            woodCutter.Military.Upgrade = Ref<BuildingDef>.To(sawMill);
        });
        if (registry is null || OpenOnSteinfjord("woodCutter", modOn: true, registry: registry, fences: false) is not { } s) return;

        var settlers = s.World.System<SettlerSystem>();
        var village = s.World.System<VillageSystem>();
        RunToCompletion(s);
        var worker = Assert.IsType<Worker>(settlers.ById(s.Builder));

        // Remove the initial worker so WorkerCount drops back to 0.
        var grace = new HashSet<EntityId>();
        worker.StartDying();
        for (int i = 0; i < 200 && s.Site.WorkerCount > 0; i++) StepAndCheck(s.World, s.Host, s.Events, postStep9Grace: grace);
        Assert.Equal(0, s.Site.WorkerCount);

        // Drain castle tools so no depot fulfills the open worker order before the upgrade finishes,
        // while stocking 1 constructor directly so the upgrade can dispatch its builder.
        var workerGood = WorkerGood(s.Site);
        var tool = GoodLists.GoodOf(((GoodDef)workerGood.Definition).Costs[0])!;
        var constructorGood = s.World.System<PlayerTable>()[0].TribeDef!.Constructor!.Entry!;
        var castle = village.DepotBuildings.First(d => d.Owner == 0);
        foreach (var depot in village.DepotBuildings.Where(d => d.Owner == 0))
            depot.OutputStock.RemoveEntry(tool, depot.OutputStock.GetCount(tool));
        castle.OutputStock.AddEntry(constructorGood, 1);

        if (!s.Site.HasOrderFor(workerGood)) s.Site.Order(workerGood);
        Assert.True(s.Site.HasOrderFor(workerGood));

        Assert.True(s.Site.StartUpgrade());
        foreach (var req in s.Site.Requests.All.ToArray())
            s.Site.EffectiveConstruction.Stock.AddEntry(req.Good, 1);

        for (int i = 0; i < 3000 && !s.Site.Upgrade.Builder.IsValid; i++)
            StepAndCheck(s.World, s.Host, s.Events);
        var upgradeBuilderId = s.Site.Upgrade.Builder;
        Assert.True(upgradeBuilderId.IsValid);

        for (int i = 0; i < 8000 && (s.Site.Upgrade.Active || s.Site.Upgrade.Builder.IsValid); i++)
            StepAndCheck(s.World, s.Host, s.Events);

        Assert.Equal(1, s.Site.WorkerCount);
        var newWorker = Assert.IsType<Worker>(settlers.ById(upgradeBuilderId));
        Assert.Equal(s.Site.Id, newWorker.WorkplaceBuilding);
        Assert.False(s.Site.HasOrderFor(workerGood));
        Assert.DoesNotContain(village.Orders, o => ReferenceEquals(o.Building, s.Site) && ReferenceEquals(o.Good, workerGood));
        // Note: workerGood above is captured before the upgrade switches s.Site.Type to sawMill; the resulting
        // pre-upgrade vs post-upgrade worker profession mismatch is pinned by UpgradeBuilderConvertsUsingPostUpgradeBuildingDef.
    }

    /// <summary>
    /// Pins the upgrade-completion timing bug (<c>BuilderFinished.Finish</c> in Step 9 reading pre-upgrade
    /// <c>b.Definition</c> before <c>VillageUpgrades.Complete</c> switches <c>b.Type</c> in Step 7 of the next tick;
    /// by the same timing, an upgrade from WorkerLimit 1 to 0 converts on the old limit and violates WorkerLimit on
    /// the next tick). Also note <c>VillageSystem.TakeAsWorker</c> passes <c>EntranceFlagCell(b)</c> (<c>MapPos.None</c>
    /// if the flag is missing) to <c>SettlerSystem.ChangeProfession(at ?? cell)</c>.
    /// </summary>
    [Fact(Skip = "BuilderFinished.Finish runs in Step 9 before VillageUpgrades.Complete switches b.Type in Step 7 of the next tick, so BuilderBecomesWorker converts an upgrade builder using the pre-upgrade BuildingDef (e.g. woodcutter instead of cabinetmaker for woodCutter->sawMill, and can violate WorkerLimit on 1->0 upgrades)")]
    public void UpgradeBuilderConvertsUsingPostUpgradeBuildingDef()
    {
        var registry = MatchKit.RegistryWith(r =>
        {
            var sawMill = r.Get(BaseKinds.Building, "sawMill");
            var woodCutter = r.Get(BaseKinds.Building, "woodCutter").As<BuildingDef>();
            woodCutter.Military.Upgrade = Ref<BuildingDef>.To(sawMill);
        });
        if (registry is null || OpenOnSteinfjord("woodCutter", modOn: true, registry: registry, fences: false) is not { } s) return;

        var settlers = s.World.System<SettlerSystem>();
        var village = s.World.System<VillageSystem>();
        RunToCompletion(s);
        var worker = Assert.IsType<Worker>(settlers.ById(s.Builder));

        // Remove the initial worker so WorkerCount drops back to 0.
        var grace = new HashSet<EntityId>();
        worker.StartDying();
        for (int i = 0; i < 200 && s.Site.WorkerCount > 0; i++) StepAndCheck(s.World, s.Host, s.Events, postStep9Grace: grace);
        Assert.Equal(0, s.Site.WorkerCount);

        // Ensure no depot fulfills the woodCutter worker order before the upgrade finishes, while supplying 1 constructor
        // and any tool required by the post-upgrade sawMill worker.
        var preUpgradeGood = WorkerGood(s.Site);
        var preUpgradeTool = GoodLists.GoodOf(((GoodDef)preUpgradeGood.Definition).Costs[0])!;
        var constructorGood = s.World.System<PlayerTable>()[0].TribeDef!.Constructor!.Entry!;
        var castle = village.DepotBuildings.First(d => d.Owner == 0);
        foreach (var depot in village.DepotBuildings.Where(d => d.Owner == 0))
            depot.OutputStock.RemoveEntry(preUpgradeTool, depot.OutputStock.GetCount(preUpgradeTool));
        castle.OutputStock.AddEntry(constructorGood, 1);

        var sawMillDef = (BuildingDef)registry.Get(BaseKinds.Building, "sawMill").Definition;
        if (sawMillDef.Production.Worker?.Entry is { Definition: GoodDef sawMillWorkerGood })
        {
            foreach (var cost in sawMillWorkerGood.Costs)
                if (GoodLists.GoodOf(cost) is { } postTool && !ReferenceEquals(postTool, preUpgradeTool) && castle.OutputStock.GetCount(postTool) < cost.Amount)
                    castle.OutputStock.AddEntry(postTool, cost.Amount);
        }

        Assert.True(s.Site.StartUpgrade());
        foreach (var req in s.Site.Requests.All.ToArray())
            s.Site.EffectiveConstruction.Stock.AddEntry(req.Good, 1);

        for (int i = 0; i < 3000 && !s.Site.Upgrade.Builder.IsValid; i++)
            StepAndCheck(s.World, s.Host, s.Events);
        var upgradeBuilderId = s.Site.Upgrade.Builder;
        Assert.True(upgradeBuilderId.IsValid);

        for (int i = 0; i < 8000 && (s.Site.Upgrade.Active || s.Site.Upgrade.Builder.IsValid); i++)
            StepAndCheck(s.World, s.Host, s.Events);

        Assert.False(s.Site.Upgrade.Active);
        Assert.Equal("sawMill", s.Site.Type!.Key);
        Assert.Equal(1, s.Site.WorkerCount);
        var newWorker = Assert.IsType<Worker>(settlers.ById(upgradeBuilderId));
        Assert.Equal(s.Site.Id, newWorker.WorkplaceBuilding);
        Assert.Same(WorkerGood(s.Site), newWorker.Profession);
    }

    [Fact]
    public void BuildingDestroyedWhileBuilderConstructingSendsBuilderHomeCleanly()
    {
        if (OpenOnSteinfjord("woodCutter", modOn: true) is not { } s) return;
        var settlers = s.World.System<SettlerSystem>();

        for (int i = 0; i < 3000 && settlers.ById(s.Builder)?.State != SettlerStates.ConstructBuilding; i++)
            StepAndCheck(s.World, s.Host, s.Events);
        var builder = Assert.IsType<Constructor>(settlers.ById(s.Builder));
        Assert.Equal(SettlerStates.ConstructBuilding, builder.State);

        Assert.True(s.World.Execute(new DestroyBuilding(s.Site.Id.Value), 0).Accepted);
        Assert.Equal(EntityId.None, builder.Site);
        StepAndCheck(s.World, s.Host, s.Events);
        Assert.Equal(SettlerStates.GoingHome, builder.State);
        Assert.Empty(s.Events.OfType<SettlerProfessionChanged>());

        bool entered = false;
        for (int i = 0; i < 2000 && !entered; i++)
        {
            var tickEvents = StepAndCheck(s.World, s.Host, s.Events);
            entered |= tickEvents.OfType<EntityRemoved>().Any(r => r.Id == s.Builder && r.Reason == RemoveReason.Entered);
        }
        Assert.True(entered, "builder of destroyed site should return home and enter castle");
    }

    [Fact]
    public void TwoSitesFinishingSameTickShareSingleMissingToolSafely()
    {
        var registry = MatchKit.RegistryWith(r =>
        {
            foreach (var e in r.Entries(BaseKinds.Good).Where(e => e.Key.StartsWith("good_woodcutter", StringComparison.OrdinalIgnoreCase)))
            {
                var costs = e.As<GoodDef>().Costs;
                costs.Set(costs[0].Good!, 2);
            }
        });
        if (registry is null || !MatchKit.Available) return;

        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var world = new World(MatchKit.BuilderProfessionCatalog(true), MatchKit.WithoutComputers(map), new WorldInputs(registry, map.Map));

        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var settlers = world.System<SettlerSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var woodCutterType = world.System<PlayerTable>()[0].TribeDef!.Buildings.Select(r => r.Entry!)
            .First(e => e.Key.StartsWith("woodCutter", StringComparison.OrdinalIgnoreCase));
        var def = (BuildingDef)woodCutterType.Definition;

        // Place two woodCutter sites connected to the castle flag.
        var sites = new List<Building>();
        foreach (var c in HexGrid.Spiral(castle.Cell, 12))
        {
            if (HexGrid.Distance(c, castle.Cell) < 4 || !world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)) continue;
            var path = new List<MapPos>();
            if (!((IStreetNetQueries)net).PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) || path.Count < 2)
                continue;
            Assert.True(world.Execute(new PlaceBuilding(woodCutterType.OriginalId!.Value, c.X, c.Y), 0).Accepted);
            Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
            sites.Add(village.BuildingAt(c)!);
            if (sites.Count == 2) break;
        }
        Assert.Equal(2, sites.Count);

        var workerGood = WorkerGood(sites[0]);
        var tool = GoodLists.GoodOf(((GoodDef)workerGood.Definition).Costs[0])!;
        var events = new List<SimEvent>();
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options() with { Fences = false });
        host.Flush();

        // Wait until both sites have their builders dispatched before setting castle missing-tool count to 1
        // (constructors themselves also cost 1 tool to spawn).
        for (int i = 0; i < 3000 && !(sites[0].Builder.IsValid && sites[1].Builder.IsValid); i++)
            StepAndCheck(world, host, events);
        var b0 = Assert.IsType<Constructor>(settlers.ById(sites[0].Builder));
        var b1 = Assert.IsType<Constructor>(settlers.ById(sites[1].Builder));

        foreach (var depot in village.DepotBuildings.Where(d => d.Owner == 0))
            depot.OutputStock.RemoveEntry(tool, depot.OutputStock.GetCount(tool));
        castle.OutputStock.AddEntry(tool, 1);

        for (int i = 0; i < 8000 && (sites[0].UnderConstruction || sites[1].UnderConstruction || sites[0].Builder.IsValid || sites[1].Builder.IsValid); i++)
            StepAndCheck(world, host, events);

        Assert.Equal(1, sites.Sum(x => x.WorkerCount));
        Assert.Equal(0, castle.OutputStock.GetCount(tool));
        var converted = Assert.Single(events.OfType<SettlerProfessionChanged>());
        var rejectedId = converted.Settler == b0.Id ? b1.Id : b0.Id;
        if (settlers.ById(rejectedId) is { } remaining)
        {
            var rejected = Assert.IsType<Constructor>(remaining);
            Assert.Equal(SettlerStates.GoingHome, rejected.State);
        }
        else
        {
            Assert.Contains(events, e => e is EntityRemoved { Reason: RemoveReason.Entered } r && r.Id == rejectedId);
        }
    }

    [Heavy]
    [Fact]
    public void ScriptedSaveLoadRoundTripWithBuilderProfessionPreservesHashes()
    {
        if (OpenOnSteinfjord("woodCutter", modOn: true) is not { } s) return;

        // Save mid-construction, reload, re-save byte-for-byte, and match uninterrupted run through conversion and beyond.
        s.Host.Step(50);
        var midBytes = s.Host.Save();
        var midLoaded = World.Load(s.World.Catalog, MatchKit.Registry, SaveGame.Parse(midBytes, MatchKit.Registry));
        var midHost = MatchKit.Host(midLoaded);
        midHost.Flush();
        Assert.True(midHost.Save().AsSpan().SequenceEqual(midBytes), "mid-construction immediate re-save must be byte-identical");

        for (int t = 0; t < 3000 && (s.Site.UnderConstruction || s.Site.Builder.IsValid); t++)
        {
            s.Host.Step(1);
            midHost.Step(1);
            Assert.Equal(s.World.ComputeChecksum(), midLoaded.ComputeChecksum());
            Assert.Equal(s.World.ComputeStateHash(), midLoaded.ComputeStateHash());
        }
        Assert.Equal(1, s.Site.WorkerCount);

        // Save post-conversion, reload, re-save byte-for-byte, and run 1000 more ticks matching uninterrupted run.
        var postBytes = s.Host.Save();
        var postLoaded = World.Load(s.World.Catalog, MatchKit.Registry, SaveGame.Parse(postBytes, MatchKit.Registry));
        var postHost = MatchKit.Host(postLoaded);
        postHost.Flush();
        Assert.True(postHost.Save().AsSpan().SequenceEqual(postBytes), "post-conversion immediate re-save must be byte-identical");

        for (int t = 0; t < 1000; t++)
        {
            s.Host.Step(1);
            postHost.Step(1);
            AssertTickInvariants(postLoaded, Array.Empty<SimEvent>());
            Assert.Equal(s.World.ComputeChecksum(), postLoaded.ComputeChecksum());
            Assert.Equal(s.World.ComputeStateHash(), postLoaded.ComputeStateHash());
        }
    }

    [Heavy]
    [Theory]
    [InlineData("MP_2P_steinfjord", "computer:egyptians,computer:scots", 6000)]
    [InlineData("MP_4P_icicles", "computer:bavarians,computer:egyptians,computer:scots,computer:bavarians", 6000)]
    [InlineData("MP_6P_ship_ahoi", "computer:bavarians,computer:egyptians,computer:scots,computer:bavarians,computer:egyptians,computer:scots", 6000)]
    [InlineData("sp05_icebound", "computer:egyptians,computer:bavarians", 6000)]
    public void MultiMapMultiTribeAiInvariantsHoldAndEconomyRuns(string mapName, string slotSpec, int ticks)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(mapName);
        var setup = MatchSetups.ForMap(map, MatchKit.Registry, slotSpec);
        var world = MatchKit.Build(map, setup, MatchKit.BuilderProfessionCatalog(true));
        var host = MatchKit.GameSpeedHost(world);
        host.Flush();

        var village = world.System<VillageSystem>();
        var players = world.System<PlayerTable>();
        var activePlayers = Enumerable.Range(0, PlayerTable.SlotCount).Where(i => players[i].Active).ToArray();
        var buildingsCompleted = new int[PlayerTable.SlotCount];
        var buildersConverted = new int[PlayerTable.SlotCount];
        var productsDelivered = new int[PlayerTable.SlotCount];
        var convertedSingleSlots = new Dictionary<EntityId, (EntityId Worker, RegistryEntry Good)>();
        var postStep9Grace = new HashSet<EntityId>();

        for (int t = 0; t < ticks; t++)
        {
            var tickEvents = host.Step(1).Records.SelectMany(r => r.Events.ToArray()).ToArray();
            AssertTickInvariants(world, tickEvents, convertedSingleSlots, postStep9Grace);
            foreach (var e in tickEvents)
            {
                switch (e)
                {
                    case BuildingCompleted c when village.ById(c.Id) is { } b && PlayerTable.IsSlot(b.Owner):
                        buildingsCompleted[b.Owner]++;
                        break;
                    case SettlerProfessionChanged ch when PlayerTable.IsSlot(ch.Owner):
                        buildersConverted[ch.Owner]++;
                        break;
                    case ProductsDelivered d when village.ById(d.Building) is { } pb && PlayerTable.IsSlot(pb.Owner):
                        productsDelivered[pb.Owner] += d.Goods.Sum(g => g.Amount);
                        break;
                }
            }
        }

        foreach (int p in activePlayers)
        {
            int manned = village.Buildings.Count(b => b.Owner == p && b.WorkerCount > 0);
            output.WriteLine($"{mapName} player {p} ({players[p].TribeDef?.Name}): completed={buildingsCompleted[p]}, converted={buildersConverted[p]}, manned={manned}, delivered={productsDelivered[p]}");
            Assert.True(players[p].Active, $"{mapName}: player {p} lost active state");
            Assert.True(buildingsCompleted[p] > 0, $"{mapName}: player {p} completed 0 buildings");
            Assert.True(buildersConverted[p] > 0, $"{mapName}: player {p} converted 0 builders");
            Assert.True(manned > 0, $"{mapName}: player {p} has 0 manned buildings");
            Assert.True(productsDelivered[p] > 0, $"{mapName}: player {p} delivered 0 products");
        }
    }
}
