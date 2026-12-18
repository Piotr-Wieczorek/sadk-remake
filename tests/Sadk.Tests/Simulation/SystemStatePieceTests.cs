using Core.Game;
using Core.Game.AI;
using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The lockstep's check of a large system in pieces (<see cref="SimSystem.StatePieces"/>, docs/remake/multiplayer.md §6): the
/// parts name each piece, a net tick's check hashes the piece in turn, and the pieces together hold the system's whole state.
/// </summary>
public sealed class SystemStatePieceTests
{
    static World Ahoi()
    {
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        return MatchKit.Build(map, MatchKit.Setup(map));
    }

    static uint Piece(SimSystem system, int piece, int pieces)
    {
        var w = new ChecksumWriter();
        system.WriteStatePiece(piece, pieces, w);
        if (piece == 0 && SavedFields.Has(system.GetType())) SavedFields.WriteChecksum(system, w);
        return w.Value;
    }

    static uint Whole(SimSystem system)
    {
        var w = new ChecksumWriter();
        system.WriteState(w);
        if (SavedFields.Has(system.GetType())) SavedFields.WriteChecksum(system, w);
        return w.Value;
    }

    /// <summary>
    /// The computer players come in a piece per slot and one for their shared state: each is a part of the check of its own, the
    /// state hash names the system once, whole.
    /// </summary>
    [Fact]
    public void EachPieceIsAPartOfTheCheckInItsTurn()
    {
        if (!MatchKit.Available) return;
        var world = Ahoi();
        var parts = world.CheckParts.ToList();
        var ai = world.System<ComputerPlayerSystem>();
        int pieces = PlayerTable.SlotCount + 1;
        Assert.Equal(Enumerable.Range(0, pieces).Select(k => $"core.game.ai/{k}"), parts.Where(p => p.StartsWith("core.game.ai/", StringComparison.Ordinal)));
        Assert.DoesNotContain("core.game.ai", parts);
        for (int k = 0; k < pieces; k++)
        {
            int part = parts.IndexOf($"core.game.ai/{k}");
            // a later round of the parts: the same part in turn
            var check = world.ComputeNetTickCheck(part + 2 * parts.Count);
            Assert.Equal((part, Piece(ai, k, pieces)), (check.Part, check.Hash));
        }
        Assert.Equal(Whole(ai), Assert.Single(world.ComputeStateHashes(), h => h.Id == "core.game.ai").Hash);
    }

    /// <summary>
    /// On MP_6P_ship_ahoi with its computer players, tick by tick: whenever the whole state of a system checked in pieces changes,
    /// one of its pieces changes as well, and no piece changes while the whole stays. The systems split by the map's area are
    /// split in four here, whatever this map's size gives them.
    /// </summary>
    [Heavy]
    [Fact]
    public void ThePiecesHoldTheWholeState()
    {
        if (!MatchKit.Available) return;
        var world = Ahoi();
        var host = MatchKit.GameSpeedHost(world);
        var systems = world.Systems.Where(s => s.StatePieces > 1 || s is MapSystem or DoodadSystem or ResourceSystem or MapDirections).ToArray();
        Assert.Equal(5, systems.Length);
        (uint Whole, uint[] Pieces) Hashes(SimSystem s)
        {
            int n = s.StatePieces > 1 ? s.StatePieces : 4;
            return (Whole(s), Enumerable.Range(0, n).Select(k => Piece(s, k, n)).ToArray());
        }
        var before = systems.Select(Hashes).ToArray();
        var changes = new int[systems.Length];
        for (int t = 0; t < 200; t++)
        {
            host.Step(1);
            for (int i = 0; i < systems.Length; i++)
            {
                var now = Hashes(systems[i]);
                bool whole = now.Whole != before[i].Whole, piece = !now.Pieces.SequenceEqual(before[i].Pieces);
                Assert.True(whole == piece, $"{systems[i].Id} at tick {world.Tick}: the whole state {(whole ? "changed" : "stayed")}, its pieces {(piece ? "changed" : "stayed")}");
                if (whole) changes[i]++;
                before[i] = now;
            }
        }
        // the computer players, the map and the resources (the animals) change in such a run
        foreach (var id in new[] { "core.game.ai", "core.game.map", "core.game.resources" })
            Assert.True(changes[Array.FindIndex(systems, s => s.Id == id)] > 10, $"{id} changed at {changes[Array.FindIndex(systems, s => s.Id == id)]} ticks");
    }
}
