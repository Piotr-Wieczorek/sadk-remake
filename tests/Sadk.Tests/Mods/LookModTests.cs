using Core.Game.Map;
using Core.Game.Rendering;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Messages;
using Core.Game.Rendering.Selection;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Renderer;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// The look's registries opened in 0.4 and the selection's presentation rules, used by one mod (<c>tests/TestMods/LookMod</c>)
/// loaded as a player's mod with its client code: its message kind, its map script interface handler, its hover tip source
/// before the flag's, its look of the mine class and its layer of <c>selection.actions</c> take effect, and unloaded, the base
/// game's are back and the mod unloads clean. The registries are process-wide, so the test runs alone (the harmony collection).
/// </summary>
[Collection("harmony")]
public sealed class LookModTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    static readonly MapPos Castle = new(46, 56), CastleFlag = new(46, 55);

    [Fact]
    public void AModsLookEntriesAndSelectionLayerTakeEffectAndGoOnUnload()
    {
        BaseSelection.Ensure();
        var dir = kit.Mod("lookmod", extra: "<Assemblies><Client>bin/LookMod.dll</Client></Assemblies>");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "testmods", "LookMod", "bin", "LookMod.dll"), Path.Combine(dir, "bin", "LookMod.dll"));
        var set = Load();
        Check(loaded: true, set);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        Check(loaded: false, set);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet Load()
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "lookmod" });
        Assert.Empty(errors);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var set = ModSet.Load(new ModHost { Vfs = new VirtualFileSystem(), AssetLoaders = loaders, Log = kit.Log.Add, LoadClientCode = true }, order);
        Assert.Single(set.Mods.Single().ClientEntries);
        return set;
    }

    // every entry of the mod, with it and after it (in a frame of its own, so nothing of the mod stays referenced by the test's)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Check(bool loaded, ModSet set)
    {
        // the message kind: type 9 has an icon, a sound and a filter entry while the mod is loaded, and no kind after it
        Assert.Equal(loaded, MessageKinds.Of(9) is not null);
        Assert.Equal(loaded ? 9 : null, MessageKinds.TypeOfFilterEntry(7));
        // the handler: lookmod.ping posts a message of the mod's kind
        var store = new MessageStore();
        var presenter = new ScriptUiPresenter(m => store.Post(m), _ => true, 0);
        presenter.Apply(new SimEvent[] { new ScriptUi(0, "lookmod.ping", new object?[] { "!lookmod.hello" }) });
        Assert.Equal(loaded ? 1 : 0, store.Count);
        // the hover tip sources: the mod's before the flag's
        var names = RegistrySet.Current.Get(HoverTips.Registry).Entries.Select(e => e.Name).ToArray();
        Assert.Equal(loaded
            ? new[] { HoverTips.Settler, "lookmod.hover.flag", HoverTips.Flag, HoverTips.Building, HoverTips.Ship, HoverTips.Sign }
            : new[] { HoverTips.Settler, HoverTips.Flag, HoverTips.Building, HoverTips.Ship, HoverTips.Sign }, names);
        // the mine class's look: a mine falls in the large dust while the mod is loaded; tab, icon and help stay
        Assert.Equal(loaded ? "DemolitionDust" : PlotLooks.SmallDust, BuildingRules.DemolitionDust(8));
        Assert.Equal(3, BuildMenuModel.Tab(8));
        Assert.Equal(3 + 11, ConstructionIcons.IconIndex(8));
        Assert.Equal("!Infobox_Mine_Help", BuildMenuModel.HelpKey(8));
        // the layer of selection.actions in the set's rules
        var rules = set.PresentationRules;
        if (loaded) Assert.Equal(new[] { "lookmod:LookMod.NoDestroyOnStores" }, rules.Find("selection.actions")!.Layers.Select(l => l.ToString()));
        else Assert.Null(rules.Find("selection.actions"));
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        // the tip on the own castle's flag: the mod's source answers first
        string Text(string key) => $"[{key}]";
        Assert.Equal(loaded ? "[!lookmod.flag]" : "[!Flag]", HoverTipRules.For(world, 0, CastleFlag, EntityId.None, EntityId.None, _ => true, Text).Text);
        // the castle's store box: without its destroy button while the mod's layer is there
        var s = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => world.Execute(c, 0).Accepted, SelectionDecisions.From(rules));
        Assert.True(s.SelectAt(Castle));
        Assert.Equal(SelectionKind.Depot, s.Kind);
        Assert.Equal(loaded ? new string?[] { null, null, null, null } : new[] { GameActions.BuildingDestroy, null, null, null }, s.Actions);
    }
}
