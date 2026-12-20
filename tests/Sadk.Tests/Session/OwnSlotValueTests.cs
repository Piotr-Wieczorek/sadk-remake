using Core.Game.AI;
using Core.Game.Rendering.FreeGame;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Session;

/// <summary>
/// A joined player's own slot values in a room (docs/remake/multiplayer.md §2 "The slot's values"; mods.md §6.2), two peers
/// without Godot, the host checking with the set-ups' own check (<see cref="SlotColumn.Accepts"/> as
/// <see cref="NetSessionOptions.AcceptSlotValue"/>): the player sets its value and the host takes it; a value outside its
/// declaration, a setting for computers only and a setting nobody declares are refused; a player sets no other slot; the host
/// sets a computer's; both peers start from the same set-up, byte for byte but for which human is the local one, and build the
/// same match.
/// </summary>
public sealed class OwnSlotValueTests
{
    const string Handicap = "slots.handicap";
    const string Profile = "core.game.aiProfile";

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

    static byte[] Bytes(Action<SimBinaryWriter> write)
    {
        var w = new SimBinaryWriter();
        write(w);
        return w.ToArray();
    }

    // the set-up as both peers share it: each peer's own human is the other's remote one
    static MatchSetup Shared(MatchSetup s) =>
        s with { Slots = s.Slots.Select(x => x.Kind == SlotKind.LocalHuman ? x with { Kind = SlotKind.RemoteHuman } : x).ToArray() };

    [Fact]
    public void AJoinedPlayerSetsItsOwnValueTheHostChecksItAndBothStartFromTheSameSetup()
    {
        var settings = new ModSettings();
        settings.DeclareMod("slots", new[] { typeof(SlotHandicap) });
        settings.DeclareMod("core.game", new[] { typeof(ComputerPlayerSystem) });
        var catalog = SimKit.Build(new[] { SimKit.CoreGame, SimulationSource.Of("slots", typeof(SlotHandicap)) }, settings);
        Assert.Empty(catalog.Diagnostics.Errors);
        var hub = new LoopbackHub();
        using var host = NetSession.HostRoom(hub.Host(), catalog.Commands,
            new NetSessionOptions { Name = "Host", PingSeconds = null, AcceptSlotValue = SlotColumn.Accepts(settings) },
            "map", NetGuid.Empty, 3);
        using var guest = NetSession.Join(hub.Join(), catalog.Commands, new NetSessionOptions { Name = "Ada", PingSeconds = null });
        var both = new[] { host, guest };
        PumpUntil(() => guest.LocalSlot == 1, both);
        Assert.True(host.SetSlotSetup(2, SlotKindNet.Ai, 0, 2, 2, 2));

        // the player's own value: the host takes it and both see it on the player's slot
        Assert.True(guest.SendSlotValues(new[] { (Handicap, "250") }));
        PumpUntil(() => guest.Description.Slots[1].Values.Count == 1, both);
        Assert.Equal(new[] { (Handicap, "250") }, host.Description.Slots[1].Values);
        Assert.Equal(new[] { (Handicap, "250") }, guest.Description.Slots[1].Values);

        // outside its declaration (the range 0..500), a computer's setting, a setting nobody declares: refused, the slot at the
        // defaults (the player's list is its slot's values; what the host refuses is not among them)
        foreach (var refused in new[] { (Handicap, "900"), (Handicap, "many"), (Profile, "ai_strong"), ("slots.cheat", "1") })
        {
            Assert.True(guest.SendSlotValues(new[] { (Handicap, "250") }));
            PumpUntil(() => guest.Description.Slots[1].Values.Count == 1, both);
            Assert.True(guest.SendSlotValues(new[] { refused }));
            PumpUntil(() => guest.Description.Slots[1].Values.Count == 0, both);
            Assert.Empty(host.Description.Slots[1].Values);
        }

        // a player sets no slot but its own: the host's call is the host's alone, a sent value lands on the sender's slot
        Assert.False(guest.SetSlotValues(2, new[] { (Handicap, "50") }));
        Assert.False(guest.SetSlotValues(0, new[] { (Handicap, "50") }));
        Assert.True(guest.SendSlotValues(new[] { (Handicap, "300") }));
        PumpUntil(() => guest.Description.Slots[1].Values.Count == 1, both);
        Assert.Empty(host.Description.Slots[0].Values);
        Assert.Empty(host.Description.Slots[2].Values);

        // the host sets the computer's profile
        Assert.True(host.SetSlotValues(2, new[] { (Profile, "ai_strong") }));
        PumpUntil(() => guest.Description.Slots[2].Values.Count == 1, both);

        // both start: the same set-up but for the local human, and the same match from it
        Assert.True(guest.SendPlayerReady(true));
        PumpUntil(() => host.Description.Slots[1].ReadyState == 1, both);
        Assert.True(host.StartLoading());
        PumpUntil(() => both.All(s => s.LoadingRequested), both);
        var map = new MapRef("maps/room", "h");
        var setups = both.Select(s => s.BuildRoomSetup(map)).ToArray();
        Assert.Equal(SlotKind.LocalHuman, setups[0].Slots[0].Kind);
        Assert.Equal(SlotKind.LocalHuman, setups[1].Slots[1].Kind);
        Assert.Equal("300", setups[1].Slots[1].Values[Handicap]);
        Assert.Equal("ai_strong", setups[1].Slots[2].Values[Profile]);
        Assert.Equal(Bytes(Shared(setups[0]).Write), Bytes(Shared(setups[1]).Write));
        var worlds = setups.Select(s => new World(catalog, s with { Map = null }, new WorldInputs())).ToArray();
        Assert.Equal(Bytes(worlds[0].Identity.Write), Bytes(worlds[1].Identity.Write));
        Assert.Equal(worlds[0].ComputeStateHash(), worlds[1].ComputeStateHash());
        Assert.Equal(300, worlds[1].System<SlotHandicap>().Handicap[1]);
        Assert.Equal("ai_strong", worlds[0].System<ComputerPlayerSystem>().ChosenProfiles[2]);
    }

    /// <summary>
    /// A slot that stops being a computer's keeps none of the computer's settings (<see cref="NetSessionOptions.SlotSetting"/>):
    /// a guest who joins the slot a computer with a chosen profile held finds no value; the host's own call cannot put a
    /// computer's setting on the guest's slot, the description goes out without it; the slot a computer again holds the
    /// default.
    /// </summary>
    [Fact]
    public void ASlotThatStopsBeingAComputersKeepsNoneOfItsComputersValues()
    {
        var settings = new ModSettings();
        settings.DeclareMod("slots", new[] { typeof(SlotHandicap) });
        settings.DeclareMod("core.game", new[] { typeof(ComputerPlayerSystem) });
        var hub = new LoopbackHub();
        using var host = NetSession.HostRoom(hub.Host(), NoCommands,
            new NetSessionOptions { Name = "Host", PingSeconds = null, AcceptSlotValue = SlotColumn.Accepts(settings), SlotSetting = settings.Find },
            "map", NetGuid.Empty, 3);
        Assert.True(host.SetSlotSetup(1, SlotKindNet.Ai, 0, 1, 1, 1));
        Assert.True(host.SetSlotValues(1, new[] { (Profile, "ai_strong"), (Handicap, "50") }));
        Assert.Equal(2, host.Description.Slots[1].Values.Count);

        // the host opens the slot and a guest takes it
        Assert.True(host.SetSlotSetup(1, SlotKindNet.Open, 0, 1, 1, 1));
        using var guest = NetSession.Join(hub.Join(), NoCommands, new NetSessionOptions { Name = "Ada", PingSeconds = null, SlotSetting = settings.Find });
        PumpUntil(() => guest.LocalSlot == 1, host, guest);
        Assert.Empty(host.Description.Slots[1].Values);
        Assert.Empty(guest.Description.Slots[1].Values);

        // the host's own call: the description goes out with the handicap and without the computer's profile
        Assert.True(host.SetSlotValues(1, new[] { (Profile, "ai_strong"), (Handicap, "75") }));
        PumpUntil(() => guest.Description.Slots[1].Values.Count == 1, host, guest);
        Assert.Equal(new[] { (Handicap, "75") }, guest.Description.Slots[1].Values);
        Assert.Equal(new[] { (Handicap, "75") }, host.Description.Slots[1].Values);
        Assert.DoesNotContain(guest.BuildRoomSetup(new MapRef("maps/room", "h")).Slots, s => s.Values.ContainsKey(Profile));

        // a computer's again: the default, and a profile may be chosen
        Assert.True(host.SetSlotSetup(1, SlotKindNet.Ai, 0, 1, 1, 1));
        Assert.Empty(host.Description.Slots[1].Values);
        Assert.True(host.SetSlotValues(1, new[] { (Profile, "ai_c5_pirates") }));
        Assert.Equal(new[] { (Profile, "ai_c5_pirates") }, host.Description.Slots[1].Values);
    }

    static readonly CommandRegistry NoCommands = new();
}
