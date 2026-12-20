using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <summary>
/// A territory source (<c>{x, y, player, radius}</c>, S 0067a260; map-resources.md §3.6): not stored, collected from the
/// buildings whenever needed.
/// </summary>
public readonly record struct TerritorySource(MapPos Cell, int Player, int Radius);

/// <remarks>
/// <para>
/// Territory (NMap::Territory with ai::map::MapModifier, map-resources.md §3.6): the owner grid recomputed around a source
/// that comes or goes, then the border bits, the construction flags, the announcement and the street and building checks
/// around it.
/// </para>
/// </remarks>
public sealed partial class MapSystem
{
    readonly List<TerritorySource> sourceScratch = new();

    /// <summary>
    /// <c>MapModifier::AddTerritorySource(cell, radius, owner, notify)</c> S 00673af0 → <c>NMap::Territory::AddSource</c>
    /// S 0067a260 (read 2026-10-16): with a radius other than 0, the source list is the new source first, then the sources the
    /// village collects around it (<c>Territory_CollectSources</c> S 0067a030), and the owner of every in-map cell of the
    /// spiral of <c>radius</c> is recomputed (<see cref="RecalcArea"/>); then <see cref="OnTerritoryChangedAt"/>.
    /// </summary>
    public void AddTerritorySource(MapPos cell, int radius, int player, bool notify)
    {
        if (radius != 0)
        {
            sourceScratch.Clear();
            sourceScratch.Add(new TerritorySource(cell, player, radius));
            if (World.TryGetSystem<VillageSystem>(out var village)) village.CollectTerritorySources(cell, radius, sourceScratch);
            RecalcArea(cell, radius, sourceScratch, notify);
        }
        OnTerritoryChangedAt(cell, radius);
    }

    /// <summary>
    /// <c>MapModifier::RemoveTerritorySource(cell, radius, owner)</c> S 00673b20 → <c>NMap::Territory::RemoveSource</c> S 0067a320
    /// (read 2026-10-16; the owner is not read): with a radius other than 0, the remaining sources collected (the collector
    /// leaves out the building anchored on <c>cell</c>, and the removed building has already left the vector) and the same
    /// spiral recomputed without notification; then <see cref="OnTerritoryChangedAt"/>. Its caller is the territory updater's
    /// destructor (<c>TerritoryUpdater::dtor</c> S 00565270, <see cref="VillageSystem"/>'s removal).
    /// </summary>
    public void RemoveTerritorySource(MapPos cell, int radius)
    {
        if (radius != 0)
        {
            sourceScratch.Clear();
            if (World.TryGetSystem<VillageSystem>(out var village)) village.CollectTerritorySources(cell, radius, sourceScratch);
            RecalcArea(cell, radius, sourceScratch, false);
        }
        OnTerritoryChangedAt(cell, radius);
    }

    /// <summary>
    /// <c>ai::map::MapModifier::DetectTerritoryContacts(center, radius, player)</c> S 00674ad0 (read 2026-10-16; players-victory.md
    /// §3.5): the ring at <c>radius + 1</c> around <c>center</c> (<see cref="HexGrid.Ring(MapPos, int)"/>, in-map cells only) is
    /// walked twice. The first walk counts, per foreign owner <c>o</c> that has not reached <paramref name="player"/>, its ring
    /// cells; each count is halved (integer division). The second walk counts each such cell down again, and where the count of
    /// <c>o</c> falls below 0 (its middle cell) the contact is recorded: <c>o.reached[player]</c> with <c>center</c> as its position,
    /// <c>player.reached[o]</c> with that ring cell, and <c>o.spotted[player]</c> (<c>Player::SetPlayerSpotted</c> S 005be2d0)
    /// when not set yet. Later cells of <c>o</c> find it reached and are skipped.
    /// </summary>
    public void DetectTerritoryContacts(MapPos center, int radius, int player)
    {
        if (!PlayerTable.IsSlot(player) || !World.TryGetSystem<PlayerTable>(out var players)) return;
        var owner = players[player];
        Span<int> count = stackalloc int[PlayerTable.SlotCount];
        foreach (var c in HexGrid.Ring(center, radius + 1))
        {
            if (!InMap(c)) continue;
            int o = territory[c.Y * Width + c.X];
            if (o != -1 && o != player && PlayerTable.IsSlot(o) && !players[o].HasReached(player)) count[o]++;
        }
        for (int i = 0; i < count.Length; i++) count[i] /= 2;
        foreach (var c in HexGrid.Ring(center, radius + 1))
        {
            if (!InMap(c)) continue;
            int o = territory[c.Y * Width + c.X];
            if (o == -1 || o == player || !PlayerTable.IsSlot(o)) continue;
            var other = players[o];
            if (other.HasReached(player) || --count[o] >= 0) continue;
            other.SetReached(player, center);
            owner.SetReached(o, c);
            if (!other.HasSpotted(player)) other.SetSpotted(player);
        }
    }

    /// <summary>
    /// The territory's message key (<c>TerritoryLostFlags::NotifyLostTerritory</c> S 006797f0).
    /// </summary>
    public static string LostTerritoryMessage => "!Lost Territory.";

    /// <summary>
    /// The message type of <see cref="LostTerritoryMessage"/> (S 006797f0).
    /// </summary>
    public static int LostTerritoryMessageType => 1;

    // the message's one empty argument, shared by every post (a read-only list: no post can change it)
    static readonly IReadOnlyList<string> EmptyArgument = [""];

    /// <summary>
    /// <c>NMap::Territory::RecalcArea</c> S 00679960 (read 2026-10-16): every in-map cell of the spiral of <c>radius</c>, in
    /// spiral order, takes the owner <c>map.cellOwner</c> gives (<see cref="ICellOwnerRule"/>, the original's
    /// <see cref="ComputeCellOwner"/>). A player who owned a cell that now has another owner is flagged
    /// (<c>TerritoryLostFlags</c>; a cell without an owner before, or with the same owner, flags no one); then
    /// <see cref="NotifyLostTerritory"/> at <c>center</c>. A step of <see cref="AddTerritorySource"/> and
    /// <see cref="RemoveTerritorySource"/>: [decision: closed — a step of the source operations; a cell's owner is the rule's]
    /// </summary>
    void RecalcArea(MapPos center, int radius, List<TerritorySource> sources, bool notify)
    {
        Span<bool> lost = stackalloc bool[PlayerTable.SlotCount];
        var rule = CellOwnerRule();
        foreach (var c in HexGrid.SpiralWalk(center, radius))
            if (InMap(c)) SetCellOwner(c, OwnerOf(rule, c, sources), lost);
        NotifyLostTerritory(lost, notify, center);
    }

    /// <summary>
    /// The match's <c>map.cellOwner</c> when a mod layers it, null while it is the base game's alone: resolved once per
    /// recomputation.
    /// </summary>
    ICellOwnerRule? CellOwnerRule()
    {
        var slot = World.Rules.Slot<ICellOwnerRule>();
        return slot.IsBase ? null : slot.Top;
    }

    // a cell's owner by the rule (null: the original's formula), a mod's answer checked
    static int OwnerOf(ICellOwnerRule? rule, MapPos c, List<TerritorySource> sources)
    {
        if (rule is null) return ComputeCellOwner(c, sources);
        int owner = rule.Owner(new CellOwnerQuery(c, sources));
        if (owner != -1 && !PlayerTable.IsSlot(owner))
            throw new InvalidOperationException($"map.cellOwner answered {owner} for cell {c}: an owner is -1 or a player slot 0..{PlayerTable.SlotCount - 1}");
        return owner;
    }

    /// <summary>
    /// The owner write of <c>RecalcArea</c> S 00679960 and <c>RecalcFullMap</c> S 00679ac0: the new owner stored; a previous owner
    /// other than −1 and the new one is flagged.
    /// </summary>
    void SetCellOwner(MapPos c, int owner, Span<bool> lost)
    {
        int i = c.Y * Width + c.X;
        int old = territory[i];
        territory[i] = owner;
        if (old != -1 && old != owner && old >= 0 && old < lost.Length) lost[old] = true;
    }

    /// <summary>
    /// <c>ai::map::TerritoryLostFlags::NotifyLostTerritory(pos)</c> S 006797f0 (read 2026-10-16): only with <c>notify</c> (set by
    /// <c>TerritoryUpdater::Activate</c>'s source and by the sacrifices' full recomputation); for players 0..7 in order, each
    /// flagged player gets <see cref="LostTerritoryMessage"/> (type 1, an empty argument) at <paramref name="pos"/> unless a
    /// message of that type and key is already pending on the cell (<c>PlayerMessages_FindNearForPlayer(1, player, key, pos, 1)</c>
    /// S 005c01b0: the argument not compared, the pending one not refreshed). <paramref name="lost"/> is indexed by player; a mod
    /// that writes the territory itself (<see cref="SetTerritory"/>) tells the players who lost cells with it.
    /// </summary>
    [ModApi]
    public void NotifyLostTerritory(ReadOnlySpan<bool> lost, bool notify, MapPos pos)
    {
        if (!notify) return;
        for (int p = 0; p < lost.Length; p++)
            if (lost[p])
                World.Emit(new MessagePosted(p, LostTerritoryMessage, LostTerritoryMessageType, pos)
                {
                    Args = EmptyArgument, UnlessPending = true, MatchKeyOnly = true,
                });
    }

    /// <summary>
    /// <c>Territory_ComputeCellOwner</c> S 00679510 (read 2026-10-16): the first source in list order nearer than 3 owns the
    /// cell at once; otherwise each source whose (doubled below distance 5) radius reaches the cell offers
    /// <c>(float)r / (float)(d·d)</c> to its player, who keeps the largest offer; the owner is the player with the largest
    /// influence above 0, the lower index on a tie (strict comparison while scanning 0..7); −1 without one.
    /// </summary>
    public static int ComputeCellOwner(MapPos cell, IReadOnlyList<TerritorySource> sources)
    {
        Span<float> influence = stackalloc float[PlayerTable.SlotCount];
        foreach (var s in sources)
        {
            int d = HexGrid.Distance(s.Cell, cell);
            if (d < 3) return s.Player;
            int r = d < 5 ? s.Radius * 2 : s.Radius;
            float f = (float)r / (float)(d * d);
            if (d <= r && influence[s.Player] < f) influence[s.Player] = f;
        }
        int best = -1;
        float bestValue = 0f;
        for (int p = 0; p < PlayerTable.SlotCount; p++)
            if (bestValue < influence[p])
            {
                bestValue = influence[p];
                best = p;
            }
        return best;
    }

    /// <summary>
    /// <c>MapModifier::OnTerritoryChangedAt(cell, radius)</c> S 00673a50 (read 2026-10-16; its <c>bEnabled</c> byte is 1 during a
    /// match): the border bits of the half-open square <c>cell ± (radius + 2)</c>, the construction flags of the spiral of
    /// <c>radius + 4</c>, the territory announcement (the original's <c>TerritoryChanged</c> has no rectangle; here the square
    /// that holds every cell the change can touch), the foreign streets and the buildings outside territory within
    /// <c>radius + 4</c>.
    /// </summary>
    public void OnTerritoryChangedAt(MapPos cell, int radius)
    {
        int b = radius + 2;
        RefreshTerritoryBorderBits(cell.X - b, cell.Y - b, cell.X + b, cell.Y + b);
        World.MapBatch.InvalidateConstruction(cell, radius + 4, Width, Height);
        var rect = new GridRect(cell.X - b, cell.Y - b, cell.X + b - 1, cell.Y + b - 1).Clamp(Width, Height);
        if (!rect.IsEmpty) World.Emit(new MapChanged(MapLayer.Territory, rect));
        if (World.TryGetSystem<StreetNetSystem>(out var net)) net.RemoveForeignStreetsInRadius(cell, radius + 4);
        if (World.TryGetSystem<VillageSystem>(out var village)) village.MarkBuildingsOutsideTerritoryNear(cell, radius + 4);
    }

    /// <summary>
    /// <c>MapCellUpdater::RefreshTerritoryBorderBits(x0, y0, x1, y1)</c> S 0067b910: for every in-map cell of the half-open
    /// rectangle <c>x0 ≤ x &lt; x1</c>, <c>y0 ≤ y &lt; y1</c>, bit 0x20 is set when the cell is a border cell and cleared otherwise.
    /// </summary>
    public void RefreshTerritoryBorderBits(int x0, int y0, int x1, int y1)
    {
        statesDirty.Mark(new GridRect(x0, y0, x1 - 1, y1 - 1));
        for (int y = Math.Max(0, y0); y < Math.Min(y1, Height); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(x1, Width); x++)
            {
                int i = y * Width + x;
                if (IsTerritoryBorderCell(new MapPos(x, y))) gridStates[i] |= GridBits.Border;
                else gridStates[i] &= ~GridBits.Border;
            }
    }

    /// <summary>
    /// <c>MapCellUpdater::IsTerritoryBorderCell</c> S 0067b5a0 (map-resources.md §3.3): the cell has an owner and one of its six
    /// neighbours lies outside the map or has another owner.
    /// </summary>
    public bool IsTerritoryBorderCell(MapPos cell)
    {
        int owner = territory[cell.Y * Width + cell.X];
        if (owner == -1) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (!InMap(n) || territory[n.Y * Width + n.X] != owner) return true;
        }
        return false;
    }
}
