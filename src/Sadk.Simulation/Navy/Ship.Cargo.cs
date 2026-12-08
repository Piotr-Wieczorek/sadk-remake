using Core.Game.Settlers;
using Sadk.Engine;

namespace Core.Game.Navy;

/// <summary>
/// The ship's cargo, route and service operations as mods write them (the SDK guide's "Friendly forms"): each calls the
/// operation of the navy's part it names (<see cref="ShipCargo"/>, <see cref="SeaRoutes"/>, <see cref="NavySystem"/>) and adds
/// nothing.
/// </summary>
public sealed partial class Ship
{
    /// <summary>
    /// <see cref="ShipCargo.IsEmpty"/>: no package and no settler aboard.
    /// </summary>
    [ModApi]
    public bool IsEmpty() => OwnNavy.Cargo.IsEmpty(this);

    /// <summary>
    /// <see cref="ShipCargo.IsFull"/>: the packages aboard reached the stock limit.
    /// </summary>
    [ModApi]
    public bool IsFull() => OwnNavy.Cargo.IsFull(this);

    /// <summary>
    /// <see cref="ShipCargo.LinkCargoSettler"/>: the settler joins the ship's passengers (not yet aboard).
    /// </summary>
    [ModApi]
    public void LinkPassenger(Settler settler) => ShipCargo.LinkCargoSettler(this, settler);

    /// <summary>
    /// <see cref="ShipCargo.UnlinkCargoSettler"/>: the settler leaves the ship's passengers (where it stands).
    /// </summary>
    [ModApi]
    public void UnlinkPassenger(Settler settler) => ShipCargo.UnlinkCargoSettler(this, settler);

    /// <summary>
    /// <see cref="ShipCargo.EnterShip"/>: a settler already linked to the ship goes aboard, leaving the flag it waits at with
    /// <paramref name="unlinkFromFlag"/>.
    /// </summary>
    [ModApi]
    public void Board(Settler settler, bool unlinkFromFlag = true) => OwnNavy.Cargo.EnterShip(settler, unlinkFromFlag);

    /// <summary>
    /// <see cref="ShipCargo.AssignWaitingSettlers"/>: the settlers waiting at its harbour's flag for the other end become its
    /// passengers.
    /// </summary>
    [ModApi]
    public void AssignWaitingPassengers() => OwnNavy.Cargo.AssignWaitingSettlers(this);

    /// <summary>
    /// <see cref="ShipCargo.UnassignPendingSettlers"/>: its passengers not yet aboard are let go.
    /// </summary>
    [ModApi]
    public void UnassignPendingPassengers() => OwnNavy.Cargo.UnassignPendingSettlers(this);

    /// <summary>
    /// <see cref="ShipCargo.LoadAtHarbour"/>: one loading step at its harbour; false when nothing was to be done.
    /// </summary>
    [ModApi]
    public bool LoadAtHarbour() => OwnNavy.Cargo.LoadAtHarbour(this);

    /// <summary>
    /// <see cref="ShipCargo.UnloadStep"/>: one unloading step at its harbour; false when nothing is left to unload.
    /// </summary>
    [ModApi]
    public bool UnloadStep() => OwnNavy.Cargo.UnloadStep(this);

    /// <summary>
    /// <see cref="ShipCargo.UnloadOnePackage"/>: one package for its harbour handed to the harbour's flag.
    /// </summary>
    [ModApi]
    public bool UnloadOnePackage(bool throttled) => OwnNavy.Cargo.UnloadOnePackage(this, throttled);

    /// <summary>
    /// <see cref="ShipCargo.DisembarkOneSettler(Ship, out Settler?)"/>: the first settler aboard put ashore, every fifth tick of
    /// the ship; <paramref name="left"/> is the settler that left.
    /// </summary>
    [ModApi]
    public bool DisembarkOne(out Settler? left) => OwnNavy.Cargo.DisembarkOneSettler(this, out left);

    /// <summary>
    /// <see cref="ShipCargo.DisembarkAt"/>: the settler put ashore at the ship's harbour cell (or the nearest walkable cell beside
    /// the ship without a harbour); unlink it first (<see cref="UnlinkPassenger"/>).
    /// </summary>
    [ModApi]
    public void Disembark(Settler settler) => OwnNavy.Cargo.DisembarkAt(settler, this);

    /// <summary>
    /// <see cref="SeaRoutes.LinkMovementRoute"/>: the ship serves the route (its movement's route, the route's ship list, the sea
    /// street).
    /// </summary>
    [ModApi]
    public void LinkRoute(ShipRoute route) => OwnNavy.SeaRoutes.LinkMovementRoute(this, route);

    /// <summary>
    /// <see cref="SeaRoutes.UnlinkMovementRoute"/>: the ship no longer serves the route; its state stays (see
    /// <see cref="TakeOffRoute"/>).
    /// </summary>
    [ModApi]
    public void UnlinkRoute(ShipRoute route) => OwnNavy.SeaRoutes.UnlinkMovementRoute(this, route);

    /// <summary>
    /// <see cref="NavySystem.LeaveService"/>: its pending passengers let go, its expedition or mission ended, state 0.
    /// </summary>
    [ModApi]
    public void LeaveService() => OwnNavy.LeaveService(this);
}
