using Sadk.Engine.Mods;
using Sadk.Engine.Content;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The original's info boxes (<c>CreateInfoBoxes</c> S 006167b0, ingame-ui.md §3.6) as <see cref="IInfoBox"/>es: per selection
/// kind (<see cref="SelectionKind"/>) its layout element, its members, its actions (<see cref="ISelectionActionsRule"/>,
/// whose base is <see cref="SelectionRules.Actions(string?, bool, bool, bool, int)"/>, <c>SetSelectionKind</c> S 00616f40) and
/// its per-frame keep test; registered by core.game's client entry.
/// </summary>
public static class OriginalInfoBoxes
{
    /// <summary>
    /// The boxes, in the order of the original's kinds 0..0x14.
    /// </summary>
    public static IReadOnlyList<IInfoBox> All { get; } = new IInfoBox[]
    {
        // InfoBoxShipRoute::Update S 0063cb70 and InfoBoxShip::Update S 0063c100 close their box once the reference is invalid
        // (MenuSelection's test of a gone object)
        Box(SelectionKind.ShipRoute, "infoboxShipRoute", ShipBoxPart.RouteMembers, () => new ShipBoxPart(route: true)),
        Box(SelectionKind.Ship, "infoboxShip", ShipBoxPart.ShipMembers, () => new ShipBoxPart(route: false)),
        Box(SelectionKind.Casern, "infoboxCasern", MilitaryBoxPart.CasernMembers, () => new MilitaryBoxPart(casern: true)),
        // InfoBoxTerritoryBuilding::Update S 0063a4b0: an upgrade runs (the construction box takes over)
        Box(SelectionKind.TerritoryBuilding, "infoboxTerritoryBuilding", MilitaryBoxPart.TerritoryMembers, () => new MilitaryBoxPart(casern: false),
            s => KeepsBuilding(s, static (b, _) => !b.Upgrading)),
        // InfoBoxConstruction::Update S 006397e0: the effective construction (Building::GetConstruction S 0055bf90, the upgrade's
        // while one runs) has no work left and no upgrade runs (Building+0x104 → +8): the site is finished, or an upgrade ended
        Box(SelectionKind.Construction, "infoboxConstruction", ConstructionBoxPart.Members, () => new ConstructionBoxPart(),
            s => KeepsBuilding(s, static (b, _) => b.Upgrading || b.RemainingA > 0f || b.RemainingB > 0f)),
        Box(SelectionKind.Flag, "infoboxFlag", FlagBoxPart.Members, () => new FlagBoxPart()),
        // kind 6 has no box: SetSelectionKind binds the attack slider to the selected building, updates its labels and shows it
        new InfoBox(SelectionKind.Attack, null, null)
        {
            ActionsOf = s => s.Decisions.Actions.Actions(new SelectionActionsQuery(SelectionKind.Attack, s)),
            OnSelected = s => s.AttackSlider.Bind(s.Target.Kind == GameSelection.Building ? s.Target.Id : EntityId.None),
        },
        // InfoBoxFight::Update S 006382e0: it stays while the selection is a building whose fight reference is valid and whose
        // fight is active
        Box(SelectionKind.Fight, "infoboxFight", Array.Empty<BoxMember>(), () => new FightBoxPart(),
            s => KeepsBuilding(s, static (b, s) => SelectionRules.ActiveFightOf(s.World, b.Id) is not null)),
        // the sacrifice boxes choose again every frame (S 00637340, S 00636d80)
        Box(SelectionKind.SacrificeSelect, "infoboxSacrificeSelect", SacrificeBoxPart.SelectMembers, () => new SacrificeBoxPart(select: true), rechooses: true),
        Box(SelectionKind.SacrificeRunning, "infoboxSacrificeRunning", SacrificeBoxPart.RunningMembers, () => new SacrificeBoxPart(select: false), rechooses: true),
        Box(SelectionKind.Production, "infoboxProduction", ProductionBoxPart.Members, () => new ProductionBoxPart(), s => KeepsBuilding(s, ProductionKeeps)),
        Box(SelectionKind.ProductionPlain, "infoboxProduction", ProductionBoxPart.Members, () => new ProductionBoxPart(), s => KeepsBuilding(s, ProductionKeeps)),
        // the build menu shows the create-building box (BuildMenuView)
        new InfoBox(SelectionKind.CreateBuilding, "infoboxCreateBuilding", null)
        {
            ActionsOf = s => s.Decisions.Actions.Actions(new SelectionActionsQuery(SelectionKind.CreateBuilding, s)),
        },
        Box(SelectionKind.Depot, "infoboxDepot", DepotBoxPart.Members, () => new DepotBoxPart()),
        // InfoBoxCatapult::Update S 006329f0: the type is no catapult (property +0xb0)
        Box(SelectionKind.Catapult, "infoboxCatapult", CatapultBoxPart.Members, () => new CatapultBoxPart(),
            s => KeepsBuilding(s, static (b, _) => b.Type?.Definition is BuildingDef { Military.Catapult: true })),
        Box(SelectionKind.Mine, "infoboxMine", ProductionBoxPart.Members, () => new ProductionBoxPart(), s => KeepsBuilding(s, ProductionKeeps)),
        Box(SelectionKind.BuildingDefault, "infoboxBuildingDefault", BuildingDefaultBoxPart.Members, () => new BuildingDefaultBoxPart()),
        Box(SelectionKind.BuildingDefaultScholar, "infoboxBuildingDefault", BuildingDefaultBoxPart.Members, () => new BuildingDefaultBoxPart()),
        Box(SelectionKind.Street, "infoboxStreet", Array.Empty<BoxMember>(), () => new FrameBoxPart()),
        Box(SelectionKind.CreateFlag, "infoboxCreateFlag", Array.Empty<BoxMember>(), () => new FrameBoxPart()),
        // kind 0x14 has no box of its own
        new InfoBox(SelectionKind.SacrificePanelSelect, null, null)
        {
            ActionsOf = s => s.Decisions.Actions.Actions(new SelectionActionsQuery(SelectionKind.SacrificePanelSelect, s)),
        },
    };

    /// <summary>
    /// Registers the boxes (core.game's client entry).
    /// </summary>
    public static void Register(Registrar to)
    {
        foreach (var box in All) to.Register(InfoBoxes.Registry, box.Name, box);
    }

    // a box of the original: its actions by SetSelectionKind's table; its keep test, which the thread that holds the world runs
    // with its copy of the selection (a gone object is MenuSelection's own test, the boxes' invalid-selection branch)
    static InfoBox Box(string name, string element, IReadOnlyList<BoxMember> members, Func<InfoBoxPart> open,
                       [ReadsWorld] Func<MenuSelection, bool>? keeps = null, bool rechooses = false) =>
        new(name, element, open)
        {
            Members = members,
            ActionsOf = s => s.Decisions.Actions.Actions(new SelectionActionsQuery(name, s)),
            KeepsWhen = keeps,
            Rechooses = rechooses,
        };

    // a keep test on the selected building: another selection keeps the box, and so does a building that is gone
    [ReadsWorld]
    static bool KeepsBuilding(MenuSelection s, Func<IBuildingView, MenuSelection, bool> keeps) =>
        s.Target.Kind != GameSelection.Building || !s.World.TryGet<IBuildingView>(s.Target.Id, out var b) || keeps(b, s);

    // InfoBoxProduction::Update S 00635c50 (production and mine): the type has no product (HasGoods(0)) and no planted deposit
    // (PropertyKeyD4_GetField3C −1)
    [ReadsWorld]
    static bool ProductionKeeps(IBuildingView b, MenuSelection _) =>
        b.Type?.Definition is not BuildingDef def
        || def.Production.Product.Good is { IsResolved: true }
        || def.Production.PlantingDeposit is { IsResolved: true } d && d.Definition.Good is { IsResolved: true };
}
