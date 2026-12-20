using Core.Game.AI.Save;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Expansion;

/// <summary>
/// <c>MilitaryMapElement</c> (0x28; ai-player.md §2.2): the military weights of one player in one 8 x 8 low-res cell.
/// </summary>
public sealed class MilitaryMapElement
{
    /// <summary>
    /// +0x04 <c>value[0]</c>: the <c>bp aiThreat</c> sum (a garrisoned military building: <c>garrison · (aiThreat / soldierLimit)</c>).
    /// </summary>
    public int Threat;

    /// <summary>
    /// +0x08 <c>value[1]</c>: the part of <see cref="Threat"/> from construction sites (and running upgrades).
    /// </summary>
    public int ThreatUnfinished;

    /// <summary>
    /// +0x0c <c>value[2]</c>: the part of <see cref="Threat"/> from catapult types.
    /// </summary>
    public int ThreatCatapult;

    /// <summary>
    /// +0x10 <c>value[3]</c>: the <c>bp aiScore</c> sum of catapult types.
    /// </summary>
    public int ScoreCatapult;

    /// <summary>
    /// +0x14 <c>value[4]</c>: the <c>bp aiScore</c> sum.
    /// </summary>
    public int Score;

    /// <summary>
    /// +0x18: the player's harbour cells in the block.
    /// </summary>
    public List<MapPos> Harbors { get; } = new();

    /// <summary>
    /// <c>value[k]</c> by index, as the threat sums read it (<c>(&amp;element.strengthTotal)[category]</c>).
    /// </summary>
    public int Value(int k) => k switch { 0 => Threat, 1 => ThreatUnfinished, 2 => ThreatCatapult, 3 => ScoreCatapult, 4 => Score, _ => 0 };
}

/// <summary>
/// <c>NAI::MilitaryMap</c> (<c>NAI::System+0x30</c>, one per slot; ai-player.md §2.2, §4): <c>InitForMapSize</c> S 005872f0 sizes
/// it to <c>(mapW + 7) / 8</c> x <c>(mapH + 7) / 8</c> zero elements with the cursor at 0 when the map is loaded; while the slot's
/// game player is active, <c>UpdateStep</c> S 00586bb0 recomputes one cell per AI tick (row-major, wrapping).
/// </summary>
public sealed class MilitaryMap
{
    MilitaryMapElement[] elements = Array.Empty<MilitaryMapElement>();

    internal MilitaryMap(int slot) => Slot = slot;

    public int Slot { get; }

    public bool Initialized { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>
    /// +0x28: the update cursor; (−1, −1) from the constructor S 005864e0.
    /// </summary>
    public GridPos Cursor { get; private set; } = GridPos.None;

    public bool Contains(GridPos p) => p.X >= 0 && p.Y >= 0 && p.X < Width && p.Y < Height;

    /// <summary>
    /// <c>MilitaryMap::GetElement</c>; the caller tests <see cref="Contains"/>.
    /// </summary>
    public MilitaryMapElement At(GridPos p) => elements[p.Y * Width + p.X];

    internal void InitForMapSize(int mapWidth, int mapHeight)
    {
        Width = (mapWidth + 7) / 8;
        Height = (mapHeight + 7) / 8;
        elements = Enumerable.Range(0, Width * Height).Select(_ => new MilitaryMapElement()).ToArray();
        Cursor = new GridPos(0, 0);
        Initialized = true;
    }

    /// <summary>
    /// S 00586bb0. Without the map's sizing (a world without a map) there is nothing to step; the original would index an
    /// empty vector.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void UpdateStep(ComputerPlayerSystem ai)
    {
        if (!Initialized || elements.Length == 0) return;
        UpdateCell(ai, Cursor);
        int x = Cursor.X + 1, y = Cursor.Y;
        if (x == Width)
        {
            y++;
            x = 0;
        }
        if (Height <= y) y = 0;
        Cursor = new GridPos(x, y);
    }

    // the harbour cells of the cell being updated, copied into its element at the end
    readonly List<MapPos> harborScratch = new();

    /// <summary>
    /// <c>NAI::MilitaryMap::UpdateCell</c> S 00586790 (read 2026-10-16): over the map cells of the 8 x 8 block on the map (x outer,
    /// y inner), the building anchored there (<c>FindBuildingAtOrNearest(cell, 0)</c>) when the slot owns it: <c>aiScore</c> into
    /// <see cref="MilitaryMapElement.Score"/>; <c>aiThreat</c>, for a territory building that is no depot and has a soldier limit
    /// <c>garrison · (aiThreat / soldierLimit)</c> (integer division first), into <see cref="MilitaryMapElement.Threat"/>, and
    /// into <see cref="MilitaryMapElement.ThreatUnfinished"/> while its effective construction (<c>Building::GetEffectiveConstruction</c>
    /// S 0055bf90: an upgrade's while one runs) has work left; a catapult type adds both to the catapult parts. A navy harbour on
    /// the cell (<c>HarborList::FindAtPos</c> S 005b5d20, the first in list order) owned by the slot adds the cell to the harbour
    /// list.
    /// <para>
    /// A building counts once, in the block of its anchor (disassembly read 2026-10-18): the lookup with radius 0 reads object
    /// layer 1 (S 005588e0), and <c>MapModifier::SetBuildingAtCell</c> S 006737d0, the only writer of that layer, is called with
    /// the building's anchor (+0x20/+0x24) by <c>ctor_Place</c> S 0055d980, <c>ctor_Transfer</c> S 0055d4e0, <c>PostLoad</c>
    /// S 0055c260 and <c>dtor</c> S 0055ce70. The other cells of a large footprint hold no building there, so a footprint that
    /// reaches into a neighbouring block adds nothing to it.
    /// </para>
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void UpdateCell(ComputerPlayerSystem ai, GridPos pos)
    {
        var map = ai.Map;
        var village = ai.Village;
        ai.World.TryGetSystem<NavySystem>(out var navy);
        ai.World.TryGetSystem<Core.Game.Military.MilitarySystem>(out var military);
        int threat = 0, unfinished = 0, score = 0, scoreCatapult = 0, threatCatapult = 0;
        var harbors = harborScratch;
        harbors.Clear();
        int x0 = pos.X * 8, y0 = pos.Y * 8;
        for (int x = x0; x < x0 + 8; x++)
            for (int y = y0; y < y0 + 8; y++)
            {
                var c = new MapPos(x, y);
                if (!map.InMap(c)) continue;
                if (village.BuildingAt(c) is { } b && b.Owner == Slot)
                {
                    var d = b.Definition;
                    score += d.Ai.Score;
                    int t = d.Ai.Threat;
                    if (d.Military.TerritoryBuilding && !d.Depot && d.Military.SoldierLimit != 0)
                        // the building's garrison policy (IGarrisonPolicy.Threat; the original's: garrison × (threat / limit))
                        t = military is not null ? military.Garrisons.ThreatOf(b, t) : b.Military.Garrison.Count * (t / d.Military.SoldierLimit);
                    threat += t;
                    if (b.EffectiveConstruction.IsUnderConstruction) unfinished += t;
                    if (d.Military.Catapult)
                    {
                        scoreCatapult += d.Ai.Score;
                        threatCatapult += t;
                    }
                }
                if (navy?.HarbourAt(c) is { } h && h.Owner == Slot) harbors.Add(c);
            }
        var e = At(pos);
        e.ScoreCatapult = scoreCatapult;
        e.Score = score;
        e.ThreatUnfinished = unfinished;
        e.Threat = threat;
        e.ThreatCatapult = threatCatapult;
        e.Harbors.Clear();
        e.Harbors.AddRange(harbors);
    }

    /// <summary>
    /// <c>MilitaryMap::HasNeighborWithNonzeroValue0</c> S 00586000: one of the 8 neighbours (<see cref="Neighbor"/>) inside the
    /// grid has a non-zero <see cref="MilitaryMapElement.Threat"/>.
    /// </summary>
    public bool HasNeighborWithNonzeroThreat(GridPos p)
    {
        for (int dir = 0; dir < 8; dir++)
        {
            var n = Neighbor(p, dir);
            if (Contains(n) && At(n).Threat != 0) return true;
        }
        return false;
    }

    /// <summary>
    /// <c>MilitaryMap::HasNeighborWithZeroValue4</c> S 00585f60: one of the 8 neighbours inside the grid has a zero
    /// <see cref="MilitaryMapElement.Score"/>.
    /// </summary>
    public bool HasNeighborWithZeroScore(GridPos p)
    {
        for (int dir = 0; dir < 8; dir++)
        {
            var n = Neighbor(p, dir);
            if (Contains(n) && At(n).Score == 0) return true;
        }
        return false;
    }

    /// <summary>
    /// <c>LowResPosition::GetNeighbor(dir)</c> S 00589ad0: 0 (−1, −1), 1 (0, −1), 2 (+1, −1), 3 (−1, 0), 4 (+1, 0), 5 (−1, +1),
    /// 6 (0, +1), 7 (+1, +1); any other value the position itself.
    /// </summary>
    public static GridPos Neighbor(GridPos p, int dir) => dir switch
    {
        0 => new(p.X - 1, p.Y - 1),
        1 => new(p.X, p.Y - 1),
        2 => new(p.X + 1, p.Y - 1),
        3 => new(p.X - 1, p.Y),
        4 => new(p.X + 1, p.Y),
        5 => new(p.X - 1, p.Y + 1),
        6 => new(p.X, p.Y + 1),
        7 => new(p.X + 1, p.Y + 1),
        _ => p,
    };

    /// <summary>
    /// <c>NAI::MilitaryMap::Store</c> S 005862c0: the tag <c>Ai Military Map</c> v0; initialized; width; height; every element
    /// (no count; S 00586370: the tag <c>AI Military Map Element</c> v2, the five values in offset order, the harbour cells); the
    /// cursor.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai Military Map", 0);
        w.Bool(Initialized);
        w.Int32(Width);
        w.Int32(Height);
        foreach (var e in elements)
        {
            w.Section("AI Military Map Element", 2);
            w.Int32(e.Threat);
            w.Int32(e.ThreatUnfinished);
            w.Int32(e.ThreatCatapult);
            w.Int32(e.ScoreCatapult);
            w.Int32(e.Score);
            w.Cells(e.Harbors);
        }
        AiSave.Grid(w, Cursor);
    }

    /// <summary>
    /// <c>NAI::MilitaryMap::Load</c> S 00587380: the grid resized to width × height fresh elements, each loaded
    /// (<c>MilitaryMapElement::Load</c> S 00586700: up to version 1 threat, unfinished threat and score, the catapult parts 0;
    /// the harbour cells from version 1), then the cursor.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("Ai Military Map", 0);
        Initialized = r.Bool();
        Width = r.Int32();
        Height = r.Int32();
        elements = Enumerable.Range(0, Math.Max(0, Width * Height)).Select(_ => new MilitaryMapElement()).ToArray();
        foreach (var e in elements)
        {
            int v = r.Section("AI Military Map Element", 0, 1, 2);
            e.Threat = r.Int32();
            e.ThreatUnfinished = r.Int32();
            if (v >= 2)
            {
                e.ThreatCatapult = r.Int32();
                e.ScoreCatapult = r.Int32();
            }
            e.Score = r.Int32();
            if (v > 0) e.Harbors.AddRange(r.Cells());
        }
        Cursor = AiSave.Grid(r);
    }
}
