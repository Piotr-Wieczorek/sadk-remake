using System.Text;
using Core.Game;
using Core.Game.Chests;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Xunit;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The map chests (<see cref="ChestSystem"/>, logic-core.md §3.5): opened by territory, created by the map script, placed by a
/// network match's distribution, and kept by the saves of the original byte for byte.
/// </summary>
public class ChestTests
{
    static string? SaveFolder =>
        Environment.GetEnvironmentVariable("SADK_ORIGINAL_SAVES") is { Length: > 0 } named ? named
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "sadk_saves_original");

    [Heavy]
    [Theory]
    [InlineData("MPSaveTest-Start.aav", 4, 0)]
    [InlineData("MPSaveTest-Built.aav", 4, 0)]
    [InlineData("Autosave_editor_2121.aav", 1, 1)]
    public void TheChestsOfAnOriginalSaveLoadAndSaveByteForByte(string file, int count, int kind)
    {
        if (!MatchKit.Available || SaveFolder is not { } folder || !File.Exists(Path.Combine(folder, file))) return;
        var save = SaveGame.ReadFile(Path.Combine(folder, file), MatchKit.Registry);
        var world = World.Load(MatchKit.Catalog(), MatchKit.Registry, save);
        var chests = world.System<ChestSystem>();
        Assert.Equal(count, chests.Chests.Count);
        Assert.All(chests.Chests, c => Assert.Equal(kind, c.ContentKind));
        Assert.DoesNotContain(world.BuildWarnings, w => w.Contains("chest"));
        // the post-load announces each (LogicChestSystem::PostLoad S 0052d2c0), drawn as the config's chest doodad
        var added = world.TakeEvents().OfType<EntityAdded>().Where(e => e.Kind == EntityKind.Chest).ToArray();
        Assert.Equal(chests.Chests.Select(c => c.Id), added.Select(e => e.Id));
        Assert.All(added, e => Assert.NotNull(e.Type));

        // the section as the original wrote it (the writer's output starts with the stream's record header before the tag)
        var written = SectionOf(chests);
        int tag = IndexOfTag(save.Data, "Logic ChestSystem");
        Assert.True(tag > 0, "the save has no chest section");
        int at = tag - (IndexOfTag(written, "Logic ChestSystem"));
        Assert.Equal(written, save.Data.AsSpan(at, written.Length).ToArray());

        // the remake's own save keeps them, and a run on keeps the state hash steady across a load
        var host = MatchKit.Host(world);
        host.Step(20);
        var again = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(host.Save(), MatchKit.Registry));
        Assert.Equal(SectionOf(chests), SectionOf(again.System<ChestSystem>()));
        Assert.Equal(StateOf(world), StateOf(again));
    }

    [Fact]
    public void AChestInAPlayersTerritoryOpensAfterTheOwningTimeAndPaysIntoTheHeadquarters()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var (player, hq, cell) = CellInTerritory(world);
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(g => hq.OutputStock.GetCount(g) == 0);
        var chests = world.System<ChestSystem>();
        var chest = chests.AddChest(Chest.GoodsContent, cell);
        chest.SetContentGood(good.Id, 7);
        Assert.True(world.System<MapSystem>().HasBits(cell, GridBits.LogicObject));
        Assert.Equal(-1, chest.Owner);
        int time = chests.OwningTime;
        Assert.Equal(3000, time);
        var host = MatchKit.Host(world);
        host.Flush();

        // the first update finds the owner: progress 0, the player told, the others warned
        var first = host.Step(1).Records.SelectMany(r => r.Events.ToArray()).OfType<MessagePosted>().ToArray();
        Assert.Equal((player, 0), (chest.Owner, chest.OpenProgress));
        Assert.Contains(first, m => m.Player == player && m.MessageKey == "!chest found" && m.Cell == cell && m.Type == ChestSystem.MessageType);
        Assert.Contains(first, m => m.Player != player && m.MessageKey == "!Player is trying to open a chest!");

        // one tick short of the owning time it is still closed
        var events = host.Step(time - 1).Records.SelectMany(r => r.Events.ToArray()).ToArray();
        Assert.Empty(events.OfType<ChestOpened>());
        Assert.Equal(time - 1, chest.OpenProgress);
        Assert.False(chest.IsOpen(time));
        Assert.Equal(0, hq.OutputStock.GetCount(good));

        // the next tick opens it: the goods in the headquarters' output stock, the open look, the messages
        var opening = host.Step(1).Records.Single();
        var opened = opening.Events.ToArray();
        Assert.Equal(new ChestOpened(chest.Id, player, Chest.GoodsContent, cell), opened.OfType<ChestOpened>().Single());
        Assert.Equal(7, hq.OutputStock.GetCount(good));
        Assert.True(chest.IsOpen(time));
        var config = world.Config<GameConfigDef>(BaseKinds.GameConfigKey)!;
        Assert.Equal(config.OpenChestDoodad!.Entry, chest.Type);
        Assert.Contains(opened, e => e is EntityAdded { Reason: AddReason.TypeChanged } a && a.Kind == EntityKind.Chest && a.Type == config.OpenChestDoodad.Entry);
        Assert.Contains(opened.OfType<MessagePosted>(), m => m.Player == player && m.MessageKey == "!chest opened!");
        Assert.Contains(opened.OfType<MessagePosted>(), m => m.Player != player && m.MessageKey == "!chest opened by Player!");

        // an open chest is never touched again
        host.Step(3);
        Assert.Equal(time, chest.OpenProgress);
        Assert.Equal(7, hq.OutputStock.GetCount(good));
    }

    [Fact]
    public void TheCinematicsEnabledByteStopsTheOpening()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var (player, _, cell) = CellInTerritory(world);
        var chests = world.System<ChestSystem>();
        var chest = chests.AddChest(Chest.GoodsContent, cell);
        var host = MatchKit.Host(world);
        chests.Enabled = false;
        host.Step(10);
        Assert.Equal((-1, 0), (chest.Owner, chest.OpenProgress));
        chests.Enabled = true;
        host.Step(3);
        Assert.Equal((player, 2), (chest.Owner, chest.OpenProgress));
        // a save keeps the byte
        chests.Enabled = false;
        var again = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(host.Save(), MatchKit.Registry));
        Assert.False(again.System<ChestSystem>().Enabled);
        Assert.Equal((player, 2), (again.System<ChestSystem>().Chests.Single().Owner, again.System<ChestSystem>().Chests.Single().OpenProgress));
    }

    [Fact]
    public void MapCreateChestPlacesAChestWithGoods()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var start = loaded.Map.Info.StartPositions[0];
        int x = start.X + 4, y = start.Y + 2;
        var source = $"function onStarted() logic.map_createChest({x}, {y}, 5, 12) logic.map_createChest({x + 2}, {y}, -1, 3) "
                     + "logic.map_createChest(-1, 0, 5, 3) end";
        var script = new MapScriptFile("script/test.lua", Encoding.Latin1.GetBytes(source));
        var world = new World(MatchKit.Catalog(), MatchKit.Setup(loaded),
            new WorldInputs(MatchKit.Registry, loaded.Map, new MapScriptSource(script, MatchKit.Vfs, MatchKit.ScriptSupport)));
        Assert.Equal(0, world.System<MapScriptSystem>().ErrorCount);
        var chest = world.System<ChestSystem>().Chests.Single();
        Assert.Equal((new MapPos(x, y), Chest.GoodsContent, 5, 12, -1), (chest.Cell, chest.ContentKind, chest.GoodId, chest.GoodCount, chest.Owner));
        var ids = new List<EntityId>();
        world.Query(EntityKind.Chest, new GridRect(x, y, x, y), ids);
        Assert.Equal(new[] { chest.Id }, ids);
        Assert.Same(chest, world.System<ChestSystem>().FindAt(new MapPos(x, y)));
    }

    [Fact]
    public void TheNetworkDistributionPlacesTheSameChestsOnEveryRun()
    {
        if (!MatchKit.Available) return;
        var name = MatchKit.FreeGameMaps.First(n => MatchKit.Map(n).Map.Info is var i && i.StartPositions.Count > 0
                                                         && i.ChestPositions.Count >= i.StartPositions.Count);
        var map = MatchKit.Map(name);
        const uint seed = 0x2f6b9e17;
        var setup = MatchKit.WithoutComputers(map) with { GameSeed = seed };
        var a = MatchKit.Build(map, setup);
        var b = MatchKit.Build(map, setup);
        var chestsA = a.System<ChestSystem>().Chests.Select(c => (c.Id, c.Cell, c.ContentKind, c.ChestId)).ToArray();
        Assert.Equal(chestsA, b.System<ChestSystem>().Chests.Select(c => (c.Id, c.Cell, c.ContentKind, c.ChestId)));

        var info = map.Map.Info;
        int active = Enumerable.Range(0, 8).Count(i => a.System<PlayerTable>()[i].Active);
        Assert.Equal(active * (info.ChestPositions.Count / info.StartPositions.Count), chestsA.Length);
        Assert.All(chestsA, c => Assert.Equal(Chest.RefereeContent, c.ContentKind));
        Assert.Equal(chestsA.Length, chestsA.Select(c => c.Cell).Distinct().Count());
        Assert.All(chestsA, c => Assert.Contains(info.ChestPositions, p => p.X == c.Cell.X && p.Y == c.Cell.Y));
        // the chest numbers are the draws of its own generator, the logic's untouched
        var rng = new SimRandom(seed);
        Assert.Equal(chestsA.Select(_ => rng.Next()), chestsA.Select(c => c.ChestId));
        Assert.Equal(MatchKit.Build(map, MatchKit.WithoutComputers(map)).Random.State, a.Random.State);
        Assert.Empty(MatchKit.Build(map, MatchKit.WithoutComputers(map)).System<ChestSystem>().Chests);
        // the first chest is the candidate farthest from every player's first building
        var first = a.System<ChestSystem>().Chests[0];
        var homes = Enumerable.Range(0, 8).Where(i => a.System<PlayerTable>()[i].Active)
            .Select(i => a.System<VillageSystem>().Buildings.First(bd => bd.Owner == i).Cell).ToArray();
        int Nearest(MapPos p) => homes.Min(h => HexGrid.Distance(p, h));
        Assert.Equal(info.ChestPositions.Max(p => Nearest(new MapPos(p.X, p.Y))), Nearest(first.Cell));
    }

    /// <summary>
    /// The first active player, its headquarters and a free cell of its territory near it.
    /// </summary>
    static (int Player, Building Hq, MapPos Cell) CellInTerritory(World world)
    {
        var village = world.System<VillageSystem>();
        var map = world.System<MapSystem>();
        var hq = village.DepotBuildings.First(b => VillageSystem.IsHeadquartersType(b.Definition));
        for (int r = 3; r < 10; r++)
            for (int y = hq.Cell.Y - r; y <= hq.Cell.Y + r; y++)
                for (int x = hq.Cell.X - r; x <= hq.Cell.X + r; x++)
                {
                    var c = new MapPos(x, y);
                    if (!map.InMap(c) || HexGrid.Distance(c, hq.Cell) != r || map.TerritoryAt(c) != hq.Owner) continue;
                    if (map.HasBits(c, GridBits.LogicObject) || map.ObjectAt(c, CellLayer.Building).IsValid || map.ObjectAt(c, CellLayer.Flag).IsValid)
                        continue;
                    return (hq.Owner, hq, c);
                }
        throw new InvalidOperationException("no free cell in the territory");
    }

    static byte[] SectionOf(ChestSystem chests)
    {
        var w = new SaveWriter();
        chests.Save(w);
        return w.ToArray();
    }

    static string StateOf(World world) =>
        string.Join(",", world.ComputeStateHashes().Where(h => h.Id == "core.game.chests").Select(h => h.Hash));

    static int IndexOfTag(byte[] data, string name)
    {
        var bytes = Encoding.ASCII.GetBytes(name);
        var tag = new byte[8];
        BitConverter.TryWriteBytes(tag.AsSpan(0, 4), Crc32.Compute(bytes));
        BitConverter.TryWriteBytes(tag.AsSpan(4, 4), (uint)bytes.Length);
        return data.AsSpan().IndexOf(tag);
    }
}
