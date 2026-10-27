using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <see cref="World.View{TView}"/> and <see cref="World.TryGet{TView}"/> answer from a per-world cache and the list of
/// entity providers; they give what a scan over every system in tick order gives.
/// </summary>
public sealed class WorldLookupTests
{
    static TView? ScanView<TView>(World w) where TView : class => w.Systems.OfType<TView>().FirstOrDefault();

    static TView? ScanEntity<TView>(World w, EntityId id) where TView : class
    {
        foreach (var s in w.Systems)
            if (s is IEntityProvider p && p.TryGetEntity(id, out var e) && e is TView v) return v;
        return null;
    }

    [Fact]
    public void ViewsAndEntitiesComeOutAsTheScanGivesThem()
    {
        var world = PlacementRuleTests.Build();
        AssertView<IMapView>(world);
        AssertView<IMapInfoView>(world);
        AssertView<IVictoryView>(world);
        AssertView<IFightListView>(world);
        AssertView<ISacrificesView>(world);
        AssertView<IPlayerSettingsView>(world);
        AssertView<IEntityProvider>(world);
        AssertView<IComparable>(world);   // no system: null, and null again from the cache
        Assert.Same(ScanView<IMapView>(world), world.Map);

        var ids = new List<EntityId>();
        var all = new GridRect(0, 0, world.Map!.Width - 1, world.Map.Height - 1);
        foreach (var kind in new[] { EntityKind.Building, EntityKind.Flag, EntityKind.Settler, EntityKind.Street, EntityKind.Deposit,
                                     EntityKind.Animal, EntityKind.Package, EntityKind.Remains, EntityKind.Doodad, EntityKind.Ship,
                                     EntityKind.Harbour, EntityKind.ShipRoute, EntityKind.Projectile, EntityKind.Fight, EntityKind.Sacrifice,
                                     EntityKind.Chest, EntityKind.SpawnPoint })
            world.Query(kind, all, ids);
        Assert.NotEmpty(ids);   // the start building and its flag at least
        foreach (var id in ids.Append(new EntityId(987654321)).Append(EntityId.None))
        {
            Assert.Equal(world.TryGet<object>(id, out var any), ScanEntity<object>(world, id) is not null);
            if (any is not null) Assert.Same(ScanEntity<object>(world, id), any);
            world.TryGet<IBuildingView>(id, out var building);
            Assert.Same(ScanEntity<IBuildingView>(world, id), building);
            world.TryGet<IFlagView>(id, out var flag);
            Assert.Same(ScanEntity<IFlagView>(world, id), flag);
        }
    }

    static void AssertView<TView>(World w) where TView : class
    {
        Assert.Same(ScanView<TView>(w), w.View<TView>());
        Assert.Same(ScanView<TView>(w), w.View<TView>());
    }
}
