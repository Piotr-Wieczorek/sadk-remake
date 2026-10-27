using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Entities;

public sealed partial class DoodadSystem : IMapPartSource
{
    /// <summary>
    /// The map part's sections this system writes.
    /// </summary>
    public IReadOnlyList<string> MapSections => new[] { MapPartSections.Doodads };

    /// <summary>
    /// <c>NDoodads::System::Store</c> S 00543bf0: the static, the temporary and the blocking doodads, each by ascending id; a
    /// record carries the lifetime when its type has one (map-format.md §4.13). The vertex indices are rebuilt by the load.
    /// </summary>
    public void ExportMap(S2mMap m)
    {
        for (int list = 0; list < 3; list++)
        {
            m.Doodads[list].Clear();
            foreach (var d in classes[list].Values)
                m.Doodads[list].Add(new Sadk.Formats.Map.Doodad
                {
                    PropertyId = d.TypeId, Id = MapPartValues.Id(d.Id), FinePos = MapPartValues.Cell(d.FinePos),
                    Lifetime = d.Definition is { LifeTime: >= 0 } ? d.Lifetime : null,
                });
        }
    }

    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        foreach (var c in classes)
        {
            w.Int32(c.Count);
            foreach (var d in c.Values)
            {
                w.Int64(d.Id.Value);
                w.Int32(d.TypeId);
                w.Int32(d.FinePos.X); w.Int32(d.FinePos.Y);
                w.Int32(d.Cell.X); w.Int32(d.Cell.Y);
                w.Int32(d.Lifetime);
            }
        }
    }
}
