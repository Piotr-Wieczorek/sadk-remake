using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Expansion;

/// <summary>
/// <c>TerritoryMapElement</c> (0x30; ai-player.md §2.2): the AI cell covering a low-res cell and the seven bookkeeping counters of
/// the table in §2.2 (0 failed military orders, 1 attack results 2, 2 catapult "no place", 3 attack results 0/1, 4 caserns,
/// 5 attack results 1, 6 secondary targets).
/// </summary>
public sealed class TerritoryMapElement
{
    /// <summary>
    /// +0x08: the Unique of the AI cell covering it (−1 none).
    /// </summary>
    public EntityId CellId = EntityId.None;

    /// <summary>
    /// +0x10: <c>counters[7]</c> (u32), indexed by the constants below.
    /// </summary>
    public uint[] Counters { get; } = new uint[7];

    /// <summary>
    /// The indices of <see cref="Counters"/> (ai-player.md §2.2; the original names none): the failed military building orders at
    /// the place, the started attacks on a building there that ended without a capture (attack result 2), the catapult orders that
    /// found no place, the attack results 0 and 1, the caserns (and the casern orders that found no place), the attack results 1,
    /// the secondary attack targets still standing.
    /// </summary>
    public const int FailedMilitaryOrders = 0, AttacksWithoutCapture = 1, FailedCatapultOrders = 2, AttackMisses = 3, Caserns = 4,
        AttacksNotStarted = 5, StandingSecondaryTargets = 6;
}

/// <summary>
/// <c>NAI::TerritoryMap</c> (per computer player, <c>Player+0x28</c>; ai-player.md §2.2): the low-res (8 x 8) grid of
/// <see cref="TerritoryMapElement"/>. <c>Initialize</c> S 00591dd0 sizes it to <c>(mapW + 7) / 8</c> x <c>(mapH + 7) / 8</c> fresh
/// elements (no cell, counters 0); one AI cell covers 2 x 2 elements (<c>OnCellAdded</c> S 00591260, <c>OnCellRemoved</c>
/// S 00591330).
/// </summary>
public sealed class TerritoryMap
{
    TerritoryMapElement[] elements = Array.Empty<TerritoryMapElement>();

    public bool Initialized { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    public bool Contains(GridPos p) => p.X >= 0 && p.Y >= 0 && p.X < Width && p.Y < Height;

    /// <summary>
    /// <c>TerritoryMap::GetElement</c> S 00591210 (no clamp in the original). A position off the grid, a fault there, yields a
    /// scratch element here so a caller's write goes nowhere.
    /// </summary>
    public TerritoryMapElement At(GridPos p) => Contains(p) ? elements[p.Y * Width + p.X] : new TerritoryMapElement();

    /// <summary>
    /// S 00591dd0.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Initialize(int mapWidth, int mapHeight)
    {
        Width = (mapWidth + 7) / 8;
        Height = (mapHeight + 7) / 8;
        elements = Enumerable.Range(0, Width * Height).Select(_ => new TerritoryMapElement()).ToArray();
        Initialized = true;
    }

    /// <summary>
    /// <c>TerritoryMap::Reset</c> (from <c>Player::Deactivate</c> S 005839a0): the grid released.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Reset()
    {
        elements = Array.Empty<TerritoryMapElement>();
        Width = Height = 0;
        Initialized = false;
    }

    /// <summary>
    /// S 00591260 / S 00591330: the 2 x 2 elements from <c>(2x, 2y)</c> inside the grid get the cell's Unique, or −1.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void SetCell(AiCell cell, bool added)
    {
        for (int x = cell.Pos.X * 2; x < cell.Pos.X * 2 + 2; x++)
            for (int y = cell.Pos.Y * 2; y < cell.Pos.Y * 2 + 2; y++)
            {
                var p = new GridPos(x, y);
                if (Contains(p)) elements[y * Width + x].CellId = added ? cell.Id : EntityId.None;
            }
    }

    /// <summary>
    /// <c>NAI::TerritoryMap::Store</c> S 005915d0: the tag <c>Ai TerritoryMap</c> v0; initialized; width; height; per element (no
    /// count) the tag <c>AI TerritoryMap Element</c> v2, the cell's Unique and the 7 counters (u32).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai TerritoryMap", 0);
        w.Bool(Initialized);
        w.Int32(Width);
        w.Int32(Height);
        foreach (var e in elements)
        {
            w.Section("AI TerritoryMap Element", 2);
            w.Unique(e.CellId);
            foreach (uint c in e.Counters) w.UInt32(c);
        }
    }

    /// <summary>
    /// <c>NAI::TerritoryMap::Load</c> S 00591e90: the fields of <see cref="Save"/>, the grid resized to width × height fresh
    /// elements; an element's counters by its version (<c>TerritoryMapElement::Load</c> S 005910c0: 5 at version 0, 6 at 1, 7
    /// from 2; the others stay 0).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("Ai TerritoryMap", 0);
        Initialized = r.Bool();
        Width = r.Int32();
        Height = r.Int32();
        elements = Enumerable.Range(0, Math.Max(0, Width * Height)).Select(_ => new TerritoryMapElement()).ToArray();
        foreach (var e in elements)
        {
            int v = r.Section("AI TerritoryMap Element", 0, 1, 2);
            e.CellId = r.Unique();
            int n = v == 0 ? 5 : v == 1 ? 6 : 7;
            for (int i = 0; i < n; i++) e.Counters[i] = r.UInt32();
        }
    }
}

/// <summary>
/// <c>NAI::ResourceMapAdds</c> (per computer player, <c>Player+0x68</c>; ai-player.md §3.4, §3.8): one claim per cell of the
/// shared <see cref="ResourceMap"/>, the Unique of the need that claimed it (−1 free). <c>Initialize</c> S 00590190 sizes it to the
/// resource map's cells.
/// </summary>
public sealed class ResourceMapAdds
{
    EntityId[] claims = Array.Empty<EntityId>();
    int width;

    public bool Initialized { get; private set; }

    internal void Initialize(ResourceMap map)
    {
        width = map.Width;
        claims = Enumerable.Repeat(EntityId.None, map.Width * map.Height).ToArray();
        Initialized = true;
    }

    internal void Reset()
    {
        claims = Array.Empty<EntityId>();
        Initialized = false;
    }

    int Index(GridPos p) => p.Y * width + p.X;

    bool InRange(GridPos p) => p.X >= 0 && p.Y >= 0 && p.X < width && Index(p) < claims.Length;

    /// <summary>
    /// The claim of a resource cell (the element's Unique high word negative = free).
    /// </summary>
    public EntityId ClaimAt(GridPos p) => InRange(p) ? claims[Index(p)] : EntityId.None;

    public bool IsClaimed(GridPos p) => ClaimAt(p).Value >= 0;

    /// <summary>
    /// <c>ResourceMapAdds::ClaimCell</c> S 0058f030: the cell at the need's resource position gets the need's Unique.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void Claim(AiNeed n)
    {
        if (InRange(n.ResourcePos)) claims[Index(n.ResourcePos)] = n.Id;
    }

    /// <summary>
    /// <c>ResourceMapAdds::UnclaimCell</c> S 0058efc0: the cell at the need's resource position gets −1.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void Unclaim(AiNeed n)
    {
        if (InRange(n.ResourcePos)) claims[Index(n.ResourcePos)] = EntityId.None;
    }

    /// <summary>
    /// <c>ResourceMapAdds::FindBestOwnedCellInLowResCell(cellPos, need)</c> S 0058f770 (read 2026-10-16): over the 4 x 4 resource
    /// cells of an AI cell (x outer, y inner) that are valid, hold the need's mining good (<see cref="ResourceMapElements.GetTotalAmount"/>
    /// above 0) and are not claimed, the four corner map cells <c>(4x, 4y)</c>, <c>(4x + 4, 4y + 4)</c>, <c>(4x, 4y + 4)</c>,
    /// <c>(4x + 4, 4y)</c> (each clamped to the map) count when the player owns them and their map state has no bit 5 (border).
    /// Walking the cell's elements of the good: a map-table element (kind 1) with at least 2 counting corners and an amount above
    /// the best so far (from 0) makes the cell the best; any other kind with at least one counting corner returns the cell at
    /// once. The best cell, or (−1, −1).
    /// </summary>
    public GridPos FindBestOwnedCell(AiPlayer player, ResourceMap map, GridPos cellPos, int good)
    {
        var m = player.Map;
        int me = player.GamePlayer.Index, w = m.Width, h = m.Height;
        int bestAmount = 0;
        var best = GridPos.None;
        bool Counts(int x, int y)
        {
            var c = new MapPos(Math.Clamp(x, 0, w - 1), Math.Clamp(y, 0, h - 1));
            return m.TerritoryAt(c) == me && !m.HasBits(c, GridBits.Border);
        }
        for (int x = cellPos.X * 4; x < cellPos.X * 4 + 4; x++)
            for (int y = cellPos.Y * 4; y < cellPos.Y * 4 + 4; y++)
            {
                var p = new GridPos(x, y);
                if (!map.IsValid(p)) continue;
                var list = map.At(p);
                if (list.GetTotalAmount(good) <= 0 || IsClaimed(p)) continue;
                int cx = x * 4, cy = y * 4;
                foreach (var e in list.Items)
                {
                    if (e.ResourceId != good) continue;
                    if (e.SourceKind == 1)
                    {
                        int n = (Counts(cx, cy) ? 1 : 0) + (Counts(cx + 4, cy + 4) ? 1 : 0) + (Counts(cx, cy + 4) ? 1 : 0) + (Counts(cx + 4, cy) ? 1 : 0);
                        if (n > 1 && bestAmount < e.Amount)
                        {
                            best = p;
                            bestAmount = e.Amount;
                        }
                    }
                    else if (Counts(cx, cy) || Counts(cx + 4, cy + 4) || Counts(cx, cy + 4) || Counts(cx + 4, cy)) return p;
                }
            }
        return best;
    }

    /// <summary>
    /// <c>ResourceMapAdds::FindNearestUnclaimedCellInLowResCell(lowResPos, refPos, need)</c> S 0058edc0: over the 4 x 4 resource
    /// cells of a low-res resource cell (x outer, y inner) that are valid, hold the good and are unclaimed, the one whose map
    /// position <c>4 · cell</c> is nearest (hex distance, strictly) to <c>4 · refPos</c>; (−1, −1) when none.
    /// </summary>
    public GridPos FindNearestUnclaimedCell(ResourceMap map, GridPos lowResPos, GridPos refPos, int good)
    {
        var best = GridPos.None;
        int bestDistance = int.MaxValue;
        var reference = new MapPos(refPos.X * 4, refPos.Y * 4);
        for (int x = lowResPos.X * 4; x < lowResPos.X * 4 + 4; x++)
            for (int y = lowResPos.Y * 4; y < lowResPos.Y * 4 + 4; y++)
            {
                var p = new GridPos(x, y);
                if (!map.IsValid(p) || map.At(p).GetTotalAmount(good) <= 0 || IsClaimed(p)) continue;
                int d = HexGrid.Distance(new MapPos(x * 4, y * 4), reference);
                if (d < bestDistance)
                {
                    best = p;
                    bestDistance = d;
                }
            }
        return best;
    }

    /// <summary>
    /// <c>NAI::ResourceMapAdds::Store</c> S 0058f130: the tag <c>Ai ResourceMapAdds</c> v0; initialized; the count; per element
    /// (S 0058ec60) the tag <c>Ai ResourceMapAddsElement</c> v0, the claim's Unique, the byte +0x18 (always 0).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai ResourceMapAdds", 0);
        w.Bool(Initialized);
        w.Count(claims.Length);
        foreach (var c in claims)
        {
            w.Section("Ai ResourceMapAddsElement", 0);
            w.Unique(c);
            w.Bool(false);
        }
    }

    /// <summary>
    /// <c>NAI::ResourceMapAdds::Load</c> S 005901e0 with the element's S 0058eca0: the claims as saved. The grid's width is the
    /// shared resource map's (<see cref="SetWidth"/>, once that map is loaded: the original's object reads it through its
    /// pointer to the map).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("Ai ResourceMapAdds", 0);
        Initialized = r.Bool();
        int n = r.Count(24);
        claims = new EntityId[n];
        for (int i = 0; i < n; i++)
        {
            r.Section("Ai ResourceMapAddsElement", 0);
            claims[i] = r.Unique();
            r.Bool();
        }
    }

    internal void SetWidth(int value) => width = value;
}

/// <summary>
/// <c>NAI::LowResResourceMapAdds</c> (per computer player, <c>Player+0x6c</c>): two counters per cell of the shared
/// <see cref="LowResResourceMap"/>. <c>value0</c> (+0x04) is the ResourceSystem's failure counter (§3.8: halved on a successful,
/// raised on a failed expansion towards the cell); <c>value1</c> (+0x08) is the counter the ConstructionHunter's callback halves
/// (§7). <c>InitFromMap</c> S 0058eb50 sizes it to the low-res resource map's cells.
/// </summary>
public sealed class LowResResourceMapAdds
{
    uint[] value0 = Array.Empty<uint>(), value1 = Array.Empty<uint>();
    int width;

    public bool Initialized { get; private set; }

    internal void Initialize(LowResResourceMap map)
    {
        width = map.Width;
        value0 = new uint[map.Width * map.Height];
        value1 = new uint[map.Width * map.Height];
        Initialized = true;
    }

    internal void Reset()
    {
        value0 = value1 = Array.Empty<uint>();
        Initialized = false;
    }

    int Index(GridPos p) => p.X >= 0 && p.Y >= 0 && p.X < width && p.Y * width + p.X < value0.Length ? p.Y * width + p.X : -1;

    /// <summary>
    /// <c>LowResResourceMapAdds::GetElementAt(pos)</c> S 0058e150, <c>value0</c>; 0 off the grid (a fault in the original).
    /// </summary>
    public uint Failures(GridPos p) => Index(p) is var i and >= 0 ? value0[i] : 0;

    internal void SetFailures(GridPos p, uint v)
    {
        if (Index(p) is var i and >= 0) value0[i] = v;
    }

    public uint Value1(GridPos p) => Index(p) is var i and >= 0 ? value1[i] : 0;

    internal void SetValue1(GridPos p, uint v)
    {
        if (Index(p) is var i and >= 0) value1[i] = v;
    }

    /// <summary>
    /// <c>NAI::LowResResourceMapAdds::Store</c> S 0058e3a0: the tag <c>Ai LowResResourceMapAdds</c> v0; initialized; the count; per
    /// element (S 0058e200) the tag <c>Ai LowResResourceMapAddsElement</c> v1, the count 2 and the two values.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai LowResResourceMapAdds", 0);
        w.Bool(Initialized);
        w.Count(value0.Length);
        for (int i = 0; i < value0.Length; i++)
        {
            w.Section("Ai LowResResourceMapAddsElement", 1);
            w.UInt32(2);
            w.UInt32(value0[i]);
            w.UInt32(value1[i]);
        }
    }

    /// <summary>
    /// <c>NAI::LowResResourceMapAdds::Load</c> S 0058eba0 with the element's S 0058e250: version 0 holds <c>value0</c> only
    /// (<c>value1</c> 0); from version 1 a count and that many values from +0x04 on (the original writes past the element for a
    /// count above 2; here the values beyond the two are read and dropped). The width is the shared map's (<see cref="SetWidth"/>).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("Ai LowResResourceMapAdds", 0);
        Initialized = r.Bool();
        int n = r.Count(16);
        value0 = new uint[n];
        value1 = new uint[n];
        for (int i = 0; i < n; i++)
        {
            int v = r.Section("Ai LowResResourceMapAddsElement", 0, 1);
            if (v == 0)
            {
                value0[i] = r.UInt32();
                continue;
            }
            uint k = r.UInt32();
            for (uint j = 0; j < k; j++)
            {
                uint value = r.UInt32();
                if (j == 0) value0[i] = value;
                else if (j == 1) value1[i] = value;
            }
        }
    }

    internal void SetWidth(int value) => width = value;
}
