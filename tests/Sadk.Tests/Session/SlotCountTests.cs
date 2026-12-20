using Sadk.Engine.Simulation;
using Sadk.Session.Net;

namespace Sadk.Tests.Session;

/// <summary>
/// The session's slot count from the setup or the room (docs/remake/multiplayer.md §2 "The slot count"): the original's six at
/// least, up to the setup's eight, the count travelling with the description; a description of more is refused.
/// </summary>
public sealed class SlotCountTests
{
    static readonly CommandRegistry NoCommands = new();

    static void PumpUntil(Func<bool> condition, params NetSession[] sessions)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            foreach (var s in sessions) s.Pump();
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("the sessions did not get there");
            Thread.Sleep(2);
        }
        foreach (var s in sessions) s.Pump();
    }

    [Fact]
    public void ASetupOfEightPlayersHostsEightSlotsAndAJoinerTakesTheLast()
    {
        var slots = Enumerable.Range(0, 8).Select(i => i switch
        {
            0 => new MatchSlot(SlotKind.LocalHuman, 10, 0, 0, 0, "Host"),
            7 => new MatchSlot(SlotKind.RemoteHuman, 17, 7, 7, 0, "Last"),
            _ => new MatchSlot(SlotKind.Computer, 10 + i, i, i, 1, $"AI {i}"),
        }).ToArray();
        var setup = new MatchSetup { Map = new MapRef("maps/eight", "h"), Slots = slots };
        var hub = new LoopbackHub();
        using var host = NetSession.Host(hub.Host(), NoCommands, new NetSessionOptions { Name = "Host", PingSeconds = null }, setup, Array.Empty<(string, string)>());
        using var client = NetSession.Join(hub.Join(), NoCommands, new NetSessionOptions { Name = "Last", PingSeconds = null });
        PumpUntil(() => client.LocalSlot == 7, host, client);

        Assert.Equal(8, client.Description.Slots.Length);
        Assert.Equal(8, client.Description.MaxPlayers);
        var local = client.LocalSetup;
        Assert.Equal(SlotKind.LocalHuman, local.Slots[7].Kind);
        Assert.Equal(SlotKind.RemoteHuman, local.Slots[0].Kind);
        Assert.Equal(17, local.Slots[7].Tribe);
    }

    [Fact]
    public void ASmallerSetupKeepsTheOriginalsSixAndARoomGrowsWithItsMap()
    {
        var hub = new LoopbackHub();
        using var room = NetSession.HostRoom(hub.Host(), NoCommands, new NetSessionOptions { Name = "Host", PingSeconds = null }, "map", NetGuid.Empty, 2);
        Assert.Equal(SessionDescription.DefaultSlotCount, room.Description.Slots.Length);
        Assert.True(room.SetGameSettings("eight", NetGuid.Empty, 8, 2, 1, 0));
        Assert.Equal(8, room.Description.Slots.Length);
        Assert.Equal(SlotKindNet.Human, room.Description.Slots[0].Kind);
        Assert.All(room.Description.Slots.Skip(1), s => Assert.Equal(SlotKindNet.Open, s.Kind));
    }

    [Fact]
    public void TheCountTravelsWithTheDescriptionAndMoreThanEightIsRefused()
    {
        var codec = new NetCodec(NoCommands);
        var d = new SessionDescription { GameName = "eight", MaxPlayers = 8 };
        d.EnsureSlots(8);
        var back = (GameInformationEvent)codec.Decode(codec.Encode(new GameInformationEvent(NetEventIds.GameInformation, d)));
        Assert.Equal(8, back.Description.Slots.Length);

        d.EnsureSlots(12);
        Assert.Equal(SessionDescription.MaxSlots, d.Slots.Length);
        var bytes = codec.Encode(new GameInformationEvent(NetEventIds.GameInformation, d));
        bytes[16] = 9;   // the slot count after the event's header
        Assert.Throws<InvalidDataException>(() => codec.Decode(bytes));
    }
}
