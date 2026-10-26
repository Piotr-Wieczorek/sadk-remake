using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// <c>NMovie::ShipConstruct</c> (<c>Start</c> S 0077fa30, <c>Update</c> S 0077f9c0; read 2026-10-16; navy.md §3.3 step d): the hammering
/// at the hull. <c>Start</c>: <c>strokes = trunc(constructTime)</c> of the ship configuration, <c>workPerStroke = 1 / (n ·
/// constructTime)</c> with <c>n</c> the total count of the site type's frame list while the ship's frame work is not done
/// (<c>1 − remaining &lt; 1</c>), else of its main list. <c>Update</c>, every tick: while strokes are left the hammer animation (kind 4
/// for <c>constructTime</c>) restarts when it ran out, one stroke and one portion of work; at none left one more portion, finished.
/// </summary>
public sealed partial class ShipConstruct(Constructor owner, NavySystem navy) : Movie(owner)
{
    /// <summary>
    /// +0x08.
    /// </summary>
    public int StrokesLeft { get; private set; }

    /// <summary>
    /// +0x0c, float32.
    /// </summary>
    public float WorkPerStroke { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        float constructTime = navy.Config.ConstructTime;
        StrokesLeft = (int)constructTime;
        if (navy.ShipById(owner.ConstructionShip) is not { } ship || navy.Village?.ById(owner.Site) is not { } site) return true;
        var type = site.Definition.Construction;
        int n = 1f - ship.RemainingFrame < 1f ? GoodLists.TotalUnits(type.FrameCost) : GoodLists.TotalUnits(type.Cost);
        WorkPerStroke = 1f / (n * constructTime);
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        var ship = navy.ShipById(owner.ConstructionShip);
        if (StrokesLeft > 0)
        {
            if (Owner.Timer.RanOut) Owner.Timer.Start(ActionKinds.Work, navy.Config.ConstructTime);
            StrokesLeft--;
            if (ship is not null) NavySystem.AddWork(ship, WorkPerStroke);
            return false;
        }
        if (ship is not null) NavySystem.AddWork(ship, WorkPerStroke);
        return true;
    }
}

/// <summary>
/// <c>NMovie::ConstructShip</c> (<c>Start</c> S 0077d5d0 shared with <c>ConstructBuilding</c>: step 7 only; <c>Update</c> S 0077d6c0,
/// read 2026-10-16; navy.md §3.3 step 4): step 7, the decision: a paused site finishes the movie; an empty site stock →
/// <see cref="BeNervous"/> (0x0d); else one unit of the first good of <c>frameCost ++ cost</c> taken from the site stock, made a
/// package in the builder's hands and carried to the hull's build cell (step 2). Step 2 done → the drop (0x13: the package is put
/// down where no flag is, so it goes). 0x13 done → <see cref="ShipConstruct"/> (10). 10 done → back to the site's flag cell (0x18).
/// 0x18 done: work left → step 7 next tick; none → the owner's <c>!Ship constructed</c> (kind 6, the ship's name key, at the
/// ship's cell), finished. 0x0d done → the decision in the same update.
/// </summary>
public sealed partial class ConstructShip : MoviePackage
{
    readonly Constructor builder;
    readonly NavySystem navy;
    readonly MoveToPosition moveToPosition;
    readonly Drop drop;

    internal ConstructShip(Constructor builder, NavySystem navy, VillageSystem village, ICarryWorld carry, HandlingTimes times) : base(builder)
    {
        this.builder = builder;
        this.navy = navy;
        moveToPosition = new MoveToPosition(builder);
        drop = new Drop(builder, carry, times);
        ShipConstruct = new ShipConstruct(builder, navy);
        BeNervous = new BeNervous(builder, village);
    }

    /// <summary>
    /// +0x4c: the hammering (step 10).
    /// </summary>
    public ShipConstruct ShipConstruct { get; }

    /// <summary>
    /// +0x0c: the idle walk without material (step 0x0d).
    /// </summary>
    public BeNervous BeNervous { get; }

    /// <inheritdoc/>
    public override bool Start()
    {
        CurrentStep = MovieSteps.Search;
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        var site = navy.Village?.ById(builder.Site);
        var ship = navy.ShipById(builder.ConstructionShip);
        switch (CurrentStep)
        {
            case MovieSteps.WalkToWorkingPlace:
                if (moveToPosition.Update()) StartStep(drop, MovieSteps.Drop);
                return false;
            case MovieSteps.Drop:
                if (drop.Update()) StartStep(ShipConstruct, MovieSteps.Work);
                return false;
            case MovieSteps.Work:
                if (ShipConstruct.Update() && site is not null)
                    StartStep(moveToPosition, MovieSteps.PackageSpecific, MapGrid.Of(navy.Village!.EntranceFlagCell(site)));
                return false;
            case MovieSteps.PackageSpecific:
                if (!moveToPosition.Update()) return false;
                if (ship is not null && HasRemainingWork(ship))
                {
                    CurrentStep = MovieSteps.Search;
                    return false;
                }
                if (ship is not null)
                    navy.World.Emit(new MessagePosted(builder.Player, "!Ship constructed", 6, ship.Cell) { Args = new[] { navy.ShipNameKey(ship) } });
                return true;
            case MovieSteps.BeNervous:
                if (!BeNervous.Update()) return false;
                CurrentStep = MovieSteps.Search;
                break;
            case MovieSteps.Search:
                break;
            default:
                return false;
        }
        if (site is null) return true;
        var stock = site.EffectiveConstruction;
        if (stock.Paused) return true;
        if (stock.Stock.EntryCount == 0)
        {
            StartStep(BeNervous, MovieSteps.BeNervous);
            return false;
        }
        var type = site.Definition.Construction;
        // GoodAmountList_AddList S 00552bb0: the first good of frameCost ++ cost is the first of frameCost, else of cost
        var first = type.FrameCost.Count > 0 ? type.FrameCost[0] : type.Cost.Count > 0 ? type.Cost[0] : null;
        if (first is not null && GoodLists.GoodOf(first) is { } good)
        {
            stock.Stock.RemoveOne(good);
            if (navy.Transport is { } t) t.CreateCarriedPackage(builder, good);
        }
        StartStep(moveToPosition, MovieSteps.WalkToWorkingPlace, MapGrid.Of(ship?.BuildCell ?? builder.Cell));
        return false;
    }

    static bool HasRemainingWork(Ship s) => s.RemainingMain > 0f || s.RemainingFrame > 0f;
}

// The ship-building site (navy.md §3.3; Constructor::UpdateShipConstruction S 0065e770, read 2026-10-16).
public sealed partial class NavySystem : IVillageNavy, ISettlerShips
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

    /// <summary>
    /// <c>Ship::GetNameKey</c> S 005bb8b0: <c>"!" + tribe name + "ShipName" + number</c>.
    /// </summary>
    public string ShipNameKey(Ship s) =>
        $"!{(PlayerTable.IsSlot(s.Owner) ? Players[s.Owner].TribeDef?.Name : null) ?? ""}ShipName{s.ShipNumber}";

    ConstructShip MovieOf(Constructor builder)
    {
        if (!shipMovies.TryGetValue(builder.Id, out var movie))
            shipMovies[builder.Id] = movie = new ConstructShip(builder, this, Village!, Transport!.Carry, HandlingTimes.From(Settlers!.Config));
        return movie;
    }

    /// <summary>
    /// The ship-building site's ship (<c>Construction +0x50</c> of the site): the ship whose site reference is the building.
    /// </summary>
    Ship? ShipOfSite(Building site)
    {
        foreach (var s in ships)
            if (s.Shipyard == site.Id) return s;
        return null;
    }

    /// <summary>
    /// <c>Constructor::UpdateShipConstruction</c> S 0065e770: state 1 starts the walk to the site's flag (state 4; a failed start →
    /// home). State 4 finished on the site's flag cell: a site that already has a ship links the builder to it; otherwise the launch
    /// cell (<see cref="FindShipPlacement"/> from the building cell within the type's working radius) gets a new unfinished ship
    /// linked to the builder and the site; then <see cref="ConstructShip"/> (state 0x1c). No launch cell: <c>!No Place for Ship
    /// found!</c> (kind 6, the type's name, at the building) and the site removed. State 0x1c finished: the builder unlinked from the
    /// ship; a finished ship unlinks the site and the site is removed. Every other end sends the builder home.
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
                        builder.SetStateAndStartMovie(MovieOf(builder), ShipConstructionState);
                        return;
                    }
                    var (water, shore) = FindShipPlacement(site.Cell, site.Definition.Production.WorkingRadius, builder.Player);
                    if (Map.InMap(water))
                    {
                        var ship = CreateShipAtPlacement(builder.Player, water, shore);
                        LinkShipConstructor(ship, builder);
                        ship.Shipyard = site.Id;
                        builder.SetStateAndStartMovie(MovieOf(builder), ShipConstructionState);
                        return;
                    }
                    World.Emit(new MessagePosted(builder.Player, "!No Place for Ship found!", 6, site.Cell) { Args = new[] { site.Definition.Name } });
                    village.RemoveBuilding(site, true);
                }
                break;
            case ShipConstructionState:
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

    /// <summary>
    /// The builder's state while <see cref="ConstructShip"/> runs (0x1c).
    /// </summary>
    public const int ShipConstructionState = 0x1c;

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
    /// outlives the ship (mirrored in <c>NavySystem.Ships.cs</c>).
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
    /// (<see cref="EraseShip"/>), an unfinished one with it.
    /// </summary>
    public void ShipSiteRemoved(Building site)
    {
        if (ShipOfSite(site) is { } s) EraseShip(s.Id);
    }

    /// <inheritdoc/>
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
}
