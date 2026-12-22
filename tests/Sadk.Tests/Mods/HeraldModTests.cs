using System.Runtime.CompilerServices;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// A profession of a mod's own (accessibility pass, settler classes by name): the mod <c>src/Mods/Heralds</c>,
/// loaded as a player's mod after core.game, defines the herald's good in XML, which names the mod's settler class; its command
/// hires one at player 0's castle. The herald leaves the castle, walks to the flags of his owner's buildings and calls at
/// them by his own state machine; a save in the middle of his round loads him as a herald with his saved state, and the loaded
/// match plays on as the saved one does. A good naming a class no mod registers stops the load.
/// Skipped without a conversion.
/// </summary>
public sealed class HeraldModTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [Heavy]
    [Fact]
    public void AHeraldWalksHisRoundAndKeepsItThroughASave()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        CopyMod();
        var set = Load(conversion);
        Play(set);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    [Fact]
    public void AGoodNamingAnUnregisteredClassStopsTheLoad()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        CopyMod();
        var defs = Path.Combine(kit.ModsFolder, "heralds", "defs", "heralds.xml");
        File.WriteAllText(defs, File.ReadAllText(defs).Replace("SettlerClass=\"heralds.herald\"", "SettlerClass=\"heralds.crier\""));
        var e = Assert.Throws<ModLoadException>(() => Open(conversion));
        Assert.Contains("the settler class heralds.crier is registered by no mod of the set", e.Message);
    }

    void CopyMod()
    {
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "HeraldMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, "heralds", Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Load(string conversion)
    {
        var set = Open(conversion);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return set;
    }

    ModSet Open(string conversion)
    {
        var catalog = ModCatalog.Scan(new[] { ModTestKit.CoreGame() }, kit.ModsFolder, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "heralds" });
        Assert.Empty(errors);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        return ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add }, order);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Play(ModSet set)
    {
        var registry = set.Registry;
        var good = registry.Get(BaseKinds.Good, "heralds.herald");
        Assert.Equal("heralds.herald", ((GoodDef)good.Definition).SettlerClass);
        var map = MatchMaps.Load(MatchKit.Vfs, registry, MatchKit.FreeGameMaps[0]);
        var setup = MatchKit.Setup(map, (i, s) => s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s);
        var world = new World(set.Simulation!, setup, new WorldInputs(registry, map.Map));
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0 && b.Finished);

        // hired at the castle: made by the mod's class, announced, leaving the building
        var hire = set.Simulation!.Commands.Types.Single(t => t.Id == "heralds.hire").Type;
        Assert.True(world.Execute((IGameCommand)Activator.CreateInstance(hire, castle.Id.Value)!, 0).Accepted);
        var settlers = world.System<SettlerSystem>();
        var herald = settlers.Of(SettlerType.Npc).Single(s => s.Profession == good);
        Assert.Equal("Herald", herald.GetType().Name);
        Assert.IsAssignableFrom<NamedSettler>(herald);
        Assert.Equal(SettlerStates.LeavingBuilding, herald.State);

        // his round: calls at the flags of the owner's finished buildings, by his own states
        int Calls(Settler s) => (int)s.GetType().GetField("Calls")!.GetValue(s)!;
        for (int t = 0; t < 6000 && Calls(herald) < 2; t++) Tick(world);
        Assert.True(Calls(herald) >= 2, $"the herald called {Calls(herald)} times");
        Assert.True(ModStates.IsModState(herald.State), $"the herald is in state {herald.State}");
        while (herald.State != ModStates.IdOf("heralds.walking")) Tick(world);      // saved while he walks

        // saved and loaded: a herald again, with his saved state, and both matches play on alike
        var save = world.Save(world.CurrentClock);
        var loaded = World.Load(set.Simulation!, registry, SaveGame.Parse(save, registry));
        Assert.Empty(loaded.BuildWarnings);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        var again = loaded.System<SettlerSystem>().ById(herald.Id)!;
        Assert.Equal("Herald", again.GetType().Name);
        Assert.Equal(Calls(herald), Calls(again));
        Assert.Equal(herald.GetType().GetField("Target")!.GetValue(herald), again.GetType().GetField("Target")!.GetValue(again));
        // a save of 0.3, where the states were numbered from 0x100: he walks on
        int walking = herald.State;
        herald.State = 0x100;
        var before04 = World.Load(set.Simulation!, registry, SaveGame.Parse(world.Save(world.CurrentClock), registry));
        herald.State = walking;
        Assert.Equal(walking, before04.System<SettlerSystem>().ById(herald.Id)!.State);
        for (int t = 0; t < 300; t++)
        {
            Tick(world);
            Tick(loaded);
        }
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Assert.True(Calls(again) >= Calls(herald) - 1);
    }

    static void Tick(World world)
    {
        world.BeginTick();
        world.UpdateSystems();
        world.TakeEvents();
    }
}
