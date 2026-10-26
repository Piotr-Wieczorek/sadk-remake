using Core.Game;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Rendering.Messages;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The geologist's <c>!Found Resource</c> message (<c>GoDigging::PlaceResourceSignAndNotify</c> S 0077b2f0; map-resources.md
/// §3.8 "Geologist"): a find refreshes the first listed message of the same type, key and good whose cell lies at hex distance
/// below 7 (<c>NPlayer::Messages::FindMatchingWithArg</c> S 005c1e40 with the 7 pushed at 0077b430) and is added otherwise, so
/// the finds of one deposit raise one message and a find of another group raises another. The message list is the
/// presentation's (<see cref="MessageStore"/>), so nothing of it is simulation state or saved. The scholar hut case runs on
/// MP_2P_steinfjord with the shipped data.
/// </summary>
public sealed class GeologistMessageTests(ITestOutputHelper output)
{
    static MessagePosted Find(int x, int y, string good = "Coal") =>
        new(0, "!Found Resource", 2, new MapPos(x, y))
        {
            Args = new[] { good }, Refresh = true, RefreshDistance = GoDigging.FoundResourceMessageDistance,
        };

    [Fact]
    public void FindsOfOneGroupRaiseOneMessageAndAnotherGroupAnother()
    {
        Assert.Equal(7, GoDigging.FoundResourceMessageDistance);
        var store = new MessageStore();
        var first = store.Post(Find(40, 40));
        // cells of the same deposit: each within 6 of the first find's cell refreshes its message
        foreach (var (x, y) in new[] { (41, 40), (41, 41), (40, 43), (43, 42), (46, 40) })
        {
            Assert.True(HexGrid.Distance(new MapPos(x, y), first.Cell) < 7);
            Assert.Same(first, store.Post(Find(x, y)));
        }
        Assert.Equal(1, store.Count);
        // a find 7 cells away belongs to another group: a second message
        Assert.Equal(7, HexGrid.Distance(new MapPos(47, 40), first.Cell));
        var second = store.Post(Find(47, 40));
        Assert.NotSame(first, second);
        Assert.Equal(2, store.Count);
        // later finds next to either group raise none; the refresh resets the time and keeps the message's cell
        store.Tick(100f);
        Assert.Same(first, store.Post(Find(40, 41)));
        Assert.Same(second, store.Post(Find(48, 41)));
        Assert.Equal(2, store.Count);
        Assert.Equal(MessageStore.Lifetime, first.TimeRemaining);
        Assert.Equal(new MapPos(40, 40), first.Cell);
        // the first listed match is taken, oldest first: (44, 40) is within 6 of both
        Assert.Same(first, store.Post(Find(44, 40)));
        // another good on the same cell is another message
        Assert.NotSame(first, store.Post(Find(40, 40, "Iron")));
        Assert.Equal(3, store.Count);
    }

    [Fact]
    public void ARefreshNeverMovesTheMessageSoAChainAwayFromItRaisesANewOne()
    {
        var store = new MessageStore();
        var a = store.Post(Find(10, 10, "Stone"));
        Assert.Same(a, store.Post(Find(15, 10, "Stone")));
        // 5 from the last find, 10 from the message's cell
        Assert.NotSame(a, store.Post(Find(20, 10, "Stone")));
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public void AnExpiredOrDeletedMessageIsRaisedAgain()
    {
        // Messages::RemoveExpired S 005c1c10 (time ≤ 0) and RemoveById S 005c1ad0 (the right click) end the memory
        var store = new MessageStore();
        var a = store.Post(Find(40, 40));
        store.Tick(MessageStore.Lifetime);
        Assert.True(store.RemoveExpired());
        var b = store.Post(Find(41, 40));
        Assert.NotSame(a, b);
        Assert.True(store.Remove(b.Id));
        Assert.NotSame(b, store.Post(Find(40, 40)));
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void OtherPostersStillRefreshOnlyOnTheSameCell()
    {
        // PlayerMessages_SendOrRefreshToPlayer S 005c0270 passes 1: a neighbouring cell is another message
        var store = new MessageStore();
        MessagePosted NoResources(int x, int y) => new(0, "!No resources found.", 3, new MapPos(x, y)) { Args = new[] { "WoodcutterHut" }, Refresh = true };
        var a = store.Post(NoResources(40, 40));
        Assert.Same(a, store.Post(NoResources(40, 40)));
        Assert.NotSame(a, store.Post(NoResources(41, 40)));
        // two messages without a cell lie at distance 0 (MapPos::HexDistance S 00675040 on (−1, −1))
        var low = store.Post(new MessagePosted(0, "!low soldiers", 1, MapPos.None) { Args = new[] { "" }, Refresh = true });
        Assert.Same(low, store.Post(new MessagePosted(0, "!low soldiers", 1, MapPos.None) { Args = new[] { "" }, Refresh = true }));
        Assert.Equal(3, store.Count);
    }

    // player 0's scholar hut placed by a god (complete with its worker inside in the tick it is placed, core.game's god mode) at
    // the first cell around the castle where the dig search from its flag finds a cell; null when the map has none
    static World? OpenHut(string mapName, ITestOutputHelper output)
    {
        var map = MatchKit.Map(mapName);
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } });
        world.TakeEvents();
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef { Production.WorkingMode: BuildingWorkingMode.Scholar });
        var def = (BuildingDef)type.Definition;
        var resources = world.System<ResourceSystem>();
        var cell = HexGrid.Spiral(castle.Cell, 14).FirstOrDefault(c => HexGrid.Distance(c, castle.Cell) >= 4
            && world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)
            && resources.FindDigPlace(HexGrid.Step(c, 1), SearchScholarDiggingPosition.Radius, 0, new List<MapPos>()), MapPos.None);
        if (cell.IsNone) return null;
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        output.WriteLine($"{mapName}: {type.Key} at {cell}");
        return world;
    }

    [Fact]
    public void AScholarHutsFindsRaiseOneMessagePerGroup()
    {
        if (!MatchKit.Available) return;
        if (MatchKit.FreeGameMaps.Select(m => OpenHut(m, output)).FirstOrDefault(w => w is not null) is not { } world)
        {
            output.WriteLine("no place for a scholar hut near mining ground");
            return;
        }
        // at most 6000 ticks (600 s at 0.1 s a tick), so no listed message can run out
        var store = new MessageStore();
        var posts = new List<(int Tick, MessagePosted Post)>();
        var signs = new HashSet<(int, MapPos)>();
        for (int i = 0; i < 6000 && posts.Count < 8; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            store.Tick(0.1f);
            foreach (var e in world.TakeEvents())
                switch (e)
                {
                    case EntityAdded { Kind.Name: "doodad" } a when a.Type?.Definition is DoodadDef { Type: DoodadType.Sign }:
                        signs.Add((world.Tick, a.Cell));
                        break;
                    case MessagePosted { MessageKey: "!Found Resource" } m:
                        posts.Add((world.Tick, m));
                        int before = store.Count;
                        var listed = store.Post(m);
                        output.WriteLine($"tick {world.Tick}: {m.Args[0]} at {m.Cell}: " +
                                         (store.Count > before ? "a message" : $"refreshes the one at {listed.Cell}"));
                        break;
                }
        }
        Assert.NotEmpty(posts);
        foreach (var (tick, m) in posts)
        {
            // the settler's player, type 2, the good's name, at the dig cell where the sign went up that tick
            Assert.Equal((0, 2, true, 7), (m.Player, m.Type, m.Refresh, m.RefreshDistance));
            Assert.Contains((tick, m.Cell), signs);
            var good = world.System<MapSystem>().ResourceAt(m.Cell).Type;
            Assert.True(world.Registry!.TryGetById(BaseKinds.Good, good, out var entry));
            Assert.Equal(((GoodDef)entry.Definition).Name, m.Args[0]);
        }
        // one message per group: listed messages of one good lie 7 or more apart, and every find lies within 6 of one
        foreach (var a in store.Messages)
            foreach (var b in store.Messages)
                if (!ReferenceEquals(a, b) && a.Arg == b.Arg)
                    Assert.True(HexGrid.Distance(a.Cell, b.Cell) >= 7, $"{a.Cell} and {b.Cell}");
        foreach (var (_, m) in posts)
            Assert.Contains(store.Messages, l => l.Arg == m.Args[0] && HexGrid.Distance(l.Cell, m.Cell) < 7);
        output.WriteLine($"{posts.Count} finds, {store.Count} messages");
        Assert.True(store.Count < posts.Count);
    }
}
