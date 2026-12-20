using Core.Game.Map;
using Core.Game.Navy;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The names of the settlers' named pieces.
/// </summary>
[ModApi]
public static class SettlerNames
{
    /// <summary>
    /// The registry of what a settler without a home does (<see cref="IHomelessSettler"/>).
    /// </summary>
    public const string NoHomeRegistry = "homelessSettler";

    /// <summary>
    /// What a settler going home does when it finds no home, and after each stray walk (<see cref="HomelessSettler"/>).
    /// </summary>
    public const string NoHome = "settlers.noHome";
}

/// <summary>
/// What a settler going home (state 3, <see cref="LeaveMap"/>) does when no home can be reached, and whether it tries again
/// after a stray walk; registered by name (<see cref="NoHomeAttribute"/>). Extend it through <see cref="HomelessSettler"/>.
/// </summary>
[ModApi]
[Slot(SettlerNames.NoHomeRegistry, Pieces = true)]
public interface IHomelessSettler
{
    /// <summary>
    /// The settler's <c>MoveToHome</c> could not start (<c>NMovie::MoveToHome::Start</c> S 007776f0 returned false, from
    /// <c>LeaveMap::Update</c> S 00776bd0 step 0x18 or from <c>MoveToHome::Update</c> S 007775f0): true when the piece takes the
    /// settler, so it does not stray.
    /// </summary>
    bool OnNoHome(in NoHomeContext c);

    /// <summary>
    /// A stray walk ended (<c>LeaveMap::Update</c> S 00776bd0 step 0x19): true when the settler tries again for a home, false
    /// when <c>LeaveMap</c> ends (the settler then enters a home within two cells or dies, <see cref="Settler.UpdateBase"/>).
    /// </summary>
    bool AfterStray(in NoHomeContext c);
}

/// <summary>
/// The settler a homeless piece decides for: going home (state 3), in its <see cref="LeaveMap"/> movie.
/// </summary>
[ModApi]
public readonly record struct NoHomeContext(SettlerSystem Settlers, Settler Settler)
{
    /// <summary>
    /// The world the settler is in.
    /// </summary>
    public World World => Settlers.World;

    /// <summary>
    /// The settler's owner.
    /// </summary>
    public int Player => Settler.Owner;

    /// <summary>
    /// The settler's cell.
    /// </summary>
    public MapPos Cell => Settler.Cell;

    /// <summary>
    /// The settler as a soldier (its life points, its fight state), null for any other settler.
    /// </summary>
    public Soldier? Soldier => Settler as Soldier;

    /// <summary>
    /// The settler's going-home movie: its step and its stray count (<see cref="LeaveMap.StrayRetries"/>).
    /// </summary>
    public LeaveMap Movie => Settler.LeaveMap;

    /// <summary>
    /// The land mass of the settler's cell (<see cref="MapSystem.ContinentAt"/>), −1 off the map or without a map.
    /// </summary>
    public int Landmass => World.TryGetSystem<MapSystem>(out var map) && map.InMap(Cell) ? map.ContinentAt(Cell) : -1;

    /// <summary>
    /// The harbours on the settler's land mass (the land mass of the harbour's cell), nearest first by hex distance from the
    /// settler's cell, equal distances in the navy's list order; empty without a navy. A remake addition for the pieces that
    /// fetch a settler by sea; it reads only and makes a new list each call.
    /// </summary>
    public IReadOnlyList<Harbour> NearestHarbours()
    {
        if (!World.TryGetSystem<NavySystem>(out var navy) || !World.TryGetSystem<MapSystem>(out var map) || !map.InMap(Cell))
            return Array.Empty<Harbour>();
        var cell = Cell;
        int landmass = map.ContinentAt(cell);
        var found = new List<(Harbour Harbour, int Distance, int Index)>();
        var harbours = navy.Harbours;
        for (int i = 0; i < harbours.Count; i++)
        {
            var h = harbours[i];
            if (map.InMap(h.Cell) && map.ContinentAt(h.Cell) == landmass) found.Add((h, HexGrid.Distance(h.Cell, cell), i));
        }
        found.Sort((a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Index.CompareTo(b.Index));
        return found.Select(f => f.Harbour).ToList();
    }
}

/// <summary>
/// Registers what a settler without a home does (<see cref="IHomelessSettler"/>) under its name.
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class NoHomeAttribute(string name) : NamedAttribute(name);

/// <summary>
/// The base game's homeless settler, <see cref="SettlerNames.NoHome"/>: the original's no-home branch of <c>NMovie::LeaveMap</c>
/// (vftable 008343c0, <c>Update</c> S 00776bd0; settlers-jobs.md §3.4). Where <c>MoveToHome</c> cannot start
/// (S 007776f0) the settler strays (<c>Stray</c>, step 0x19; <see cref="OnNoHome"/> takes no settler); after each stray walk a
/// soldier loses one life point and tries again while it lives, any other settler tries again 26 times
/// (<see cref="AfterStray"/>), then <c>LeaveMap</c> ends and the settler dies unless a home stands within two cells.
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the piece before
/// it (a constructor taking <see cref="IHomelessSettler"/>, <see cref="StackedPiece{TSelf, TContract}"/>) keeps every step of
/// the mods below it that it does not override (<c>base.Step</c> goes one mod down). A settler <see cref="OnNoHome"/> takes
/// stays with its <c>LeaveMap</c> in the move-home step (0x0b) and the movie asks again on each of its updates while the
/// settler's movement is idle: the building in front (one step in direction 4) when it takes the settler, else
/// <c>MoveToHome</c>'s search, else the piece. So a piece that answers true keeps the settler waiting where it stands (or
/// where the piece walked it); a piece that gives the settler another state (a soldier sent to a ship) takes it out of
/// <c>LeaveMap</c>, which runs only in state 3; and once the piece answers false the settler strays as in the original. What
/// a piece remembers of a settler lives in the mod's own system.
/// </para>
/// <para>
/// Completeness: S 00776bd0's steps 0x18 and 0x19 complete; S 007776f0 and S 007775f0 are <see cref="MoveToHome"/>'s.
/// </para>
/// </summary>
[ModApi]
[SlotImplementation(SettlerNames.NoHome)]
public class HomelessSettler : StackedPiece<HomelessSettler, IHomelessSettler>, IHomelessSettler
{
    /// <summary>
    /// The base game's piece (or a mod's that replaces it).
    /// </summary>
    public HomelessSettler() { }

    /// <summary>
    /// A piece over the one registered before it.
    /// </summary>
    protected HomelessSettler(IHomelessSettler below) : base(below) { }

    /// <summary>
    /// The one object a settler system falls back on when no mod of the set registers <see cref="SettlerNames.NoHome"/>.
    /// </summary>
    internal static HomelessSettler Base { get; } = new();

    /// <summary>
    /// S 00776bd0 step 0x18: no settler is taken, it strays (<c>Stray</c> S 0077e0c0).
    /// </summary>
    public virtual bool OnNoHome(in NoHomeContext c) => Below?.OnNoHome(c) ?? false;

    /// <summary>
    /// S 00776bd0 step 0x19: a soldier loses one life point (<see cref="Soldier.Damage"/>) and tries again while it has life
    /// points left; any other settler tries again while <see cref="LeaveMap.StrayRetries"/> is below 26 (0x1a), counting one, so
    /// it strays at most 27 times (the 1 and the 26: <see cref="Sadk.Engine.Content.SettlerLimitsSection.StrayDamage"/>,
    /// <see cref="Sadk.Engine.Content.SettlerLimitsSection.StrayRetries"/>).
    /// </summary>
    public virtual bool AfterStray(in NoHomeContext c)
    {
        if (Below is { } below) return below.AfterStray(c);
        var limits = c.Settlers.Config.Settlers;
        if (c.Settler is Soldier soldier)
        {
            soldier.Damage(limits.StrayDamage);
            return soldier.HitPoints > 0;
        }
        if (c.Movie.StrayRetries < limits.StrayRetries)
        {
            c.Movie.StrayRetries++;
            return true;
        }
        return false;
    }
}
