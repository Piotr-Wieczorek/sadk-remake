using Core.Game.Rendering.Streets;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The buildings' door paths as the street layer's source hands them out (<c>Building::CreateEntranceStreet</c> S 006aa7b0):
/// from the entrance flag's cell to the building's anchor, made once the world shows the entrance flag, and gone at once or
/// after the demolition sink. Needs the converted installation.
/// </summary>
public sealed class DoorPathTests
{
    sealed class Sink : IStreetSink
    {
        public List<DoorPathSpawn> Added { get; } = new();
        public List<(long Building, bool Demolished)> Removed { get; } = new();
        public void Add(StreetSpawn street) { }
        public void Remove(long id) { }
        public void Upgrade(long id) { }
        public void HeightsChanged(GridRect vertices) { }
        public void AddDoorPath(DoorPathSpawn path) => Added.Add(path);
        public void RemoveDoorPath(long building, bool demolished) => Removed.Add((building, demolished));
    }

    [Fact]
    public void EveryBuildingGetsAPathFromItsEntranceFlagToItsAnchorOnceTheFlagIsThere()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var source = new SimulationStreets();
        var sink = new Sink();
        using var _ = source.Connect(sink);
        var built = world.TakeEvents();
        var castles = built.OfType<BuildingAdded>().ToList();
        Assert.NotEmpty(castles);
        // nothing with the buildings' added events alone: the original makes the path in the render building's constructor or
        // update, once the logic building's entrance flag reference is valid; the records give the flag's cell with the
        // building's render inputs, which follow in the build's record
        foreach (var e in built)
            if (e is not BuildingRenderInputsChanged) source.Apply(e);
        Assert.Empty(sink.Added);
        foreach (var e in built)
            if (e is BuildingRenderInputsChanged) source.Apply(e);
        Assert.Equal(castles.Count, sink.Added.Count);
        foreach (var b in castles)
        {
            var path = sink.Added.Single(p => p.Building == b.Id.Value);
            Assert.Equal(b.Owner, path.Owner);
            Assert.Equal(b.Cell, path.Anchor);
            // the entrance flag stands one step in direction 1 of the anchor (Building_AttachEntranceFlag S 00557660)
            Assert.Equal(HexGrid.Step(b.Cell, 1), path.Flag);
        }
        // once only; a layer that connects later gets them all
        foreach (var e in built)
            if (e is BuildingRenderInputsChanged) source.Apply(e);
        Assert.Equal(castles.Count, sink.Added.Count);
        // a building with remains keeps its path through the demolition sink; one without goes at once
        var first = castles[0];
        source.Apply(new BuildingRemoved(first.Id, first.Type, first.Owner, first.Cell, first.FinePos, RemoveReason.Removed, true, false, first.Tribe));
        var second = castles[^1];
        source.Apply(new BuildingRemoved(second.Id, second.Type, second.Owner, second.Cell, second.FinePos, RemoveReason.Removed, false, true, second.Tribe));
        Assert.Equal(new[] { (first.Id.Value, true), (second.Id.Value, false) }, sink.Removed);
        Assert.Equal(castles.Count - 2, source.DoorPathCount);
        // a layer that connects later gets the paths still there (the source feeds one sink at a time)
        var late = new Sink();
        using (source.Connect(late)) Assert.Equal(sink.Added.Where(p => p.Building != first.Id.Value && p.Building != second.Id.Value), late.Added);
    }
}
