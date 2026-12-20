using System.Collections;
using System.Numerics;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <summary>
/// The names of the placement classes (<see cref="IPlacementClass"/>): the registry and the base game's five, the plot classes
/// of the original's size mask (<c>bp_setSize</c>, village-buildings.md §3.1, properties-data.md §3.6) under the numbers of
/// their bits: <c>SizeSmall</c> 7, <c>SizeMedium</c> 6 and <c>SizeLarge</c> 4 are the plots a type fits (a small type fits every
/// land plot), <c>SizeMine</c> 8 and <c>SizeShip</c> 16 one each.
/// </summary>
[ModApi(Since = "0.4")]
public static class PlacementClassNames
{
    /// <summary>
    /// The registry of the placement classes.
    /// </summary>
    public const string Registry = "placement.class";

    /// <summary>
    /// 0, bit 0x1: a small plot.
    /// </summary>
    public const string Small = "placement.class.small";

    /// <summary>
    /// 1, bit 0x2: a medium plot.
    /// </summary>
    public const string Medium = "placement.class.medium";

    /// <summary>
    /// 2, bit 0x4: a large plot, four cells.
    /// </summary>
    public const string Large = "placement.class.large";

    /// <summary>
    /// 3, bit 0x8: a mine on mining ground.
    /// </summary>
    public const string Mine = "placement.class.mine";

    /// <summary>
    /// 4, bit 0x10: a ship site on the shore.
    /// </summary>
    public const string Ship = "placement.class.ship";
}

/// <summary>
/// A placement class, a kind of the map (docs/remake/mods.md §14.6): a shape of plot and what its ground must be, the values one
/// evaluator reads for every class (<see cref="GameQuery.CanPlaceBuildingAt"/>, <c>GameQuery::CanPlaceBuildingAt</c>
/// S 0052fbe0, village-buildings.md §3.1). A building type fits the classes whose bits its size mask
/// (<see cref="BuildingDef.Size"/>) carries, and is tested by the rules of the lowest of them (a small type, 7, by the small
/// class's: the original's tests of the mask's bits do the same for every mask of its data); the construction flags of a cell
/// (<c>ConstructionMap_ComputeCellFlags</c> S 00675610) carry the plot of the first class of the probe that fits there, and
/// a type fits a cell whose flags share one of its class bits (<see cref="PlacementClassSet.FitsFlags"/>).
/// <para>
/// A class is a piece, not a definition: its values are the executable's own (the original keeps them as code, S 0052fbe0,
/// S 0052fa00, S 0055ac80), not converted data, and as pieces the base game's five enter neither the registry checksum nor the
/// match identity, so its checksums and saves stay what they were. A world reads them once into a
/// <see cref="PlacementClassSet"/>; the evaluator reads its fields, it never calls a class per cell.
/// </para>
/// A mod adds a class under a name of its own with an id of 7 to 30 (bits 0x20 and 0x40 are the flag and the military bit of
/// the construction flags and of the size mask); a building of that class carries its bit, <c>1 &lt;&lt; Id</c>, in its size
/// mask:
/// <code><![CDATA[
/// [SlotImplementation("terraces.class.terrace")]
/// public sealed class Terrace : PlacementClassKind
/// {
///     public override int Id => 7;                              // size="128" in the building's definition
///     public override IReadOnlyList<int> FootprintSteps => [3]; // the anchor and its west neighbour
///     public override int NeighbourAverageRadius => 1;
///     public override int SlopeLimit => 6;                      // steeper than any plot of the original
/// }
/// ]]></code>
/// A class with a parameterless constructor under a base name replaces that class (its id must stay the same). What a type
/// must find beyond its class's ground (water nearby, a resource) is a placement rule of the type (<see cref="IPlacementRule"/>).
/// </summary>
[ModApi(Since = "0.4")]
[Slot(PlacementClassNames.Registry, Pieces = true)]
public interface IPlacementClass
{
    /// <summary>
    /// The class's number, the index of its bit in a type's size mask and in the construction flags: the original's 0 small,
    /// 1 medium, 2 large, 3 mine, 4 ship; 7 to 30 for a mod's. Unique in the mod set.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// The construction flags of a cell this class fits (it includes the class's own bit, never 0x20 or 0x40): a plot fits the
    /// types of every class whose bit it carries. The original's large plot is 7, medium 3, small 1, mine 8, ship 0x10
    /// (S 00675610).
    /// </summary>
    uint Plot { get; }

    /// <summary>
    /// The class's place in the probe of the construction flags (S 00675610: large 0, medium 1, small 2, mine 3, ship 4): the
    /// first of the probe that fits a cell gives the cell its <see cref="Plot"/>. −1: the class is asked on its own, and its
    /// plot is added to a cell's flags wherever it fits.
    /// </summary>
    int Probe { get; }

    /// <summary>
    /// The grid bits of which the entrance flag cell (one step in direction 1 from the anchor) needs one
    /// (<c>CanUseEntranceFlagCell</c> S 0052fa00: the mining bit 0x10 for a mine, the buildable bit 0x200 for the others).
    /// </summary>
    uint EntranceGround { get; }

    /// <summary>
    /// Grid bits whose absence also lets the entrance flag cell pass, 0 for none (S 0052fa00: a ship site's flag cell is
    /// buildable or no mining ground, the mining bit 0x10).
    /// </summary>
    uint EntranceOtherwiseClear { get; }

    /// <summary>
    /// The radius of the average height the six neighbours' slopes are measured against, 0 for no such test (rule 5 of
    /// S 0052fbe0: radius 2 for a small plot, 1 for a mine; a neighbour outside the map or in water is skipped).
    /// </summary>
    int NeighbourAverageRadius { get; }

    /// <summary>
    /// The slope class (<c>GetSlopeClassFromHeight</c> S 00675ec0) a tested cell may have against the average height, either
    /// way: 3 for every class of the original (rules 5, 8 and 9 of S 0052fbe0).
    /// </summary>
    int SlopeLimit { get; }

    /// <summary>
    /// The anchor must be a free owned mining cell without a street, and nothing of the footprint is tested (rule 6 of
    /// S 0052fbe0, <c>IsOwnedCellFree_NoStreet_GridBit10</c> S 0052f820): the original's mine.
    /// </summary>
    bool MiningAnchor { get; }

    /// <summary>
    /// The footprint as a walk from the anchor: each direction one step from the cell before (<c>FootprintIter::Next</c>
    /// S 0055ac80: the large plot's directions 3, 5 and 0, the other plots the anchor alone). The cells are tested for free
    /// ground and blocked by a building.
    /// </summary>
    IReadOnlyList<int> FootprintSteps { get; }

    /// <summary>
    /// The grid bits of which each footprint cell needs one (<c>IsBuildingFootprintFree</c> S 0052f460: the buildable bit
    /// 0x200, the ship-ground bit 0x20000 for a ship site).
    /// </summary>
    uint FootprintGround { get; }

    /// <summary>
    /// The grid bits no footprint cell may carry, beside what a free owned cell lacks (S 0052f460: the street 0x2).
    /// </summary>
    uint FootprintForbidden { get; }

    /// <summary>
    /// The radius within which every cell must be in the map and none may be the anchor of a building whose class has a
    /// clearance too, 0 for none (rule 8 of S 0052fbe0: radius 2 around a large plot, no other large building's anchor).
    /// </summary>
    int Clearance { get; }

    /// <summary>
    /// The hex ring on which the slopes are tested against the average of <see cref="LevelAverageRadius"/>, 0 for none (rule 8
    /// of S 0052fbe0: ring 3 of a large plot; <c>HexRing3Iterator</c> S 0052db50 / S 0052db80 starts on the corner the
    /// ring's radius away in direction 4, is advanced once before the loop, and the step back onto the corner ends the walk
    /// untested; a cell outside the map fails, water is not skipped).
    /// </summary>
    int SlopeRing { get; }

    /// <summary>
    /// The radius of the spiral around the anchor (the anchor left out) whose cells must be in the map and within the slope
    /// limit against the average of <see cref="LevelAverageRadius"/>, 0 for none (rule 9 of S 0052fbe0: radius 2 for the
    /// medium and the large plot; water is not skipped).
    /// </summary>
    int LevelRadius { get; }

    /// <summary>
    /// The radius of the average height <see cref="SlopeRing"/> and <see cref="LevelRadius"/> measure against (S 0052fbe0: 2).
    /// </summary>
    int LevelAverageRadius { get; }

    /// <summary>
    /// The anchor needs a shore neighbour and a neighbour of water without a ship (rule 10 of S 0052fbe0,
    /// <c>Map_HasShoreAndFreeWaterNeighbour</c> S 0052e610): the original's ship site.
    /// </summary>
    bool Shore { get; }

    /// <summary>
    /// A cell whose flags carry this class's bit gets the military bit 0x40 where no territory building is within radius 4
    /// (S 00675610 tests bit 1 of the flags, the small class's, which the small, medium and large plots carry).
    /// </summary>
    bool MarksMilitary { get; }

    /// <summary>
    /// A site of this class builds a ship, not a building: it is no building site in the goods distribution (S 00652b70), its
    /// constructor builds the ship (<c>Constructor::Update</c>), the editor and batch editing never place one, and its removal
    /// tells the navy (the original compares the size mask with <c>SizeShip</c> 0x10).
    /// </summary>
    bool ShipSite { get; }
}

/// <summary>
/// The base of a placement class (<see cref="IPlacementClass"/>): a one-cell plot on buildable ground with a buildable entrance,
/// no slope test, the slope limit of the original (3) and its level average (radius 2), its plot its own bit, asked on its
/// own.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class PlacementClassKind : IPlacementClass
{
    /// <inheritdoc/>
    public abstract int Id { get; }

    /// <inheritdoc/>
    public virtual uint Plot => 1u << Id;

    /// <inheritdoc/>
    public virtual int Probe => -1;

    /// <inheritdoc/>
    public virtual uint EntranceGround => GridBits.Buildable;

    /// <inheritdoc/>
    public virtual uint EntranceOtherwiseClear => 0;

    /// <inheritdoc/>
    public virtual int NeighbourAverageRadius => 0;

    /// <inheritdoc/>
    public virtual int SlopeLimit => 3;

    /// <inheritdoc/>
    public virtual bool MiningAnchor => false;

    /// <inheritdoc/>
    public virtual IReadOnlyList<int> FootprintSteps => [];

    /// <inheritdoc/>
    public virtual uint FootprintGround => GridBits.Buildable;

    /// <inheritdoc/>
    public virtual uint FootprintForbidden => GridBits.Street;

    /// <inheritdoc/>
    public virtual int Clearance => 0;

    /// <inheritdoc/>
    public virtual int SlopeRing => 0;

    /// <inheritdoc/>
    public virtual int LevelRadius => 0;

    /// <inheritdoc/>
    public virtual int LevelAverageRadius => 2;

    /// <inheritdoc/>
    public virtual bool Shore => false;

    /// <inheritdoc/>
    public virtual bool MarksMilitary => false;

    /// <inheritdoc/>
    public virtual bool ShipSite => false;
}

/// <summary>
/// 0, the small plot (bit 1 of S 0052fbe0's mask): the six land neighbours within the slope limit against the average of
/// radius 2 (rule 5), the anchor on free buildable ground (rule 7); probed third (S 00675610), plot 1, the cell's military bit
/// follows it.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(PlacementClassNames.Small)]
public sealed class CoreGameSmallPlot : PlacementClassKind
{
    /// <inheritdoc/>
    public override int Id => 0;

    /// <inheritdoc/>
    public override int Probe => 2;

    /// <inheritdoc/>
    public override int NeighbourAverageRadius => 2;

    /// <inheritdoc/>
    public override bool MarksMilitary => true;
}

/// <summary>
/// 1, the medium plot (bit 2 without bit 1 of S 0052fbe0's mask): the anchor on free buildable ground (rule 7), the spiral of
/// radius 2 within the slope limit against its average (rule 9); probed second, plot 3.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(PlacementClassNames.Medium)]
public sealed class CoreGameMediumPlot : PlacementClassKind
{
    /// <inheritdoc/>
    public override int Id => 1;

    /// <inheritdoc/>
    public override uint Plot => 3;

    /// <inheritdoc/>
    public override int Probe => 1;

    /// <inheritdoc/>
    public override int LevelRadius => 2;
}

/// <summary>
/// 2, the large plot (<c>BuildingSize_IsLarge</c> S 0052d900: bit 4 without bits 1 and 2): four cells of free buildable ground
/// (<c>FootprintIter</c> S 0055ac80, rule 7), no other large building's anchor within radius 2 and hex ring 3 within the slope
/// limit (rule 8), the spiral of radius 2 within it (rule 9); probed first, plot 7.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(PlacementClassNames.Large)]
public sealed class CoreGameLargePlot : PlacementClassKind
{
    /// <inheritdoc/>
    public override int Id => 2;

    /// <inheritdoc/>
    public override uint Plot => 7;

    /// <inheritdoc/>
    public override int Probe => 0;

    /// <inheritdoc/>
    public override IReadOnlyList<int> FootprintSteps => [3, 5, 0];

    /// <inheritdoc/>
    public override int Clearance => 2;

    /// <inheritdoc/>
    public override int SlopeRing => 3;

    /// <inheritdoc/>
    public override int LevelRadius => 2;
}

/// <summary>
/// 3, the mine (<c>size &amp; 8</c> of S 0052fbe0, <c>size == 8</c> of S 0052fa00): the entrance on mining ground, the six land
/// neighbours within the slope limit against the average of radius 1 (rule 5), the anchor a free mining cell and nothing more
/// (rule 6); probed fourth, plot 8.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(PlacementClassNames.Mine)]
public sealed class CoreGameMinePlot : PlacementClassKind
{
    /// <inheritdoc/>
    public override int Id => 3;

    /// <inheritdoc/>
    public override int Probe => 3;

    /// <inheritdoc/>
    public override uint EntranceGround => GridBits.Mining;

    /// <inheritdoc/>
    public override int NeighbourAverageRadius => 1;

    /// <inheritdoc/>
    public override bool MiningAnchor => true;
}

/// <summary>
/// 4, the ship site (<c>size == 0x10</c> of S 0052fa00 and S 0052f460, <c>size &amp; 0x10</c> of rule 10): the entrance buildable
/// or no mining ground, the anchor on ship ground 0x20000, a shore and a free water neighbour; probed last, plot 0x10. A site of
/// it builds a ship.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(PlacementClassNames.Ship)]
public sealed class CoreGameShipPlot : PlacementClassKind
{
    /// <inheritdoc/>
    public override int Id => 4;

    /// <inheritdoc/>
    public override int Probe => 4;

    /// <inheritdoc/>
    public override uint EntranceOtherwiseClear => GridBits.Mining;

    /// <inheritdoc/>
    public override uint FootprintGround => GridBits.ShipGround;

    /// <inheritdoc/>
    public override bool Shore => true;

    /// <inheritdoc/>
    public override bool ShipSite => true;
}

/// <summary>
/// A placement class of the match (<see cref="IPlacementClass"/>), resolved once per world (<see cref="PlacementClassSet"/>): its
/// name, its bit and its values read into fields, which the evaluator reads per cell.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class PlacementClass
{
    internal readonly int[] Steps;

    internal PlacementClass(string name, IPlacementClass kind)
        : this(name, kind.Id, kind.Plot, kind.Probe, kind.EntranceGround, kind.EntranceOtherwiseClear, kind.NeighbourAverageRadius,
            kind.SlopeLimit, kind.MiningAnchor, kind.FootprintSteps.ToArray(), kind.FootprintGround, kind.FootprintForbidden,
            kind.Clearance, kind.SlopeRing, kind.LevelRadius, kind.LevelAverageRadius, kind.Shore, kind.MarksMilitary, kind.ShipSite)
    {
    }

    PlacementClass(string name, int id, uint plot, int probe, uint entranceGround, uint entranceOtherwiseClear, int neighbourAverageRadius,
        int slopeLimit, bool miningAnchor, int[] steps, uint footprintGround, uint footprintForbidden, int clearance, int slopeRing,
        int levelRadius, int levelAverageRadius, bool shore, bool marksMilitary, bool shipSite)
    {
        Name = name;
        Id = id;
        Bit = id >= 0 ? 1u << id : 0;
        Plot = plot;
        Probe = probe;
        EntranceGround = entranceGround;
        EntranceOtherwiseClear = entranceOtherwiseClear;
        NeighbourAverageRadius = neighbourAverageRadius;
        SlopeLimit = slopeLimit;
        MiningAnchor = miningAnchor;
        Steps = steps;
        FootprintGround = footprintGround;
        FootprintForbidden = footprintForbidden;
        Clearance = clearance;
        SlopeRing = slopeRing;
        LevelRadius = levelRadius;
        LevelAverageRadius = levelAverageRadius;
        Shore = shore;
        MarksMilitary = marksMilitary;
        ShipSite = shipSite;
    }

    /// <summary>
    /// What the original's code tests for a size mask without a class bit (<c>SizeInvalid</c> 0, the scaffold types): the
    /// four-cell footprint (S 0055ac80 walks on for a mask without the bits 0x1b) on free buildable ground with a buildable
    /// entrance, and no slope test (S 0052fbe0 with size 0). Its id is −1, it has no bit and no plot, and no cell is probed
    /// for it.
    /// </summary>
    internal static PlacementClass NoClass { get; } = new("", -1, 0, -1, GridBits.Buildable, 0, 0, 3, false, [3, 5, 0],
        GridBits.Buildable, GridBits.Street, 0, 0, 0, 2, false, false, false);

    /// <summary>
    /// The class's name (<see cref="PlacementClassNames"/>, a mod's own); empty for the mask without a class.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// <see cref="IPlacementClass.Id"/>.
    /// </summary>
    public int Id { get; }

    /// <summary>
    /// The class's bit in a size mask and in the construction flags, <c>1 &lt;&lt; Id</c>.
    /// </summary>
    public uint Bit { get; }

    /// <summary>
    /// <see cref="IPlacementClass.Plot"/>.
    /// </summary>
    public uint Plot { get; }

    /// <summary>
    /// <see cref="IPlacementClass.Probe"/>.
    /// </summary>
    public int Probe { get; }

    /// <summary>
    /// <see cref="IPlacementClass.EntranceGround"/>.
    /// </summary>
    public uint EntranceGround { get; }

    /// <summary>
    /// <see cref="IPlacementClass.EntranceOtherwiseClear"/>.
    /// </summary>
    public uint EntranceOtherwiseClear { get; }

    /// <summary>
    /// <see cref="IPlacementClass.NeighbourAverageRadius"/>.
    /// </summary>
    public int NeighbourAverageRadius { get; }

    /// <summary>
    /// <see cref="IPlacementClass.SlopeLimit"/>.
    /// </summary>
    public int SlopeLimit { get; }

    /// <summary>
    /// <see cref="IPlacementClass.MiningAnchor"/>.
    /// </summary>
    public bool MiningAnchor { get; }

    /// <summary>
    /// <see cref="IPlacementClass.FootprintSteps"/>.
    /// </summary>
    public IReadOnlyList<int> FootprintSteps => Steps;

    /// <summary>
    /// <see cref="IPlacementClass.FootprintGround"/>.
    /// </summary>
    public uint FootprintGround { get; }

    /// <summary>
    /// <see cref="IPlacementClass.FootprintForbidden"/>.
    /// </summary>
    public uint FootprintForbidden { get; }

    /// <summary>
    /// <see cref="IPlacementClass.Clearance"/>.
    /// </summary>
    public int Clearance { get; }

    /// <summary>
    /// <see cref="IPlacementClass.SlopeRing"/>.
    /// </summary>
    public int SlopeRing { get; }

    /// <summary>
    /// <see cref="IPlacementClass.LevelRadius"/>.
    /// </summary>
    public int LevelRadius { get; }

    /// <summary>
    /// <see cref="IPlacementClass.LevelAverageRadius"/>.
    /// </summary>
    public int LevelAverageRadius { get; }

    /// <summary>
    /// <see cref="IPlacementClass.Shore"/>.
    /// </summary>
    public bool Shore { get; }

    /// <summary>
    /// <see cref="IPlacementClass.MarksMilitary"/>.
    /// </summary>
    public bool MarksMilitary { get; }

    /// <summary>
    /// <see cref="IPlacementClass.ShipSite"/>.
    /// </summary>
    public bool ShipSite { get; }

    /// <summary>
    /// Whether an entrance flag cell's grid bits pass the class's entrance rule (<c>CanUseEntranceFlagCell</c> S 0052fa00, its
    /// ground part).
    /// </summary>
    public bool IsEntranceGround(uint gridBits) =>
        (gridBits & EntranceGround) != 0 || (EntranceOtherwiseClear != 0 && (gridBits & EntranceOtherwiseClear) == 0);

    /// <inheritdoc/>
    public override string ToString() => Id < 0 ? "no class" : $"{Name} ({Id})";
}

/// <summary>
/// The placement classes of a world (<see cref="IPlacementClass"/>): every name of <see cref="PlacementClassNames.Registry"/> in
/// the order of their ids, the class a size mask is tested by, the probe of the construction flags, and the footprints. The
/// simulation resolves it once per world (<see cref="MapSystem.PlacementClasses"/>), the presentation the same from the
/// match's pieces.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class PlacementClassSet
{
    readonly PlacementClass[] all;
    // by the lowest class bit of a size mask; the 33rd entry, which a mask without one finds (TrailingZeroCount(0) is 32), the
    // mask without a class
    readonly PlacementClass[] byBit = new PlacementClass[33];

    PlacementClassSet(PlacementClass[] all)
    {
        this.all = all;
        byBit[32] = PlacementClass.NoClass;
        foreach (var c in all)
        {
            byBit[c.Id] = c;
            ClassBits |= c.Bit;
            if (c.MarksMilitary) MilitaryMarks |= c.Bit;
        }
        Probed = all.Where(c => c.Probe >= 0).OrderBy(c => c.Probe).ToArray();
        OnTheirOwn = all.Where(c => c.Probe < 0).ToArray();
    }

    /// <summary>
    /// The military bit of a size mask and of the construction flags (<c>SizeMilitary</c> 64): a type with it keeps 4 cells
    /// away from a territory building (rule 2 of S 0052fbe0, S 0052dc30) and needs a cell whose flags carry it
    /// (S 0052eab0, S 0052e510).
    /// </summary>
    public static uint MilitaryBit => 0x40;

    /// <summary>
    /// The flag bit of the construction flags (S 00675610: a flag fits the cell).
    /// </summary>
    public static uint FlagBit => 0x20;

    /// <summary>
    /// The base game's five classes, the number of the first id a mod's class may take is 7.
    /// </summary>
    public static int FirstModId => 7;

    /// <summary>
    /// The highest id a class may take (its bit the highest of a size mask but the sign).
    /// </summary>
    public static int LastId => 30;

    /// <summary>
    /// The classes in the order of their ids.
    /// </summary>
    public IReadOnlyList<PlacementClass> All => all;

    /// <summary>
    /// The bits of every class of the set (the original's 0x1f, and a mod's above 0x40).
    /// </summary>
    public uint ClassBits { get; }

    /// <summary>
    /// The bits of the classes whose plots take the military bit (<see cref="IPlacementClass.MarksMilitary"/>: the original's 1).
    /// </summary>
    public uint MilitaryMarks { get; }

    /// <summary>
    /// The classes of the probe (<see cref="IPlacementClass.Probe"/>) in its order.
    /// </summary>
    internal PlacementClass[] Probed { get; }

    /// <summary>
    /// The classes asked on their own (no place in the probe).
    /// </summary>
    internal PlacementClass[] OnTheirOwn { get; }

    /// <summary>
    /// The class registered under a name, or null.
    /// </summary>
    public PlacementClass? Named(string name) => Array.Find(all, c => c.Name == name);

    /// <summary>
    /// The class a size mask is tested by: the lowest of its class bits (for the original's masks 7, 6, 4, 8 and 0x10, with or
    /// without 0x40, the class whose rules <c>CanPlaceBuildingAt</c> S 0052fbe0 tests for it); a mask without a class bit
    /// (<c>SizeInvalid</c> 0) is tested as the original's code tests it, by a class without a name, bit or plot whose
    /// footprint is four cells of buildable ground.
    /// </summary>
    public PlacementClass ClassOf(int size) => byBit[BitOperations.TrailingZeroCount((uint)size & ClassBits)];

    /// <summary>
    /// The class of a building type (<see cref="ClassOf(int)"/> of its size mask).
    /// </summary>
    public PlacementClass ClassOf(BuildingDef type) => ClassOf(type.Size);

    /// <summary>
    /// <c>GameQuery_BuildingTypeFitsCellFlags</c> S 0052eab0 and <c>Building_TypeFitsConstructionFlags</c> S 0052e510: a type with
    /// the military bit needs it in the cell's flags; then the type's size mask and the cell's flags share a bit beside the
    /// military one (the original's six low bits, 0x3f: the five classes and the flag bit; a mod's classes have theirs above
    /// 0x40, which the original's flags never carry).
    /// </summary>
    public static bool FitsFlags(uint cellFlags, int size) =>
        ((cellFlags & MilitaryBit) != 0 || ((uint)size & MilitaryBit) == 0) && (cellFlags & (uint)size & ~MilitaryBit) != 0;

    /// <summary>
    /// The footprint cells of a building of the size mask <paramref name="size"/> anchored on <paramref name="anchor"/>, in the
    /// order of its class's walk (<see cref="IPlacementClass.FootprintSteps"/>): a value that <c>foreach</c> walks without
    /// allocating, an <see cref="IEnumerable{T}"/> for LINQ.
    /// </summary>
    public FootprintWalk Footprint(MapPos anchor, int size) => new(anchor, ClassOf(size).Steps);

    /// <summary>
    /// The bounding rectangle of a footprint.
    /// </summary>
    public GridRect FootprintBounds(MapPos anchor, int size)
    {
        var r = GridRect.Empty;
        foreach (var c in Footprint(anchor, size)) r = r.Include(c);
        return r;
    }

    /// <summary>
    /// The classes of a mod set's pieces.
    /// </summary>
    /// <exception cref="InvalidOperationException">a base class is missing or under another id, two classes share an id or a
    /// place in the probe, a mod's id is outside 7..30, a plot lacks its own bit or carries 0x20 or 0x40, or a footprint step is
    /// no direction 0..5</exception>
    public static PlacementClassSet Resolve(NamedImplementations named)
    {
        var kinds = new List<PlacementClass>();
        if (named.Registry(PlacementClassNames.Registry) is { } registry)
            foreach (var e in registry.Entries)
                if (named.TryGet<IPlacementClass>(PlacementClassNames.Registry, e.Name, out var kind)) kinds.Add(new PlacementClass(e.Name, kind));
        return Of(kinds);
    }

    // the checks of Resolve over classes read from their pieces
    static PlacementClassSet Of(List<PlacementClass> kinds)
    {
        kinds.Sort((a, b) => a.Id != b.Id ? a.Id.CompareTo(b.Id) : string.CompareOrdinal(a.Name, b.Name));
        for (int i = 1; i < kinds.Count; i++)
            if (kinds[i].Id == kinds[i - 1].Id)
                throw new InvalidOperationException($"the placement classes {kinds[i - 1].Name} and {kinds[i].Name} share the id {kinds[i].Id}");
        string[] baseNames = { PlacementClassNames.Small, PlacementClassNames.Medium, PlacementClassNames.Large, PlacementClassNames.Mine,
            PlacementClassNames.Ship };
        for (int id = 0; id < baseNames.Length; id++)
            if (id >= kinds.Count || kinds[id].Id != id || kinds[id].Name != baseNames[id])
                throw new InvalidOperationException($"the placement class {baseNames[id]} (id {id}) of the base game is missing or has another id (a mod's class needs an id of {FirstModId} to {LastId})");
        for (int i = 0; i < kinds.Count; i++)
        {
            var c = kinds[i];
            if (i >= baseNames.Length && (c.Id < FirstModId || c.Id > LastId))
                throw new InvalidOperationException($"the placement class {c.Name} has the id {c.Id}: a mod's class needs an id of {FirstModId} to {LastId}");
            if ((c.Plot & c.Bit) == 0 || (c.Plot & (MilitaryBit | FlagBit)) != 0)
                throw new InvalidOperationException($"the placement class {c.Name} has the plot 0x{c.Plot:x}: it must carry its own bit 0x{c.Bit:x} and neither 0x20 nor 0x40");
            if (c.Steps.Any(d => d is < 0 or > 5))
                throw new InvalidOperationException($"the placement class {c.Name} has a footprint step that is no direction 0..5");
            if (c.Probe >= 0 && kinds.Any(o => o != c && o.Probe == c.Probe))
                throw new InvalidOperationException($"the placement class {c.Name} shares its place {c.Probe} in the probe with another class");
        }
        return new PlacementClassSet(kinds.ToArray());
    }

    /// <summary>
    /// The base game's five classes alone, for a tool or a test without a world.
    /// </summary>
    public static PlacementClassSet Base { get; } = Of([
        new(PlacementClassNames.Small, new CoreGameSmallPlot()), new(PlacementClassNames.Medium, new CoreGameMediumPlot()),
        new(PlacementClassNames.Large, new CoreGameLargePlot()), new(PlacementClassNames.Mine, new CoreGameMinePlot()),
        new(PlacementClassNames.Ship, new CoreGameShipPlot())]);
}

/// <summary>
/// The cells of a footprint (<see cref="PlacementClassSet.Footprint"/>): the anchor, then one step from the cell before in each
/// direction of the class's walk (<c>FootprintIter::Next</c> S 0055ac80, <c>StepMultiCell</c> S 0055ac20, for the original's large
/// plot).
/// </summary>
[ModApi(Since = "0.4")]
public readonly struct FootprintWalk : IEnumerable<MapPos>
{
    readonly MapPos anchor;
    readonly int[] steps;

    internal FootprintWalk(MapPos anchor, int[] steps)
    {
        this.anchor = anchor;
        this.steps = steps;
    }

    /// <summary>
    /// The walk's enumerator, a value.
    /// </summary>
    public Enumerator GetEnumerator() => new(anchor, steps);

    IEnumerator<MapPos> IEnumerable<MapPos>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// The walk's enumerator.
    /// </summary>
    public struct Enumerator : IEnumerator<MapPos>
    {
        readonly MapPos anchor;
        readonly int[] steps;
        int index;
        MapPos current;

        internal Enumerator(MapPos anchor, int[] steps)
        {
            this.anchor = anchor;
            this.steps = steps;
            index = -1;
            current = default;
        }

        /// <inheritdoc/>
        public readonly MapPos Current => current;

        readonly object IEnumerator.Current => current;

        /// <inheritdoc/>
        public bool MoveNext()
        {
            index++;
            if (index == 0)
            {
                current = anchor;
                return true;
            }
            if (index > steps.Length) return false;
            current = HexGrid.Step(current, steps[index - 1]);
            return true;
        }

        /// <inheritdoc/>
        public void Reset()
        {
            index = -1;
            current = default;
        }

        /// <inheritdoc/>
        public readonly void Dispose() { }
    }
}
