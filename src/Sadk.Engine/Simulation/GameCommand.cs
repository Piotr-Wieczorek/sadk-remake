namespace Sadk.Engine.Simulation;

/// <summary>
/// A player's action as data (docs/remake/sim-boundary.md §7; the binding architecture §6): the only way into the
/// simulation. A command is a record whose constructor parameters are its fields, marked with
/// <see cref="GameCommandAttribute"/>; it is submitted, carried by the session's transport, and executed at a tick boundary
/// on every machine, where it is validated again against the state of that tick.
/// <code><![CDATA[
/// [GameCommand("core.game.defensefactor", Original = 0x20011)]
/// public sealed record SetDefenseFactor(float Factor) : IGameCommand
/// {
///     public CommandResult Validate(CommandContext ctx) =>
///         ctx.World.System<PlayerTable>().IsActive(ctx.Sender) ? CommandResult.Ok : CommandResult.Refused("player-inactive");
///     public void Execute(CommandContext ctx) => ctx.World.System<PlayerTable>()[ctx.Sender].Military.DefenseFactor = Factor;
/// }
/// ]]></code>
/// <para>
/// The sender is not a field: the session fills it in from the player that sent the command, so a peer cannot act in
/// another's name. <see cref="Validate"/> must not change state or draw random numbers; a refused command changes nothing,
/// and the result goes out as <see cref="CommandResolved"/> either way.
/// </para>
/// </summary>
[ModApi]
public interface IGameCommand
{
    /// <summary>
    /// The check at execution, against the state of this tick, the same on every machine; a sender-side check is only a
    /// convenience (game-commands.md §8). Accepts by default.
    /// </summary>
    CommandResult Validate(CommandContext ctx) => CommandResult.Ok;

    /// <summary>
    /// Changes the world; called only when <see cref="Validate"/> accepted.
    /// </summary>
    void Execute(CommandContext ctx);
}

/// <summary>
/// Marks a record as a game command (docs/remake/sim-boundary.md §7). The id is namespaced: a mod declares commands only
/// under its own id (<c>core.game.*</c> belongs to core.game, <c>engine.*</c> to the engine). <c>Original</c> is the original's
/// command id (game-commands.md §2.2, <c>0x20002</c>..<c>0x2002B</c>), the command's stable wire id; a command without one gets a
/// wire id from a hash of its id (docs/remake/mods.md §6.7). Every command travels in the remake's form whatever its id
/// (docs/remake/multiplayer.md §2 "One wire form"). <c>Version</c> is
/// written into command logs: a command may gain fields at its end, with default values, and stays readable.
/// <code><![CDATA[
/// [GameCommand("core.game.speed", Original = 0x20023)]
/// public sealed record SetGameSpeed(int Speed) : IGameCommand { ... }
/// ]]></code>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class GameCommandAttribute : Attribute
{
    public GameCommandAttribute(string id) => Id = id;

    public string Id { get; }

    /// <summary>
    /// The original's command id; 0 when the original has no such command.
    /// </summary>
    public int Original { get; set; }

    public int Version { get; set; } = 1;

    /// <summary>
    /// A command a watching seat may send (the remake's own: a match watched, no local human playing, sends no command as the
    /// player it shows, <c>SimHostOptions.Watching</c>): one that acts on the match rather than for a player, the game speed, a
    /// cinematic's end, the debug commands. Default false.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool Watcher { get; set; }
}

/// <summary>
/// What a command's validation and execution see: the world, the sender's player index (-1 for the session itself) and
/// the tick. Offline commands run between two ticks with the counter of the previous tick, network commands at the start
/// of the tick that closes a net tick (sim-boundary.md §4.1).
/// </summary>
[ModApi]
public sealed class CommandContext
{
    public CommandContext(World world, int sender)
    {
        World = world;
        Sender = sender;
    }

    public World World { get; }

    public int Sender { get; }

    public int Tick => World.Tick;

    public void Emit(SimEvent e) => World.Emit(e);
}

/// <summary>
/// A command's validation result: accepted, or refused with a reason (a short code the presentation can map to a text
/// key, <c>player-inactive</c>) and, where the refusal comes with a text of its own (a mod's check code with its text key,
/// as the sacrifice checks' layers name them), that text key (<see cref="Text"/>).
/// </summary>
[ModApi]
public readonly record struct CommandResult(bool Accepted, string? Reason)
{
    /// <summary>
    /// The text key that tells the player why the command was refused, as the interface shows it for the same check; null
    /// when the refusal has none beyond its <see cref="Reason"/>.
    /// </summary>
    [ModApi(Since = "0.4")]
    public string? Text { get; init; }

    public static CommandResult Ok => new(true, null);

    public static CommandResult Refused(string reason) => new(false, reason);

    /// <summary>
    /// A refusal with its text key (<see cref="Text"/>), null for none.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static CommandResult Refused(string reason, string? text) => new(false, reason) { Text = text };

    public override string ToString() => Accepted ? "accepted" : Text is null ? $"refused ({Reason})" : $"refused ({Reason}: {Text})";
}
