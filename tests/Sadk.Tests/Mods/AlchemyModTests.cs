using System.Runtime.CompilerServices;
using Core.Game;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// The maintainer's idea 5, the Blessing of mineral alchemy (accessibility pass, sacrifice effects by name): the test mod
/// <c>tests/TestMods/AlchemyMod</c>, loaded as a player's mod after core.game, defines three sacrifices in XML (one per tribe)
/// whose effect is named (<c>alchemy.restoreDeposits</c>), offers them to the tribes by data, and restores the ground
/// resources of the owner's territory to the map's own amounts, which its system recorded when the match started. A god
/// player 0 (a Bavarian) is offered the sacrifice, depletes resource cells inside and outside its territory, runs the
/// sacrifice at a flame; the cells inside come back, announced as a ground-resource change, the ones outside do not; a save
/// loads with the recorded amounts.
/// Skipped without a conversion.
/// </summary>
[Collection("harmony")]
public sealed class AlchemyModTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [Heavy]
    [Fact]
    public void TheBlessingRestoresTheOwnersDepositsToTheMapsAmounts()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "AlchemyMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, "alchemy", Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        var set = Load(conversion);
        Play(set);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Load(string conversion)
    {
        var catalog = ModCatalog.Scan(new[] { ModTestKit.CoreGame() }, kit.ModsFolder, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "alchemy" });
        Assert.Empty(errors);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return set;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Play(ModSet set)
    {
        var registry = set.Registry;
        var def = registry.Get(BaseKinds.Sacrifice, "alchemy.mineralBav");
        Assert.Equal("alchemy.restoreDeposits", ((SacrificeDef)def.Definition).NamedEffects.Single().Use);
        foreach (var name in MatchKit.FreeGameMaps)
        {
            var map = MatchMaps.Load(MatchKit.Vfs, registry, name);
            int bavarians = registry.Get(BaseKinds.Tribe, "bavarians").Id;
            var setup = MatchKit.Setup(map, (i, s) => i == 0 ? s with { Tribe = bavarians }
                : s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s) with { GodPlayers = new[] { 0 } };
            var world = new World(set.Simulation!, setup, new WorldInputs(registry, map.Map));
            world.TakeEvents();
            var mapSystem = world.System<MapSystem>();
            var inside = Cells(mapSystem, c => mapSystem.TerritoryAt(c) == 0).Take(4).ToList();
            var outside = Cells(mapSystem, c => mapSystem.TerritoryAt(c) != 0).Take(2).ToList();
            if (inside.Count < 4 || outside.Count < 2) continue;

            // offered by the tribe's data, beside the map's list
            var sacrifices = world.System<SacrificeSystem>();
            Assert.Contains(def.Id, sacrifices.OfferedTo(0));

            var full = inside.Concat(outside).ToDictionary(c => c, mapSystem.ResourceAt);
            foreach (var c in inside.Concat(outside))
                while (mapSystem.ResourceAt(c).Type != -1) mapSystem.ConsumeAnyResourceAt(c);
            Assert.All(inside, c => Assert.Equal(CellResource.None, mapSystem.ResourceAt(c)));
            world.TakeEvents();

            Run(world, def);
            bool started = false, announced = false;
            for (int t = 0; t < 50 && !announced; t++)
            {
                world.BeginTick();
                world.UpdateSystems();
                foreach (var e in world.TakeEvents())
                {
                    if (e is SacrificeState { State: SacrificeStateKind.Started } s && ReferenceEquals(s.Definition, def)) started = true;
                    if (e is MapChanged m && m.Layer == MapLayer.GroundResources && started && inside.All(c => m.Rect.Contains(c.X, c.Y))) announced = true;
                }
            }
            Assert.True(started, "the sacrifice started");
            Assert.True(announced, "the restored cells were announced as one ground-resource change");
            Assert.All(inside, c => Assert.Equal(full[c], mapSystem.ResourceAt(c)));
            Assert.All(outside, c => Assert.Equal(CellResource.None, mapSystem.ResourceAt(c)));

            // the map's amounts are the mod's state: saved, loaded and hashed with the match
            var save = world.Save(world.CurrentClock);
            var loaded = World.Load(set.Simulation!, registry, SaveGame.Parse(save, registry));
            Assert.Empty(loaded.BuildWarnings);
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
            return;
        }
        Assert.Fail("no free-game map has four resource cells in the territory of slot 0 and two outside it");
    }

    // the cells with a limited ground resource that pass the test, in row order
    static IEnumerable<MapPos> Cells(MapSystem map, Func<MapPos, bool> where)
    {
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var c = new MapPos(x, y);
                var r = map.ResourceAt(c);
                if (r.Type != -1 && r.Amount is > 0 and <= 7 && where(c)) yield return c;
            }
    }

    /// <summary>
    /// A flame of player 0 that runs the sacrifice from the next tick: ordered (command 0x20024) and its cost goods put into the
    /// input stock as the carriers would (as <c>CornBlessingTests</c> does).
    /// </summary>
    static void Run(World world, Sadk.Engine.Registry.RegistryEntry def)
    {
        var village = world.System<VillageSystem>();
        var flameType = world.Registry!.Get(BaseKinds.Building, "sacrificeOlympicFlame");
        var castle = village.Buildings.First(b => b.Owner == 0);
        var map = world.System<MapSystem>();
        var spiral = HexGrid.Spiral(castle.Cell, 16).ToList();
        var cell = spiral.First(c => HexGrid.Distance(c, castle.Cell) >= 4 && map.Query.CanPlaceBuildingTypeAt((BuildingDef)flameType.Definition, c, 0));
        var flame = village.PlaceBuilding(world.System<PlayerTable>()[0], flameType, cell);
        Assert.True(world.Execute(new OrderSacrifice(flame.Id.Value, def.Id), 0).Accepted);
        flame.Requests.ClearAll();
        foreach (var cost in ((SacrificeDef)def.Definition).Costs) flame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
    }
}
