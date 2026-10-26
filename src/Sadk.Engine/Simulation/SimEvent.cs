namespace Sadk.Engine.Simulation;

/// <summary>
/// Something the simulation tells the presentation (docs/remake/sim-boundary.md §5): an open base record, so a mod's
/// systems emit event types of their own and the presentation maps event types to handlers. Events are output only:
/// they are appended in emission order (the commands of a tick first, then the systems in their order), published with
/// their tick after it ran, and never read by the simulation; nothing about them enters the checksum or the save, and
/// whether anyone listens changes nothing. An event carries what its consumer needs at emission time, since the object it
/// describes may be gone when the event is consumed.
/// </summary>
[ModApi]
public abstract record SimEvent;

/// <summary>
/// A command ran (sim-boundary.md §7): accepted, or refused by its validation at execution, with the reason. The local
/// feedback the original gives by direct calls from its executors (closing the street placement mode, refusing a
/// waypoint) comes from this event; the presentation decides whether <c>Sender</c> is its own player.
/// </summary>
/// <param name="Sender">the player index of the sender; -1 for the session itself</param>
/// <param name="Command">the command's id (<c>core.game.speed</c>)</param>
/// <param name="Result">accepted, or refused with a reason</param>
[ModApi]
public sealed record CommandResolved(int Sender, string Command, CommandResult Result) : SimEvent;

/// <summary>
/// The game speed was set (sim-boundary.md §5.1, session group): the presentation's time scale follows it.
/// </summary>
[ModApi]
public sealed record SpeedChanged(int Speed) : SimEvent;

/// <summary>
/// The number of base logic ticks per net tick was set (the original's session event 0x3000D, logic-core.md §3.2).
/// </summary>
[ModApi]
public sealed record NetTickLengthChanged(int Length) : SimEvent;
