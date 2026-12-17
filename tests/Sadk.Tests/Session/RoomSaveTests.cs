using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Xunit;

namespace Sadk.Tests.Session;

/// <summary>
/// A room that starts from a save (docs/remake/multiplayer.md §9) over the in-process loopback: who plays which player of the save
/// (the mpsave mod's <c>AssignByName</c>, the host's swap), a human of the save nobody takes as a computer player, the save sent to
/// the players at the loading start.
/// </summary>
public sealed class RoomSaveTests
{
    static readonly CommandRegistry Commands = new();
    static readonly NetGuid MapGuid = new(new Guid("0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0"));
    static readonly byte[] Plain = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray();

    // a save of three humans (Cid on 0, Ann on 2, Bob on 3) and a computer player on 1
    static RoomSave Save() => new("match", 1200, RoomSave.HashOf(Plain), Plain.Length, new RoomSavePlayer[]
    {
        new(0, true, "Cid", 0, 0, 0),
        new(1, false, "Bavarian_AI_1_1", 1, 1, 1),
        new(2, true, "Ann", 2, 2, 0),
        new(3, true, "Bob", 0, 3, 1),
    });

    static void PumpUntil(Func<bool> done, params NetSession[] sessions)
    {
        for (int i = 0; i < 400 && !done(); i++)
            foreach (var s in sessions) s.Pump();
        Assert.True(done(), "the session did not reach the expected state");
    }

    static NetSession Join(LoopbackHub hub, string name) =>
        NetSession.Join(hub.Join(), Commands, new NetSessionOptions { Name = name, Guid = NetGuid.New(), PingSeconds = null });

    static int SeatOf(NetSession viewer, string name) =>
        viewer.Description.Slots.First(s => s.Kind == SlotKindNet.Human && s.Name == name).PlayerIndex;

    [Fact]
    public void TheRoomsHumansTakeTheSavesPlayersByNameAndTheHostSwapsThem()
    {
        var hub = new LoopbackHub();
        using var ann = NetSession.HostRoom(hub.Host(), Commands, new NetSessionOptions { Name = "Ann", PingSeconds = null }, "maps/x.sadkmap", MapGuid, maxPlayers: 4);
        using var bob = Join(hub, "Bob");
        PumpUntil(() => bob.LocalSlot >= 0, ann, bob);
        Assert.True(ann.SetRoomSave(Save(), Plain));
        PumpUntil(() => bob.Description.Save is not null && SeatOf(bob, "Ann") == 2, ann, bob);
        // one human slot per human of the save; the save's computer player takes none
        Assert.Equal(3, ann.Description.MaxPlayers);
        Assert.Equal(3, SeatOf(bob, "Bob"));
        // the open slot keeps the rest
        Assert.Equal(0, ann.Description.Slots.First(s => s.Kind == SlotKindNet.Open).PlayerIndex);

        // a later joiner finds its player by name
        using var cid = Join(hub, "Cid");
        PumpUntil(() => cid.LocalSlot >= 0 && cid.Description.Slots.Any(s => s.Name == "Cid" && s.PlayerIndex == 0), ann, bob, cid);
        // a joiner's own seat choice is the save's: refused
        cid.SendPlayerInformation(0, 0, 0, 2);
        for (int i = 0; i < 20; i++) foreach (var s in new[] { ann, bob, cid }) s.Pump();
        Assert.Equal(0, SeatOf(ann, "Cid"));

        // the host swaps Ann and Bob: the choice stands before the names
        Assert.True(ann.SetSaveSeat(ann.LocalSlot, 3));
        PumpUntil(() => SeatOf(bob, "Ann") == 3 && SeatOf(bob, "Bob") == 2, ann, bob, cid);
        // Bob's machine: Cid on 0, the save's computer player on 1, Bob itself on 2, Ann on 3
        Assert.Equal(new[] { SlotKind.RemoteHuman, SlotKind.Computer, SlotKind.LocalHuman, SlotKind.RemoteHuman },
            bob.SaveSeats!.Value.Kinds.Take(4).ToArray());
        Assert.Equal("Bob", bob.SaveSeats!.Value.Names[2]);
    }

    [Fact]
    public void AHumanOfTheSaveNobodyTakesBecomesAComputerPlayerAndThePlayersGetTheHostsSave()
    {
        var hub = new LoopbackHub();
        using var ann = NetSession.HostRoom(hub.Host(), Commands, new NetSessionOptions { Name = "Ann", PingSeconds = null }, "maps/x.sadkmap", MapGuid, maxPlayers: 4);
        using var bob = Join(hub, "Bob");
        PumpUntil(() => bob.LocalSlot >= 0, ann, bob);
        Assert.True(ann.SetRoomSave(Save(), Plain));
        PumpUntil(() => bob.Description.Save is not null, ann, bob);
        // the open slot of Cid does not hold the room back
        ann.SendPlayerReady(true);
        bob.SendPlayerReady(true);
        PumpUntil(() => ann.Description.AreAllSlotsReady(), ann, bob);
        Assert.True(ann.StartLoading());
        PumpUntil(() => bob.LoadingRequested, ann, bob);
        Assert.Equal(Plain, bob.StartSave);
        Assert.True(ann.LoadingRequested);
        var seats = bob.SaveSeats!.Value;
        Assert.Equal(SlotKind.Computer, seats.Kinds[0]);
        Assert.Equal(NetSession.FormerHumanLevel, seats.Levels[0]);
        Assert.Equal(SlotKind.Computer, seats.Kinds[1]);
        Assert.Equal(SlotKind.RemoteHuman, seats.Kinds[2]);
        Assert.Equal(SlotKind.LocalHuman, seats.Kinds[3]);
        Assert.Equal(SlotKind.Closed, seats.Kinds[4]);
    }

    [Fact]
    public void ARoomWithoutASaveStaysTheOriginalsDescription()
    {
        var d = new SessionDescription { MapName = "maps/x.sadkmap" };
        Assert.Equal(NetClassTags.EventGameInformation, new GameInformationEvent(NetEventIds.GameInformation, d).ClassTag);
        d.AutosaveSeconds = 300;
        Assert.Equal(NetClassTags.RemakeGameInformation, new GameInformationEvent(NetEventIds.GameInformation, d).ClassTag);
    }
}
