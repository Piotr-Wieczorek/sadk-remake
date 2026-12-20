using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Renderer;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// A mod's own info box and actions by name (mods.md §14.3), loaded as a player's mod with its client code
/// (<c>tests/TestMods/SelectionMod</c>): its layer of <c>selection.box</c> picks its box for the local player's wood cutters over
/// the original's rule, its box shows its own content, its action sends a typed command, the action it adds to the base game's store
/// box takes the store's first hidden button; unloaded, the base game's boxes and buttons are back.
/// The registries are process-wide, so the test runs alone (the harmony collection).
/// </summary>
[Collection("harmony")]
public sealed class SelectionModTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    const string Box = "selectionmod.cutter", Toggle = "selectionmod.toggle";
    static readonly MapPos Castle = new(46, 56), Cutter = new(51, 60);

    [Fact]
    public void AModAddsABoxAndActionsByNameAndTakesThemAwayOnUnload()
    {
        BaseSelection.Ensure();
        var dir = kit.Mod("selectionmod", extra: "<Assemblies><Client>bin/SelectionMod.dll</Client></Assemblies>");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "testmods", "SelectionMod", "bin", "SelectionMod.dll"), Path.Combine(dir, "bin", "SelectionMod.dll"));
        var set = Load();
        Registered(true);
        if (MatchKit.Available) Play(withMod: true, set);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        Registered(false);
        if (MatchKit.Available) Play(withMod: false, set);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet Load()
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "selectionmod" });
        Assert.Empty(errors);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var set = ModSet.Load(new ModHost { Vfs = new VirtualFileSystem(), AssetLoaders = loaders, Log = kit.Log.Add, LoadClientCode = true }, order);
        Assert.Single(set.Mods.Single().ClientEntries);
        return set;
    }

    // the mod's box and action registered, and its action added to the store box (in a frame of its own, so nothing of the mod
    // stays referenced by the test's frame)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Registered(bool yes)
    {
        Assert.Equal(yes, InfoBoxes.Find(Box) is not null);
        Assert.Equal(yes, SelectionActions.Find(Toggle) is not null);
        Assert.Equal(yes, SelectionActions.AddedTo(SelectionKind.Depot).Contains(Toggle));
    }

    // the castle's store box and a wood cutter's site, with the mod and after it
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Play(bool withMod, ModSet set)
    {
        var rules = set.PresentationRules;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        // the set's selection.box: the mod's layer while it is loaded, the base game's after it
        if (withMod) Assert.Equal(new[] { "selectionmod:SelectionMod.CutterBox" }, rules.Find("selection.box")!.Layers.Select(l => l.ToString()));
        else Assert.Null(rules.Find("selection.box"));
        var s = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => world.Execute(c, 0).Accepted, SelectionDecisions.From(rules));
        // the store box: the mod's action on its first hidden button, sending core.game's typed production toggle
        Assert.True(s.SelectAt(Castle));
        Assert.Equal(SelectionKind.Depot, s.Kind);
        Assert.Equal(new[] { GameActions.BuildingDestroy, withMod ? Toggle : null, null, null }, s.Actions);
        if (withMod)
        {
            Assert.Equal(Toggle, s.Press(1));
            Assert.Equal(new ToggleProduction(s.Target.Id.Value), s.Sent[^1]);
        }
        // the wood cutter's site: the mod's box by its rule, else the original's construction box
        Assert.True(MatchKit.Registry.TryGet(BaseKinds.Building, "woodCutter", out var wood));
        Assert.True(world.Execute(new PlaceBuilding(wood.OriginalId!.Value, Cutter.X, Cutter.Y), 0).Accepted);
        Assert.True(s.SelectAt(Cutter));
        if (!withMod)
        {
            Assert.Equal(SelectionKind.Construction, s.Kind);
            return;
        }
        Assert.Equal(Box, s.Kind);
        Assert.Equal("infoboxBuildingDefault", InfoBoxes.ElementOf(s.Kind));
        Assert.Equal(new[] { GameActions.BuildingDestroy, Toggle, null, null }, s.Actions);
        var part = InfoBoxes.Read(world, s.Kind, s.Target, "")!;
        Assert.Equal(wood.Definition, part.Building);
        Assert.Equal(((BuildingDef)wood.Definition).Name, part.Headline);
        Assert.Equal(world.TryGet<IBuildingView>(s.Target.Id, out var site) ? site.Requests.Count : -1,
            (int)part.GetType().GetProperty("Requests")!.GetValue(part)!);
        Assert.Equal(Toggle, s.Press(1));
        Assert.Equal(new ToggleProduction(s.Target.Id.Value), s.Sent[^1]);
    }
}
