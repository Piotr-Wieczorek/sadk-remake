using Core.Game.ReadModel.Queries;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The match's players as the interface reads them on the main thread (docs/remake/sim-boundary.md §4.4, "The interface's
/// reads"): a copy of the player table's rows (<see cref="PlayerRow"/>: name, kind, tribe, colour, team, who has spotted and
/// reached whom, the victory state), read once at the match's set-up and kept by a standing question
/// (<see cref="PlayerRows"/>) that the simulation's thread answers with every frame. The panels, the avatars, the music and
/// the rules of who is shown to whom read this, never the table; a change shows with the frame after its tick.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class PlayerRoster : IDisposable
{
    PlayerRow[] rows;
    readonly WatchedAnswer<PlayerRows, PlayerRow[]> watched = new();
    static readonly PlayerRows Question = new();

    /// <summary>
    /// The roster with the rows the world has now; at the match's set-up, on the thread that holds the world.
    /// </summary>
    [ReadsWorld]
    public PlayerRoster(IWorldView world) => rows = (PlayerRow[])((IWorldQuery<PlayerRow[]>)Question).Answer(world).Clone();

    /// <summary>
    /// A roster of the given rows (tests, a panel shown without a match).
    /// </summary>
    public PlayerRoster(IEnumerable<PlayerRow> rows) => this.rows = rows.ToArray();

    /// <summary>
    /// The player slots.
    /// </summary>
    public int Slots => rows.Length;

    /// <summary>
    /// The slot's row; a slot outside the table has an inactive one.
    /// </summary>
    public PlayerRow Of(int slot) => slot >= 0 && slot < rows.Length ? rows[slot] : PlayerRow.None(slot);

    /// <summary>
    /// The slot holds a player.
    /// </summary>
    public bool IsActive(int slot) => slot >= 0 && slot < rows.Length && rows[slot].Active;

    /// <summary>
    /// The tribe of the slot's player, null for none.
    /// </summary>
    public TribeDef? TribeOf(int slot) => Of(slot).Tribe?.Definition as TribeDef;

    /// <summary>
    /// The rows of the slots that hold a player, in slot order.
    /// </summary>
    public IEnumerable<PlayerRow> Active => rows.Where(r => r.Active);

    /// <summary>
    /// Takes the rows of the frame shown now (once per frame, after the host's advance): the standing question's answer,
    /// copied, since an answer belongs to its frame.
    /// </summary>
    public void Take(IMatchHost? host, IWorldView world)
    {
        if (!watched.TryAnswer(host, world, Question, out var now) || now.Length == 0) return;
        if (rows.Length != now.Length) rows = new PlayerRow[now.Length];
        now.CopyTo(rows, 0);
    }

    public void Dispose() => watched.Dispose();
}

/// <summary>
/// What the map's info record says, fixed for the match (<see cref="IMapInfoView"/>): read once at the match's set-up.
/// </summary>
/// <param name="Name">the map's name, a text key in the original's maps</param>
/// <param name="MapType">the type the match was started as (<see cref="IMapInfoView.MapType"/>), the setup's when the map has no
/// info record</param>
/// <param name="Starts">where each slot's game starts (<see cref="IMapInfoView.StartOf"/>), null for a slot without a start</param>
[ModApi(Since = "0.3")]
public sealed record MapFacts(string Name, int MapType, IReadOnlyList<MapPos?> Starts)
{
    /// <summary>
    /// The facts of a world's map; at the match's set-up, on the thread that holds the world.
    /// </summary>
    [ReadsWorld]
    public static MapFacts Of(IWorldView world, int slots)
    {
        var info = world.View<IMapInfoView>();
        var starts = new MapPos?[slots];
        for (int i = 0; i < slots; i++) starts[i] = info?.StartOf(i);
        return new MapFacts(info?.Name ?? "", info?.MapType ?? world.Setup.MapType, starts);
    }

    /// <summary>
    /// Where a slot's game starts, null for none.
    /// </summary>
    public MapPos? StartOf(int slot) => slot >= 0 && slot < Starts.Count ? Starts[slot] : null;
}
