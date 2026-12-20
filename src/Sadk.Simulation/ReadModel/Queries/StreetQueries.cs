using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.ReadModel.Queries;

/// <summary>
/// The street cursor's question (docs/remake/sim-boundary.md §4.4; the markers of <c>StreetCursorRules</c>, S 00788f90 and
/// S 007885e0): for the six neighbours of the placement's anchor that are not on its path, whether a land street may pass the cell
/// (<c>CanStreetPassCell</c> S 0052fb10, placement kinds 1 and 2) and whether the anchor may step to it
/// (<c>CanStreetStepTo</c> S 0052f5c0 with the path, kinds 2 and 0); whether a land street may pass the cursor's cell and a flag
/// stand there (<c>CanPlaceFlagAt</c>). A standing query while the street is placed, asked anew when its terms change.
/// </summary>
[ModApi]
public sealed record StreetCursor(int Player, MapPos Anchor, MapPos Cursor, int Kind, MapPos[] Path) : IWorldQuery<StreetCursorAnswer>
{
    public StreetCursorAnswer Answer(IWorldView live) =>
        live.View<IStreetNetQueries>() is { } q ? Compute(q, Player, Anchor, Cursor, Kind, Path) : default;

    /// <summary>
    /// The answer from the street queries (the query's own evaluation, and the rules' tests with their own queries).
    /// </summary>
    public static StreetCursorAnswer Compute(IStreetNetQueries queries, int player, MapPos anchor, MapPos cursor, int kind,
                                             IReadOnlyList<MapPos> path)
    {
        int pass = 0, step = 0;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(anchor, dir);
            if (Contains(path, n)) continue;
            if (kind is 1 or 2 && queries.CanStreetPassCell(n, player, StreetType.Land, EntityId.None)) pass |= 1 << dir;
            if (kind is 2 or 0 && queries.CanStreetStepTo(anchor, n, player, path, EntityId.None)) step |= 1 << dir;
        }
        bool passes = queries.CanStreetPassCell(cursor, player, StreetType.Land, EntityId.None);
        bool flag = passes && queries.CanPlaceFlagAt(player, cursor);
        return new StreetCursorAnswer(true, (byte)pass, (byte)step, passes, flag);
    }

    /// <summary>
    /// Whether the question is the one for these terms (compared without a copy of the path).
    /// </summary>
    public bool Matches(int player, MapPos anchor, MapPos cursor, int kind, IReadOnlyList<MapPos> path)
    {
        if (player != Player || anchor != Anchor || cursor != Cursor || kind != Kind || path.Count != Path.Length) return false;
        for (int i = 0; i < Path.Length; i++)
            if (path[i] != Path[i]) return false;
        return true;
    }

    public bool Equals(StreetCursor? other) => other is not null && other.Matches(Player, Anchor, Cursor, Kind, Path);

    public override int GetHashCode() => HashCode.Combine(Player, Anchor, Cursor, Kind, Path.Length);

    static bool Contains(IReadOnlyList<MapPos> path, MapPos c)
    {
        for (int i = 0; i < path.Count; i++)
            if (path[i] == c) return true;
        return false;
    }
}

/// <summary>
/// The answer of <see cref="StreetCursor"/>: bit <c>d</c> of <c>Pass</c> / <c>Step</c> for the anchor's neighbour in direction
/// <c>d</c>; <c>Known</c> false without the street net's queries.
/// </summary>
[ModApi]
public readonly record struct StreetCursorAnswer(bool Known, byte Pass, byte Step, bool CursorPasses, bool CursorFlag)
{
    public bool Passes(int dir) => (Pass & (1 << dir)) != 0;

    public bool Steps(int dir) => (Step & (1 << dir)) != 0;
}

/// <summary>
/// The owner of the flag on <paramref name="Cell"/>, −1 without a flag there (<c>StreetBuildMode::IsValid</c> S 0078b4a0 asks
/// it of the street's start).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record FlagOwnerAt(MapPos Cell) : IWorldQuery<int>
{
    public int Answer(IWorldView live) =>
        live.Map is { } map && map.InMap(Cell) && map.ObjectAt(Cell, EntityKind.Flag) is { IsValid: true } f
        && live.TryGet<IFlagView>(f, out var flag) ? flag.Owner : -1;
}
