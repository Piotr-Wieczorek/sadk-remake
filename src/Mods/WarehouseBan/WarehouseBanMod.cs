using Core.Game;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace WarehouseBanMod;

/// <summary>
/// The presentation's read of the bans (<see cref="IWorldView.View{TView}"/>).
/// </summary>
public interface IBansView
{
    /// <summary>
    /// Whether the depot forbids the good.
    /// </summary>
    bool Forbids(EntityId depot, RegistryEntry good);
}

/// <summary>
/// The forbidden goods of the depots, saved and checksummed: a forbidden good's stock goes out, one unit at a time, to the
/// nearest depot that takes it; a depot whose flag for the good is switched on again (it pulls the good in) no longer forbids it.
/// </summary>
[SimSystem("warehouseban.bans", After = "core.game.transport")]
public sealed class Bans : GameSystem, ISaveSection, IBansView
{
    /// <summary>
    /// How often a depot sends a unit of a forbidden good out.
    /// </summary>
    public const int SendPeriod = 20;

    readonly SortedSet<(long Depot, int Good)> bans = new();

    public IReadOnlyCollection<(long Depot, int Good)> All => bans;

    public bool Forbids(Building depot, RegistryEntry good) => Forbids(depot.Id, good);

    public bool Forbids(EntityId depot, RegistryEntry good) => bans.Contains((depot.Value, good.Id));

    /// <summary>
    /// The depot forbids the good (its pull flag switched off), or allows it again.
    /// </summary>
    public void Forbid(Building depot, RegistryEntry good, bool on = true)
    {
        if (!on)
        {
            bans.Remove((depot.Id.Value, good.Id));
            return;
        }
        if (depot.PullsIn(good)) Village.ToggleGoodFlag(depot, good);
        bans.Add((depot.Id.Value, good.Id));
    }

    public override void Start(MatchSetup setup)
    {
        OnBuildingRemoved(e => bans.RemoveWhere(b => b.Depot == e.Id.Value));
        On<GoodFlagChanged>(e => { if (e.Enabled) bans.Remove((e.Id.Value, e.Good.Id)); });
    }

    public override void Update()
    {
        if (World.Tick % SendPeriod != 0) return;
        var transport = World.System<TransportSystem>();
        foreach (var (id, goodId) in bans.ToList())
        {
            if (World.Building(new EntityId(id)) is not { } depot || depot.Flag() is not { } flag) continue;
            var good = World.Registry!.GetById("good", goodId);
            // only toward another depot that takes it: the base choice would bring the unit straight back
            if (transport.NearestConnectedDepot(flag, 0, d => !Forbids(d, good)) is { } other && other != depot) depot.SendOut(good);
        }
    }

    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(bans.Count);
        foreach (var (d, g) in bans)
        {
            w.Int64(d);
            w.Int32(g);
        }
    }

    public void Save(SaveWriter w)
    {
        w.Int32(bans.Count);
        foreach (var (d, g) in bans)
        {
            w.Int64(d);
            w.Int32(g);
        }
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        bans.Clear();
        int n = r.Int32();
        for (int i = 0; i < n; i++) bans.Add((r.Int64(), r.Int32()));
    }
}

/// <summary>
/// The return depot of a free good: the nearest one that does not forbid it, nor refuses it in a mod below (core.game falls
/// back on the nearest of all when none takes it, so a good never stays without a destination).
/// </summary>
[SlotImplementation(TransportNames.ReturnDepot)]
public sealed class RefusingDepots(IReturnDepot below) : ReturnDepotChooser(below)
{
    protected override bool Accepts(in ReturnDepotContext choice, Building depot) =>
        !choice.Transport.World.System<Bans>().Forbids(depot, choice.Package.Good) && base.Accepts(choice, depot);
}

/// <summary>
/// The player forbids a good in one of his depots, or allows it again.
/// </summary>
[GameCommand("warehouseban.forbid")]
public sealed record Forbid(long Depot, int Good, bool On) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.World.Building(new EntityId(Depot)) is { Owner: var owner } && owner == ctx.Sender
            ? CommandResult.Ok : CommandResult.Refused("not a building of the player");

    public void Execute(CommandContext ctx) =>
        ctx.World.System<Bans>().Forbid(ctx.World.Building(new EntityId(Depot))!, ctx.World.Registry!.GetById("good", Good), On);
}
