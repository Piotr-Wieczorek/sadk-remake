using Core.Game;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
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
/// The goods one depot forbids (the component <c>warehouseban.bans</c>, attached to the depot with its first ban and
/// detached with its last): saved, loaded and hashed by the world's component store, gone with the depot.
/// </summary>
[SlotImplementation(Name)]
public sealed class DepotBansType : IComponentType
{
    public const string Name = "warehouseban.bans";

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();

    public ComponentState Create(in ComponentContext component) => new DepotBans();
}

/// <summary>
/// One depot's forbidden goods, by their ids.
/// </summary>
public sealed class DepotBans : SavedComponentState
{
    /// <summary>
    /// The ids of the forbidden goods, ascending (the order the depot sends them out in, the same after a load).
    /// </summary>
    [Saved] public List<int> Goods { get; set; } = new();

    /// <summary>
    /// Whether the depot forbids the good of an id.
    /// </summary>
    public bool Contains(int good) => Goods.BinarySearch(good) >= 0;

    /// <summary>
    /// Forbids the good of an id; nothing when it is forbidden already.
    /// </summary>
    public void Add(int good)
    {
        int at = Goods.BinarySearch(good);
        if (at < 0) Goods.Insert(~at, good);
    }

    /// <summary>
    /// Allows the good of an id again.
    /// </summary>
    public void Remove(int good)
    {
        int at = Goods.BinarySearch(good);
        if (at >= 0) Goods.RemoveAt(at);
    }
}

/// <summary>
/// The forbidden goods of the depots (each depot's own in its component, <see cref="DepotBans"/>): a forbidden good's stock
/// goes out, one unit at a time, to the nearest depot that takes it; a depot whose flag for the good is switched on again (it
/// pulls the good in) no longer forbids it.
/// </summary>
[SimSystem("warehouseban.bans", After = "core.game.transport")]
public sealed class Bans : GameSystem, IBansView
{
    /// <summary>
    /// How often a depot sends a unit of a forbidden good out.
    /// </summary>
    public const int SendPeriod = 20;

    /// <summary>
    /// Every ban, by depot id and good id.
    /// </summary>
    public IReadOnlyCollection<(long Depot, int Good)> All
    {
        get
        {
            var all = new List<(long, int)>();
            foreach (var c in World.Components.All(DepotBansType.Name))
                foreach (int good in ((DepotBans)c.State).Goods) all.Add((c.Holder.Id, good));
            return all;
        }
    }

    public bool Forbids(Building depot, RegistryEntry good) => Forbids(depot.Id, good);

    public bool Forbids(EntityId depot, RegistryEntry good) =>
        World.Components.Get<DepotBans>(depot, DepotBansType.Name) is { } bans && bans.Contains(good.Id);

    /// <summary>
    /// The depot forbids the good (its pull flag switched off), or allows it again.
    /// </summary>
    public void Forbid(Building depot, RegistryEntry good, bool on = true)
    {
        if (!on)
        {
            Allow(depot.Id, good.Id);
            return;
        }
        if (depot.PullsIn(good)) Village.ToggleGoodFlag(depot, good);
        World.Components.Ensure<DepotBans>(depot.Id, DepotBansType.Name)?.Add(good.Id);
    }

    // the ban goes; a depot without bans has no component
    void Allow(EntityId depot, int good)
    {
        if (World.Components.Get<DepotBans>(depot, DepotBansType.Name) is not { } bans) return;
        bans.Remove(good);
        if (bans.Goods.Count == 0) World.Components.Detach(depot, DepotBansType.Name);
    }

    public override void Start(MatchSetup setup)
    {
        On<GoodFlagChanged>(e => { if (e.Enabled) Allow(e.Id, e.Good.Id); });
        // a depot that changes hands takes its components along (the store's rule); its bans were the old owner's choice
        On<BuildingAdded>(e => { if (e.Reason == AddReason.Transferred) World.Components.Detach(e.Id, DepotBansType.Name); });
    }

    public override void Update()
    {
        if (World.Tick % SendPeriod != 0) return;
        var transport = World.System<TransportSystem>();
        foreach (var (id, goodId) in All)
        {
            if (World.Building(new EntityId(id)) is not { } depot || depot.Flag() is not { } flag) continue;
            var good = World.Registry!.GetById("good", goodId);
            // only toward another depot that takes it: the base choice would bring the unit straight back
            if (transport.NearestConnectedDepot(flag, 0, d => !Forbids(d, good)) is { } other && other != depot) depot.SendOut(good);
        }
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

/// <summary>
/// The bans of a save made before 0.4, which one system kept for all depots (the section <c>warehouseban.bans</c>: the count,
/// then each ban's depot and good).
/// </summary>
public sealed class BansBefore04 : ISaveUpgrade
{
    public void Upgrade(SaveLoad load)
    {
        if (load.Former("warehouseban.bans") is not { } r) return;
        for (int n = r.Int32(); n > 0; n--)
        {
            var depot = new EntityId(r.Int64());
            int good = r.Int32();
            load.World.Components.Ensure<DepotBans>(depot, DepotBansType.Name)?.Add(good);
        }
    }
}
