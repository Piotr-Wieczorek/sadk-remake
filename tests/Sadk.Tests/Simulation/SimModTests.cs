using System.Runtime.CompilerServices;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Tests.Mods;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A mod's commands and systems (docs/remake/sim-boundary.md §7, mods.md §6.7): the test mod <c>SimMod</c> is a real
/// assembly in a collectible context; its command and systems join the set's catalog, run, replay, and are released with
/// the set.
/// </summary>
[Collection("harmony")]
public sealed class SimModTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    ModSet Load(params string[] enabled)
    {
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), enabled);
        Assert.Empty(errors);
        return ModSet.Load(kit.Host(new VirtualFileSystem(), loaders), order);
    }

    static void Unload(ModSet set)
    {
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        Assert.Null(set.Simulation);
    }

    /// <summary>
    /// Everything that touches the mod's types, in a frame of its own: no local may keep the mod alive into the unload.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static (string Wire, string[] Systems, uint LiveEnd, ReplayResult Replay, string[] Events) Run(ModSet set)
    {
        var catalog = set.Simulation!;
        Assert.True(catalog.Commands.TryGet("simmod.add", out var add));
        Assert.Equal("simmod", add.Owner);
        var world = new World(catalog, new MatchSetup { Players = new[] { 0 } });
        var host = new SimHost(world, new OfflineTransport(catalog.Commands), SimHostOptions.For(set) with { Fences = true });
        Assert.Equal(0.1, host.Options.TickInterval, 6);                  // the registry's GameConfig default
        var events = new List<string>();
        void Frame(double s) { foreach (var e in SimKit.Events(host.Advance(s, s).Records)) events.Add(e.ToString()); }
        Frame(0);
        host.Submit((IGameCommand)Activator.CreateInstance(add.Type, 5, "first")!);
        Frame(0.35);
        host.Submit((IGameCommand)Activator.CreateInstance(add.Type, -1, null)!);
        host.Submit((IGameCommand)Activator.CreateInstance(add.Type, 2, null)!);
        Frame(1.0);
        var log = host.FinishLog();
        var bytes = new MemoryStream();
        log.Write(bytes, catalog.Commands);
        var replay = Replay.Run(catalog, CommandLog.Read(bytes.ToArray(), catalog.Commands), SimHostOptions.For(set) with { Fences = true });
        return ($"{add.WireId:x8}", catalog.Systems.Select(s => s.Id).ToArray(), log.EndStateHash!.Value, replay,
                events.Where(e => e.Contains("simmod") || e.StartsWith("Added", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public void AModsCommandAndSystemsJoinTheCatalogRunReplayAndUnload()
    {
        kit.CodeMod("simmod", "SimMod");
        var set = Load("simmod");
        Assert.Equal(new[] { ("simmod", "1.0.0") }, set.MatchSet);
        var (wire, systems, liveEnd, replay, events) = Run(set);
        Assert.Equal($"{CommandType.HashWireId("simmod.add"):x8}", wire);
        Assert.Equal(new[] { "simmod.counter", "simmod.watcher" }, systems);
        Assert.True(replay.Matches, string.Join("; ", replay.Mismatches));
        Assert.Equal(liveEnd, replay.EndStateHash);
        Assert.Equal(new[]
        {
            "Added { Total = 5, Tick = 0 }",
            "CommandResolved { Sender = 0, Command = simmod.add, Result = accepted }",
            "CommandResolved { Sender = 0, Command = simmod.add, Result = refused (negative) }",
            "Added { Total = 7, Tick = 3 }",
            "CommandResolved { Sender = 0, Command = simmod.add, Result = accepted }",
        }, events);
        Unload(set);
    }

    [Fact]
    public void AModDeclaresCommandsOnlyUnderItsOwnId()
    {
        kit.CodeMod("othermod", "SimMod");
        var e = Assert.Throws<ModLoadException>(() => Load("othermod"));
        Assert.Contains(e.Errors.Texts(), x => x.Contains("simmod.add") && x.Contains("outside its own namespace"));
    }
}
