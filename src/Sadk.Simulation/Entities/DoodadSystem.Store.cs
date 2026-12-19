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

    public override void WriteState(ChecksumWriter w) => WriteStatePiece(0, 1, w);

    /// <summary>
    /// The lockstep checks the doodads in a piece per 262,144 cells of the map (docs/remake/multiplayer.md §6; a 1024 x 1024 map
    /// holds some 115,000 doodads, 6 ms to hash whole on a capped processor).
    /// </summary>
    public override int StatePieces => PiecesByMapArea(1 << 18);

    /// <summary>
    /// A share of each class's doodads by ascending id (<see cref="SimSystem.PieceRange"/>), each class after its count.
    /// </summary>
    public override void WriteStatePiece(int piece, int pieces, ChecksumWriter w)
    {
        w.Bool(Initialized);
        foreach (var c in classes)
        {
            var values = c.Values;
            w.Int32(values.Count);
            var range = PieceRange(values.Count, piece, pieces);
            for (int i = range.Start.Value; i < range.End.Value; i++)
            {
                var d = values[i];
                w.Int64(d.Id.Value);
                w.Int32(d.TypeId);
                w.Int32(d.FinePos.X); w.Int32(d.FinePos.Y);
                w.Int32(d.Cell.X); w.Int32(d.Cell.Y);
                w.Int32(d.Lifetime);
            }
        }
    }
}
