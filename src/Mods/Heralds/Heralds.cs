using Core.Game;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Heralds;

/// <summary>
/// The herald's class: his good (<c>heralds.herald</c> in <c>defs/heralds.xml</c>) names it, so every herald the game makes,
/// or reads from a save, is a <see cref="Herald"/>.
/// </summary>
[SlotImplementation("heralds.herald")]
public sealed class HeraldClass : ISettlerClass
{
    public Settler Create(in SettlerInit init) => new Herald(init);
}

/// <summary>
/// A herald: from the building he was hired at he walks to the flag of each of his owner's finished buildings in turn (by
/// id), calls there for <see cref="CallTicks"/> ticks, and starts the next round after the last one. He counts his calls and
/// rounds; with no building left to call at he goes home. His state is his <c>[Saved]</c> members: saved with him, loaded
/// and in the checksum.
/// </summary>
public sealed class Herald(SettlerInit init) : NamedSettler(init)
{
    /// <summary>
    /// Walking to a building's flag.
    /// </summary>
    public static readonly ModState Walking = new("heralds.walking");

    /// <summary>
    /// Calling at a building.
    /// </summary>
    public static readonly ModState Calling = new("heralds.calling");

    /// <summary>
    /// How long a call lasts.
    /// </summary>
    public const int CallTicks = 30;

    /// <summary>
    /// The building he walks to or calls at.
    /// </summary>
    [Saved] public EntityId Target = EntityId.None;

    /// <summary>
    /// The calls he made.
    /// </summary>
    [Saved] public int Calls;

    /// <summary>
    /// The rounds he began over the owner's buildings.
    /// </summary>
    [Saved] public int Rounds;

    protected override void UpdateState(int state)
    {
        // the own states are numbered by their names (ModState), not constants: tested one after the other
        if (state == Walking && !IsWalking)
        {
            if (System.World.Building(Target)?.Flag() is { } flag && flag.Cell == Cell) Act(ActionKinds.Work, CallTicks, Calling);
            else WalkOn();
        }
        else if (state == Calling && !IsActing)
        {
            Calls++;
            WalkOn();
        }
        else if (state == SettlerStates.Ready) WalkOn();
    }

    // to the flag of the next of the owner's finished buildings after the target (by id), from the first one again after the
    // last; home when there is none or no walk there starts
    void WalkOn()
    {
        var mine = System.World.System<VillageSystem>().Buildings
            .Where(b => b.Owner == Owner && b.Finished && b.Flag() is not null).OrderBy(b => b.Id.Value).ToList();
        var next = mine.FirstOrDefault(b => b.Id.Value > Target.Value);
        if (next is null)
        {
            next = mine.FirstOrDefault();
            Rounds++;
        }
        if (next is null)
        {
            GoHome();
            return;
        }
        Target = next.Id;
        if (!WalkTo(next.Flag()!.Cell, Walking)) GoHome();
    }
}

/// <summary>
/// Hires a herald at a finished building of the sender's: he leaves it and starts his round.
/// </summary>
[GameCommand("heralds.hire")]
public sealed record Hire(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.World.Building(new EntityId(Building)) is not { } b ? CommandResult.Refused("no-building")
        : b.Owner != ctx.Sender ? CommandResult.Refused("not-own")
        : !b.Finished ? CommandResult.Refused("unfinished")
        : CommandResult.Ok;

    public void Execute(CommandContext ctx)
    {
        var b = ctx.World.Building(new EntityId(Building))!;
        if (b.SpawnSettler(ctx.World.Registry!.Get("good", "heralds.herald")) is { } herald)
            ctx.World.System<Guild>().Hired[ctx.Sender] = ctx.World.System<Guild>().Hired.GetValueOrDefault(ctx.Sender) + 1;
    }
}

/// <summary>
/// The heralds' guild: how many heralds each player hired and how many went away (home, dead or removed).
/// </summary>
[SimSystem("heralds.guild", After = "core.game.settlers")]
public sealed class Guild : GameSystem
{
    [Saved] public Dictionary<int, int> Hired = new();
    [Saved] public int Gone;

    public override void Start(MatchSetup setup) =>
        OnSettlerRemoved(e => { if (e.Type?.Key == "heralds.herald") Gone++; });
}

/// <summary>
/// The heralds of a save made before 0.4, where a mod's states were numbered from 0x100 on instead of by their names.
/// </summary>
public sealed class HeraldsBefore04 : ISaveUpgrade
{
    const int Walking = 0x100, Calling = 0x101;

    public void Upgrade(SaveLoad load)
    {
        foreach (var herald in load.World.System<SettlerSystem>().All.OfType<Herald>())
            if (herald.State == Walking) herald.State = Herald.Walking;
            else if (herald.State == Calling) herald.State = Herald.Calling;
    }
}
