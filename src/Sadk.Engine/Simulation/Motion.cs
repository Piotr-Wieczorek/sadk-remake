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
