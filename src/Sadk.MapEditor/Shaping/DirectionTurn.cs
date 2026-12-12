using Core.Game.Map;
using Core.MapEditor.Mirror;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// What happens to the objects' directions (<see cref="MapDirections"/>) when a part of the map is put down turned or mirrored
/// (docs/remake/map-editor.md §3.4, §4.3: Copy's flips, Rotate, Mirror): a direction is turned over first when the part is, then
/// turned by some degrees, clockwise seen from above. Read off what the part's places do (<see cref="Of(Func{int, int, ValueTuple{int, int}})"/>),
/// so every map of the lattice turns the directions as it turns the ground. An object without a direction gets none.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct DirectionTurn(bool Mirrored, int Degrees)
{
    /// <summary>
    /// The directions kept.
    /// </summary>
    public static DirectionTurn None => default;

    /// <summary>
    /// An object's direction after the turn; null for one without any.
    /// </summary>
    public int? Of(int? direction) => direction is { } d ? MapDirections.Wrap((Mirrored ? -d : d) + Degrees) : null;

    // how far the places asked for lie apart, in steps: a map that only lands near a place (a quarter turn of the hex grid) is then
    // off by far less than a degree
    const int Far = 1 << 12;

    /// <summary>
    /// The turn of a map of the vertex grid's offsets (<see cref="MapCopy.PasteMapped"/>: from a place on an even row).
    /// </summary>
    public static DirectionTurn Of(Func<int, int, (int X, int Y)> place) => Of((columns, rows) =>
    {
        var (x, y) = place(columns, rows);
        return MapTurn.Plane(x, y);
    });

    /// <summary>
    /// The turn a mirror's copy makes (<see cref="MirrorCopy.Forward"/>).
    /// </summary>
    public static DirectionTurn Of(MirrorCopy copy) => Of((columns, rows) =>
    {
        var v = copy.Forward(new MapPos(columns, rows)).SampleVertex;
        return MapTurn.Plane(v.X, v.Y);
    });

    static DirectionTurn Of(Func<int, int, (double X, double Y)> plane)
    {
        var from = plane(0, 0);
        int Towards((double X, double Y) to) => MapDirections.Towards(to.X - from.X, to.Y - from.Y);
        // where the way up the rows (0°) and the way along the columns (90°) go
        int up = Towards(plane(0, Far)), along = Towards(plane(Far, 0));
        return new(MapDirections.Wrap(along - up) > 180, up);
    }
}
