using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Statistics;
using Core.Game.Transport.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The hand-over at a flag (streets-transport.md §3.8, §3.9): the admission test with its tickets, the exchange, the drop and
/// the pick-up, the package choice of a street carrier, and goods put onto a flag by the village.
/// </summary>
public sealed partial class TransportSystem
{
    /// <summary>
    /// The text key of the full-flag message (S 0064dae0).
    /// </summary>
    public static string FlagBlockedMessage => "!flag blocked";

    /// <summary>
    /// The message type of <see cref="FlagBlockedMessage"/> (S 0064dae0).
    /// </summary>
    public static int FlagBlockedMessageType => 3;

    PackageChoice<Flag, Package>? choice;
    CarryWorld? carry;

    PackageChoice<Flag, Package> Choice => choice ??= new PackageChoice<Flag, Package>(
        f => f.Stacks,
        (p, f) => p.HasTarget && p.HasNextWaypoint && !p.Carrier.IsValid && p.NextWaypoint == f.Cell,
        (f, good) => RankOf(f.Owner, good));

    /// <summary>
    /// The carrying side of the settler movies (<see cref="ICarryWorld"/>): the pick-up and drop of <c>Pickup</c>, <c>Drop</c>
    /// and <c>PutDownPackage</c>, and the flag test of every "can the flag take my package" (workers included).
    /// </summary>
    public ICarryWorld Carry => carry ??= new CarryWorld(this);

    Package? PackageOf(Settler s) => PackageById(s.Package);

    Flag? OwnFlagAt(Settler s, MapPos cell) => Net.FindFlagAt(s.Player, cell);

    /// <summary>
    /// <c>Transport_CarrierTryPlacePackageOnFlag(settler, flag)</c> S 0064dae0: may the settler walk on and put his package
    /// down here. In order:
    /// <list type="number">
    /// <item>A carrier with an exchange reservation: true when the swap is still allowed (<see cref="CanSwap"/>); else the
    /// reservation is dropped.</item>
    /// <item>With a next waypoint: true when the package has a building target, its next waypoint is its target flag and that
    /// is this flag (it will be carried into the building); for a carrier, true when an exchange partner is found at this end
    /// of his street (<c>FindSwapPackageAtStreetEnd</c> S 0064d750), which is reserved.</item>
    /// <item>The flag cannot take it (<see cref="FlagStacks{TPackage}.CannotTakePackage"/>): blocked count +1, ticket
    /// <c>+= 19 − rank</c>, every 180th time (the package's own count, so per package) the message <c>"!flag blocked"</c>
    /// (type 3, an empty argument) to the owner at the flag's cell, posted or refreshed
    /// (<c>PlayerMessages_SendOrRefreshToPlayer</c> S 005c0270: a pending one on the flag's cell only gets its 600 again, so a
    /// jammed flag keeps one row); false.</item>
    /// <item>Not registered on a flag: a higher ticket than the flag's announces itself (false), another one waits (false),
    /// the announced one is attached now.</item>
    /// <item>True.</item>
    /// </list>
    /// </summary>
    public bool TryPlacePackageOnFlag(Settler settler, Flag? flag)
    {
        if (PackageOf(settler) is not { } p || flag is null) return false;
        if (settler is Carrier c && PackageById(c.ReservedPackage) is { } partner)
        {
            if (CanSwap(p, partner, flag)) return true;
            UnlinkReserved(c);
        }
        if (p.HasNextWaypoint)
        {
            if (p.TargetBuilding is not null && IsNextWaypointTargetFlag(p) && p.NextWaypoint == flag.Cell) return true;
            if (settler is Carrier carrier && FindSwapPackageAtStreetEnd(carrier, flag) is { } swap)
            {
                LinkReserved(swap, carrier);
                return true;
            }
        }
        var stacks = flag.Stacks;
        if (stacks.CannotTakePackage(p))
        {
            // AddFlagFullWaitTick S 006513b0
            p.BlockedCount++;
            p.Ticket += FlagStacks<Package>.TicketBase - RankOf(p.Owner, p.Good);
            // PlayerMessages_SendOrRefreshToPlayer S 005c0270 (empty argument): a listed "!flag blocked" on the flag's cell is
            // refreshed, not listed again
            if (p.BlockedCount % FlagStacks<Package>.BlockedMessagePeriod == 0)
                World.Emit(new MessagePosted(p.Owner, FlagBlockedMessage, FlagBlockedMessageType, flag.Cell) { Args = new[] { "" }, Refresh = true });
            return false;
        }
        if (p.FlagRef is null)
        {
            if (stacks.LastServedTicket < p.Ticket)
            {
                stacks.LastServedTicket = p.Ticket;
                return false;
            }
            if (p.Ticket != stacks.LastServedTicket) return false;
            AttachToFlag(p, flag);
        }
        return true;
    }

    /// <summary>
    /// <c>NTransport::System::CanSwapPackagesAtFlag(carried, partner, flag)</c> S 0064d120
    /// (<see cref="FlagStacks{TPackage}.CanSwap"/>).
    /// </summary>
    public static bool CanSwap(Package carried, Package partner, Flag flag) => flag.Stacks.CanSwap(carried, partner);

    /// <summary>
    /// <c>FindSwapPackageAtStreetEnd(carrier, flag)</c> S 0064d750: the best exchange partner on <paramref name="flag"/> that
    /// goes to the other end of the carrier's street.
    /// </summary>
    Package? FindSwapPackageAtStreetEnd(Carrier c, Flag flag)
    {
        if (Net.FindStreet(c.Street) is not { Start: { } a, End: { } b } || PackageOf(c) is not { } carried) return null;
        var other = ReferenceEquals(flag, a) ? b : a;
        return Choice.FindBestSwapPackageOnFlag(flag, other, carried);
    }

    /// <summary>
    /// <c>NTransport::System::ShouldKeepWalkingToFlag(carrier, flag)</c> S 0064d1a0: with a reservation, whether the swap is
    /// allowed; else true for a building target whose final flag this is, or for a package already registered on a flag.
    /// </summary>
    public bool ShouldKeepWalkingToFlag(Carrier c, Flag flag)
    {
        if (PackageOf(c) is not { } p) return false;
        if (PackageById(c.ReservedPackage) is { } partner) return CanSwap(p, partner, flag);
        if (p.TargetBuilding is not null && IsNextWaypointTargetFlag(p) && p.NextWaypoint == flag.Cell) return true;
        return p.FlagRef is not null;
    }

    /// <summary>
    /// <c>NTransport::System::CarrierChoosePackageOnStreet(carrier)</c> S 0064d8d0 (<see cref="PackageChoice{TFlag, TPackage}.ChooseOnStreet"/>).
    /// </summary>
    public Package? ChoosePackageOnStreet(Carrier c)
    {
        if (Net.FindStreet(c.Street) is not { Start: { } a, End: { } b }) return null;
        var on = OwnFlagAt(c, c.Cell);
        return Choice.ChooseOnStreet(a, b, on);
    }

    /// <summary>
    /// <c>NTransport::System::CarrierBeginDropAtFlag(settler)</c> S 0064d410, from <c>Drop::Start</c>: a carrier's reservation
    /// is checked again (dropped when the swap is no longer allowed or the partner lies on another flag); a package not yet
    /// registered on a flag is attached when the settler is a carrier without a reservation, the package is not at its final
    /// destination and the flag can take it; one registered on another flag moves to this one.
    /// </summary>
    public void BeginDropAtFlag(Settler s)
    {
        if (PackageOf(s) is not { } p) return;
        var flag = OwnFlagAt(s, s.Cell);
        if (s is Carrier c && PackageById(c.ReservedPackage) is { } partner && flag is not null)
        {
            if (CanSwap(p, partner, flag))
            {
                if (!ReferenceEquals(partner.FlagRef, flag))
                {
                    UnlinkReserved(c);
                    if (p.FlagRef is null || ReferenceEquals(p.FlagRef, flag)) return;
                    MoveToFlag(p, flag);
                    return;
                }
            }
            else UnlinkReserved(c);
        }
        if (flag is null) return;
        if (p.FlagRef is null)
        {
            if (s is Carrier { ReservedPackage.IsValid: false } && (p.TargetBuilding is null || !IsNextWaypointTargetFlag(p))
                && !flag.Stacks.CannotTakePackage(p))
                AttachToFlag(p, flag);
        }
        else if (!ReferenceEquals(p.FlagRef, flag)) MoveToFlag(p, flag);
    }

    void MoveToFlag(Package p, Flag flag)
    {
        DetachFromFlag(p, p.FlagRef!);
        AttachToFlag(p, flag);
    }

    /// <summary>
    /// <c>NTransport::System::PutDownCarriedPackage(settler)</c> S 0064d590, the drop's hand-over: a carrier with a live
    /// reservation takes the partner off the flag he stands on (<see cref="DetachFromFlag"/> with that flag, even when the
    /// partner lies elsewhere; else the reservation is dropped, and a flag that cannot accept the package
    /// keeps it in his hands); the package leaves his hands and the partner, if any, becomes the carried package. On a flag
    /// (a builder only with his site set) the package is attached if it is not yet, registered as a free package when it has
    /// no target, and placed (<see cref="OnPlacedOnFlag"/>); with no flag it is destroyed.
    /// </summary>
    public void PutDownCarriedPackage(Settler s)
    {
        if (PackageOf(s) is not { } p) return;
        var flag = OwnFlagAt(s, s.Cell);
        if (s is Carrier c)
        {
            bool swapped = false;
            if (PackageById(c.ReservedPackage) is { } partner)
            {
                if (flag is not null && CanSwap(p, partner, flag))
                {
                    // TransportLink_DetachPackageFromFlag(partner, the carrier's flag), whichever flag the partner lies on: the
                    // flag's ticket −1, the partner's ticket and blocked count 0, its flag reference cleared
                    DetachFromFlag(partner, flag);
                    swapped = true;
                }
                else UnlinkReserved(c);
            }
            if (!swapped && flag is not null && flag.Stacks.CannotAcceptPackage(p)) return;
        }
        UnlinkCarried(p, s);
        if (s is Carrier carrier && PackageById(carrier.ReservedPackage) is { } next)
        {
            UnlinkReserved(carrier);
            LinkCarried(next, carrier);
            next.PlacedOnFlag = false;
        }
        if (flag is not null && (s is not Constructor builder || builder.Site.IsValid))
        {
            if (p.FlagRef is null) AttachToFlag(p, flag);
            if (!p.HasTargetReference && !IsFree(p)) AddFreePackage(p);
            OnPlacedOnFlag(p);
            return;
        }
        RemovePackage(p);
    }

    /// <summary>
    /// <c>Transport_PickupPackageFromFlag(settler)</c> S 0064cd10: the claimed package detached from the owner's flag on the
    /// settler's cell, <c>placedOnFlag = 0</c>.
    /// </summary>
    public void PickupPackageFromFlag(Settler s)
    {
        if (PackageOf(s) is not { } p) return;
        if (OwnFlagAt(s, s.Cell) is { } flag && ReferenceEquals(p.FlagRef, flag)) DetachFromFlag(p, flag);
        p.PlacedOnFlag = false;
        p.RefreshCell();
    }

    /// <summary>
    /// <c>NTransport::System::CreateCarriedPackage(settler, good)</c> S 0064cce0: a new package of the good in the settler's
    /// hands (a worker's product, the ship-building movie).
    /// </summary>
    public Package CreateCarriedPackage(Settler s, RegistryEntry good)
    {
        var p = CreatePackage(s.Player, good, s.Cell, s.FinePos);
        LinkCarried(p, s);
        p.RefreshCell();
        return p;
    }

    /// <summary>
    /// One unit of a good as a new package on the flag: created, attached, registered as a free package and placed
    /// (<c>CreatePackageAt</c> S 0064cd90 for an aborted construction; one pass of <c>SpillGoodsOntoFlag</c> S 0064d9d0). The
    /// caller tests <see cref="FlagStacks{TPackage}.IsFullForGood"/> first.
    /// </summary>
    public Package PutPackageOnFlag(Flag flag, RegistryEntry good)
    {
        var p = CreatePackage(flag.Owner, good, flag.Cell, flag.FinePos);
        AttachToFlag(p, flag);
        AddFreePackage(p);
        OnPlacedOnFlag(p);
        return p;
    }

    /// <summary>
    /// <c>SpillGoodsOntoFlag(flag, goods)</c> S 0064d9d0: round-robin over the goods in ascending good id, one package per good
    /// per pass, until the first good for which the flag is full; what is left stays in <paramref name="goods"/>.
    /// </summary>
    public void SpillGoodsOntoFlag(Flag flag, SortedDictionary<int, (RegistryEntry Good, int Count)> goods)
    {
        while (goods.Count > 0)
            foreach (var id in goods.Keys.ToArray())
            {
                var (good, count) = goods[id];
                if (flag.Stacks.IsFullForGood(good)) return;
                PutPackageOnFlag(flag, good);
                if (count <= 1) goods.Remove(id);
                else goods[id] = (good, count - 1);
            }
    }

    /// <summary>
    /// The end of <c>PutDownPackage</c>'s drop (S 0077a8e0, streets-transport.md §3.9 "Extra units of a worker's product"): for
    /// a worker holding nothing whose workplace type works in mode 1, 2, 3 or 7 (mining, farming, fishing, hunting), the
    /// workplace's product slot 0 as <c>GetEntryWithModifiers</c> S 00661c50 gives it (the rule <c>production.productAmount</c>,
    /// <see cref="VillageSystem.ProductAmount"/>, with the owner's sacrifice flag 12, <see cref="IVillageSacrifices.CornDoublingFlag"/>);
    /// with the owner's flag on his cell, <c>count − 1</c>
    /// more packages of the good are made in his hands one after another, each put down when the flag test passes on the first
    /// or the second try, else discarded. Before the flag is looked for, the whole count goes to the worker's owner's
    /// statistics (<c>Statistics::AddGoodAmount</c>).
    /// </summary>
    // the match's rule production.productAmount (docs/remake/mods.md §14), taken once
    IProductAmountRule? productAmount;

    public void OnPutDownFinished(Settler s)
    {
        if (s is not Worker w || w.Package.IsValid) return;
        if (Village.BuildingById(w.WorkplaceBuilding) is not { } b) return;
        if (b.Definition.Production.WorkingMode is not (BuildingWorkingMode.Mining or BuildingWorkingMode.Farming
            or BuildingWorkingMode.Fishing or BuildingWorkingMode.Hunting)) return;
        if (Core.Game.Village.Kernels.ProductionRules.ProductOutput(b.Definition, 0, b.Owner,
            World.Systems.OfType<IVillageSacrifices>().FirstOrDefault()?.CornDoublingFlag(b.Owner) ?? 0,
            productAmount ??= World.Rules.Get<IProductAmountRule>()) is not { } output) return;
        if (World.TryGetSystem<StatisticsSystem>(out var statistics)) statistics.AddGoodAmount(w.Owner, output.Good, output.Amount);
        if (OwnFlagAt(w, w.Cell) is not { } flag) return;
        for (int i = 1; i < output.Amount; i++)
        {
            var p = CreateCarriedPackage(w, output.Good);
            if (TryPlacePackageOnFlag(w, flag) || TryPlacePackageOnFlag(w, flag)) PutDownCarriedPackage(w);
            else DiscardPackage(p);
        }
    }

    /// <summary>
    /// <c>FindFlagNearPos</c> S 00664c50: the owner's flag on the cell one step in direction 1, else on that cell's neighbours
    /// in directions 0, 1, 2.
    /// </summary>
    Flag? FindFlagNearPos(Settler s)
    {
        var front = HexGrid.Step(s.Cell, 1);
        if (OwnFlagAt(s, front) is { } f) return f;
        for (int d = 0; d < 3; d++)
            if (OwnFlagAt(s, HexGrid.Step(front, d)) is { } g) return g;
        return null;
    }

    // the kernel movies' view of the carrying side
    sealed class CarryWorld(TransportSystem t) : ICarryWorld
    {
        static Settler S(SettlerCore s) => (Settler)s;

        public long OwnFlagAt(SettlerCore settler, GridCell cell) => t.Net.FindFlagAt(settler.Player, MapGrid.Of(cell))?.Id.Value ?? -1;

        public bool HoldsPackage(SettlerCore settler) => S(settler).Package.IsValid;

        public void CreateCarriedPackage(SettlerCore settler, int good)
        {
            if (t.World.Registry?.EntriesById(Sadk.Engine.Content.BaseKinds.Good).FirstOrDefault(e => e.Id == good) is { } entry)
                t.CreateCarriedPackage(S(settler), entry);
        }

        public void PickupPackageFromFlag(SettlerCore settler) => t.PickupPackageFromFlag(S(settler));

        public void BeginDropAtFlag(SettlerCore settler) => t.BeginDropAtFlag(S(settler));

        public void PutDownCarriedPackage(SettlerCore settler) => t.PutDownCarriedPackage(S(settler));

        public bool TryPlacePackageOnFlag(SettlerCore settler, long flag) => t.TryPlacePackageOnFlag(S(settler), t.Net.FlagById(new EntityId(flag)));

        public void OnPutDownFinished(SettlerCore settler) => t.OnPutDownFinished(S(settler));
    }
}
