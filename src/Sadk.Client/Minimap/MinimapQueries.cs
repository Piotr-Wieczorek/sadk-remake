using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Minimap;

/// <summary>
/// The buildings of the minimap's object overlay (<c>UpdateObjectOverlay</c> S 005f4390), asked once per capture
/// (sim-boundary.md §4.4): every building that stands on its anchor cell's object layer 1 (S 005f4390 walks that layer), with
/// what the overlay draws of it and whether a chest lies on its cell (<c>LogicChestSystem::FindChestAt</c>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MinimapObjectsQuery : IWorldQuery<MinimapBuilding[]>
{
    /// <inheritdoc/>
    public MinimapBuilding[] Answer(IWorldView live)
    {
        if (live.Map is not { } map) return Array.Empty<MinimapBuilding>();
        var ids = new List<EntityId>();
        live.Query(EntityKind.Building, GridRect.All(map.Width, map.Height), ids);
        var chests = new List<EntityId>();
        var work = live.View<IWorkBehaviourView>();
        var found = new List<MinimapBuilding>(ids.Count);
        foreach (var id in ids)
        {
            if (!live.TryGet<IEntityView>(id, out var b) || b.Type?.Definition is not BuildingDef def) continue;
            if (map.ObjectAt(b.Cell, EntityKind.Building) != id) continue;
            chests.Clear();
            live.Query(EntityKind.Chest, new GridRect(b.Cell.X, b.Cell.Y, b.Cell.X, b.Cell.Y), chests);
            found.Add(new MinimapBuilding(b.Cell.X, b.Cell.Y, def.Military.TerritoryBuilding, def.Depot,
                work?.TraitsOf(def).Sacrifice == true, chests.Count > 0));
        }
        return found.ToArray();
    }
}

/// <summary>
/// A symbol the minimap draws from the world's state: its type in the symbol definitions, its cell and its opacity.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct MinimapWorldSymbol(int Type, int X, int Y, float Alpha);

/// <summary>
/// The answer of <see cref="MinimapSymbolsQuestion"/>: the symbols in the order they are drawn, filled again with every answer.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MinimapSymbolsShown
{
    /// <summary>The symbols, in drawing order.</summary>
    public readonly List<MinimapWorldSymbol> Symbols = new();
}

/// <summary>
/// The minimap's symbols of ships and fights, watched for as long as the minimap stands (sim-boundary.md §4.4).
/// <c>MiniMap::RenderSymbols</c> S 005f5bb0 items 1 to 3, in its order: the local player's finished ships (symbol 3: the
/// construction's remaining work 1 and 2 are both &lt;= 0), at the ship's cell; the fights the local player is a side of
/// (symbol 4), at the target building's anchor cell; then the other fights at half alpha, unless both sides are enemies of the
/// local player (<c>Player::IsEnemyOf</c> S 005be280); a fight counts once its target reference is bound. There is no fog test,
/// no blinking and no age.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MinimapSymbolsQuestion(int Local) : IWorldRefill<MinimapSymbolsShown>
{
    /// <inheritdoc/>
    public MinimapSymbolsShown Answer(IWorldView live, MinimapSymbolsShown? into)
    {
        var shown = into ?? new MinimapSymbolsShown();
        var list = shown.Symbols;
        list.Clear();
        if (live.Map is not { } map) return shown;
        var all = GridRect.All(map.Width, map.Height);
        var queried = new List<EntityId>();
        live.Query(EntityKind.Ship, all, queried);
        foreach (var id in queried)
            if (live.TryGet<IShipView>(id, out var s) && s.Owner == Local && s.Finished && !s.Cell.IsNone)
                list.Add(new MinimapWorldSymbol(3, s.Cell.X, s.Cell.Y, 1f));
        queried.Clear();
        live.Query(EntityKind.Fight, all, queried);
        foreach (var id in queried)
            if (live.TryGet<IFightView>(id, out var f) && f.Target.IsValid && !f.Cell.IsNone && (f.AttackerPlayer == Local || f.DefenderPlayer == Local))
                list.Add(new MinimapWorldSymbol(4, f.Cell.X, f.Cell.Y, 1f));
        foreach (var id in queried)
            if (live.TryGet<IFightView>(id, out var f) && f.Target.IsValid && !f.Cell.IsNone && f.AttackerPlayer != Local && f.DefenderPlayer != Local
                && !(Selection.SelectionRules.IsEnemy(live, Local, f.AttackerPlayer) && Selection.SelectionRules.IsEnemy(live, Local, f.DefenderPlayer)))
                list.Add(new MinimapWorldSymbol(4, f.Cell.X, f.Cell.Y, 0.5f));
        return shown;
    }
}
