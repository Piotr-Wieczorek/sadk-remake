using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;
using Sadk.Tests.Simulation;
using WarehouseBanMod;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The base game's boxes opened to mods (mods.md §14.4 item 17): a mod's extension of a box by name
/// (<see cref="InfoBoxes.Extend"/>) changes what the store box shows and what its click does without copying it; the store box
/// without one keeps the original's click (<c>InfoBoxDepot::OnChildClicked</c> S 00632e40). The refusing warehouse's client part
/// (<c>src/Mods/WarehouseBan/Client</c>): off → pulled in → refused → off, a refused ware marked "not available". The
/// ring of choices' geometry (<see cref="UiRadialMenu"/>). The world cases need the converted installation (MP_2P_steinfjord:
/// the local castle at (46, 56)).
/// </summary>
public sealed class BoxExtensionTests
{
    static readonly MapPos Castle = new(46, 56);

    [Fact]
    public void TheRingStartsAtTheTopAndRunsClockwise()
    {
        var p = UiRadialMenu.Places(4, 10f);
        Assert.Equal(new Vector2(0, -10), Round(p[0]));
        Assert.Equal(new Vector2(10, 0), Round(p[1]));
        Assert.Equal(new Vector2(0, 10), Round(p[2]));
        Assert.Equal(new Vector2(-10, 0), Round(p[3]));
        // the buttons a button and a quarter apart, at least a button from the centre
        Assert.Equal(UiRadialMenu.ButtonSize, UiRadialMenu.Radius(4));
        Assert.Equal(50f, UiRadialMenu.Radius(6), 3);
        // kept on the screen
        Assert.Equal(new Vector2(60, 60), UiRadialMenu.Fit(Vector2.Zero, 40f, new Vector2(800, 600)));
        Assert.Equal(new Vector2(400, 540), UiRadialMenu.Fit(new Vector2(400, 599), 40f, new Vector2(800, 600)));
    }

    static Vector2 Round(Vector2 v) => new(MathF.Round(v.X, 3), MathF.Round(v.Y, 3));

    static (World World, MenuSelection Selection, Building Castle)? Open(SimulationCatalog? catalog = null)
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        world.TakeEvents();
        var s = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => world.Execute(c, 0).Accepted);
        Assert.True(s.SelectAt(Castle));
        Assert.Equal(SelectionKind.Depot, s.Kind);
        return (world, s, world.System<VillageSystem>().BuildingAt(Castle)!);
    }

    static DepotBoxPart Read(World world, MenuSelection s) =>
        Assert.IsType<DepotBoxPart>(InfoBoxes.Read(world, s.Kind, s.Target, "", 0, s));

    [Fact]
    public void WithoutAnExtensionAStoresWareTogglesItsCollectionFlag()
    {
        if (Open() is not var (world, s, castle)) return;
        var part = Read(world, s);
        Assert.Empty(part.Extensions);
        var plank = castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        Assert.All(part.List, e => Assert.False(e.NotAvailable));
        bool before = castle.PullsIn(plank);
        part.ClickGood("goods", plank);
        Assert.Equal(new ToggleGoodFlag(castle.Id.Value, plank.Id), s.Sent[^1]);
        Assert.NotEqual(before, castle.PullsIn(plank));
    }

    [Fact]
    public void ARefusingWarehouseCyclesOffPullRefusedAndMarksTheRefusedWare()
    {
        var catalog = MatchKit.Available ? MatchKit.Catalog(new SimulationSource("warehouseban", new[] { typeof(Bans).Assembly })) : null;
        if (Open(catalog) is not var (world, s, castle)) return;
        using var scope = Sadk.Engine.Mods.RegistrySet.Current.OpenScope("test");
        using var used = Sadk.Engine.Mods.RegistrySet.Use(scope);
        RefusalBox.Register(scope.For("warehouseban"));
        var bans = world.System<Bans>();
        var plank = castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        GoodSlot Plank(DepotBoxPart p) => p.List.First(e => e.Good == plank);

        var part = Read(world, s);
        Assert.IsType<RefusalBox>(Assert.Single(part.Extensions));
        Assert.False(castle.PullsIn(plank));
        Assert.False(Plank(part).NotAvailable);
        // off → pulled in: the original's toggle
        part.ClickGood(RefusalBox.Wares, plank);
        Assert.Equal(new ToggleGoodFlag(castle.Id.Value, plank.Id), s.Sent[^1]);
        Assert.True(castle.PullsIn(plank));
        // pulled in → refused: the mod's command, which switches the flag off
        part = Read(world, s);
        part.ClickGood(RefusalBox.Wares, plank);
        Assert.Equal(new Forbid(castle.Id.Value, plank.Id, true), s.Sent[^1]);
        Assert.True(bans.Forbids(castle, plank));
        Assert.False(castle.PullsIn(plank));
        part = Read(world, s);
        Assert.True(Plank(part).NotAvailable);
        Assert.False(part.Flags.GetValueOrDefault(plank));
        // the other wares are not marked
        Assert.All(part.List.Where(e => e.Good != plank), e => Assert.False(e.NotAvailable));
        // refused → off
        part.ClickGood(RefusalBox.Wares, plank);
        Assert.Equal(new Forbid(castle.Id.Value, plank.Id, false), s.Sent[^1]);
        Assert.False(bans.Forbids(castle, plank));
        Assert.False(castle.PullsIn(plank));
        part = Read(world, s);
        Assert.False(Plank(part).NotAvailable);
        // the castle's soldier lists keep the original's click
        int sent = s.Sent.Count;
        part.ClickGood("soldiers0", plank);
        Assert.Equal(new ToggleGoodFlag(castle.Id.Value, plank.Id), s.Sent[^1]);
        Assert.Equal(sent + 1, s.Sent.Count);
        // taken away, the box is the original's again
        scope.RemoveOwner("warehouseban");
        Assert.Empty(Read(world, s).Extensions);
    }
}
