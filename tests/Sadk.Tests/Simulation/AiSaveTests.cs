using System.Buffers.Binary;
using Core.Game;
using Core.Game.AI;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer players in a save (ai-player.md §7; <c>NAI::System::Store</c> S 00581ad0, <c>Load</c> S 005821f0): MP_6P_ship_ahoi
/// with its five computer slots at the medium level (the maintainer's play test: a game loaded from a save had computer
/// players that never built anything, because the section held every computer player inactive). A save keeps every computer
/// player; the loaded game continues exactly as the uninterrupted one; a save the remake wrote before the computer players
/// were saved is repaired at the first tick and its computer players build.
/// </summary>
public sealed class AiSaveTests(ITestOutputHelper output)
{
    const string MapName = "MP_6P_ship_ahoi";

    static MatchSetup MediumSetup(LoadedMap map) =>
        MatchKit.Setup(map, (_, s) => s.Kind == SlotKind.Computer ? s with { AiLevel = 1 } : s);

    static int ComputerBuildings(World world) =>
        world.System<VillageSystem>().Buildings.Count(b => world.System<PlayerTable>()[b.Owner].Kind == SlotKind.Computer);

    /// <summary>
    /// Saved at tick 2500 (every computer player active with its cells, needs, orders and streets), loaded, saved again: the bytes
    /// are equal, every computer player is active, and both worlds run on with every system's state hash equal at every tick
    /// until the village's settler orders part (about 140 ticks after the load: a castle releases another settler in the loaded
    /// game than in the uninterrupted one). That parting is the original's: its load rebuilds the order index from the order
    /// vector (<c>OrderSystem</c> post-load S 005625c0; village-buildings.md §7), so the entries' first-use order is lost; the
    /// computer players' state is never the first to differ. Then the loaded game's computer players go on building.
    /// </summary>
    [Heavy]
    [Fact]
    public void TheComputerPlayersOfShipAhoiRoundTrip()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var catalog = MatchKit.Catalog();
        var world = MatchKit.Build(map, MediumSetup(map), catalog);
        var host = MatchKit.GameSpeedHost(world);
        host.Step(2500);
        var ai = world.System<ComputerPlayerSystem>();
        Assert.Equal(5, ai.AiPlayers.Count(p => p.Active));
        var bytes = host.Save();
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        foreach (var w in loaded.BuildWarnings) output.WriteLine($"warning: {w}");
        Assert.Empty(loaded.BuildWarnings);
        var loadedHost = MatchKit.GameSpeedHost(loaded);
        loadedHost.Flush();
        Assert.Equal(5, loaded.System<ComputerPlayerSystem>().AiPlayers.Count(p => p.Active));
        Assert.True(loadedHost.Save().AsSpan().SequenceEqual(bytes), "saved again, the bytes differ");
        int before = ComputerBuildings(loaded), equalTicks = 0;
        for (int t = 0; t < 3000; t++)
        {
            host.Step(1);
            loadedHost.Step(1);
            if (equalTicks < t) continue;
            var differ = world.ComputeStateHashes().Zip(loaded.ComputeStateHashes()).Where(p => p.First.Hash != p.Second.Hash)
                .Select(p => p.First.Id).ToList();
            if (differ.Count == 0)
            {
                equalTicks++;
                continue;
            }
            output.WriteLine($"tick {world.Tick}: {string.Join(", ", differ)} differ");
            Assert.DoesNotContain("core.game.ai", differ);
        }
        output.WriteLine($"equal for {equalTicks} ticks; computer buildings {before} at the load, {ComputerBuildings(loaded)} 3000 ticks later");
        Assert.True(equalTicks >= 100);
        Assert.True(ComputerBuildings(loaded) > before);
    }

    /// <summary>
    /// A save in the form the remake wrote before the computer players were saved (the AI section with every player inactive
    /// and the shared grids in their constructors' form, no <c>core.game.ai.remakestate</c> extension) is repaired: the load warns,
    /// the first tick activates the five computer slots of the start setup and sizes the grids, and the computer players
    /// place buildings within the next 3000 ticks.
    /// </summary>
    [Heavy]
    [Fact]
    public void AnOldSaveWithoutComputerPlayersIsRepaired()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var catalog = MatchKit.Catalog();
        var world = MatchKit.Build(map, MediumSetup(map), catalog);
        var host = MatchKit.GameSpeedHost(world);
        host.Step(93);
        var old = WithoutComputerPlayers(world, host.Save());
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(old, MatchKit.Registry));
        Assert.Contains(loaded.BuildWarnings, w => w.Contains("activated anew"));
        var ai = loaded.System<ComputerPlayerSystem>();
        Assert.Equal(0, ai.AiPlayers.Count(p => p.Active));
        var loadedHost = MatchKit.GameSpeedHost(loaded);
        loadedHost.Flush();
        loadedHost.Step(1);
        Assert.Equal(5, ai.AiPlayers.Count(p => p.Active));
        Assert.All(ai.AiPlayers.Where(p => p.Active), p => Assert.Equal(2, p.ProfileId));
        Assert.True(ai.ResourceMap.Initialized);
        int before = ComputerBuildings(loaded);
        loadedHost.Step(3000);
        output.WriteLine($"computer buildings {before} after the load, {ComputerBuildings(loaded)} 3000 ticks later");
        Assert.True(ComputerBuildings(loaded) >= before + 5);
    }

    /// <summary>
    /// The save as the remake wrote it before the computer players were saved: the AI section replaced by that writer's form
    /// (S 00581ad0's layout with every player inactive, the military maps and resource maps as their constructors leave them,
    /// the AI tick as the tick count), the AI extension section dropped from the remake part.
    /// </summary>
    static byte[] WithoutComputerPlayers(World world, byte[] save)
    {
        var current = new SaveWriter();
        ((ISaveSection)world.SystemById("core.game.ai")!).Save(current);
        var oldForm = new SaveWriter();
        oldForm.Section("AI System", 2);
        oldForm.Bool(true);
        var table = world.System<PlayerTable>();
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            oldForm.Section("AI Player", 7);
            oldForm.Bool(false);
            oldForm.Int32(-1);
            if (!table.IsActive(i)) continue;
            oldForm.Section("Ai Military Map", 0);
            oldForm.Bool(false);
            oldForm.Int32(0);
            oldForm.Int32(0);
            oldForm.Int32(-1);
            oldForm.Int32(-1);
        }
        oldForm.UInt32(unchecked((uint)(world.Tick + 1)));
        oldForm.Section("Ai ResourceMap", 1);
        oldForm.Bool(false);
        for (int i = 0; i < 2; i++) oldForm.Int32(0);
        for (int i = 0; i < 4; i++) oldForm.Int32(-1);
        oldForm.Int32(1);
        oldForm.Section("Ai LowResResourceMap", 0);
        oldForm.Bool(false);
        for (int i = 0; i < 2; i++) oldForm.Int32(0);
        for (int i = 0; i < 2; i++) oldForm.Int32(-1);
        oldForm.Bool(true);

        var parsed = SaveGame.Parse(save, MatchKit.Registry);
        int remake = parsed.RemakeOffset;
        var logic = save.AsSpan(0, remake).ToArray();
        int at = logic.AsSpan().IndexOf(current.Written);
        Assert.True(at > 0, "the AI section is not in the logic part");
        var w = new SaveWriter();
        w.Bytes(logic.AsSpan(0, at));
        w.Bytes(oldForm.Written);
        w.Bytes(logic.AsSpan(at + current.Length));
        int newOffset = w.Length;
        // the remake part up to the extension count as it is (the count, then per extension its id, length and bytes; the first
        // extension written is the one at the lowest offset), then the extensions without the AI's
        var first = parsed.Extensions.OrderBy(e => e.Value.Offset).First();
        int countAt = first.Value.Offset - 4 - (4 + first.Key.Length) - 4;
        w.Bytes(save.AsSpan(remake, countAt - remake));
        var extensions = parsed.Extensions.OrderBy(e => e.Value.Offset).Where(e => e.Key != AiRemakeStateSystem.SystemId)
            .Select(e => (Id: e.Key, Bytes: save.AsSpan(e.Value.Offset, e.Value.Length).ToArray())).ToList();
        Assert.Contains(parsed.Extensions.Keys, k => k == AiRemakeStateSystem.SystemId);
        w.Count(extensions.Count);
        foreach (var (id, bytes) in extensions)
        {
            w.String(id);
            w.Count(bytes.Length);
            w.Bytes(bytes);
        }
        // the record tails after the extensions, as they are
        var last = parsed.Extensions.Values.OrderBy(e => e.Offset).Last();
        w.Bytes(save.AsSpan(last.Offset + last.Length, save.Length - 16 - last.Offset - last.Length));
        w.Bytes(save.AsSpan(save.Length - 16, 8));
        w.Int32(newOffset);
        w.Int32(1);
        var result = w.ToArray();
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(result.AsSpan(result.Length - 4)));
        return result;
    }
}
