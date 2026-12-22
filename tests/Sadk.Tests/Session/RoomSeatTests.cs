using System.Net;
using Core.Game.AI;
using Core.Game.Rendering.FreeGame;
using Core.Game.Rendering.Lobby;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Net.Lobby;
using Sadk.Session.Net;
using SimTestTypes;

namespace Sadk.Tests.Session;

/// <summary>
/// The room's eight seats (docs/remake/multiplayer.md §2 "The slot count"; the dialog's rows <see cref="RoomRows"/>): rooms of two,
/// six, seven and eight seats on the LAN path and the online lobby's (the session options each overlay opens its room with, over
/// the UDP link), a room started from a save of seven or eight humans, rows that show no slot and send nothing, and the host's
/// checks of a seventh and eighth player's team, start position and slot values.
/// </summary>
public sealed class RoomSeatTests
{
    static readonly CommandRegistry Commands = new();
    const int ContentHash = 0x5eed0008;
    const string Handicap = "slots.handicap";
    const string Profile = "core.game.aiProfile";

    static void PumpUntil(Func<bool> condition, IEnumerable<NetSession> sessions)
    {
        var all = sessions.ToArray();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            foreach (var s in all) s.Pump();
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("the sessions did not get there");
            Thread.Sleep(2);
        }
        foreach (var s in all) s.Pump();
    }

    // the options the LAN overlay (LanOverlayView.HostRoom, StartJoin) and the lobby's (LobbyRooms) open and join a room with
    static NetSessionOptions HostOptions(bool lobby, ModSettings? settings = null)
    {
        var options = lobby
            ? LobbyRooms.HostOptions("Host", 1, ContentHash)
            : new NetSessionOptions { Name = "Host", ProtocolVersion = NetSession.RemakeProtocolVersion, ContentHash = ContentHash };
        return options with
        {
            PingSeconds = null,
            AcceptSlotValue = settings is not null ? SlotColumn.Accepts(settings) : null,
            SlotSetting = settings is not null ? settings.Find : null,
        };
    }

    static NetSessionOptions JoinOptions(bool lobby, string name, ModSettings? settings = null)
    {
        var options = lobby
            ? LobbyRooms.JoinOptions(name, 2, ContentHash, password: null, findMap: (_, _) => "room")
            : new NetSessionOptions { Name = name, ProtocolVersion = NetSession.RemakeProtocolVersion, ContentHash = ContentHash };
        return options with { PingSeconds = null, SlotSetting = settings is not null ? settings.Find : null };
    }

    static IEnumerable<bool> Shown(SessionDescription d) => Enumerable.Range(0, RoomRows.Count).Select(i => RoomRows.Shows(d, i));

    [Fact]
    public void TheRoomHasARowForEverySlotASessionCanHave()
    {
        Assert.Equal(SessionDescription.MaxSlots, RoomRows.Count);
        Assert.Equal(8, RoomRows.Count);
        Assert.Equal("PlayerSeven", RoomRows.Names[6]);
        Assert.Equal("PlayerEight", RoomRows.Names[7]);
        // a room has two seats at least and one per row at most; a map of six keeps the session's six slots
        Assert.Equal(new[] { 2, 2, 6, 7, 8, 8 }, new[] { 1, 2, 6, 7, 8, 12 }.Select(RoomRows.Seats));
        // the six teams with an emblem (S 0087a7c8), the none emblem for a random team, a seventh and eighth team by its number
        var emblems = Core.Game.Rendering.TeamEmblems.Base;
        Assert.Equal((6, Core.Game.Rendering.TeamEmblems.OriginalCount), (emblems.Count, 6));
        Assert.Equal(("t_freegamebuttoniconnone", ""), emblems.Look(-1));
        Assert.Equal(("t_freegamebuttoniconcaro", ""), emblems.Look(0));
        Assert.Equal(("t_freegamebuttoniconcross", ""), emblems.Look(5));
        Assert.Equal(((string?)null, "7"), emblems.Look(6));
        Assert.Equal(((string?)null, "8"), emblems.Look(7));
        // the data gives a further team an emblem (core.game's visuals/team-emblems.xml, a mod's patch) or replaces one; an entry
        // that does not read is reported and left out
        var data = Core.Game.Rendering.TeamEmblems.Build(System.Xml.Linq.XDocument.Parse("""
            <TeamEmblems none="t_mod_none"><Team id="6" template="t_mod_seven"/><Team id="0" template="t_mod_one"/><Team id="x" template="t"/><Team id="9"/></TeamEmblems>
            """));
        Assert.Equal((7, 2), (data.Count, data.Problems.Count));
        Assert.Equal([("t_mod_none", ""), ("t_mod_one", ""), ("t_mod_seven", ""), (null, "8")], new[] { -1, 0, 6, 7 }.Select(data.Look));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    [InlineData(8, false)]
    [InlineData(2, true)]
    [InlineData(6, true)]
    [InlineData(7, true)]
    [InlineData(8, true)]
    public void ARoomFillsItsSeatsGivesEveryPlayerItsOwnTeamAndStarts(int players, bool lobby)
    {
        var links = new List<INetLink>();
        var sessions = new List<NetSession>();
        try
        {
            var hostLink = UdpLink.Listen(IPAddress.Loopback, 0);
            links.Add(hostLink);
            var host = NetSession.HostRoom(hostLink, Commands, HostOptions(lobby), "room", NetGuid.Empty, RoomRows.Seats(players));
            sessions.Add(host);
            // the session's six slots for a map of up to six, one per player past that; a row for each seat and no other
            Assert.Equal(Math.Max(SessionDescription.DefaultSlotCount, players), host.Description.Slots.Length);
            Assert.Equal(players, host.Description.MaxPlayers);
            Assert.Equal(Enumerable.Range(0, RoomRows.Count).Select(i => i < players), Shown(host.Description));

            NetSession Join(string name)
            {
                var link = UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, hostLink.Port));
                links.Add(link);
                var session = NetSession.Join(link, Commands, JoinOptions(lobby, name));
                sessions.Add(session);
                return session;
            }
            for (int i = 1; i < players; i++)
            {
                var joiner = Join($"P{i + 1}");
                PumpUntil(() => joiner.LocalSlot == i, sessions);
            }
            // one more is turned away
            var late = Join("Late");
            PumpUntil(() => late.Failure is not null, sessions);
            Assert.Equal("!GAME FULL", late.Failure);
            sessions.Remove(late);
            late.Dispose();
            PumpUntil(() => sessions.All(s => Enumerable.Range(0, players).All(i => s.Description.Slots[i].Kind == SlotKindNet.Human)), sessions);
            if (lobby)
            {
                var listed = new LobbyGameInfo { ServerId = 1 };
                Assert.True(listed.TryParseDescription(LobbyRooms.Description(host.Description)));
                Assert.True(LobbyRooms.IsRemakeRoom(listed));
                Assert.Equal(players, listed.PlayerNames.Count);
            }

            // the team button reaches a team per seat, then a random one: from none through every team and back
            var d = host.Description.Copy();
            d.Slots[0].Team = -1;
            var cycle = new List<int>();
            do { d.Slots[0].Team = RoomRows.NextTeam(d, 0); cycle.Add(d.Slots[0].Team); } while (d.Slots[0].Team != -1);
            Assert.Equal([.. Enumerable.Range(0, players), -1], cycle);
            d.Slots[0].PlayerIndex = (byte)(players - 1);
            Assert.Equal(-1, RoomRows.NextStart(d, 0));

            // every player its own team; a team or start position the room lacks is refused whole (the host takes a team per seat,
            // the last one below the seat count, and no other)
            Assert.True(host.SetSlotSetup(0, SlotKindNet.Human, host.Description.Slots[0].Tribe, (sbyte)(players - 1), host.Description.Slots[0].Colour, 0));
            Assert.Equal(players - 1, host.Description.Slots[0].Team);
            Assert.True(host.SetSlotSetup(0, SlotKindNet.Human, host.Description.Slots[0].Tribe, 0, host.Description.Slots[0].Colour, 0));
            Assert.False(host.SetSlotSetup(0, SlotKindNet.Human, 7, (sbyte)players, 0, 0));
            Assert.False(host.SetSlotSetup(0, SlotKindNet.Human, 7, -2, 0, 0));
            Assert.False(host.SetSlotSetup(0, SlotKindNet.Human, 7, (sbyte)host.Description.Slots.Length, 0, 0));
            Assert.False(host.SetSlotSetup(0, SlotKindNet.Human, 7, 0, 0, (sbyte)players));
            for (int i = 1; i < players; i++)
            {
                var me = sessions[i];
                var own = me.Description.Slots[i];
                Assert.True(me.SendPlayerInformation(99, (sbyte)players, own.Colour, (sbyte)i));
                Assert.True(me.SendPlayerInformation(99, (sbyte)i, own.Colour, (sbyte)players));
                Assert.True(me.SendPlayerInformation(own.Tribe, (sbyte)i, own.Colour, (sbyte)i));
                Assert.True(me.SendPlayerReady(true));
                int slot = i;
                PumpUntil(() => host.Description.Slots[slot].ReadyState == 1, sessions);
                Assert.Equal(i, host.Description.Slots[i].Team);
                Assert.NotEqual(99, host.Description.Slots[i].Tribe);
            }
            Assert.True(host.SendPlayerReady(true));
            PumpUntil(() => sessions.All(s => s.Description.AreAllSlotsReady()), sessions);
            Assert.True(host.Description.ArePlayerIndicesUnique() && host.Description.AreColorsUnique());
            Assert.True(host.StartLoading());
            PumpUntil(() => sessions.All(s => s.LoadingRequested), sessions);

            // every machine sets the match up with each player on its own seat and in its own team
            var map = new MapRef("maps/room", "h");
            for (int i = 0; i < players; i++)
            {
                var setup = sessions[i].BuildRoomSetup(map);
                var humans = setup.Slots.Take(players).ToArray();
                Assert.All(humans, s => Assert.True(s.Kind is SlotKind.LocalHuman or SlotKind.RemoteHuman));
                Assert.Equal(SlotKind.LocalHuman, setup.Slots[i].Kind);
                Assert.Equal(Enumerable.Range(0, players), humans.Select(s => s.Team));
                Assert.All(setup.Slots.Skip(players), s => Assert.Equal(SlotKind.Closed, s.Kind));
            }
        }
        finally
        {
            foreach (var s in sessions) s.Dispose();
            foreach (var l in links) (l as IDisposable)?.Dispose();
        }
    }

    static readonly byte[] Plain = Enumerable.Range(0, 3000).Select(i => (byte)(i * 11)).ToArray();

    // a save of seven humans and a computer player on 3, or of eight humans
    static RoomSave Save(int humans) => new("eight", 900, RoomSave.HashOf(Plain), Plain.Length, Enumerable.Range(0, 8)
        .Select(i => humans == 8 || i != 3
            ? new RoomSavePlayer(i, true, $"P{i + 1}", 0, (sbyte)i, (sbyte)i)
            : new RoomSavePlayer(i, false, "Bavarian_AI_1_1", 0, (sbyte)i, (sbyte)i)).ToArray());

    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    public void ARoomFromASaveOfSevenOrEightHumansShowsARowForEach(int humans)
    {
        var hub = new LoopbackHub();
        var sessions = new List<NetSession>();
        try
        {
            var host = NetSession.HostRoom(hub.Host(), Commands, new NetSessionOptions { Name = "P1", PingSeconds = null }, "maps/eight.sadkmap",
                NetGuid.Empty, RoomRows.Seats(8));
            sessions.Add(host);
            Assert.True(host.SetRoomSave(Save(humans), Plain));
            Assert.Equal(humans, host.Description.MaxPlayers);
            Assert.Equal(humans, host.Description.Slots.Length);
            Assert.Equal(Enumerable.Range(0, RoomRows.Count).Select(i => i < humans), Shown(host.Description));

            // the save's humans come back by name, each to its own player of the save
            var names = Save(humans).Players.Where(p => p.Human && p.Index != 0).Select(p => p.Name).ToArray();
            foreach (var name in names)
            {
                var joiner = NetSession.Join(hub.Join(), Commands, new NetSessionOptions { Name = name, PingSeconds = null });
                sessions.Add(joiner);
                PumpUntil(() => joiner.LocalSlot >= 0, sessions);
            }
            PumpUntil(() => sessions.All(s => s.Description.Slots.Count(x => x.Kind == SlotKindNet.Human && x.IsFilled) == humans), sessions);
            foreach (var p in Save(humans).Players.Where(p => p.Human))
                Assert.Equal(p.Index, host.Description.Slots.First(s => s.Name == p.Name).PlayerIndex);
        }
        finally { foreach (var s in sessions) s.Dispose(); }
    }

    [Fact]
    public void RowsThatShowNoSlotSendNothingAndTheHostRefusesThem()
    {
        var hub = new LoopbackHub();
        using var host = NetSession.HostRoom(hub.Host(), Commands, new NetSessionOptions { Name = "Host", PingSeconds = null }, "map", NetGuid.Empty,
            RoomRows.Seats(4));
        // a room on a map of four: six slots, rows five and six cleared, seven and eight without a slot
        Assert.Equal(SessionDescription.DefaultSlotCount, host.Description.Slots.Length);
        Assert.Equal(new[] { true, true, true, true, false, false, false, false }, Shown(host.Description));
        for (int row = 4; row < RoomRows.Count; row++)
        {
            Assert.False(host.SetSlotSetup(row, SlotKindNet.Ai, 0, 0, 0, 0));
            Assert.False(host.SetSlotAiLevel(row, 2));
            Assert.False(host.SetSlotValues(row, new[] { (Handicap, "100") }));
        }
        Assert.Equal(SessionDescription.DefaultSlotCount, host.Description.Slots.Length);
        Assert.All(host.Description.Slots.Skip(4), s => Assert.Equal(SlotState.Cleared, s.State));
        Assert.All(host.Description.Slots, s => Assert.Empty(s.Values));

        // a joiner's description has the host's six slots: nothing comes for rows seven and eight
        using var guest = NetSession.Join(hub.Join(), Commands, new NetSessionOptions { Name = "Ada", PingSeconds = null });
        PumpUntil(() => guest.LocalSlot == 1, [host, guest]);
        Assert.Equal(SessionDescription.DefaultSlotCount, guest.Description.Slots.Length);
        Assert.Equal(Shown(host.Description), Shown(guest.Description));
    }

    [Fact]
    public void TheHostChecksTheEighthPlayersValuesAsAnyPlayers()
    {
        var settings = new ModSettings();
        settings.DeclareMod("slots", new[] { typeof(SlotHandicap) });
        settings.DeclareMod("core.game", new[] { typeof(ComputerPlayerSystem) });
        var links = new List<INetLink>();
        var sessions = new List<NetSession>();
        try
        {
            var hostLink = UdpLink.Listen(IPAddress.Loopback, 0);
            links.Add(hostLink);
            var host = NetSession.HostRoom(hostLink, Commands, HostOptions(lobby: false, settings), "room", NetGuid.Empty, RoomRows.Seats(8));
            sessions.Add(host);
            // computers on rows two to seven: the joiner takes the eighth
            for (int row = 1; row < 7; row++) Assert.True(host.SetSlotSetup(row, SlotKindNet.Ai, 0, (sbyte)row, (sbyte)row, (sbyte)row));
            var link = UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, hostLink.Port));
            links.Add(link);
            var eighth = NetSession.Join(link, Commands, JoinOptions(lobby: false, "Eighth", settings));
            sessions.Add(eighth);
            PumpUntil(() => eighth.LocalSlot == 7, sessions);

            // its own value is taken; one outside its declaration, a computer's and one nobody declares are refused
            Assert.True(eighth.SendSlotValues(new[] { (Handicap, "250") }));
            PumpUntil(() => eighth.Description.Slots[7].Values.Count == 1, sessions);
            foreach (var refused in new[] { (Handicap, "900"), (Profile, "ai_strong"), ("slots.cheat", "1") })
            {
                Assert.True(eighth.SendSlotValues(new[] { refused }));
                PumpUntil(() => eighth.Description.Slots[7].Values.Count == 0, sessions);
                Assert.True(eighth.SendSlotValues(new[] { (Handicap, "250") }));
                PumpUntil(() => eighth.Description.Slots[7].Values.Count == 1, sessions);
            }
            Assert.Equal(new[] { (Handicap, "250") }, host.Description.Slots[7].Values);

            // the eighth team is the player's own; a start position past the eight is refused whole (its team too), what follows it
            // is taken
            Assert.Equal(7, host.Description.Slots[7].Team);
            int tribe = eighth.Description.Slots[7].Tribe;
            Assert.True(eighth.SendPlayerInformation(tribe, 0, 7, 8));
            Assert.True(eighth.SendPlayerReady(true));
            PumpUntil(() => host.Description.Slots[7].ReadyState == 1, sessions);
            Assert.Equal(7, host.Description.Slots[7].Team);
            Assert.Equal(7, host.Description.Slots[7].PlayerIndex);
            Assert.True(eighth.SendPlayerInformation(tribe, 6, 7, 7));
            PumpUntil(() => host.Description.Slots[7].Team == 6, sessions);

            // the host's own call on the eighth seat: a computer's setting does not apply to a human's, the description goes out
            // without it
            Assert.True(host.SetSlotValues(7, new[] { (Profile, "ai_strong"), (Handicap, "75") }));
            PumpUntil(() => eighth.Description.Slots[7].Values.SequenceEqual(new[] { (Handicap, "75") }), sessions);
            Assert.Equal(new[] { (Handicap, "75") }, host.Description.Slots[7].Values);
        }
        finally
        {
            foreach (var s in sessions) s.Dispose();
            foreach (var l in links) (l as IDisposable)?.Dispose();
        }
    }
}
