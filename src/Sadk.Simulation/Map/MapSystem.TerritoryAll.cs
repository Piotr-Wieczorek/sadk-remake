using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <remarks>
/// <para>
/// The full territory recomputation (map-resources.md §3.6 "Full recomputation"), read in Ghidra 2026-10-16:
/// MapModifier::RecalcTerritoryAll S 00672f10, NMap::Territory::RecalcAll S 0067a3b0, RecalcFullMap S 00679ac0,
/// MapModifier::RefreshTerritoryAll S 00672eb0. Its only caller is the sacrifices' territory toggle (effect type 14).
/// </para>
/// </remarks>
public sealed partial class MapSystem
{
    /// <summary>
    /// <c>ai::map::MapModifier::RecalcTerritoryAll(anchor, notify)</c> S 00672f10: <c>NMap::Territory::RecalcAll</c> S 0067a3b0
    /// collects every territory source anew (<c>Territory_CollectSources</c> from cell (0, 0) with radius 0x7fffffff: every
    /// building with an active territory updater and a range above 0, at its current range, in the building vector's order; a
    /// building anchored on (0, 0) is left out), then <c>RecalcFullMap</c> S 00679ac0 gives every cell (x outer, y inner) the
    /// owner <c>map.cellOwner</c> gives (<see cref="ICellOwnerRule"/>, the original's <see cref="ComputeCellOwner"/>). A player who owned a cell that now has another owner is flagged, and with
    /// <c>notify</c> <see cref="NotifyLostTerritory"/> posts <c>!Lost Territory.</c> at <c>anchor</c>, as <see cref="RecalcArea"/>
    /// does. Then <see cref="RefreshTerritoryAll"/>.
    /// </summary>
    public void RecalcTerritoryAll(MapPos anchor, bool notify)
    {
        sourceScratch.Clear();
        if (World.TryGetSystem<VillageSystem>(out var village)) village.CollectTerritorySources(new MapPos(0, 0), int.MaxValue, sourceScratch);
        Span<bool> lost = stackalloc bool[PlayerTable.SlotCount];
        var rule = CellOwnerRule();
        for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
                SetCellOwner(new MapPos(x, y), OwnerOf(rule, new MapPos(x, y), sourceScratch), lost);
        NotifyLostTerritory(lost, notify, anchor);
        RefreshTerritoryAll();
    }

    /// <summary>
    /// <c>ai::map::MapModifier::RefreshTerritoryAll</c> S 00672eb0 (its <c>bEnabled</c> byte is 1 during a match): the border bits of
    /// the whole map, the whole construction map (through the map-update batch), the territory announcement for the whole map,
    /// <c>NNet::System::RemoveStreetsOutsideTerritory</c> S 00665750, and every building outside its owner's territory marked
    /// (<c>MarkBuildingsOutsideTerritoryNear((0, 0), 0x7fffffff)</c>).
    /// </summary>
    public void RefreshTerritoryAll()
    {
        RefreshTerritoryBorderBits(0, 0, Width, Height);
        World.MapBatch.InvalidateAllConstruction();
        var rect = new GridRect(0, 0, Width - 1, Height - 1).Clamp(Width, Height);
        if (!rect.IsEmpty) World.Emit(new MapChanged(MapLayer.Territory, rect));
        if (World.TryGetSystem<StreetNetSystem>(out var net)) net.RemoveStreetsOutsideTerritory();
        if (World.TryGetSystem<VillageSystem>(out var village)) village.MarkBuildingsOutsideTerritoryNear(new MapPos(0, 0), int.MaxValue);
    }
}
