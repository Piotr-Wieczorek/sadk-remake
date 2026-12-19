namespace Sadk.Engine.Simulation;

/// <summary>
/// What a command does (docs/remake/mods.md §14.4): its validation and its execution, looked up by the command's id in the
/// registry <see cref="CommandHandlers.Registry"/>, so a mod changes what another mod's or the base game's command does while
/// the command record stays data (its fields, its wire id, its place in replays and logs). The base handler of every command
/// is <see cref="CommandRecordHandler"/>: the record's own <see cref="IGameCommand.Validate"/> and
/// <see cref="IGameCommand.Execute"/>. A mod registers a handler under a command's id with
/// <c>[SlotImplementation("&lt;command id&gt;")]</c>; as every slot's implementation (<see cref="SlotImplementationAttribute"/>) its public constructor
/// decides whether it wraps the handler before it (it takes <see cref="ICommandHandler"/>) or replaces it (it takes nothing).
/// <see cref="CommandHandler{T}"/> is the friendly base for one command type.
/// </summary>
[ModApi]
[Slot(CommandHandlers.Registry, Pieces = true)]
public interface ICommandHandler
{
    /// <summary>
    /// Whether the command may run (it changes nothing).
    /// </summary>
    CommandResult Validate(IGameCommand command, CommandContext ctx);

    /// <summary>
    /// Runs the command (only after it was accepted).
    /// </summary>
    void Execute(IGameCommand command, CommandContext ctx);
}

/// <summary>
/// Registers a command handler (<see cref="ICommandHandler"/>) under the id of the command it handles (its
/// <see cref="GameCommandAttribute.Id"/>, core.game's <c>core.game.place</c>). A handler under an id no loaded mod declares a
/// command for is a load error.
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class CommandHandlerAttribute(string commandId) : NamedAttribute(commandId);

/// <summary>
/// The registry of the command handlers.
/// </summary>
[ModApi]
public static class CommandHandlers
{
    /// <summary>
    /// The named implementations' registry of <see cref="ICommandHandler"/>, keyed by command id.
    /// </summary>
    public const string Registry = "commandHandler";
}

/// <summary>
/// The base handler of every command: the record's own <see cref="IGameCommand.Validate"/> and
/// <see cref="IGameCommand.Execute"/>, what a world runs when no mod registers a handler for the command.
/// </summary>
[ModApi]
public sealed class CommandRecordHandler : ICommandHandler
{
    /// <summary>
    /// The one object every command without a mod's handler runs through.
    /// </summary>
    public static CommandRecordHandler Instance { get; } = new();

    public CommandResult Validate(IGameCommand command, CommandContext ctx) => command.Validate(ctx);

    public void Execute(IGameCommand command, CommandContext ctx) => command.Execute(ctx);
}

/// <summary>
/// A handler of one command type over the handler below it (the record's own, or a mod's before it), a
/// <see cref="Layer{TContract}"/>: override
/// <see cref="Validate(T, CommandContext)"/> to refuse more (or less), <see cref="Execute(T, CommandContext)"/> to do more or
/// other; what you do not override, and <c>base</c>, is the handler below.
/// <code><![CDATA[
/// [SlotImplementation("core.game.place")]
/// public sealed class NoCastlesInTheFirstMinute(ICommandHandler below) : CommandHandler<PlaceBuilding>(below)
/// {
///     public override CommandResult Validate(PlaceBuilding c, CommandContext ctx) =>
///         ctx.World.Tick < 600 && IsCastle(c) ? CommandResult.Refused("not yet") : base.Validate(c, ctx);
/// }
/// ]]></code>
/// </summary>
/// <typeparam name="T">the command type the handler is registered for</typeparam>
[ModApi]
public abstract class CommandHandler<T> : Layer<ICommandHandler>, ICommandHandler where T : class, IGameCommand
{
    /// <summary>
    /// A handler over <paramref name="below"/>, the one registered for the command before it (its
    /// <see cref="Layer{TContract}.Below"/>).
    /// </summary>
    protected CommandHandler(ICommandHandler below) : base(below) { }

    /// <summary>
    /// Whether the command may run; the handler below's answer by default.
    /// </summary>
    public virtual CommandResult Validate(T command, CommandContext ctx) => Below.Validate(command, ctx);

    /// <summary>
    /// Runs the command; the handler below by default.
    /// </summary>
    public virtual void Execute(T command, CommandContext ctx) => Below.Execute(command, ctx);

    CommandResult ICommandHandler.Validate(IGameCommand command, CommandContext ctx) =>
        command is T typed ? Validate(typed, ctx) : Below.Validate(command, ctx);

    void ICommandHandler.Execute(IGameCommand command, CommandContext ctx)
    {
        if (command is T typed) Execute(typed, ctx);
        else Below.Execute(command, ctx);
    }
}
