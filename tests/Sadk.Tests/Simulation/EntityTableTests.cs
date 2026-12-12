using Core.Game.Editing;
using Core.Game.Entities;
using Core.MapEditor;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.MapEditor;
using Xunit;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The doodads, deposits and animals found by their cell (<see cref="World.Query"/>) and a deposit's place in the creation order
/// (<see cref="ResourceSystem.DetachDeposit"/>): always what a walk over all of them finds.
/// </summary>
public sealed class EntityTableTests
{
    static void AssertFoundByCell(World world, Random random)
    {
        var map = world.System<Core.Game.Map.MapSystem>();
        var doodads = world.System<DoodadSystem>();
        var resources = world.System<ResourceSystem>();
        var all = new Dictionary<EntityKind, List<MapEntity>>
        {
            [EntityKind.Doodad] = Enum.GetValues<DoodadClass>().SelectMany(c => doodads.Of(c)).ToList<MapEntity>(),
            [EntityKind.Deposit] = resources.Deposits.ToList<MapEntity>(),
            [EntityKind.Animal] = resources.Animals.ToList<MapEntity>(),
        };
        var found = new List<EntityId>();
        void Same(GridRect cells)
        {
            foreach (var (kind, entities) in all)
            {
                found.Clear();
                world.Query(kind, cells, found);
                Assert.Equal(entities.Where(e => cells.Contains(e.Cell)).Select(e => e.Id).Order(), found);
            }
        }
        Same(GridRect.All(map.Width, map.Height));
        Same(GridRect.Empty);
        foreach (var animal in resources.Animals) Same(GridRect.Around(animal.Cell, 0));
        for (int i = 0; i < 300; i++)
            Same(GridRect.Around(new MapPos(random.Next(map.Width), random.Next(map.Height)), random.Next(8)));
    }

    /// <summary>
    /// In a match whose animals walk, and after trees were felled and doodads made and removed.
    /// </summary>
    [Fact]
    public void AQueryFindsWhatAWalkFinds()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        var host = MatchKit.Host(world);
        var resources = world.System<ResourceSystem>();
        var random = new Random(5);
        AssertFoundByCell(world, random);
        var start = resources.Animals.ToDictionary(a => a.Id, a => a.Cell);
        for (int round = 0; round < 4; round++)
        {
            for (int i = 0; i < 300; i++) host.Step();
            AssertFoundByCell(world, random);
        }
        Assert.Contains(resources.Animals, a => start.TryGetValue(a.Id, out var was) && was != a.Cell);
    }

    /// <summary>
    /// While deposits and doodads are put down and taken off in the map editor, undone and made again.
    /// </summary>
    [Fact]
    public void EditsKeepTheTables()
    {
        if (!MatchKit.Available) return;
        var world = EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_4P_icicles"));
        var edit = new MapEditing(world);
        var resources = world.System<ResourceSystem>();
        var random = new Random(9);
        var before = LogicTests.Export(world);
        var tree = resources.Deposits[0].Type!;
        edit.Begin("tables");
        for (int i = 0; i < 400; i++)
        {
            var c = new MapPos(random.Next(edit.Map.Width), random.Next(edit.Map.Height));
            foreach (var kind in new[] { EntityKind.Deposit, EntityKind.Doodad, EntityKind.Animal })
                foreach (var e in edit.ObjectsIn(kind, GridRect.Around(c, 1)).Where(_ => random.Next(2) == 0)) edit.Remove(e.Id);
            if (edit.CanPlaceDeposit(c, tree)) edit.AddDeposit(tree, c);
        }
        var record = edit.End();
        AssertPlaces();
        AssertFoundByCell(world, random);
        var after = LogicTests.Export(world);
        edit.Undo(record);
        Assert.Equal(before, LogicTests.Export(world));
        AssertPlaces();
        AssertFoundByCell(world, random);
        edit.Redo(record);
        Assert.Equal(after, LogicTests.Export(world));
        AssertPlaces();

        void AssertPlaces()
        {
            var order = resources.Deposits.ToList();
            foreach (int i in Enumerable.Range(0, order.Count).OrderBy(_ => random.Next()).Take(200).ToList())
            {
                Assert.Equal(i, resources.DetachDeposit(order[i]));
                resources.ReattachDeposit(order[i], i);
            }
            Assert.Equal(order, resources.Deposits);
        }
    }
}
