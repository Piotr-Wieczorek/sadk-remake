using Sadk.Engine;
using Core.Game.Map;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NMovie::LeaveMap</c> (vftable 008343c0, ctor S 007769c0; settlers-jobs.md §3.4): going home, the settler's state 3.
/// <c>Start</c> (S 00776d00) discards a held package, cancels a street route (or leaves a flag queue or a ship), clears the
/// look-at cell and waits for a running free or fine walk (step 0x0f). <c>Update</c> (S 00776bd0):
/// <list type="table">
/// <item><term>0x0f</term><description>movement not busy → <c>ReturnToLogicGrid</c>, step 0x0e</description></item>
/// <item><term>0x0e</term><description>finished → step 0x18</description></item>
/// <item><term>0x18</term><description><c>MoveToHome</c> (0x0b); if it cannot start, <c>Stray</c> (0x19)</description></item>
/// <item><term>0x0b</term><description>finished → <c>EnterBuilding</c> (0x0c)</description></item>
/// <item><term>0x0c</term><description>finished → the movie is finished</description></item>
/// <item><term>0x19</term><description><c>Stray</c> finished: a soldier loses one hit point and tries again (0x18) while it
/// lives; any other settler tries again while <see cref="StrayRetries"/> &lt; 26 (raised by one), so it strays at most 27
/// times; then the movie is finished</description></item>
/// </list>
/// When it finishes away from a building, the base update kills the settler (<see cref="Settler.UpdateBase"/>). The no-home
/// branch is the named piece <c>settlers.noHome</c> (<see cref="HomelessSettler"/>): it is asked where <c>MoveToHome</c> cannot
/// start (<see cref="IHomelessSettler.OnNoHome"/>, before the stray) and after each stray walk
/// (<see cref="IHomelessSettler.AfterStray"/>, the retry decision above).
/// </summary>
public sealed partial class LeaveMap : MoviePackage
{
    readonly Settler settler;
    readonly MoveToHome moveToHome;
    readonly EnterBuilding enterBuilding;
    readonly ReturnToLogicGrid returnToLogicGrid;
    readonly Stray stray;

    internal LeaveMap(Settler owner) : base(owner)
    {
        settler = owner;
        moveToHome = new MoveToHome(owner);
        enterBuilding = new EnterBuilding(owner, owner.System.Buildings);
        returnToLogicGrid = new ReturnToLogicGrid(owner);
        stray = new Stray(owner);
    }

    /// <summary>
    /// <c>+0x3c</c>: the stray walks after the first, counted by the base game's <see cref="HomelessSettler.AfterStray"/>;
    /// <see cref="Start"/> clears it. Saved with the movie; a homeless piece of a mod may count its own way.
    /// </summary>
    [ModApi]
    public int StrayRetries { get; set; }

    /// <summary>
    /// The stray sub-movie (its step is saved).
    /// </summary>
    public Stray Stray => stray;

    /// <summary>
    /// The enter sub-movie (its state is saved).
    /// </summary>
    public EnterBuilding EnterBuilding => enterBuilding;

    /// <inheritdoc/>
    public override bool Start()
    {
        settler.System.Transport?.DiscardPackage(settler);
        var m = settler.Movement;
        if (m.Rough.Path.Street.Active || m.IsQueued || m.IsAboard) m.CancelRoute();
        if (settler.LookAt.X != -1) settler.ClearLookAt();
        CurrentStep = MovieSteps.WaitUntilIdle;
        StrayRetries = 0;
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        switch (CurrentStep)
        {
            case MovieSteps.MoveHome:
                if (moveToHome.Update()) StartStep(enterBuilding, MovieSteps.EnterHome);
                return false;
            case MovieSteps.EnterHome:
                return enterBuilding.Update();
            case MovieSteps.ReturnToLogicGrid:
                if (returnToLogicGrid.Update()) CurrentStep = MovieSteps.PackageSpecific;
                return false;
            case MovieSteps.WaitUntilIdle:
                if (!settler.Movement.IsBusy) StartStep(returnToLogicGrid, MovieSteps.ReturnToLogicGrid);
                return false;
            case MovieSteps.PackageSpecific:
                if (!StartStep(moveToHome, MovieSteps.MoveHome)) StartStep(stray, MovieSteps.Stray);
                return false;
            case MovieSteps.Stray:
                if (!stray.Update()) return false;
                if (!settler.System.Homeless.AfterStray(new NoHomeContext(settler.System, settler))) return true;
                CurrentStep = MovieSteps.PackageSpecific;
                return false;
        }
        return false;
    }

    /// <summary>
    /// Restores the saved fields (<c>LeaveMap::Load</c>).
    /// </summary>
    internal void Restore(int step, int strayRetries)
    {
        CurrentStep = step;
        StrayRetries = strayRetries;
    }

    /// <summary>
    /// <c>LeaveMap::Store</c> S 00776af0: the tag <c>Movie LeaveMap</c> v0, <c>MoveToHome</c> (nothing),
    /// <c>EnterBuilding</c>, <c>ReturnToLogicGrid</c> (nothing), <c>Stray</c>, int stray retries, the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie LeaveMap", 0);
        enterBuilding.Save(w);
        stray.Save(w);
        w.Int32(StrayRetries);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie LeaveMap", 0);
        enterBuilding.Load(r);
        stray.Load(r);
        StrayRetries = r.Int32();
        LoadStep(r);
    }

    /// <summary>
    /// What the record keeps of the parts (the state of its <c>EnterBuilding</c>, the step of its <c>Stray</c>), for the state
    /// hash.
    /// </summary>
    internal void WriteParts(ChecksumWriter w)
    {
        w.Int32(enterBuilding.State);
        w.Int32(stray.CurrentStep);
    }
}

/// <summary>
/// <c>NMovie::MoveToHome</c> (vftable 008344bc; settlers-jobs.md §3.4). <c>Start</c> (S 007776f0), with
/// <c>R = gameConfig +0x30</c> (<see cref="Sadk.Engine.Content.GameConfigDef.HomeSearchRadius"/>):
/// <list type="number">
/// <item>the home reference if valid; else (a soldier that completes an order where it stands succeeds at once) the street-
/// connected search from the settler's cell;</item>
/// <item>a building found: street-walk to its flag cell (the anchor stepped once in direction 1); success ends;</item>
/// <item>the street-connected search from the cell in front (one step in direction 1): found → free-walk to that cell;</item>
/// <item>the search by distance (limit 1000) from the settler's cell: when the building's flag is valid and the nearest flag of
/// its walking net on the settler's land mass is within <c>R</c>, free-walk to that flag's cell;</item>
/// <item>otherwise it cannot start.</item>
/// </list>
/// <c>Update</c> (S 007775f0), when the movement is idle: finished if the building one step in direction 4 accepts the
/// settler; else <c>Start</c> again, finished only when that fails.
/// <para>
/// The three searches ask <c>settlers.home</c> (<see cref="SettlerSystem.FindHome"/>; <see cref="HomeSearchSite.TowardsHome"/>,
/// <see cref="HomeSearchSite.FromFront"/>, <see cref="HomeSearchSite.Far"/>) while a mod layers it.
/// </para>
/// <para>
/// Where <c>Start</c> cannot start, from either caller, the named piece <c>settlers.noHome</c> is asked
/// (<see cref="IHomelessSettler.OnNoHome"/>); a settler it takes counts as started. The base game's piece takes none, so the
/// original's result stands.
/// </para>
/// </summary>
public sealed class MoveToHome : Movie
{
    readonly Settler settler;

    internal MoveToHome(Settler owner) : base(owner) => settler = owner;

    /// <inheritdoc/>
    public override bool Start() =>
        StartTowardsHome() || settler.System.Homeless.OnNoHome(new NoHomeContext(settler.System, settler));

    // S 007776f0: the searches and the walk; false = no home to start for
    bool StartTowardsHome()
    {
        var system = settler.System;
        int radius = system.Config.HomeSearchRadius;
        var m = settler.Movement;
        var homes = system.Homes;
        var cell = settler.Cell;
        HomeBuilding home;
        if (!settler.Home.IsValid)
        {
            if (settler is Soldier soldier && soldier.TryCompleteOrderAtCurrentPos()) return true;
            home = system.FindHome(settler, HomeSearchSite.TowardsHome, cell, radius, HomeSearch.Connected);
        }
        else home = homes?.Resolve(settler.Home) ?? HomeBuilding.None;
        if (home.Found && m.StartStreetMoveTo(MapGrid.Of(HexGrid.Step(home.Anchor, 1)))) return true;
        var front = HexGrid.Step(cell, 1);
        var near = system.FindHome(settler, HomeSearchSite.FromFront, front, radius, HomeSearch.Connected);
        if (near.Found) return m.MoveToCell(MapGrid.Of(front), false);
        var far = system.FindHome(settler, HomeSearchSite.Far, cell, 1000, HomeSearch.ByDistance);
        if (far.Found && far.Flag.IsValid && system.Streets is { } net)
        {
            var flag = net.FindNearestFlagWithLink(settler.Player, cell, far.Flag);
            if (flag.X != -1 && HexGrid.Distance(flag, cell) <= radius) return m.MoveToCell(MapGrid.Of(flag), false);
        }
        return false;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (settler.Movement.IsBusy) return false;
        if (settler.System.Homes?.CanAcceptSettler(HexGrid.Step(settler.Cell, 4), settler) == true) return true;
        return !Start();
    }
}

/// <summary>
/// <c>NMovie::Stray</c> (vftable 00834cd4, ctor S 0077df60; settlers-jobs.md §3.4): a homeless settler wanders to a
/// neighbouring cell. <c>Start</c> (S 0077e0c0) visits the six neighbours in ring order (the neighbour in direction 4, then
/// steps in directions 0..5):
/// <list type="number">
/// <item>only on free water (water bit set, logic-object bit clear; <c>GameQuery::IsFreeWaterCell</c> S 0052e360) and when the
/// settler's own cell is explored by its owner: the in-map neighbour that is free water or walkable with the greatest vertex
/// height strictly above the settler's (first in ring order on a tie);</item>
/// <item>if that chose nothing: one draw <c>n = LogicRandom % 6</c>, then the ring again: a neighbour in the map, explored by
/// the owner, and walkable (or free water while the current target is free water) becomes the target and lowers
/// <c>n</c>; the walk stops when <c>n &lt; 0</c>. With no acceptable neighbour the target stays the settler's cell;</item>
/// <item><c>MoveToPosition(target)</c> as step 0x16; its start result is the movie's.</item>
/// </list>
/// <c>Update</c> (S 0077e020): in step 0x16 the walk's update (finished when the movement is not busy), else false.
/// </summary>
public sealed partial class Stray : MoviePackage
{
    readonly Settler settler;
    readonly MoveToPosition moveToPosition;

    internal Stray(Settler owner) : base(owner)
    {
        settler = owner;
        moveToPosition = new MoveToPosition(owner);
    }

    /// <inheritdoc/>
    public override bool Start()
    {
        var map = settler.System.World.System<MapSystem>();
        int player = settler.Player;
        var cur = settler.Cell;
        var target = cur;
        bool FreeWater(MapPos c) => map.InMap(c) && (map.GridStateAt(c) & (GridBits.Water | GridBits.LogicObject)) == GridBits.Water;
        bool Walkable(MapPos c) => map.Grid.IsWalkable(MapGrid.Of(c));
        bool Explored(MapPos c) => map.IsExplored(c, player);
        if (FreeWater(cur))
        {
            int best = map.HeightAt(HexGrid.SampleVertex(cur));
            var probe = HexGrid.Step(cur, 4);
            for (int dir = 0; dir < 6; dir++)
            {
                if (map.InMap(probe) && (FreeWater(probe) || Walkable(probe)) && Explored(cur))
                {
                    int h = map.HeightAt(HexGrid.SampleVertex(probe));
                    if (best < h)
                    {
                        target = probe;
                        best = h;
                    }
                }
                probe = HexGrid.Step(probe, dir);
            }
        }
        if (target == cur)
        {
            var probe = HexGrid.Step(cur, 4);
            int n = (int)(settler.System.World.Random.Next() % 6);
            for (int dir = 0; dir < 6; dir++)
            {
                if (map.InMap(probe) && (Walkable(probe) || (FreeWater(target) && FreeWater(probe))) && Explored(probe))
                {
                    n--;
                    target = probe;
                    if (n < 0) break;
                }
                probe = HexGrid.Step(probe, dir);
            }
        }
        return StartStep(moveToPosition, MovieSteps.MoveToPosition, MapGrid.Of(target));
    }

    /// <inheritdoc/>
    public override bool Update() => CurrentStep == MovieSteps.MoveToPosition && moveToPosition.Update();

    /// <summary>
    /// <c>Stray::Store</c> S 0077e040: the tag <c>Movie Stray</c> v0, <c>MoveToPosition</c> (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie Stray");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie Stray");
}
