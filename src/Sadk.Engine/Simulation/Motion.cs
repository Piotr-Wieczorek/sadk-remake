namespace Sadk.Engine.Simulation;

/// <summary>
/// What a motion sample says besides positions (docs/remake/sim-boundary.md §6.2): the walker's movement mode and the
/// states the presentation draws differently.
/// </summary>
[Flags]
public enum MotionFlags : byte
{
    None = 0,

    /// <summary>
    /// Fine mode (<c>movement +0xd4</c>, settlers-jobs.md §3.8.4): the position is a fine position of its own, not a cell
    /// centre; it stays set after a fine walk until the next walk starts.
    /// </summary>
    FineMode = 0x01,

    /// <summary>
    /// Queued at a flag (the settler's wait flag reference is valid, settlers-jobs.md §3.8.6).
    /// </summary>
    Queued = 0x02,

    /// <summary>
    /// Aboard a ship (flag wait state 4): not drawn on the map.
    /// </summary>
    Aboard = 0x04,

    /// <summary>
    /// Dying (state 5): the death clip plays where it stands.
    /// </summary>
    Dying = 0x08,
}

/// <summary>
/// An entity's logic position at the end of a tick (docs/remake/sim-boundary.md §6.2): the fine position the current step
/// starts from and the one it goes to (both the position itself when not moving), the interpolator's progress (−1 = not
/// moving; between 0 and just above 1 while stepping, settlers-jobs.md §3.8.1), the street walked (none for a free or fine
/// walk), the hex direction of the step (0..5, the original's numbers; kept while standing) and the flags. The
/// presentation turns these logic values into world positions; the simulation publishes only what it stores.
/// </summary>
public readonly record struct MotionSample(EntityId Id, FinePos From, FinePos To, float Progress, EntityId Street, byte Heading, MotionFlags Flags)
{
    /// <summary>
    /// The walker's logic cell (a settler's <c>SettlerMovement +0x128</c>, which the original's render movement reads for
    /// the fog of war, <c>CharacterMovement::Update</c> S 006c57b0, and for the entrance test, <c>UpdateInsideBuildingFlag</c>
    /// S 006c7590); <see cref="MapPos.None"/> where the source gives none.
    /// </summary>
    public MapPos Cell { get; init; } = MapPos.None;

    /// <summary>
    /// While the step runs, the number of cells of the rough path the walker follows (a settler's street path in street mode,
    /// else its free path: <c>SettlerMovement +0x44</c> picks <c>+0x90</c> or <c>+0x58</c>); 0 standing and where the source
    /// gives none. The original's render movement reads it with <see cref="PathIndex"/> to place a step on the route spline
    /// (<c>CharacterMovement::StepAlongSpline</c> S 006c4d90).
    /// </summary>
    [ModApi]
    public int PathCount { get; init; }

    /// <summary>
    /// While the step runs, the index of the rough path's cell the walker goes to (the street path's <c>+0x84</c>, the free
    /// path's <c>+0x68</c>; the cells are kept target first, so it counts down); 0 standing.
    /// </summary>
    [ModApi]
    public int PathIndex { get; init; }

    /// <summary>
    /// While the step runs, the rough path's last cell (where it began: the original's back of the path), and
    /// <see cref="PathTarget"/> its first (where it ends, its front); <see cref="MapPos.None"/> standing or for an empty path.
    /// <c>CharacterMovement::SetPath</c> S 006c5160 looks both up among the route spline's cells for the segment range.
    /// </summary>
    [ModApi]
    public MapPos PathStart { get; init; } = MapPos.None;

    /// <inheritdoc cref="PathStart"/>
    [ModApi]
    public MapPos PathTarget { get; init; } = MapPos.None;

    /// <summary>
    /// The step is running: <c>progress &gt;= 0</c>.
    /// </summary>
    public bool Moving => Progress >= 0f;
}

/// <summary>
/// A system whose entities move (docs/remake/sim-boundary.md §6.2): after every tick the tick driver asks every such system
/// in tick order for the samples of the entities that moved or changed, and publishes them with the tick's record. Reading
/// the samples changes nothing in the simulation.
/// </summary>
public interface IMotionSource
{
    /// <summary>
    /// Adds the samples of this tick: every entity that is moving, and every one whose sample differs from the one it
    /// gave last.
    /// </summary>
    void CollectMotion(List<MotionSample> into);
}

/// <summary>
/// A system that announces what the presentation draws of its entities besides their motion (docs/remake/sim-boundary.md
/// §4.4, pattern 3): after every tick, with the motion samples (<see cref="AnnounceMarkedRenderInputs"/>), and once at the end
/// of the world's build and after the commands of a gap between two ticks (<see cref="AnnounceRenderInputs"/>), the world asks
/// every such system in tick order to emit a change event for each entity whose render inputs differ from those it announced
/// last. The presentation keeps the values with its own objects and reads nothing of the world. Announcing only reads the world:
/// what a system remembers of the last announcement is the presentation's bookkeeping (neither saved nor in the state hash), and
/// a world ticked without any announcement ends in the same state. The events reach the tick record's consumers, not the in-tick
/// handlers (<see cref="World.On{T}"/>): they state what the tick left, they are no moment of the game.
/// </summary>
[ModApi(Since = "0.3")]
public interface IRenderInputSource
{
    /// <summary>
    /// Emits the change event of every entity whose render inputs changed since they were announced last; an entity that never
    /// announced any announces what differs from its event's documented start values. Compares every entity: the world's build,
    /// a gap's commands and the map editor's edits call it.
    /// </summary>
    void AnnounceRenderInputs();

    /// <summary>
    /// The announcement after a tick: the same events as <see cref="AnnounceRenderInputs"/>, found by comparing only the entities
    /// that may have changed, so the work follows what the tick changed and not the size of the world. core.game's systems mark an
    /// entity where a source of its inputs is written and compare the marked ones, and every tick the few whose inputs follow
    /// something that moves on its own (a soldier's opponent, a ship a settler waits for). Without an implementation of its own a
    /// system compares every entity. With <see cref="World.CheckRenderInputMarks"/> on, a system that marks also compares the
    /// entities it did not walk and throws when one of them differs: a source written without its mark.
    /// </summary>
    void AnnounceMarkedRenderInputs() => AnnounceRenderInputs();
}
