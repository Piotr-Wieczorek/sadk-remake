using Core.Game;
using Core.Game.Map;
using Core.Game.Rendering.Messages;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Base;
using static Sadk.Tests.Base.PropertiesHarness;
using Cell = Sadk.Formats.Map.Cell;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The territory's changes on a flat fixture map with two castles, at (8, 10) for player 0 and (30, 10) for player 1, and a fort
/// type (a territory building of range 5, built at once, without workers or soldiers): the occupied message and the border
/// contacts of an activation (<c>TerritoryUpdater::ActivateIfOccupied</c> S 005653d0, <c>Activate</c> S 00565350,
/// <c>DetectBorderContacts</c> S 005651e0, <c>MapModifier::DetectTerritoryContacts</c> S 00674ad0), the territory given back
/// on removal (<c>TerritoryUpdater::dtor</c> S 00565270, <c>NMap::Territory::RemoveSource</c> S 0067a320), and
/// <c>!Lost Territory.</c> (<c>RecalcArea</c> S 00679960, <c>TerritoryLostFlags::NotifyLostTerritory</c> S 006797f0) with the
/// message store's "unless pending" rule.
/// </summary>
public sealed class TerritoryChangeTests
{
    const int W = 40, H = 24;
    static readonly MapPos Castle0 = new(8, 10), Castle1 = new(30, 10), FortCell = new(15, 10);

    static PropertiesHarness Types()
    {
        var h = new PropertiesHarness();
        h.Create("plank", "gp_create", "00000301");
        h.Create("bavarians", "tp_create", "00000101");
        h.Call("tp_setName", G("bavarians"), "Bavarian");
        h.Create("castle", "bp_create", "00000201");
        h.Call("bp_setName", G("castle"), "Castle");
        h.Call("bp_setSize", G("castle"), 4);
        h.Call("bp_setDepot", G("castle"), 1);
        h.Call("bp_setCasern", G("castle"), true);
        h.Call("bp_setTerritoryBuilding", G("castle"), true);
        h.Call("bp_setTerritoryRange", G("castle"), 9);
        h.Call("bp_setExploreRadius", G("castle"), 12);
        h.Call("bp_setWorkerLimit", G("castle"), 0);
        h.Call("bp_setConstructionTime", G("castle"), -1);
        h.Create("fort", "bp_create", "00000202");
        h.Call("bp_setName", G("fort"), "Fort");
        h.Call("bp_setSize", G("fort"), 7 | 0x40);
        h.Call("bp_setTerritoryBuilding", G("fort"), true);
        h.Call("bp_setTerritoryRange", G("fort"), 5);
        h.Call("bp_setWorkerLimit", G("fort"), 0);
        h.Call("bp_setConstructionTime", G("fort"), -1);
        foreach (var b in new[] { "castle", "fort" }) h.Call("tp_addBuilding", G("bavarians"), G(b));
        h.Registry.Freeze();
        return h;
    }

    static S2mMap Fixture()
    {
        var m = new S2mMap
        {
            Width = W, Height = H, VertexWidth = 4 * W + 1, VertexHeight = 4 * H + 1, UidCounter = 1000, MinHeight = -100,
        };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        m.Patterns = new int[W * H];
        m.GridStates = Enumerable.Repeat(GridBits.Buildable, W * H).ToArray();
        m.GroundResources = Enumerable.Repeat(new GroundResource(0, -1), W * H).ToArray();
        m.Territory = Enumerable.Repeat(-1, W * H).ToArray();
        m.Exploration = Enumerable.Range(0, 8).Select(_ => new byte[W * H]).ToArray();
        m.Continent = Enumerable.Repeat(-1, W * H).ToArray();
        m.Info.Name = "fixture";
        m.Info.Width = W;
        m.Info.Height = H;
        m.Info.StartPositions.Add(new Cell(Castle0.X, Castle0.Y));
        m.Info.StartPositions.Add(new Cell(Castle1.X, Castle1.Y));
        for (int i = 0; i < 8; i++) { m.Info.Players[i] = (-1, i, -1, 0); m.Info.PlayerNames[i] = "COMPUTER"; }
        m.Info.InitialGoods[0x101] = new List<(int, int)> { (0x301, 5) };
        return m;
    }

    static World Build() =>
        new(MatchKit.Catalog(), new MatchSetup
        {
            Map = new MapRef("maps/fixture.sadkmap", ""), StartResources = 2,
            Slots = Enumerable.Range(0, 8).Select(i => i switch
            {
                0 => new MatchSlot(SlotKind.LocalHuman, 0x101, Name: "p0"),
                1 => new MatchSlot(SlotKind.RemoteHuman, 0x101, Colour: 1, Name: "p1"),
                _ => new MatchSlot(Colour: i),
            }).ToArray(),
        }, new WorldInputs(Types().Registry, Fixture()));

    static int[] Territory(World w) => w.System<MapSystem>().Territory.ToArray();

    static Building PlaceFort(World w) =>
        w.System<VillageSystem>().PlaceBuilding(w.System<PlayerTable>()[0], w.Registry!.Get(BaseKinds.Building, "fort"), FortCell);

    [Fact]
    public void AnOccupiedFortAnnouncesItselfAndMakesTheBorderContact()
    {
        var world = Build();
        var players = world.System<PlayerTable>();
        var map = world.System<MapSystem>();
        Assert.Equal(2, world.System<VillageSystem>().Buildings.Count);
        // the two castles do not touch: neither has reached or spotted the other
        Assert.False(players[0].HasReached(1) || players[1].HasReached(0) || players[0].HasSpotted(1) || players[1].HasSpotted(0));
        world.TakeEvents();

        var fort = PlaceFort(world);
        var events = world.TakeEvents();
        Assert.True(fort.TerritoryActive);
        // ActivateIfOccupied: no soldier limit and no workers, so occupied at placement; not a headquarters type, range ≥ 1:
        // "!Military building occupied!" (type 1, the type's name, at the anchor, posted, not refreshed)
        var occupied = Assert.Single(events.OfType<MessagePosted>());
        Assert.Equal((0, "!Military building occupied!", 1, FortCell, "Fort", false, false),
            (occupied.Player, occupied.MessageKey, occupied.Type, occupied.Cell, occupied.Args.Single(), occupied.Refresh, occupied.UnlessPending));
        // the territory: the spiral of 5 around the fort is player 0's (the castle's own cells stay), player 1 keeps its land
        Assert.All(HexGrid.Spiral(FortCell, 5), c => Assert.Equal(0, map.TerritoryAt(c)));
        Assert.Equal(1, map.TerritoryAt(new MapPos(21, 10)));

        // DetectTerritoryContacts(fort, 5): on the ring of 6, player 1's cells counted (n), halved; the contact is made at
        // the (n / 2)-th of them in ring order
        var p1Cells = HexGrid.Ring(FortCell, 6).Where(c => map.InMap(c) && map.TerritoryAt(c) == 1).ToList();
        Assert.NotEmpty(p1Cells);
        var contact = p1Cells[p1Cells.Count / 2];
        Assert.True(players[1].HasReached(0));
        Assert.Equal(FortCell, players[1].ReachedAt(0));        // the foreign player keeps the centre
        Assert.True(players[0].HasReached(1));
        Assert.Equal(contact, players[0].ReachedAt(1));         // the owner keeps the ring cell
        Assert.True(players[1].HasSpotted(0));                  // Player::SetPlayerSpotted on the foreign player only
        Assert.False(players[0].HasSpotted(1));
    }

    [Fact]
    public void RemovingTheFortGivesItsTerritoryBackWithoutAMessage()
    {
        var world = Build();
        var before = Territory(world);
        var fort = PlaceFort(world);
        Assert.NotEqual(before, Territory(world));
        world.TakeEvents();

        world.System<VillageSystem>().RemoveBuilding(fort, true);
        var events = world.TakeEvents();
        // TerritoryUpdater::dtor → RemoveTerritorySource: the spiral recomputed from the remaining sources, exactly as before
        Assert.Equal(before, Territory(world));
        Assert.Contains(events, e => e is MapChanged mc && mc.Layer == MapLayer.Territory);
        // RemoveSource recomputes with notify 0: player 0 lost cells, no "!Lost Territory."
        Assert.DoesNotContain(events, e => e is MessagePosted);
        // the contacts are kept (nothing clears them)
        Assert.True(world.System<PlayerTable>()[0].HasReached(1));
    }

    [Fact]
    public void ASourceInForeignLandTellsTheLoserOnlyWhenItNotifies()
    {
        var world = Build();
        var map = world.System<MapSystem>();
        world.TakeEvents();
        var inside = new MapPos(27, 10);
        Assert.Equal(1, map.TerritoryAt(inside));
        map.AddTerritorySource(inside, 3, 0, false);
        Assert.Equal(0, map.TerritoryAt(inside));
        Assert.DoesNotContain(world.TakeEvents(), e => e is MessagePosted);

        var world2 = Build();
        var map2 = world2.System<MapSystem>();
        world2.TakeEvents();
        map2.AddTerritorySource(inside, 3, 0, true);
        var lost = Assert.Single(world2.TakeEvents().OfType<MessagePosted>());
        // NotifyLostTerritory: the losing player only, type 1, an empty argument, at the source's cell, unless pending
        Assert.Equal((1, MapSystem.LostTerritoryMessage, MapSystem.LostTerritoryMessageType, inside, ""),
            (lost.Player, lost.MessageKey, lost.Type, lost.Cell, lost.Args.Single()));
        Assert.Equal("!Lost Territory.", lost.MessageKey);
        Assert.True(lost.UnlessPending);
        Assert.True(lost.MatchKeyOnly);
        Assert.False(lost.Refresh);

        // a mod that wrote the territory itself tells the losers the same way (mod-surface.md N6, navalcombatfix's takeover):
        // one post per player who lost cells (the message store keeps player 1's pending one); without notify nobody is told
        Span<bool> losers = stackalloc bool[8];
        losers[1] = losers[2] = true;
        map2.NotifyLostTerritory(losers, false, inside);
        Assert.DoesNotContain(world2.TakeEvents(), e => e is MessagePosted);
        map2.NotifyLostTerritory(losers, true, inside);
        Assert.Equal(new[] { 1, 2 }, world2.TakeEvents().OfType<MessagePosted>().Select(m => m.Player));
    }

    [Fact]
    public void AnUnlessPendingPostLeavesThePendingMessageAsItIs()
    {
        var store = new MessageStore();
        MessagePosted Lost(int x, string arg = "") =>
            new(1, "!Lost Territory.", 1, new MapPos(x, 10)) { Args = new[] { arg }, UnlessPending = true, MatchKeyOnly = true };
        var first = store.Post(Lost(27));
        store.Tick(100f);
        // PlayerMessages_FindNearForPlayer(1, player, key, pos, 1) finds it: nothing posted, its time not reset
        Assert.Same(first, store.Post(Lost(27)));
        Assert.Equal(1, store.Count);
        Assert.Equal(MessageStore.Lifetime - 100f, first.TimeRemaining);
        // FindMatching does not compare the argument
        Assert.Same(first, store.Post(Lost(27, "other")));
        // another cell (distance ≥ 1) adds a message
        store.Post(Lost(28));
        Assert.Equal(2, store.Count);
        // once expired and removed, the same post adds one again
        store.Tick(MessageStore.Lifetime);
        Assert.True(store.RemoveExpired());
        store.Post(Lost(27));
        Assert.Equal(1, store.Count);
        Assert.Equal(MessageStore.Lifetime, store.Messages[0].TimeRemaining);
    }
}
