using System.IO.Compression;
using Core.Game;
using Sadk.Engine.Content;
using Core.Game.Properties;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Assets;
using Sadk.Engine.Data;
using Sadk.Engine.Registry;
using Sadk.Formats.Container;
using Sadk.Formats.Lua;
using Sadk.Tests.Lua;

namespace Sadk.Tests.Base;

/// <summary>
/// <c>base</c>'s data stage end to end on the reference installation (<c>~/sadk_game</c>): the 22 property scripts converted,
/// mounted in a virtual file system and run through <c>CoreGameDataStage.Define</c> on the MoonSharp stand-in host; the
/// registry is then frozen. Expected values are those of properties-data.md (record counts §2.1, examples §2-§3).
/// </summary>
public sealed class ShippedPropertyScriptsTests
{
    sealed record Run(Sadk.Engine.Registry.Registry Registry, PropertyDatabase Db, MoonSharpPropertyHost Host, List<string> Log);

    static readonly Lazy<Run> Shared = new(Execute);

    static VirtualFileSystem ConvertedPropertyScripts()
    {
        var dir = Path.Combine(InstallationFactAttribute.Root, "data", "game", "scripts", "properties");
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var f in Directory.EnumerateFiles(dir, "*.lua").Order(StringComparer.Ordinal))
            {
                var path = "game/scripts/properties/" + Path.GetFileName(f);
                var r = Lua50Converter.Convert(SadkContainer.ReadFile(f), path);
                Assert.True(r.Success, string.Join("\n", r.Errors));
                using var s = zip.CreateEntry(path).Open();
                s.Write(r.Output!);
            }
        var vfs = new VirtualFileSystem();
        vfs.Mount(new ZipLayer("install", ms.ToArray()));
        return vfs;
    }

    static Run Execute()
    {
        // what the engine does before any mod (ModSet): the kinds, the database, the `properties` table on it
        var registry = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(registry, "engine");
        var db = new PropertyDatabase(registry, "base");
        var library = new PropertiesLibrary();
        library.Attach(db);
        var log = new List<string>();
        var host = new MoonSharpPropertyHost(library);
        using var vfs = ConvertedPropertyScripts();
        CoreGameDataStage.Define(db, vfs, new ModLog("base", log.Add), host);
        registry.Freeze();
        return new Run(registry, db, host, log);
    }

    static T Get<T>(Run r, string kind, string key) where T : Def => r.Registry.Get<T>(kind, key);

    /// <summary>
    /// The frozen registry of the shipped property scripts, for other tests (the audio's sound table).
    /// </summary>
    internal static Sadk.Engine.Registry.Registry FrozenRegistry() => Shared.Value.Registry;

    static Ref<TribeDef> Tribe(string key) => Ref<TribeDef>.ByKey(key);

    [InstallationFact]
    public void AllScriptsRunWithoutErrorsAndEveryRecordIsNamed()
    {
        var r = Shared.Value;
        Assert.Empty(r.Host.Errors);
        Assert.Equal(22, r.Host.Chunks.Count);
        Assert.Equal("game/scripts/properties/data.lua", r.Host.Chunks[0]);
        Assert.Contains("game/scripts/properties/Goods.lua", r.Host.Chunks);    // `goods` resolves by bare name
        Assert.DoesNotContain(r.Log, l => l.Contains("warning"));
        Assert.Empty(r.Db.Unnamed);
        Assert.True(r.Registry.IsFrozen);
        Assert.Empty(r.Registry.Warnings);     // every tribe good has its transport priority (§9)
    }

    [InstallationFact]
    public void RecordCountsAreTheOriginals()
    {
        var r = Shared.Value;
        var counts = new Dictionary<string, int>
        {
            [BaseKinds.Building] = 104, [BaseKinds.Deposit] = 53, [BaseKinds.Good] = 176, [BaseKinds.Pattern] = 114,
            [BaseKinds.Remains] = 3, [BaseKinds.Doodad] = 168, [BaseKinds.Animal] = 12, [BaseKinds.Sound] = 156,
            [BaseKinds.AiProfile] = 6, [BaseKinds.Harbour] = 8, [BaseKinds.Tribe] = 3, [BaseKinds.Sacrifice] = 77,
            [BaseKinds.SpawnPointType] = 12, [BaseKinds.Config] = 4,
        };
        foreach (var (kind, n) in counts) Assert.Equal(n, r.Registry.Entries(kind).Count);
        Assert.Equal(counts.Values.Sum() - 4, r.Db.Creates.Count);
        Assert.Equal(26, r.Db.Signs.Goods.Sum(g => g.Signs.Count));
        Assert.Equal(8, r.Db.Signs.Goods.Count);
    }

    /// <summary>
    /// The doodad lifetimes decide the size of a map's doodad records (<see cref="Sadk.Engine.Simulation.MatchMaps.Parse"/>):
    /// the 25 resource and water signs live 3000 ticks, the empty sign 30000, every other doodad type is permanent; with them every
    /// shipped map parses to its last byte and names no type the registry lacks (what <c>Sadk.Headless verify</c>
    /// checks on the converted packages).
    /// </summary>
    [InstallationFact]
    public void TheDoodadLifetimesParseEveryShippedMap()
    {
        var r = Shared.Value;
        var lifetimes = r.Registry.Entries(BaseKinds.Doodad).Select(e => (e.Key, e.As<DoodadDef>().LifeTime)).Where(d => d.LifeTime >= 0).ToList();
        Assert.Equal(25, lifetimes.Count(d => d.LifeTime == 3000));
        Assert.Equal(new[] { ("doodad_emptySign", 30000) }, lifetimes.Where(d => d.LifeTime != 3000));
        Assert.All(lifetimes, d => Assert.Contains("Sign", d.Key));
        var maps = Directory.EnumerateFiles(Path.Combine(InstallationFactAttribute.Root, "data", "game", "maps"), "*.s2m", SearchOption.AllDirectories).ToList();
        Assert.Equal(31, maps.Count);
        foreach (var path in maps)
        {
            var map = Sadk.Engine.Simulation.MatchMaps.Parse(SadkContainer.ReadFile(path), r.Registry);
            Assert.All(map.Deposits, d => Assert.True(r.Registry.TryGetById(BaseKinds.Deposit, d.PropertyId, out _)));
            Assert.All(map.Doodads.SelectMany(l => l), d => Assert.True(r.Registry.TryGetById(BaseKinds.Doodad, d.PropertyId, out _)));
            Assert.All(map.Spawns, s => Assert.True(r.Registry.TryGetById(BaseKinds.SpawnPointType, s.PropertyId, out _)));
        }
    }

    [InstallationFact]
    public void KeysAreTheGlobalsAndDefinitionOrderIsTheCreateOrder()
    {
        var r = Shared.Value;
        Assert.Equal(new[] { "bavarians", "egyptians", "scots" }, r.Registry.Entries(BaseKinds.Tribe).Select(e => e.Key));
        Assert.Equal(unchecked((int)0xb0d378a3), r.Registry.Get(BaseKinds.Tribe, "bavarians").OriginalId);
        Assert.Equal("castle", r.Registry.Entries(BaseKinds.Building)[0].Key);
        Assert.Equal(1, r.Registry.Get(BaseKinds.AiProfile, "ai_weak").OriginalId);
        Assert.Equal(new[] { "bavarians", "egyptians", "scots" }, r.Registry.EntriesById(BaseKinds.Tribe).Select(e => e.Key));
        Assert.Equal(r.Db.Creates.Where(c => c.Kind == BaseKinds.Building).Select(c => c.Id),
            r.Registry.Entries(BaseKinds.Building).Select(e => e.OriginalId!.Value));
    }

    [InstallationFact]
    public void TheBreweryIsTheArchitectureExample()
    {
        var b = Get<BuildingDef>(Shared.Value, BaseKinds.Building, "brauhaus");
        Assert.Equal("Brauhaus", b.Name);
        Assert.Equal(6, b.Size);                                   // SizeMedium
        Assert.Equal("weissbeer", b.Production.Product.Good!.Entry!.Key);
        Assert.Equal(2, b.Production.Product.Amount);
        Assert.Equal("good_brewerBav", b.Production.Worker!.Entry!.Key);
        Assert.Equal(333f, b.Production.ProductionTime);
        Assert.Equal(55, b.Production.RestTime);
        Assert.Equal(6, b.Production.StockLimit);
        Assert.Equal(0.7f, b.Production.ArrangementValue);
        Assert.Equal(BuildingWorkingMode.Producing, b.Production.WorkingMode);    // the default
        Assert.Equal(1, b.Production.WorkerLimit);                                  // the default
        Assert.Equal(new[] { "plank:2" }, b.Construction.FrameCost.Select(c => $"{c.Good!.Entry!.Key}:{c.Amount}"));
        Assert.Equal(new[] { "stoneBav:2" }, b.Construction.Cost.Select(c => $"{c.Good!.Entry!.Key}:{c.Amount}"));
        Assert.Equal(500, b.Construction.ConstructionTime);
        Assert.Equal(60, b.Ai.Score);
        Assert.Equal(new Position(-3, 1), b.Construction.ConstructionPositions[Tribe("bavarians")][0]);
        Assert.Equal(4, b.Construction.ConstructionPositions[Tribe("bavarians")].Count);
        Assert.Equal("remainsMedium", b.Remains!.Entry!.Key);
    }

    [InstallationFact]
    public void BuildingsMatchTheDocument()
    {
        var r = Shared.Value;
        var castle = Get<BuildingDef>(r, BaseKinds.Building, "castle");
        Assert.Equal(-1, castle.Construction.ConstructionTime);
        Assert.True(castle.Depot && castle.Military.Casern && castle.Military.TerritoryBuilding);
        Assert.Equal(9, castle.Military.TerritoryRange);
        Assert.Empty(castle.Construction.ConstructionPositions);     // the shared castle carries none (§3.11)
        // only castle has depot + casern + territoryBuilding (§3.5)
        Assert.Equal(new[] { "castle" }, r.Registry.Entries(BaseKinds.Building).Select(e => (e.Key, e.As<BuildingDef>()))
            .Where(x => x.Item2.Depot && x.Item2.Military.Casern && x.Item2.Military.TerritoryBuilding).Select(x => x.Key));
        var sheep = Get<BuildingDef>(r, BaseKinds.Building, "sheepBreeding");
        Assert.Equal(BuildingWorkingMode.AnimalBreeding, sheep.Production.WorkingMode);
        Assert.IsType<AnimalDef>(sheep.Production.ProducedSettler!.Definition);
        var goat = Get<BuildingDef>(r, BaseKinds.Building, "goatBreeder");
        Assert.Equal("milk", goat.Production.SecondProduct.Good!.Entry!.Key);
        Assert.Equal("tower", Get<BuildingDef>(r, BaseKinds.Building, "guardHouse").Military.Upgrade!.Entry!.Key);
        // 35 records set a working mode, none of them to 6: the other 69 keep the default (§2.5)
        Assert.Equal(69, r.Registry.Entries(BaseKinds.Building).Count(e => e.As<BuildingDef>().Production.WorkingMode == BuildingWorkingMode.Producing));
    }

    [InstallationFact]
    public void GoodsAndSoldiersMatchTheDocument()
    {
        var r = Shared.Value;
        var halberd = Get<GoodDef>(r, BaseKinds.Good, "good_soldierHalberd0");
        Assert.Equal(GoodType.Settler, halberd.Type);
        Assert.Equal(SettlerType.Soldier, halberd.SettlerType);
        Assert.Equal(new[] { "halberd:1", "weissbeer:1" }, halberd.Costs.Select(c => $"{c.Good!.Entry!.Key}:{c.Amount}"));
        Assert.Equal((10, 100, 5, 19, 2, 11), (halberd.Soldier.HitDamage, halberd.Soldier.Health, halberd.Soldier.Armor,
            halberd.Soldier.AttackWaitTime, halberd.Soldier.BlockingChance, halberd.Soldier.AttackTime));
        Assert.Equal(new[] { 4 }, halberd.Soldier.HitTimes);
        Assert.Equal(new[] { 4, 15 }, Get<GoodDef>(r, BaseKinds.Good, "good_soldierSword0").Soldier.HitTimes);
        var crossbow = Get<GoodDef>(r, BaseKinds.Good, "good_bowSoldierCrossBow2");
        Assert.Equal((7, ProjectileType.Bolt, Core.Game.Military.SoldierKind.Bow), (crossbow.Soldier.BowRange, crossbow.Soldier.ProjectileType, crossbow.Soldier.Kind));

        Assert.Equal(59, r.Registry.Entries(BaseKinds.Good).Take(100).Count(e => e.As<GoodDef>().Type == GoodType.Ware));
        Assert.Equal("foodScots", Get<GoodDef>(r, BaseKinds.Good, "bread").ArrangementGood!.Entry!.Key);
        Assert.Equal("wood", Get<GoodDef>(r, BaseKinds.Good, "wood").ArrangementGood!.Entry!.Key);       // its own group
        Assert.Equal("stone", Get<GoodDef>(r, BaseKinds.Good, "stoneScots").MiningGood!.Entry!.Key);
        Assert.False(Get<GoodDef>(r, BaseKinds.Good, "stoneScots").Ai.NeedsCosts);
        // sf_addCost made sacrificeGood the group of every sacrifice cost good (§3.2)
        var sacrificeGood = Get<GoodDef>(r, BaseKinds.Good, "sacrificeGood");
        Assert.True(sacrificeGood.Costs.AmountOf(Ref<GoodDef>.ByKey("water")) > 1);
        Assert.Equal("sacrificeGood", r.Db.GameConfig.SacrificeGood!.Entry!.Key);

        var m = r.Db.Military;
        Assert.Equal(100, m.SoldierKinds[0].Levels[0].Health[Tribe("bavarians")]);
        Assert.Equal(2, m.SoldierKinds[0].MaxLevel[Tribe("bavarians")]);
        Assert.Equal(0, m.SoldierKinds[0].MaxLevel[Tribe("egyptians")]);
        Assert.Equal(1, m.SoldierKinds[1].MaxLevel[Tribe("scots")]);
        Assert.Equal("good_bowSoldierStone1", m.SoldierKinds[1].Levels[1].Soldier[Tribe("scots")].Entry!.Key);
        Assert.Equal((100, 10, 300, 200), (m.RegenerationRate, m.WaitForTacticTime, m.ActionsInFightDelayTime, m.HealthExchangeDistance));
    }

    [InstallationFact]
    public void TribesMatchTheDocument()
    {
        var r = Shared.Value;
        var expected = new[]
        {
            ("bavarians", 26, 37, 23, 7, 23, 28, 16, "uiBuildings0"),
            ("egyptians", 26, 35, 24, 8, 23, 25, 184, "uiBuildings1"),
            ("scots", 26, 37, 22, 7, 21, 25, 352, "uiBuildings2"),
        };
        foreach (var (key, goods, buildings, sacrifices, allowed, start, bonus, menuX, texture) in expected)
        {
            var t = Get<TribeDef>(r, BaseKinds.Tribe, key);
            Assert.Equal((goods, buildings, sacrifices, allowed, start, bonus, menuX, texture),
                (t.Goods.Count, t.Buildings.Count, t.Sacrifices.Count, t.AllowedSacrifices.Count, t.StartResources.Count,
                    t.BonusResources.Count, t.MenuX, t.BuildingsTextureName));
        }
        Assert.Equal("good_oxen", Get<TribeDef>(r, BaseKinds.Tribe, "bavarians").SecondCarrier!.Entry!.Key);
        Assert.Null(Get<TribeDef>(r, BaseKinds.Tribe, "scots").SecondCarrier);
        Assert.Equal("constructionResourcesClay", Get<TribeDef>(r, BaseKinds.Tribe, "egyptians").ConstructionGood!.Entry!.Key);

        var ship = r.Db.Ship;
        Assert.Equal((0.06f, 0.09f, 0.12f), (ship.Speed[Tribe("bavarians")], ship.Speed[Tribe("egyptians")], ship.Speed[Tribe("scots")]));
        Assert.Equal("guardHouseBav", ship.ExpeditionBuilding[Tribe("bavarians")].Entry!.Key);
        Assert.Equal((1, 30f, 12, 15, 47), (ship.Size, ship.ConstructTime, ship.StockLimit, ship.WaitTime, ship.SinkingTime));
    }

    [InstallationFact]
    public void MapObjectsConfigAndSacrificesMatchTheDocument()
    {
        var r = Shared.Value;
        var cfg = r.Db.GameConfig;
        Assert.Equal(0.058f, cfg.SettlerSpeed);
        Assert.Equal(0.1f, cfg.GameSpeed);                        // not set by config.lua
        Assert.Equal((3.3f, 3.3f, 55f, 30f, 1, 2), (cfg.PickupTime, cfg.DropTime, cfg.BulldozeTime, cfg.ConstructTime, cfg.FishingDistance, cfg.FlagPackageLimit));
        Assert.Equal("pattern_border", cfg.BorderPattern!.Entry!.Key);
        Assert.Equal("doodad_chest", cfg.ChestDoodad!.Entry!.Key);
        Assert.Equal((4000, 1200, 3000), (cfg.MaxWaterStreetWaterDepth, cfg.SpawnPointUpdateTime, cfg.ChestOwningTime));

        var field = Get<DepositDef>(r, BaseKinds.Deposit, "field_01");
        Assert.Equal((0.00075f, 0.2f, 3000, true), (field.GrowingSpeed, field.GrowingStartSize, field.LifeTime, field.Blocking));
        Assert.Equal("stone_01", Get<DepositDef>(r, BaseKinds.Deposit, "stone_02").NextDeposit!.Entry!.Key);

        var harbour = Get<HarbourDef>(r, BaseKinds.Harbour, "harbor_sw");
        Assert.Equal(new Position(-2, -3), harbour.WaterStreetPositions[0]);
        Assert.Equal((new Position(-3, -3), new Position(-3, -4)), (harbour.ShipPositions[0], harbour.ShipPositions[1]));
        Assert.Equal(17, r.Registry.Entries(BaseKinds.Harbour).Sum(e => e.As<HarbourDef>().WaterStreetPositions.Count(p => p != default)));

        var deer = Get<AnimalDef>(r, BaseKinds.Animal, "animal_deer");
        Assert.Equal((6, 2, 0.045f, true), (deer.Range, deer.MoveDistance, deer.MovementSpeed, deer.Respawn));
        Assert.Equal("leather", deer.StackGoods[Tribe("bavarians")].Single().Entry!.Key);
        Assert.False(Get<AnimalDef>(r, BaseKinds.Animal, "animal_sheep").Respawn);
        Assert.All(r.Registry.Entries(BaseKinds.SpawnPointType), e => Assert.Equal(SpawnType.Animal, e.As<SpawnPointTypeDef>().Type));
        Assert.Equal(30, r.Registry.Entries(BaseKinds.SpawnPointType).Sum(e => e.As<SpawnPointTypeDef>().UniqueIds.Count));

        var carrier = Get<SacrificeDef>(r, BaseKinds.Sacrifice, "sacrifice_carrierSpeed");
        Assert.Equal(new SacrificeEffect(SacrificeEffectType.CarrierSpeed, 300, 0, 1), carrier.Effects.Single());
        Assert.Equal(9000, carrier.Duration);
        var exchange = Get<SacrificeDef>(r, BaseKinds.Sacrifice, "sacrifice_GE_fishBav");
        Assert.Equal((20, false, SacrificeCategory.Exchange, 1800), (exchange.Duration, exchange.Abortable, exchange.Category, exchange.RegenerationDelay));
        Assert.Equal("fishBav", exchange.Effects.Single().Good!.Entry!.Key);
        Assert.Equal(3, r.Registry.Entries(BaseKinds.Sacrifice).Count(e => e.As<SacrificeDef>().ForCampaign));

        Assert.Equal(new[] { 1, 3, 6, 1000 }, r.Db.Signs.Goods.Single(g => g.Good?.Entry?.Key == "coal").Signs.Select(s => s.Threshold));
        Assert.Equal("doodad_emptySign", r.Db.Signs.Lookup(null, 0)!.Entry!.Key);
        Assert.Equal("bavarians", Get<SoundDef>(r, BaseKinds.Sound, "music_bavarians").MusicTribe!.Entry!.Key);
    }

    [InstallationFact]
    public void TheChecksumIsTheSameOnEveryRun()
    {
        var a = Shared.Value.Registry.Checksum;
        var b = Execute().Registry.Checksum;
        Assert.Matches("^[0-9a-f]{64}$", a);
        Assert.Equal(a, b);
    }

    [InstallationFact]
    public void TheVocabularyReplayReproducesTheCreateIds()
    {
        var r = Shared.Value;
        var replay = new VocabularyReplay(r.Db.Creates);
        var host = new MoonSharpPropertyHost();
        host.Install("properties", VocabularyReplay.FunctionNames.ToDictionary(n => n, n => (Func<Sadk.Engine.Lua.LuaArgs, Sadk.Engine.Lua.LuaResult>)(a => replay.Call(n, a))));
        using var vfs = ConvertedPropertyScripts();
        PropertyScripts.Run(vfs, new ModLog("base", _ => { }), new PropertyDatabase(NewRegistryWithKinds(), "base"), host);
        Assert.Empty(host.Errors);
        replay.Finish();
        Assert.Equal((double)unchecked((int)0xef26fb5d), host.Global("brauhaus").Number);
        Assert.Equal(70.0, host.Global("SizeMilitary").Number + host.Global("SizeMedium").Number);
    }

    static Sadk.Engine.Registry.Registry NewRegistryWithKinds()
    {
        var r = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(r, "base");
        return r;
    }
}
