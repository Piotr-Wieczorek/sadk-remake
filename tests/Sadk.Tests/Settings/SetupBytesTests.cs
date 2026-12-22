using System.Security.Cryptography;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Settings;

/// <summary>
/// The bytes of a match set-up without slot values (docs/remake/mods.md §6.2, the slot scope): the set-up in each of its forms,
/// the session description that carries it to a room's guests, a world's match identity and a command log of a short session,
/// byte for byte (length and SHA-256) the kept file <c>Settings/setup-bytes.txt</c>, which was written before the slot scope
/// existed; its <c>wire</c> line is the session description of protocol <c>0x5adc0008</c> (docs/remake/multiplayer.md: protocol 6
/// added a slot count byte and each of the six slots' tribe as an Int32 where it was an SByte, 19 bytes more than before; protocol 8
/// the match's identity in the remake part, a GUID of 20 bytes, <c>SessionDescription.MatchId</c>), and its <c>log</c> line
/// holds the lockstep checks of the session's net ticks, whose military part leaves the menu's transient path cache out (0.4.0). Run with <c>SADK_SETUP_BYTES_DUMP=&lt;file&gt;</c> it writes the lines to that file.
/// </summary>
public sealed class SetupBytesTests
{
    static string Hash(byte[] bytes) => $"{bytes.Length} {System.Convert.ToHexString(SHA256.HashData(bytes))}";

    // a set-up with every field away from its default
    static MatchSetup Rich() => new()
    {
        Map = new MapRef("maps/test.sadkmap", "abc"), MapType = MapTypes.FreeGame, StartResources = 3, RevealMap = true, WinCondition = 1,
        GameSeed = 77, Network = true, NetTickLength = 4, Victory = "test.victory", GodPlayers = new[] { 2 },
        Slots = Enumerable.Range(0, MatchSetup.SlotCount)
            .Select(i => new MatchSlot(i < 3 ? SlotKind.Computer : SlotKind.Closed, Tribe: i, Colour: i, Team: i % 2, AiLevel: i % 3, Name: $"p{i}"))
            .ToArray(),
    };

    static byte[] Bytes(Action<SimBinaryWriter> write)
    {
        var w = new SimBinaryWriter();
        write(w);
        return w.ToArray();
    }

    static IReadOnlyList<string> Lines()
    {
        var lines = new List<string>();
        foreach (var (name, setup) in new[]
                 {
                     ("default", new MatchSetup()), ("players", new MatchSetup { Players = new[] { 0, 1 } }), ("rich", Rich()),
                     ("script", Rich() with { RunsMapScript = true }), ("seed", Rich() with { MatchSeed = 5 }),
                 })
            lines.Add($"setup {name} form={setup.Form} {Hash(Bytes(setup.Write))}");
        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var codec = new NetCodec(catalog.Commands);
        var d = new SessionDescription { GameName = "game", MapName = "maps/x", MaxPlayers = 2, GameSeed = 99, Setup = Rich(), MatchSettings = new[] { ("a", "1") } };
        d.Slots[1].Name = "p1";
        lines.Add($"wire {Hash(codec.Encode(new GameInformationEvent(NetEventIds.GameInformation, d)))}");
        var (world, host, _) = SimKit.Offline();
        lines.Add($"identity {Hash(Bytes(world.Identity.Write))}");
        host.Step(40);
        using var log = new MemoryStream();
        host.FinishLog().Write(log, catalog.Commands);
        lines.Add($"log {Hash(log.ToArray())}");
        return lines;
    }

    [Fact]
    public void ASetupWithoutSlotValuesKeepsItsBytes()
    {
        var lines = Lines();
        if (Environment.GetEnvironmentVariable("SADK_SETUP_BYTES_DUMP") is { Length: > 0 } file) File.WriteAllLines(file, lines);
        Assert.Equal(File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Settings", "setup-bytes.txt")), lines);
    }
}
