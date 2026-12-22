using Core.Game.ReadModel.Queries;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What the game's own selection holds (<c>ai::game::Selection</c> +0x04, game-commands.md §2.4): presentation state in the
/// remake, never simulation state (sim-boundary.md §7).
/// </summary>
[ModApi]
public enum GameSelection
{
    None = 0,
    Building = 1,
    Flag = 2,
    Settler = 3,
    Street = 4,
    Ship = 5,
    ShipRoute = 6,
}

/// <summary>
/// The selected object: its kind and id.
/// </summary>
[ModApi]
public readonly record struct SelectionTarget(GameSelection Kind, EntityId Id)
{
    public static SelectionTarget None => new(GameSelection.None, EntityId.None);

    public bool IsNone => Kind == GameSelection.None;
}

/// <summary>
/// The names of the base game's info boxes (<see cref="InfoBoxes"/>): the selection kinds of <c>MenuSelection</c>
/// (<c>MenuSelection_ComputeSelectionKind</c> S 006156a0, ingame-ui.md §3.6, <c>MenuSelection +0x40</c>), each with the original's
/// number; <see cref="None"/> (−1) no box.
/// </summary>
[ModApi]
public static class SelectionKind
{
    public const string? None = null;
    /// <summary>0</summary>
    public const string ShipRoute = "core.game.shipRoute";
    /// <summary>1</summary>
    public const string Ship = "core.game.ship";
    /// <summary>2</summary>
    public const string Casern = "core.game.casern";
    /// <summary>3</summary>
    public const string TerritoryBuilding = "core.game.territoryBuilding";
    /// <summary>4</summary>
    public const string Construction = "core.game.construction";
    /// <summary>5</summary>
    public const string Flag = "core.game.flag";
    /// <summary>6: the attack slider, no box</summary>
    public const string Attack = "core.game.attack";
    /// <summary>7</summary>
    public const string Fight = "core.game.fight";
    /// <summary>8</summary>
    public const string SacrificeSelect = "core.game.sacrificeSelect";
    /// <summary>9</summary>
    public const string SacrificeRunning = "core.game.sacrificeRunning";
    /// <summary>0xa</summary>
    public const string Production = "core.game.production";
    /// <summary>0xb</summary>
    public const string ProductionPlain = "core.game.productionPlain";
    /// <summary>0xc: the build menu's box</summary>
    public const string CreateBuilding = "core.game.createBuilding";
    /// <summary>0xd</summary>
    public const string Depot = "core.game.depot";
    /// <summary>0xe</summary>
    public const string Catapult = "core.game.catapult";
    /// <summary>0xf</summary>
    public const string Mine = "core.game.mine";
    /// <summary>0x10</summary>
    public const string BuildingDefault = "core.game.buildingDefault";
    /// <summary>0x11</summary>
    public const string BuildingDefaultScholar = "core.game.buildingDefaultScholar";
    /// <summary>0x12</summary>
    public const string Street = "core.game.street";
    /// <summary>0x13</summary>
    public const string CreateFlag = "core.game.createFlag";
    /// <summary>0x14: the sacrifice panel's selection, no box</summary>
    public const string SacrificePanelSelect = "core.game.sacrificePanelSelect";
}

/// <summary>
/// The rules of the world click (ingame-ui.md §3.5, §3.6; camera-input-cutscenes.md §3.10): which object a click selects, the
/// selection kind it makes and the actions the kind puts on the buttons. Pure functions of the world's views, for the thread
/// that holds the world.
/// </summary>
[ReadsWorld]
public static class SelectionRules
{
    /// <summary>
    /// <c>Cursor::SelectAtCursor</c> S 00788370 on the clicked cell, the first match: a flag of the local player on the cell
    /// (<c>FindLocalPlayerFlagAtCell</c> S 00787bf0, <c>NNet::System::FindFlagAt</c>); the building the mouse ray hits
    /// (<c>PickVisibleEntityAtMouse</c> S 00787cc0, <see cref="WorldHits.Building"/>); a building on or next to the cell
    /// (<c>PickSelectableEntityAtCell</c> S 00787f40, <see cref="BuildingAtOrAdjacent"/>) that has a render instance
    /// (<paramref name="drawn"/>; every building without it), any owner; the ship the ray hits (<c>PickShipAtMouse</c>
    /// S 00787a30, <c>NNavy::System::FindShipByUnique</c>, any owner); the sea route whose buoy the ray hits
    /// (<c>PickShipRouteAtMouse</c> S 00787b00); the local player's street on the cell when it has both flags
    /// (<c>NNet::Street::HasBothFlags</c>).
    /// </summary>
    public static SelectionTarget Pick(IWorldView world, int local, MapPos cell, WorldHits hits, Func<EntityId, bool>? drawn = null)
    {
        if (world.Map is not { } map || !map.InMap(cell)) return SelectionTarget.None;
        var flag = map.ObjectAt(cell, EntityKind.Flag);
        if (flag.IsValid && world.TryGet<IFlagView>(flag, out var f) && f.Owner == local) return new(GameSelection.Flag, flag);
        if (hits.Building.IsValid) return new(GameSelection.Building, hits.Building);
        var building = BuildingAtOrAdjacent(world, cell);
        if (building.IsValid && (drawn?.Invoke(building) ?? true)) return new(GameSelection.Building, building);
        if (hits.Ship.IsValid && world.TryGet<IShipView>(hits.Ship, out _)) return new(GameSelection.Ship, hits.Ship);
        if (hits.Route.IsValid && world.TryGet<IShipRouteView>(hits.Route, out _)) return new(GameSelection.ShipRoute, hits.Route);
        var street = map.ObjectAt(cell, EntityKind.Street);
        if (street.IsValid && world.View<IStreetNetView>()?.Street(street) is { } s && s.Owner == local)
            return new(GameSelection.Street, street);
        return SelectionTarget.None;
    }

    /// <summary>
    /// <see cref="Pick(IWorldView, int, MapPos, WorldHits, Func{EntityId, bool})"/> with nothing hit by the mouse ray (a click
    /// given as a cell).
    /// </summary>
    public static SelectionTarget Pick(IWorldView world, int local, MapPos cell) => Pick(world, local, cell, WorldHits.None);

    /// <summary>
    /// The target <c>RefreshFromGameSelection</c> S 00617800 takes from the game's selection
    /// (<c>MenuSelection_MakeUniqueFromState</c> S 00615a10), which it changes for a ship: a ship on a route
    /// (<c>Movement +0x80</c> valid) selects the route (<c>Selection::SelectShipRoute</c>); else a ship whose construction names a
    /// building (<c>Construction +0x28</c>, the ship-building site while it is on the slipway) selects that building
    /// (<c>Selection::SelectBuilding</c>); else the ship stays. Every other target stays.
    /// </summary>
    public static SelectionTarget Resolve(IWorldView world, SelectionTarget target)
    {
        if (target.Kind != GameSelection.Ship || !world.TryGet<IShipView>(target.Id, out var ship)) return target;
        if (ship.Route.IsValid) return new(GameSelection.ShipRoute, ship.Route);
        if (ship.Shipyard.IsValid) return new(GameSelection.Building, ship.Shipyard);
        return target;
    }

    /// <summary>
    /// Whether the selected object exists: <c>MenuSelection::Update</c> S 006163f0 closes the box of one that is gone
    /// (<c>InfoBoxShip::Update</c> S 0063c100 and <c>InfoBoxShipRoute::Update</c> S 0063cb70 close theirs once the reference is
    /// invalid).
    /// </summary>
    public static bool Exists(IWorldView world, SelectionTarget t) => t.Kind switch
    {
        GameSelection.Flag => world.TryGet<IFlagView>(t.Id, out _),
        GameSelection.Building => world.TryGet<IBuildingView>(t.Id, out _),
        GameSelection.Street => world.View<IStreetNetView>()?.Street(t.Id) is not null,
        GameSelection.Ship => world.TryGet<IShipView>(t.Id, out _),
        GameSelection.ShipRoute => world.TryGet<IShipRouteView>(t.Id, out _),
        _ => true,
    };

    /// <summary>
    /// <c>NVillage::System::FindBuildingAtOrAdjacentCell</c> S 00558990: a cell with the grid bit <c>0x1</c> gives the building
    /// anchored on it; a cell with the bit <c>0x100</c> (part of a building's extent) gives the building anchored on one of its
    /// neighbours in directions 0, 1, 2 whose cell has the bit <c>0x1</c> and whose type's size has bit 2 set and bit 1 clear
    /// (a large building): the placement classes' <see cref="BuildMode.PlotLook.PickedFromExtent"/>, read through the looks of
    /// the base game's classes (<see cref="BuildMode.PlotLookSet.PickedFromExtent"/>; a mod's look of a base class counts).
    /// [TODO] a class of a mod is not seen here: the simulation thread's code has the world as a view, which does not name its
    /// mod set's classes.
    /// </summary>
    public static EntityId BuildingAtOrAdjacent(IWorldView world, MapPos cell)
    {
        if (world.Map is not { } map || !map.InMap(cell)) return EntityId.None;
        uint bits = map.GridStates[cell.Y * map.Width + cell.X];
        if ((bits & GridBits.Blocked) != 0) return map.ObjectAt(cell, EntityKind.Building);
        if ((bits & GridBits.Building) == 0) return EntityId.None;
        for (int dir = 0; dir < 3; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (!map.InMap(n) || (map.GridStates[n.Y * map.Width + n.X] & GridBits.Blocked) == 0) continue;
            var id = map.ObjectAt(n, EntityKind.Building);
            if (id.IsValid && world.TryGet<IBuildingView>(id, out var b) && b.Type?.Definition is BuildingDef def
                && BuildMode.PlotLooks.For(null).PickedFromExtent(def.Size))
                return id;
        }
        return EntityId.None;
    }

    /// <summary>
    /// <c>MenuSelection_ComputeSelectionKind</c> S 006156a0 (ingame-ui.md §3.6) for the selected object: a flag or street of the
    /// local player 5 / 0x12; a building by <see cref="BuildingKind"/>; a ship of the local player 1; a sea route 0 when its
    /// harbour A is set and the local player's, or else its harbour B is set and the local player's (a harbour's owner, <c>Harbor
    /// +0x08</c>); none (−1) otherwise. The kinds are the base boxes' names (<see cref="SelectionKind"/>, their numbers
    /// there).
    /// </summary>
    public static string? Compute(IWorldView world, int local, SelectionTarget target)
    {
        switch (target.Kind)
        {
            case GameSelection.Flag:
                return world.TryGet<IFlagView>(target.Id, out var f) && f.Owner == local ? SelectionKind.Flag : SelectionKind.None;
            case GameSelection.Street:
                return world.View<IStreetNetView>()?.Street(target.Id) is { } s && s.Owner == local ? SelectionKind.Street : SelectionKind.None;
            case GameSelection.Building:
                return world.TryGet<IBuildingView>(target.Id, out var b) ? BuildingKind(world, local, b) : SelectionKind.None;
            case GameSelection.Ship:
                return world.TryGet<IShipView>(target.Id, out var ship) && ship.Owner == local ? SelectionKind.Ship : SelectionKind.None;
            case GameSelection.ShipRoute:
                if (!world.TryGet<IShipRouteView>(target.Id, out var route)) return SelectionKind.None;
                return OwnsHarbour(world, route.HarbourA, local) || OwnsHarbour(world, route.HarbourB, local) ? SelectionKind.ShipRoute : SelectionKind.None;
            default:
                return SelectionKind.None;
        }
    }

    // a set harbour whose owner (Harbor +0x08) is the player
    static bool OwnsHarbour(IWorldView world, EntityId harbour, int player) =>
        harbour.IsValid && world.TryGet<IEntityView>(harbour, out var h) && h.Owner == player;

    /// <summary>
    /// The building rows of the table: territory buildings first (an enemy's (<c>Player::IsEnemyOf</c> S 005be280 of the local
    /// player towards the owner): 7 when the building's fight is active (<c>Fight::IsActive</c> S 00571090) and led by the local
    /// player, else 6; another player's: none; own: 4 while an upgrade runs, else 3 when no construction is pending), then every
    /// other building of the local player by its type's flags.
    /// </summary>
    public static string? BuildingKind(IWorldView world, int local, IBuildingView b)
    {
        var def = b.Type?.Definition as BuildingDef;
        bool own = b.Owner == local;
        if (def is { Military.TerritoryBuilding: true })
        {
            if (IsEnemy(world, local, b.Owner))
                return ActiveFightOf(world, b.Id) is { } fight && fight.AttackerPlayer == local ? SelectionKind.Fight : SelectionKind.Attack;
            if (!own) return SelectionKind.None;
            if (!def.Depot && b.Upgrading) return SelectionKind.Construction;
            if (!def.Depot && !b.UnderConstruction) return SelectionKind.TerritoryBuilding;
        }
        if (!own) return SelectionKind.None;
        if (b.UnderConstruction) return SelectionKind.Construction;
        if (def is null) return SelectionKind.BuildingDefault;
        if (def.Military.Catapult) return SelectionKind.Catapult;
        if (def.Military.Casern && !def.Depot) return SelectionKind.Casern;
        // the sacrifice, mine and scholar tests of the working mode, as the type's work behaviour answers them
        var work = world.View<IWorkBehaviourView>()?.TraitsOf(def) ?? default;
        // BuildingSacrifice_IsIdle S 00560c20: the select box while the site is ready (state 2), else the running box
        if (work.Sacrifice)
            return world.View<ISacrificesView>()?.BuildingState(b.Id) is { State: not 2 } ? SelectionKind.SacrificeRunning : SelectionKind.SacrificeSelect;
        if (work.Mine)
            return world.View<IPlayersView>()?.PlayerOf(b.Owner) is { MinesNeedFood: true } ? SelectionKind.Mine : SelectionKind.ProductionPlain;
        if (def.Production.Product.Good is { IsResolved: true })
            return def.Production.StockLimit < 1 ? SelectionKind.ProductionPlain : SelectionKind.Production;
        if (def.Production.PlantingDeposit is { IsResolved: true } d && d.Definition.Good is { IsResolved: true })
            return SelectionKind.ProductionPlain;
        if (def.Depot) return SelectionKind.Depot;
        return work.Scholar ? SelectionKind.BuildingDefaultScholar : SelectionKind.BuildingDefault;
    }

    /// <summary>
    /// <c>Player::IsEnemyOf</c> S 005be280 of the local player towards <paramref name="owner"/>, as the world answers it
    /// (<see cref="IPlayerView.IsEnemyOf"/>: <c>players.hostility</c>, the original's team formula in the base game: another index
    /// and another team, or no team); false when either is no player of the table.
    /// </summary>
    public static bool IsEnemy(IWorldView world, int local, int owner) =>
        PlayerTable.IsSlot(local) && PlayerTable.IsSlot(owner) && local != owner && world.View<IPlayersView>() is { } players
        && players.PlayerOf(local).IsEnemyOf(owner);

    /// <summary>
    /// The fight a building is the target of (<c>Military+0x70</c>) when it is active (<c>Fight::IsActive</c> S 00571090), else
    /// null.
    /// </summary>
    public static IFightView? ActiveFightOf(IWorldView world, EntityId building) =>
        world.TryGet<IMilitaryBuildingView>(building, out var m) && m.UnderAttackBy.IsValid
        && world.TryGet<IFightView>(m.UnderAttackBy, out var f) && f.Active ? f : null;

    /// <summary>
    /// <c>Building::GetDestroyBlockReason</c> S 0055cd40 (game-commands.md §3.4 0x20003) as far as the views hold it: 1 a
    /// headquarters type (its type is a store, a barracks and a territory building at once), 3 a type that is not
    /// player-buildable (construction time below 1); 2 (in a fight with the destroy countdown running) needs the military
    /// views and is not tested yet. 0 destroyable.
    /// </summary>
    public static int DestroyBlockReason(IBuildingView b)
    {
        if (b.Type?.Definition is not BuildingDef def) return 0;
        bool headquarters = def.Depot && def.Military.Casern && def.Military.TerritoryBuilding;
        if (headquarters) return 1;
        return def.Construction.ConstructionTime < 1 ? 3 : 0;
    }

    /// <summary>
    /// The actions <c>SetSelectionKind</c> S 00616f40 puts on buttons 1..4 for a kind (ingame-ui.md §3.6), null = hidden.
    /// <paramref name="cellInMap"/> is whether the menu selection's cell lies inside the map (kind 0xc);
    /// <paramref name="productionEnabled"/> picks 24 or 25 (kinds 0xa, 0xb, 0xf, 0x11); <paramref name="upgrading"/> adds the
    /// upgrade's cancel (30) to the construction box; <paramref name="soldierKind"/> is the military building's wanted kind
    /// (<c>Military+0x68</c>): 1 (bowmen) puts 13 "set to swordsmen" on button 3, else 14 "set to bowmen".
    /// </summary>
    public static string?[] Actions(string? kind, bool cellInMap, bool productionEnabled = true, bool upgrading = false, int soldierKind = 0)
    {
        string toggle = productionEnabled ? GameActions.ProductionPause : GameActions.ProductionResume;
        return kind switch
        {
            SelectionKind.ShipRoute => new[] { GameActions.ShipRouteStartExpedition, GameActions.ShipRouteStopExpedition, GameActions.ShipRouteFinishExpedition, null },
            SelectionKind.Casern => new[] { GameActions.BuildingDestroy, GameActions.CasernEnableTrainingSword, GameActions.CasernEnableTrainingBow, GameActions.CasernEnableUpgrading },
            SelectionKind.TerritoryBuilding => new[] { GameActions.BuildingDestroy, GameActions.BuildingUpgrade, soldierKind == 1 ? GameActions.MilitarySetToSwordsMen : GameActions.MilitarySetToBowMen, null },
            SelectionKind.Construction => new[] { GameActions.BuildingDestroy, GameActions.ConstructionPause, upgrading ? GameActions.UpgradeCancel : null, null },
            SelectionKind.Flag => new[] { GameActions.FlagDestroy, GameActions.FlagBuildStreet, null, null },
            SelectionKind.Attack => new[] { GameActions.AttackBegin, null, null, null },
            SelectionKind.Fight => new[] { GameActions.FightRetreat, null, null, null },
            SelectionKind.SacrificeSelect or SelectionKind.SacrificeRunning =>
                new[] { GameActions.BuildingDestroy, GameActions.SacrificeAbortSacrifice, GameActions.SacrificeStart, GameActions.SacrificeAbortResearch },
            SelectionKind.Production or SelectionKind.ProductionPlain or SelectionKind.Mine => new[] { GameActions.BuildingDestroy, toggle, null, null },
            SelectionKind.CreateBuilding => new[] { cellInMap ? GameActions.FlagCreate : null, null, null, null },
            SelectionKind.Depot => new[] { GameActions.BuildingDestroy, null, null, null },
            SelectionKind.Catapult => new[] { GameActions.BuildingDestroy, GameActions.CatapultPause, null, null },
            SelectionKind.BuildingDefault => new[] { GameActions.BuildingDestroy, null, null, null },
            SelectionKind.BuildingDefaultScholar => new[] { GameActions.BuildingDestroy, toggle, null, null },
            SelectionKind.Street => new[] { GameActions.StreetDestroy, GameActions.FlagCreate, null, null },
            SelectionKind.CreateFlag => new[] { GameActions.FlagCreate, null, null, null },
            SelectionKind.SacrificePanelSelect => new[] { GameActions.SacrificeAbortSacrifice, GameActions.SacrificeStart, GameActions.SacrificeAbortResearch, null },
            _ => new string?[4],
        };
    }

    /// <summary>
    /// <see cref="Actions(string?, bool, bool, bool, int)"/> for the menu selection's object now: its cell, and of a selected
    /// building its production switch, its upgrade and its military's wanted soldier kind (<c>Military+0x68</c>).
    /// <para>
    /// A remake addition for mods (mods.md §14): the original offers the upgrade (action 5) only on a territory building's
    /// menu, the only types its data gives an <c>upgrade</c>. Any other finished building of the local player that has an
    /// upgrade target gets it on the first free button of its menu, with the same block reasons
    /// (<c>Upgrade::GetBlockReason</c> S 005670c0) and command (0x2000F); the base game's menus do not change. The target is
    /// the rule <c>village.upgradeTarget</c>'s answer through the read model (<see cref="UpgradeTargetOf"/>), as the block
    /// reason and the command take it: a type's own <c>upgrade</c> (the archery mod's watchtower) or a mod's layer's target
    /// for a building whose type has none. A territory building keeps the upgrade on its second button whatever the rule
    /// answers; without a target its block reason is 1 and the button is disabled, as at the end of the original's chain.
    /// </para>
    /// </summary>
    public static string?[] ActionsFor(string? kind, MenuSelection selection)
    {
        var w = selection.World;
        IBuildingView? target = null;
        if (selection.Target.Kind == GameSelection.Building && w.TryGet<IBuildingView>(selection.Target.Id, out var t)) target = t;
        int soldierKind = target is not null && w.TryGet<IMilitaryBuildingView>(selection.Target.Id, out var m) ? m.SoldierKind : 0;
        var actions = Actions(kind, selection.CellInMap(selection.Cell), target?.ProductionEnabled ?? true, target?.Upgrading ?? false, soldierKind);
        if (target is not null && OffersUpgrade(kind, actions, selection.Answer(static s => new UpgradeTargetOf(s.Target.Id))))
            PutInFirstFree(actions, GameActions.BuildingUpgrade);
        return actions;
    }

    /// <summary>
    /// Whether a building's menu gets the upgrade beside the original's: a menu of the local player's own building (one that
    /// offers its destruction first; an enemy's attack or fight menu does not) other than the construction box, which has an
    /// upgrade target (<paramref name="upgradeTarget"/>: the read model's <see cref="UpgradeTargetOf"/>, the rule
    /// <c>village.upgradeTarget</c>).
    /// </summary>
    public static bool OffersUpgrade(string? kind, string?[] actions, RegistryEntry? upgradeTarget) =>
        kind != SelectionKind.Construction && actions.Length > 0 && actions[0] == GameActions.BuildingDestroy
        && upgradeTarget?.Definition is BuildingDef;

    static void PutInFirstFree(string?[] actions, string action)
    {
        if (Array.IndexOf(actions, action) >= 0) return;
        int free = Array.IndexOf(actions, null);
        if (free >= 0) actions[free] = action;
    }
}
