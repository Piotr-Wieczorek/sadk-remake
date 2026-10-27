using Core.Game.Logic;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The ship-building sites (navy.md §3.3; <c>Constructor::UpdateShipConstruction</c> S 0065e770, <c>NNavy::Construction</c>, read
/// 2026-10-16): the builder's walk to the site, the ship it creates on the launch cell and hammers at (<see cref="ConstructShip"/>),
/// the links between ship, builder and site, and the end of the site.
/// </summary>
public sealed class Shipyards(NavySystem navy) : NavyPart(navy)
{
    readonly Dictionary<EntityId, ConstructShip> shipMovies = new();

    /// <summary>
    /// <c>NNavy::Construction::AddWork(amount)</c> S 005ba450: taken from the frame value while it is above 0, otherwise from the main
    /// value, clamped at 0; no carry from one phase into the other.
    /// </summary>
    public static void AddWork(Ship s, float amount)
    {
        if (s.RemainingFrame > 0f)
        {
            s.RemainingFrame -= amount;
            if (s.RemainingFrame < 0f) s.RemainingFrame = 0f;
        }
        else
        {
            s.RemainingMain -= amount;
            if (s.RemainingMain < 0f) s.RemainingMain = 0f;
        }
    }

    ConstructShip MovieOf(Constructor builder)
    {
        if (!shipMovies.TryGetValue(builder.Id, out var movie))
            shipMovies[builder.Id] = movie = new ConstructShip(builder, Navy, Village!, Transport!.Carry, HandlingTimes.From(Settlers!.Config));
        return movie;
    }

    /// <summary>
    /// The ship-building site's ship (<c>Construction +0x50</c> of the site): the ship whose site reference is the building.
    /// </summary>
    Ship? ShipOfSite(Building site)
    {
        var ships = Navy.Ships;
        for (int i = 0; i < ships.Count; i++)
            if (ships[i].Shipyard == site.Id) return ships[i];
        return null;
    }

    /// <summary>
    /// <c>Constructor::UpdateShipConstruction</c> S 0065e770: state 1 starts the walk to the site's flag (state 4; a failed start →
    /// home). State 4 finished on the site's flag cell: a site that already has a ship links the builder to it; otherwise the launch
    /// cell (<see cref="CoastQueries.FindShipPlacement"/> from the building cell within the type's working radius) gets a new
    /// unfinished ship linked to the builder and the site; then <see cref="ConstructShip"/> (state 0x1c,
    /// <see cref="SettlerStates.ConstructShip"/>). No launch cell: <c>!No Place for Ship found!</c> (kind 6, the type's name, at the
    /// building) and the site removed. State 0x1c finished: the builder unlinked from the ship; a finished ship unlinks the site and
    /// the site is removed. Every other end sends the builder home.
    /// </summary>
    public void UpdateShipConstruction(Constructor builder, Building site, GoToConstructionPlace walk)
    {
        var village = Village!;
        switch (builder.State)
        {
            case SettlerStates.Ready:
                if (builder.SetStateAndStartMovie(walk, SettlerStates.GoToWorkingPlace)) return;
                break;
            case SettlerStates.GoToWorkingPlace:
                if (!walk.Update()) return;
                if (builder.Cell == village.EntranceFlagCell(site))
                {
                    if (ShipOfSite(site) is { } existing)
                    {
                        LinkShipConstructor(existing, builder);
                        builder.SetStateAndStartMovie(MovieOf(builder), SettlerStates.ConstructShip);
                        return;
                    }
                    var (water, shore) = Navy.Coast.FindShipPlacement(site.Cell, site.Definition.Production.WorkingRadius, builder.Player);
                    if (Map.InMap(water))
                    {
                        var ship = Navy.CreateShipAtPlacement(builder.Player, water, shore);
                        LinkShipConstructor(ship, builder);
                        ship.Shipyard = site.Id;
                        builder.SetStateAndStartMovie(MovieOf(builder), SettlerStates.ConstructShip);
                        return;
                    }
                    World.Emit(new MessagePosted(builder.Player, "!No Place for Ship found!", NavySystem.ShipMessageType, site.Cell) { Args = new[] { site.Definition.Name } });
                    village.RemoveBuilding(site, true);
                }
                break;
            case SettlerStates.ConstructShip:
            {
                if (!MovieOf(builder).Update()) return;
                var ship = ShipById(builder.ConstructionShip);
                if (ship is not null)
                {
                    UnlinkShipConstructor(ship, builder);
                    if (ship.Finished)
                    {
                        ship.Shipyard = EntityId.None;
                        village.RemoveBuilding(site, true);
                    }
                }
                break;
            }
            default:
                return;
        }
        builder.StopAndSetState3();
    }

    // NavyLink_UnlinkShipConstructor S 0053c360: the ship construction's constructor reference (+8) and the builder's ship
    // reference (+0x120) cleared
    static void UnlinkShipConstructor(Ship s, Constructor builder)
    {
        s.Constructor = EntityId.None;
        builder.ConstructionShip = EntityId.None;
    }

    /// <summary>
    /// <see cref="ISettlerShips.UnlinkShipConstructor"/>: the builder's ship, when it still exists, loses its constructor
    /// reference; the builder's reference is cleared. The original (<c>NavyLink_UnlinkShipConstructor</c> S 0053c360) resolves the
    /// reference without a test, and the null test here guards an unreachable state ([deviation: crash] S 0053c360): [known] a ship's
    /// <c>NNavy::Construction::dtor</c> S 005ba590 unlinks its constructor (S 0053c360), so a builder's ship reference never
    /// outlives the ship (mirrored in the navy's ship destructor, <c>NavySystem.Ships.cs</c>).
    /// </summary>
    public void UnlinkShipConstructor(Constructor builder)
    {
        if (ShipById(builder.ConstructionShip) is { } s) UnlinkShipConstructor(s, builder);
        else builder.ConstructionShip = EntityId.None;
    }

    // NavyLink_LinkShipConstructor: the ship's constructor reference and the builder's ship reference (+0x120)
    static void LinkShipConstructor(Ship s, Constructor builder)
    {
        s.Constructor = builder.Id;
        builder.ConstructionShip = s.Id;
    }

    /// <summary>
    /// <c>NVillage::Construction::dtor</c> S 0055e8c0 for a site that still references a ship: the ship is erased
    /// (<see cref="NavySystem.EraseShip"/>), an unfinished one with it.
    /// </summary>
    public void ShipSiteRemoved(Building site)
    {
        if (ShipOfSite(site) is { } s) Navy.EraseShip(s.Id);
    }

    /// <inheritdoc cref="IVillageNavy.SiteShip"/>
    public (float RemainingMain, float RemainingFrame)? SiteShip(Building site) =>
        ShipOfSite(site) is { } s ? (s.RemainingMain, s.RemainingFrame) : null;

    /// <summary>
    /// The <c>ConstructShip</c> movie of <c>Constructor::Store</c>: its step, the hammering's strokes and work per stroke, the
    /// nervous walk's state.
    /// </summary>
    public void WriteShipMovie(Constructor builder, ChecksumWriter w)
    {
        var m = shipMovies.GetValueOrDefault(builder.Id);
        w.Int32(m?.CurrentStep ?? 0);
        w.Int32(m?.ShipConstruct.StrokesLeft ?? 0);
        w.Single(m?.ShipConstruct.WorkPerStroke ?? 0f);
        w.Int32(m?.BeNervous.State ?? 0);
    }

    /// <summary>
    /// The builder's ship movie when it has one (made at first use, <see cref="MovieOf"/>), for the builder's save record.
    /// </summary>
    internal ConstructShip? ExistingShipMovieOf(Constructor builder) => shipMovies.GetValueOrDefault(builder.Id);

    /// <summary>
    /// The builder's ship movie for a load (made as at first use; the settler system reads its record into it).
    /// </summary>
    internal ConstructShip ShipMovieForLoad(Constructor builder) => MovieOf(builder);
}
