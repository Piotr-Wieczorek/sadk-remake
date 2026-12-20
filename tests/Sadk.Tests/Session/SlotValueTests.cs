using Sadk.Engine.Simulation;
using Sadk.Session.Net;

namespace Sadk.Tests.Session;

/// <summary>
/// The slot's values (docs/remake/multiplayer.md §2 "The slot's values"): the host sets any slot's, a player sends its own, the
/// host keeps what its check accepts on the sender's slot (taken from the link), and the description carries them; a description
/// without any keeps the original's event class.
/// </summary>
public sealed class SlotValueTests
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
    public void TheHostSetsAnySlotsValuesAndAPlayerItsOwnWhichTheHostChecks()
    {
        var hub = new LoopbackHub();
        using var host = NetSession.HostRoom(hub.Host(), NoCommands,
            new NetSessionOptions { Name = "Host", PingSeconds = null, AcceptSlotValue = (name, _) => name.StartsWith("handicap", StringComparison.Ordinal) },
            "map", NetGuid.Empty, 3);
        using var client = NetSession.Join(hub.Join(), NoCommands, new NetSessionOptions { Name = "Ada", PingSeconds = null });
        PumpUntil(() => client.LocalSlot == 1, host, client);
        Assert.True(host.SetSlotSetup(2, SlotKindNet.Ai, 0, 2, 2, 2));

        Assert.True(host.SetSlotValues(2, new[] { ("handicap", "50"), ("ai.profile", "fast") }));
        PumpUntil(() => client.Description.Slots[2].Values.Count == 2, host, client);
        Assert.Equal(new[] { ("ai.profile", "fast"), ("handicap", "50") }, client.Description.Slots[2].Values);
        // the room's set-up hands them to the seat
        var seats = client.BuildRoomSetup(new MapRef("maps/room", "h")).Slots.Where(s => s.Values.Count > 0).ToList();
        Assert.Single(seats);
        Assert.Equal("50", seats[0].Values["handicap"]);
        Assert.Equal("fast", seats[0].Values["ai.profile"]);

        // the player's own: the host keeps what its check accepts, on the sender's slot
        Assert.True(client.SendPlayerReady(true));
        PumpUntil(() => host.Description.Slots[1].ReadyState == 1, host, client);
        Assert.True(client.SendSlotValues(new[] { ("handicap", "75"), ("cheat", "1") }));
        PumpUntil(() => client.Description.Slots[1].Values.Count == 1, host, client);
        Assert.Equal(new[] { ("handicap", "75") }, client.Description.Slots[1].Values);
        Assert.Equal(0, host.Description.Slots[1].ReadyState);
        Assert.Empty(host.Description.Slots[0].Values);
    }

    [Fact]
    public void ADescriptionCarriesItsSlotsValuesAndOneWithoutKeepsTheOriginalsClass()
    {
        var codec = new NetCodec(NoCommands);
        var plain = new SessionDescription { GameName = "room", MaxPlayers = 2 };
        Assert.Equal(NetClassTags.EventGameInformation, new GameInformationEvent(NetEventIds.GameInformation, plain).ClassTag);

        var valued = plain.Copy();
        valued.Slots[1].Values = SessionSlot.Ordered(new[] { ("b", "2"), ("a", "1"), ("a", "3") });
        Assert.Equal(new[] { ("a", "3"), ("b", "2") }, valued.Slots[1].Values);
        var e = new GameInformationEvent(NetEventIds.GameInformation, valued);
        Assert.Equal(NetClassTags.RemakeGameInformation, e.ClassTag);
        var back = (GameInformationEvent)codec.Decode(codec.Encode(e));
        Assert.Equal(valued.Slots[1].Values, back.Description.Slots[1].Values);
        Assert.All(back.Description.Slots.Where((_, i) => i != 1), s => Assert.Empty(s.Values));

        // a copy keeps the list it had: the list itself is never changed, only replaced
        var copy = valued.Copy();
        copy.Slots[1].Values = Array.Empty<(string, string)>();
        Assert.Equal(2, valued.Slots[1].Values.Count);
    }
}
