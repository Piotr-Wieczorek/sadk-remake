using Core.Game.ReadModel.Queries;
using Sadk.Engine.Simulation.ReadModel;
using Godot;
using Core.Game.Military;
using Core.Game.Military.Barracks;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// An action of the action buttons by name (mods.md §14.3; <c>nMenu::ActionButton</c>, ingame-ui.md §3.7, game-commands.md
/// §5.1): its availability for the selection with the failure code (<c>RefreshAvailability</c> S 00623da0), what it does
/// (<c>ExecuteAction</c> S 00623730: the typed command it sends, or its own step), whether it asks for a confirmation first,
/// the action a button shows instead (a toggle by the selected object's state), and its look: the icon's cell in the table of
/// <c>&lt;actionbuttons&gt;</c> (or an own picture), the red or green highlight and the tooltip. The failure texts are keyed by
/// the name (<c>&lt;Name&gt;_&lt;code&gt;</c> under <c>actionfailurecodes</c>), so the base game's actions are named as the
/// original's <c>g_ActionNames</c> (S 0087fe78).
/// <code><![CDATA[
/// ctx.Own(SelectionActions.Add(new SelectionAction("mymod.refill")
/// {
///     Tooltip = "!REFILL", Icon = (5, 1),
///     Availability = s => s.World.TryGet<IBuildingView>(s.Target.Id, out _) ? (true, 0) : (false, 1),
///     Command = s => new MyRefill(s.Target.Id.Value),
/// }, SelectionKind.Depot, SelectionKind.Production));
/// ]]></code>
/// </summary>
/// <param name="Name">the action's name, the key of the registry and of the failure texts</param>
[ModApi]
public sealed record SelectionAction(string Name)
{
    /// <summary>
    /// The original's action number (the index into <c>g_ActionNames</c>, 1..30), null for an action of the remake or a mod.
    /// </summary>
    public int? Original { get; init; }

    /// <summary>
    /// The button's tooltip, a text key (<c>g_IngameCommandNames</c> S 0087fb10 for the original's).
    /// </summary>
    public string Tooltip { get; init; } = "";

    /// <summary>
    /// The icon's (column, row) in the table of <c>&lt;actionbuttons&gt;</c> (S 00622f40 for the original's).
    /// </summary>
    public (int Column, int Row) Icon { get; init; }

    /// <summary>
    /// An own icon instead of the table's cell, null for the cell.
    /// </summary>
    public UiPicture? Picture { get; init; }

    /// <summary>
    /// The highlight is red (else green, <c>SetAction</c>).
    /// </summary>
    public bool Red { get; init; }

    /// <summary>
    /// The press opens a confirmation, and only its yes runs the action.
    /// </summary>
    public bool Confirm { get; init; }

    /// <summary>
    /// Whether the button can be pressed for the selection, and the failure code otherwise; always available when null.
    /// </summary>
    [ReadsWorld]
    public Func<MenuSelection, (bool Available, int Code)>? Availability { get; init; }

    /// <summary>
    /// The command the action sends for the selection (null sends nothing); used when <see cref="Run"/> is null.
    /// </summary>
    public Func<MenuSelection, IGameCommand?>? Command { get; init; }

    /// <summary>
    /// The action's own step instead of one command (a mode it begins, a chooser it opens).
    /// </summary>
    public Action<MenuSelection>? Run { get; init; }

    /// <summary>
    /// The action the button shows instead, by name (a toggle swaps by its object's state); itself when null.
    /// </summary>
    [ReadsWorld]
    public Func<MenuSelection, string>? Shown { get; init; }

    /// <summary>
    /// <see cref="Availability"/> for the selection.
    /// </summary>
    [ReadsWorld]
    public (bool Available, int Code) AvailableFor(MenuSelection selection) => Availability?.Invoke(selection) ?? (true, 0);

    /// <summary>
    /// Runs the action for the selection: <see cref="Run"/>, else <see cref="Command"/> sent.
    /// </summary>
    public void Execute(MenuSelection selection)
    {
        if (Run is { } run) run(selection);
        else if (Command?.Invoke(selection) is { } command) selection.Send(command);
    }

    /// <summary>
    /// The action a button of this action shows now (<see cref="Shown"/>).
    /// </summary>
    [ReadsWorld]
    public string ShownFor(MenuSelection selection) => Shown?.Invoke(selection) ?? Name;

    /// <summary>
    /// The icon's rectangle in the table: <c>start + (column, row) · spacing</c>, <c>size</c> (the shipped <c>start="576 288"</c>,
    /// <c>spacing="48 48"</c>, <c>size="44 45"</c> come from the layout).
    /// </summary>
    public Rect2 IconRect(Vector2 start, Vector2 spacing, Vector2 size) =>
        new(start.X + Icon.Column * spacing.X, start.Y + Icon.Row * spacing.Y, size.X, size.Y);

    /// <summary>
    /// The failure text key for a code (the <c>tag</c> of <c>&lt;Name&gt;_&lt;code&gt;</c> under <c>actionfailurecodes</c>, read
    /// once into a table, S 00624470), or null when the layout has none.
    /// </summary>
    public string? FailureText(IReadOnlyDictionary<string, string> failureTexts, int code) =>
        failureTexts.TryGetValue($"{Name}_{code}", out var t) ? t : null;

    /// <summary>
    /// The text key of a failure code the layout's texts lack (a code of a mod's own check, as a sacrifice rule's layer names
    /// its text: <see cref="Sadk.Engine.Simulation.ISacrificesView.RefusalText"/>), asked with the availability on the thread
    /// that holds the world; null for none. The button's tooltip takes the layout's text first (<see cref="FailureText"/>).
    /// </summary>
    [ReadsWorld]
    [ModApi(Since = "0.4")]
    public Func<MenuSelection, int, string?>? FailureOf { get; init; }

    /// <summary>
    /// <see cref="FailureOf"/> for the selection and an unavailable action's code.
    /// </summary>
    [ReadsWorld]
    [ModApi(Since = "0.4")]
    public string? FailureFor(MenuSelection selection, int code) => FailureOf?.Invoke(selection, code);
}

/// <summary>
/// The selection actions by name (mods.md §14.3, §14.5) and the actions mods add to a box by name: two registries. The base
/// game's are the original's (<see cref="GameActions"/>), registered by core.game's client entry.
/// <code><![CDATA[
/// SelectionActions.Add(ctx.Registrar, new SelectionAction("mymod.refill") { … }, SelectionKind.Depot);
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class SelectionActions
{
    /// <summary>
    /// The actions by name: an entry under a registered name replaces that action while it stands.
    /// </summary>
    public static readonly RegistryKey<SelectionAction> Registry = new("core.game.selectionActions");

    /// <summary>
    /// The actions added to boxes, each entry named <c>&lt;box&gt;/&lt;action&gt;</c> (<see cref="BoxActionName"/>): the action
    /// takes the button after the box's own actions (the added actions in the order of their names), past the original's four
    /// as well, where the panel grows its half circle (<see cref="ActionPanelRules.Geometry"/>).
    /// </summary>
    public static readonly RegistryKey<BoxAction> BoxActions = new("core.game.boxActions");

    /// <summary>
    /// The name of the entry that adds an action to a box.
    /// </summary>
    public static string BoxActionName(string box, string action) => box + "/" + action;

    /// <summary>
    /// Registers the action under its name and adds it to each of the boxes (selection kinds) named, for the registrar's owner:
    /// one entry of <see cref="Registry"/> and one of <see cref="BoxActions"/> per box.
    /// </summary>
    /// <param name="to">where it is registered and for whom (a mod's <c>ctx.Registrar</c>)</param>
    /// <param name="action">the action, with its availability and its command or step</param>
    /// <param name="boxes">the boxes whose buttons show it (<see cref="SelectionKind"/> or a mod's box)</param>
    public static void Add(Registrar to, SelectionAction action, params string[] boxes)
    {
        to.Register(Registry, action.Name, action);
        foreach (var box in boxes) to.Register(BoxActions, BoxActionName(box, action.Name), new BoxAction(box, action.Name));
    }

    static Registry<SelectionAction> actions => RegistrySet.Current.Get(Registry);

    /// <summary>
    /// The action of a name, null for none.
    /// </summary>
    public static SelectionAction? Find(string? name) => name is not null && actions.TryGet(name, out var a) ? a : null;

    /// <summary>
    /// The names registered.
    /// </summary>
    public static IReadOnlyList<string> Names => actions.Names;

    /// <summary>
    /// The actions added to the box of a name, in the order of their names.
    /// </summary>
    public static IEnumerable<string> AddedTo(string box)
    {
        foreach (var e in RegistrySet.Current.Get(BoxActions).Entries)
            if (e.Value.Box == box) yield return e.Value.Action;
    }
}

/// <summary>
/// The original's actions of its four action buttons (ingame-ui.md §3.7, game-commands.md §5.1), by their names in
/// <c>g_ActionNames</c> (31 strings, S 0087fe78, filled by S 007c81c0; 0, <c>Action_None</c>, is a hidden button), with their
/// tooltips (<c>g_IngameCommandNames</c> S 0087fb10, initialiser S 007c7e35), their icon cells (S 00622f40), their highlight
/// (red: <c>SetAction</c>) and their confirmation; their availability is <c>ActionButton::RefreshAvailability</c> S 00623da0 and
/// what they do <c>ExecuteAction</c> S 00623730, for the actions the remake has. The script override (<c>menu.allowActions</c>)
/// is not built.
/// </summary>
[ModApi]
public static class GameActions
{
    public const string ShipRouteStartExpedition = "Action_ShipRoute_StartExpedition";
    public const string ShipRouteStopExpedition = "Action_ShipRoute_StopExpedition";
    public const string ShipRouteFinishExpedition = "Action_ShipRoute_FinishExpedition";
    public const string BuildingDestroy = "Action_Building_Destroy";
    public const string BuildingUpgrade = "Action_Building_Upgrade";
    public const string ConstructionPause = "Action_Construction_Pause";
    public const string ConstructionResume = "Action_Construction_Resume";
    public const string FlagDestroy = "Action_Flag_Destroy";
    public const string FlagBuildStreet = "Action_Flag_BuildStreet";
    public const string FlagSendGeologist = "Action_Flag_SendGeologist";
    public const string AttackBegin = "Action_Attack_Begin";
    public const string FightRetreat = "Action_Fight_Retreat";
    public const string MilitarySetToSwordsMen = "Action_Military_SetToSwordsMen";
    public const string MilitarySetToBowMen = "Action_Military_SetToBowMen";
    public const string CasernEnableTrainingSword = "Action_Casern_EnableTraining_Sword";
    public const string CasernDisableTrainingSword = "Action_Casern_DisableTraining_Sword";
    public const string CasernEnableTrainingBow = "Action_Casern_EnableTraining_Bow";
    public const string CasernDisableTrainingBow = "Action_Casern_DisableTraining_Bow";
    public const string CasernEnableUpgrading = "Action_Casern_EnableUpgrading";
    public const string CasernDisableUpgrading = "Action_Casern_DisableUpgrading";
    public const string SacrificeAbortResearch = "Action_Sacrifice_AbortResearch";
    public const string SacrificeStart = "Action_Sacrifice_Start";
    public const string SacrificeAbortSacrifice = "Action_Sacrifice_AbortSacrifice";
    public const string ProductionPause = "Action_Production_Pause";
    public const string ProductionResume = "Action_Production_Resume";
    public const string CatapultPause = "Action_Catapult_Pause";
    public const string CatapultResume = "Action_Catapult_Resume";
    public const string StreetDestroy = "Action_Street_Destroy";
    public const string FlagCreate = "Action_Flag_Create";
    public const string UpgradeCancel = "Action_Upgrade_Cancel";

    /// <summary>
    /// The original's actions 1..30 (<see cref="SelectionAction.Original"/> their numbers); 10 (send a geologist) is not built:
    /// unavailable with code −1, no step.
    /// </summary>
    public static IReadOnlyList<SelectionAction> Original { get; } = new[]
    {
        Action(ShipRouteStartExpedition, 1, "!START EXPEDITION", (5, 2), red: false, confirm: false) with
            { Availability = s => RouteAvailability(s, 1), Command = s => RouteCommand(s, route => new AssignShipToRoute(route, s.Local)) },
        Action(ShipRouteStopExpedition, 2, "!STOP EXPEDITION", (6, 2), red: true, confirm: false) with
            { Availability = s => RouteAvailability(s, 2), Command = s => RouteCommand(s, route => new AbortExpedition(route, s.Local)) },
        Action(ShipRouteFinishExpedition, 3, "!FINISH EXPEDITION", (7, 2), red: false, confirm: false) with
            { Availability = s => RouteAvailability(s, 3), Command = s => RouteCommand(s, route => new FoundColony(route, s.Local)) },
        Action(BuildingDestroy, 4, "!DESTROY BUILDING", (8, 2), red: true, confirm: true) with
            { Availability = DestroyAvailability, Run = DestroyBuilding },
        Action(BuildingUpgrade, 5, "!UPGRADE BUILDING", (8, 3), red: false, confirm: false) with
            {
                // Upgrade::GetBlockReason S 005670c0 through the village's pure query
                Availability = s => Code(s.Answer(static s => new UpgradeBlockReason(s.Target.Id))),
                // SendStartUpgrade S 00781470: no test of its own, the executor tests the block reason
                Command = s => new StartUpgrade(s.Target.Id.Value),
            },
        Action(ConstructionPause, 6, "!PAUSE CONSTRUCTION", (1, 0), red: false, confirm: false) with
            { Command = s => new PauseConstruction(s.Target.Id.Value), Shown = ConstructionShown },
        Action(ConstructionResume, 7, "!RESUME CONSTRUCTION", (0, 0), red: false, confirm: false) with
            { Command = s => new ContinueConstruction(s.Target.Id.Value), Shown = ConstructionShown },
        Action(FlagDestroy, 8, "!REMOVE FLAG", (8, 1), red: true, confirm: true) with
            {
                Availability = s => Code(s.Answer(FlagRemoval)),
                // the block reason tested again when the action runs, asked of the thread that holds the world
                Run = s =>
                {
                    var flag = s.Target.Id;
                    s.Ask(new FlagRemoveBlockReason(flag), code =>
                    {
                        if (code == 0) s.Send(new RemoveFlag(flag.Value));
                    });
                },
            },
        Action(FlagBuildStreet, 9, "!BUILD STREET", (2, 2), red: false, confirm: false) with { Run = s => s.BeginStreetBuild() },
        Action(FlagSendGeologist, 10, "!SEND SCHOLAR", (1, 2), red: false, confirm: false) with { Availability = _ => (false, -1), Run = _ => { } },
        Action(AttackBegin, 11, "!BEGIN ATTACK", (3, 3), red: false, confirm: false) with { Availability = AttackAvailability, Run = BeginAttack },
        Action(FightRetreat, 12, "!RETREAT", (2, 3), red: true, confirm: true) with
            {
                Availability = RetreatAvailability,
                Run = RetreatFromFight,
            },
        Action(MilitarySetToSwordsMen, 13, "!SET TO SWORDSMEN", (5, -1), red: false, confirm: false) with
            { Availability = SoldierKindAvailability, Command = s => new ToggleSoldierKind(s.Target.Id.Value) },
        Action(MilitarySetToBowMen, 14, "!SET TO BOWMEN", (6, -1), red: false, confirm: false) with
            { Availability = SoldierKindAvailability, Command = s => new ToggleSoldierKind(s.Target.Id.Value) },
        Action(CasernEnableTrainingSword, 15, "!ENABLE SWORD TRAINING", (3, 4), red: false, confirm: false) with
            { Command = s => new ToggleCasernTraining(s.Target.Id.Value, 0), Shown = s => CasernShown(s, 0, CasernEnableTrainingSword) },
        Action(CasernDisableTrainingSword, 16, "!DISABLE SWORD TRAINING", (4, 4), red: false, confirm: false) with
            { Command = s => new ToggleCasernTraining(s.Target.Id.Value, 0), Shown = s => CasernShown(s, 0, CasernDisableTrainingSword) },
        Action(CasernEnableTrainingBow, 17, "!ENABLE BOW TRAINING", (5, 4), red: false, confirm: false) with
            { Command = s => new ToggleCasernTraining(s.Target.Id.Value, 1), Shown = s => CasernShown(s, 1, CasernEnableTrainingBow) },
        Action(CasernDisableTrainingBow, 18, "!DISABLE BOW TRAINING", (6, 4), red: false, confirm: false) with
            { Command = s => new ToggleCasernTraining(s.Target.Id.Value, 1), Shown = s => CasernShown(s, 1, CasernDisableTrainingBow) },
        Action(CasernEnableUpgrading, 19, "!ENABLE UPGRADING", (7, 4), red: false, confirm: false) with
            { Command = s => new ToggleCasernUpgrade(s.Target.Id.Value), Shown = s => CasernShown(s, 2, CasernEnableUpgrading) },
        Action(CasernDisableUpgrading, 20, "!DISABLE UPGRADING", (8, 4), red: false, confirm: false) with
            { Command = s => new ToggleCasernUpgrade(s.Target.Id.Value), Shown = s => CasernShown(s, 2, CasernDisableUpgrading) },
        Action(SacrificeAbortResearch, 21, "!SACRIFICE ABORT RESEARCH", (7, 6), red: true, confirm: true) with
            { Availability = s => SacrificeAvailability(s, 21), Command = s => new AbortSacrificeResearch(s.Target.Id.Value) },
        Action(SacrificeStart, 22, "!SACRIFICE START", (8, 5), red: false, confirm: false) with
            {
                Availability = s => SacrificeAvailability(s, 22), Run = StartSacrifice,
                FailureOf = static (s, _) => s.Answer(static s => new SacrificeActions(s.Target.Id)).StartText,
            },
        Action(SacrificeAbortSacrifice, 23, "!SACRIFICE ABORT", (8, 6), red: true, confirm: true) with
            {
                Availability = s => SacrificeAvailability(s, 23), Command = s => new AbortSacrifice(s.Target.Id.Value),
                FailureOf = static (s, _) => s.Answer(static s => new SacrificeActions(s.Target.Id)).AbortText,
            },
        Action(ProductionPause, 24, "!PRODUCTION PAUSE", (6, 1), red: false, confirm: false) with { Command = s => new ToggleProduction(s.Target.Id.Value) },
        Action(ProductionResume, 25, "!PRODUCTION RESUME", (5, 1), red: false, confirm: false) with { Command = s => new ToggleProduction(s.Target.Id.Value) },
        // the catapult's pause and resume: their availability is not built (unavailable, code −1); ExecuteAction sends the
        // production toggle 0x2000A
        Action(CatapultPause, 26, "!CATAPULT PAUSE", (0, 3), red: false, confirm: false) with
            { Availability = _ => (false, -1), Command = s => new ToggleProduction(s.Target.Id.Value) },
        Action(CatapultResume, 27, "!CATAPULT RESUME", (1, 3), red: false, confirm: false) with
            { Availability = _ => (false, -1), Command = s => new ToggleProduction(s.Target.Id.Value) },
        Action(StreetDestroy, 28, "!DESTROY STREET", (3, 2), red: true, confirm: true) with { Run = DestroyStreet },
        Action(FlagCreate, 29, "!CREATE FLAG", (7, 1), red: false, confirm: false) with
            { Availability = s => (s.CellInMap(s.Cell) && (s.ConstructionFlags(s.Cell) & ConstructionBits.Flag) != 0, 0), Run = CreateFlagAt },
        Action(UpgradeCancel, 30, "!CANCEL UPGRADE", (7, 3), red: true, confirm: false) with { Command = s => new CancelUpgrade(s.Target.Id.Value) },
    };

    /// <summary>
    /// Registers the original's actions (core.game's client entry).
    /// </summary>
    public static void Register(Registrar to)
    {
        foreach (var action in Original) to.Register(SelectionActions.Registry, action.Name, action);
    }

    static SelectionAction Action(string name, int original, string tooltip, (int, int) icon, bool red, bool confirm) =>
        new(name) { Original = original, Tooltip = tooltip, Icon = icon, Red = red, Confirm = confirm };

    static (bool Available, int Code) Code(int code) => (code == 0, code);

    // the flag's removal block reason, a standing question of the selection (sim-boundary.md §4.4)
    static IWorldQuery<int> FlagRemoval(MenuSelection s) => new FlagRemoveBlockReason(s.Target.Id);

    /// <summary>
    /// <c>RefreshAvailability</c> S 00623da0, cases 1..3, for the selected sea route and the local player: 1 available when
    /// <c>CanAssignShip</c> S 005baa90, the code <c>GetAssignShipBlockReason</c> S 005ba970; 2 when the player has an active
    /// expedition on the route (<c>HasActivePlayerExpeditionBool</c> S 005baa30), the code 1 when not
    /// (<c>HasNoActivePlayerExpedition</c> S 005baa10); 3 when <c>CanFoundColony</c> S 005baab0, the code
    /// <c>GetFoundColonyBlockReason</c> S 005baa50. Unavailable with code −1 without a selected route or the navy's queries.
    /// </summary>
    static (bool Available, int Code) RouteAvailability(MenuSelection s, int action)
    {
        // the game's selection's route (gameSelection->shipRoute)
        if (s.GameTarget.Kind != GameSelection.ShipRoute) return (false, -1);
        var codes = s.Answer(static s => new SeaRouteActions(s.GameTarget.Id, s.Local));
        if (!codes.Known) return (false, -1);
        return action switch
        {
            1 => Code(codes.AssignShip),
            2 => (codes.ActiveExpedition, codes.ActiveExpedition ? 0 : 1),
            _ => Code(codes.FoundColony),
        };
    }

    /// <summary>
    /// <c>ExecuteAction</c> S 00623730, cases 1..3: <c>nGame::System::SendCommand_2001A</c> S 00782d80, <c>_2001B</c> S 00782e40 and
    /// <c>_2001C</c> S 00782f00 with the local player's index: each sends only while the game's selection is a sea route with a
    /// valid id (<c>EventInt64_1Integer</c>: the route's unique, the player), <c>0x2001A</c> start, <c>0x2001B</c> stop,
    /// <c>0x2001C</c> found the colony. No test of the availability here; the executors test it.
    /// </summary>
    static IGameCommand? RouteCommand(MenuSelection s, Func<long, IGameCommand> make) =>
        s.GameTarget.Kind == GameSelection.ShipRoute && s.GameTarget.Id.IsValid ? make(s.GameTarget.Id.Value) : null;

    /// <summary>
    /// 4: <c>Building::GetDestroyBlockReason</c> S 0055cd40 as far as the views hold it (<see cref="SelectionRules.DestroyBlockReason"/>),
    /// −1 without a selected building.
    /// </summary>
    [ReadsWorld]
    static (bool Available, int Code) DestroyAvailability(MenuSelection s) =>
        Code(s.World.TryGet<IBuildingView>(s.Target.Id, out var site) ? SelectionRules.DestroyBlockReason(site) : -1);

    // 4: 0x20003, only for the local player's own destroyable building (the owner test of the original), asked of the thread
    // that holds the world when the action runs
    static void DestroyBuilding(MenuSelection s)
    {
        var building = s.Target.Id;
        int local = s.Local;
        s.Ask(w => w.TryGet<IBuildingView>(building, out var b) && b.Owner == local && SelectionRules.DestroyBlockReason(b) == 0, destroyable =>
        {
            if (destroyable) s.Send(new DestroyBuilding(building.Value));
        });
    }

    /// <summary>
    /// 6 / 7 swap by the selected site (resume when it is paused, S 00622f10).
    /// </summary>
    [ReadsWorld]
    static string ConstructionShown(MenuSelection s) =>
        s.Target.Kind == GameSelection.Building && s.World.TryGet<IBuildingView>(s.Target.Id, out var b) && b.Paused
            ? ConstructionResume : ConstructionPause;

    /// <summary>
    /// <c>ActionButton::RefreshAvailability</c> S 00623da0 for 13 / 14: <c>CanToggleSoldierKind</c> with the code of
    /// <c>GetToggleSoldierKindBlockReason</c> S 0055fe50. 13 / 14 do not swap: <c>SetSelectionKind</c> chose one by the kind at
    /// selection. The barracks toggles (15..20) are never disabled: they swap (<see cref="CasernShown"/>).
    /// </summary>
    static (bool Available, int Code) SoldierKindAvailability(MenuSelection s) =>
        Code(s.Answer(static s => new ToggleSoldierKindBlockReason(s.Target.Id)));

    /// <summary>
    /// The barracks' swaps of <c>RefreshAvailability</c> S 00623da0: 15 / 16 by the sword slot's switch
    /// (<c>SoldierTrainingSlot+4</c> of <c>+0x124 → +4</c>: off 15, on 16), 17 / 18 by the bow slot's, 19 / 20 by the
    /// promotion's (<c>+0x124 → +0x14</c>); without a selected barracks the button keeps its action. <c>ExecuteAction</c>
    /// S 00623730: 15 / 16 send <c>0x20018</c> with slot 0, 17 / 18 with slot 1, 19 / 20 <c>0x20019</c>; none tests anything first.
    /// </summary>
    [ReadsWorld]
    static string CasernShown(MenuSelection s, int part, string self)
    {
        var (enable, disable) = part switch
        {
            0 => (CasernEnableTrainingSword, CasernDisableTrainingSword),
            1 => (CasernEnableTrainingBow, CasernDisableTrainingBow),
            _ => (CasernEnableUpgrading, CasernDisableUpgrading),
        };
        if (s.Target.Kind != GameSelection.Building || !s.World.TryGet<ISoldierTrainingView>(s.Target.Id, out var t)) return self;
        bool on = part < 2 ? t.TrainingEnabled(part) : t.UpgradeEnabled;
        return on ? disable : enable;
    }

    /// <summary>
    /// 11 (begin attack): available when <c>Military_IsAttackAvailable</c> S 00575b50 holds for the selected building and the local
    /// player, the code <c>Attack::GetAttackAvailability</c> S 005759f0 (transient cache; the texts
    /// <c>Action_Attack_Begin_&lt;code&gt;</c>).
    /// </summary>
    static (bool Available, int Code) AttackAvailability(MenuSelection s) =>
        Code(s.Answer(static s => new Core.Game.ReadModel.Queries.AttackAvailability(s.Local, s.Target.Id)));

    /// <summary>
    /// 11: <c>AttackSlider::ExecuteAttack</c> S 00624700: with the target building found and a slider, the fraction
    /// (<see cref="AttackSlider.Fraction"/>) goes out as <c>0x2000D</c> for the selected building
    /// (<c>nGame::System::SendStartAttack</c> S 00781a00: only while a building is selected), then
    /// <c>MenuSelection::ResetAndRefresh(0)</c>.
    /// </summary>
    static void BeginAttack(MenuSelection s)
    {
        if (s.AttackSlider.Fraction() is not { } fraction) return;
        // SendStartAttack reads the game's selection (GameTarget)
        if (s.GameTarget.Kind == GameSelection.Building && s.GameTarget.Id.IsValid) s.Send(new StartAttack(s.GameTarget.Id.Value, fraction));
        s.ResetAndRefresh(refreshPanel: false);
    }

    /// <summary>
    /// 12 (retreat): available when the building's fight reference is valid, the fight active (<c>Fight::IsActive</c> S 00571090)
    /// and in phase 0 (<c>Military_IsField8A0Zero</c> S 00570d10), the code its phase (<c>Fight::GetPhase</c> S 005708a0; the
    /// texts <c>Action_Fight_Retreat_&lt;code&gt;</c>). The original reads the phase of an invalid fight reference too; the
    /// remake gives −1 there (no such fight exists while the box of kind 7 is open: its update closes it first). It sends
    /// <c>0x2000E</c> for the selected building when its fight is in phase 0, else nothing.
    /// </summary>
    [ReadsWorld]
    static (bool Available, int Code) RetreatAvailability(MenuSelection s) =>
        FightOf(s.World, s.Target) is { } f ? (f.Active && f.Phase == FightPhase.Fighting, (int)f.Phase) : (false, -1);

    // the selected building's fight (Military+0x70), whatever its state
    [ReadsWorld]
    static IFightView? FightOf(IWorldView w, SelectionTarget target) =>
        target.Kind == GameSelection.Building && w.TryGet<IMilitaryBuildingView>(target.Id, out var m) && m.UnderAttackBy.IsValid
        && w.TryGet<IFightView>(m.UnderAttackBy, out var f) ? f : null;

    // 12: 0x2000E only while the fight is in its fighting phase (ExecuteAction tests it again), asked of the thread that holds
    // the world when the action runs
    static void RetreatFromFight(MenuSelection s)
    {
        var target = s.Target;
        s.Ask(w => FightOf(w, target) is { Phase: FightPhase.Fighting }, fighting =>
        {
            if (fighting) s.Send(new Retreat(target.Id.Value));
        });
    }

    /// <summary>
    /// <c>ActionButton::RefreshAvailability</c> S 00623da0 for the sacrifice actions (game-commands.md §5.1): 21 while the owner's
    /// research runs (S 005611b0; code 1 otherwise), 22 when <c>CheckCanStart</c> is 0 (its code otherwise), 23 when
    /// <c>GetAbortOrCancelBlockReason</c> is 0 (its code otherwise). A code of a mod's layer has the text its rule names as
    /// the failure text (<see cref="SelectionAction.FailureOf"/>, <see cref="SacrificeActionCodes.StartText"/>), the one the
    /// command refuses with.
    /// </summary>
    static (bool Available, int Code) SacrificeAvailability(MenuSelection s, int action)
    {
        var codes = s.Answer(static s => new SacrificeActions(s.Target.Id));
        if (!codes.Known) return (false, -1);
        switch (action)
        {
            case 21:
                return codes.ResearchRuns ? (true, 0) : (false, 1);
            case 22:
                // the target chooser (Hud.SacrificeTargetPanel, ShowTargetChoice S 00627210) handles the request in a match; without
                // a handler a sacrifice aimed at other players cannot be started from the button
                if (codes.CanStart == 0 && !s.ChoosesSacrificeTargets
                    && codes.Definition is { Definition: SacrificeDef { Target: not SacrificeTarget.Owner } })
                    return (false, 0);
                return Code(codes.CanStart);
            default:
                return Code(codes.AbortOrCancel);
        }
    }

    /// <summary>
    /// 22: the target chooser for a definition whose target (<c>SacrificeProperty+0x7c</c>) is not 0, else <c>0x20026</c> with the
    /// owner's index (21 sends <c>0x20028</c>, 23 <c>0x20025</c>).
    /// </summary>
    static void StartSacrifice(MenuSelection s)
    {
        var site = s.Target.Id;
        // the site's owner and its sacrifice, asked of the thread that holds the world when the action runs
        s.Ask(w => w.TryGet<IBuildingView>(site, out var b) && w.View<ISacrificesView>()?.BuildingState(site) is { Definition: { } def }
            ? (Owner: b.Owner, Definition: def) : (Owner: -1, Definition: null), ordered =>
        {
            if (ordered.Definition is not { } def) return;
            if (def.Definition is SacrificeDef { Target: not SacrificeTarget.Owner }) s.RequestSacrificeTarget(site, def);
            else s.Send(new StartOrderedSacrifice(site.Value, ordered.Owner));
        });
    }

    // 28: in street placement the placement cancelled, else 0x20009 for the selected street
    static void DestroyStreet(MenuSelection s)
    {
        if (s.Mode == 3) s.Cancel(false);
        else s.Send(new RemoveStreet(s.Target.Id.Value));
    }

    // 29: a flag at the menu selection's cell; in street placement the placement ends silently
    static void CreateFlagAt(MenuSelection s)
    {
        s.Send(new CreateFlag(s.Cell.X, s.Cell.Y));
        if (s.Mode == 3) s.Cancel(true);
    }
}
