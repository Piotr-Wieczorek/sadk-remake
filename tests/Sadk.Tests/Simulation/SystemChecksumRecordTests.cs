using Core.Game;
using Core.Game.AI;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Transport;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The systems whose part of the original's checksum (<c>nGame::System::ComputeChecksum</c> S 00784080) is their own
/// <c>Store</c> on <c>NCore::CRCStream</c> hash their save record in the untagged form (logic-core.md §3.6): on MP_6P_ship_ahoi
/// after 600 ticks with its computer players, each system's checksum is the CRC of its save written untagged (the transport's
/// a prefix of it: the remake's open-need index follows the original's record).
/// </summary>
public sealed class SystemChecksumRecordTests
{
    static readonly Lazy<World?> Shared = new(() =>
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(map, MatchKit.Setup(map));
        MatchKit.GameSpeedHost(world).Step(600);
        return world;
    });

    static byte[] Untagged(Action<SaveWriter> save)
    {
        var w = new SaveWriter(0x1000) { Untagged = true };
        save(w);
        return w.ToArray();
    }

    static uint Crc(ReadOnlySpan<byte> bytes)
    {
        var c = new ChecksumWriter();
        c.Bytes(bytes);
        return c.Value;
    }

    static (uint Value, long Count) Checksum(SimSystem system)
    {
        var c = new ChecksumWriter();
        system.WriteChecksum(c);
        return (c.Value, c.Count);
    }

    /// <summary>
    /// <c>NTransport::System::Store</c> S 0064cdd0 is called on the checksum stream itself.
    /// </summary>
    [Fact]
    public void TheTransportHashesItsStore()
    {
        if (Shared.Value is not { } world) return;
        var transport = world.System<TransportSystem>();
        var bytes = Untagged(transport.Save);
        var (value, count) = Checksum(transport);
        Assert.True(count > 64 && count < bytes.Length, $"checksum {count} bytes, save {bytes.Length}");
        Assert.Equal(Crc(bytes.AsSpan(0, (int)count)), value);
    }

    /// <summary>
    /// <c>NNet::System::StoreForChecksum</c> S 00664550 is <c>Store</c> S 006640d0 without its tag.
    /// </summary>
    [Fact]
    public void TheStreetNetHashesItsStore()
    {
        if (Shared.Value is not { } world) return;
        var net = world.System<StreetNetSystem>();
        var bytes = Untagged(net.Save);
        var (value, count) = Checksum(net);
        Assert.Equal(bytes.Length, count);
        Assert.Equal(Crc(bytes), value);
    }

    /// <summary>
    /// <c>NAI::System::StoreBody</c> S 00581b90 is <c>Store</c> S 00581ad0 without its tag.
    /// </summary>
    [Fact]
    public void TheComputerPlayersHashTheirStore()
    {
        if (Shared.Value is not { } world) return;
        var ai = world.System<ComputerPlayerSystem>();
        Assert.Contains(ai.AiPlayers, p => p.Active);
        var bytes = Untagged(ai.Save);
        var (value, count) = Checksum(ai);
        Assert.Equal(bytes.Length, count);
        Assert.Equal(Crc(bytes), value);
    }

    /// <summary>
    /// <c>NMilitary::System::StoreUntagged</c> S 00570120 is its <c>Store</c> S 0056ffe0 without the tags while no projectile,
    /// fight or group exists (each of those writes the global next-id counter in place of its own id).
    /// </summary>
    [Fact]
    public void TheMilitaryWithoutFightsHashesItsStore()
    {
        if (Shared.Value is not { } world) return;
        var military = world.System<MilitarySystem>();
        Assert.Empty(military.Projectiles);
        Assert.Empty(military.Fights);
        Assert.Empty(military.Groups);
        var bytes = Untagged(military.Save);
        var (value, count) = Checksum(military);
        Assert.Equal(bytes.Length, count);
        Assert.Equal(Crc(bytes), value);
    }

    /// <summary>
    /// The transmitted checksum is pluggable (the maintainer, 2026-11-20): without a simulation mod it is exactly the original's
    /// stream (<c>nGame::System::ComputeChecksum</c> S 00784080): the random generator, the nine systems of its list in its order,
    /// the unique id counter, nothing before and nothing after (no tick, no session, no remake bookkeeping).
    /// </summary>
    [Fact]
    public void WithoutSimulationModsTheChecksumIsTheOriginalsStream()
    {
        if (Shared.Value is not { } world) return;
        var expected = new ChecksumWriter();
        world.Random.WriteChecksum(expected);
        var original = world.Systems.Where(s => s.ChecksumOrder != int.MaxValue).OrderBy(s => s.ChecksumOrder).ToList();
        Assert.Equal(new[] { 2, 3, 4, 5, 6, 7, 8, 9 }, original.Select(s => s.ChecksumOrder));
        foreach (var s in original) s.WriteChecksum(expected);
        world.Ids.WriteChecksum(expected);
        Assert.Equal(expected.Value, world.ComputeChecksum());
        // the other systems of the base game add nothing to it
        foreach (var s in world.Systems.Where(s => s.ChecksumOrder == int.MaxValue))
        {
            var part = new ChecksumWriter();
            s.WriteChecksum(part);
            Assert.True(part.Count == 0, $"{s.GetType().Name} writes {part.Count} bytes into the transmitted checksum");
        }
    }
}
