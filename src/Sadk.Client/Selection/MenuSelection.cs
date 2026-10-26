using Core.Game.Navy;
using Core.Game.Net;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The world-click state machine of the game screen (<c>nMenu::MenuSelection</c>, ingame-ui.md §2.9, §3.5-§3.7) without its
/// views: the mode (1 normal, 2 build placement, 3 street placement), the selected object and its selection kind, the clicked
/// cell, the actions on the four buttons with their availability, the pending confirmation and the street placement mode
/// (<see cref="StreetBuildMode"/>). Everything here is presentation state (sim-boundary.md §7); it reaches the simulation only
/// through the commands it hands to <c>submit</c>. The build menu's part of mode 2 is the build controller's.
/// </summary>
public sealed partial class MenuSelection
{
    readonly Func<IWorldView> world;
    readonly Func<MapPos, uint> flags;
    readonly Func<IGameCommand, bool> submit;
    readonly CommandRegistry? commands;
    readonly int[] actions = new int[4];
    readonly List<IGameCommand> outbox = new();

    /// <param name="world">the world's views (valid between two advances)</param>
    /// <param name="local">the local player</param>
    /// <param name="flags">the local player's construction flags of a cell</param>
    /// <param name="submit">sends a command of the local player; false when it was dropped</param>
    /// <param name="commands">the mod set's commands, for the commands sent by original id whose types live in another part of
    /// core.game; null leaves those buttons unavailable</param>
    public MenuSelection(Func<IWorldView> world, int local, Func<MapPos, uint> flags, Func<IGameCommand, bool> submit, CommandRegistry? commands)
    {
        this.world = world;
        Local = local;
        this.flags = flags;
        this.submit = submit;
        this.commands = commands;
    }

    public int Local { get; }

    /// <summary>
    /// The world's views the selection reads (valid between two advances).
    /// </summary>
    public IWorldView World => world();

    /// <summary>
    /// +0x88: 1 normal, 2 build placement, 3 street placement.
    /// </summary>
    public int Mode { get; set; } = 1;

    /// <summary>
    /// +0x40: the selection kind (<see cref="SelectionKind"/>), −1 none.
    /// </summary>
    public int Kind { get; private set; } = SelectionKind.None;

    /// <summary>
    /// The game's selection (<c>ai::game::Selection</c>).
    /// </summary>
    public SelectionTarget Target { get; private set; } = SelectionTarget.None;

    /// <summary>
    /// The object the scene marks (<c>PushSelectionToScene</c> S 00615bb0, which <c>RefreshFromGameSelection</c> S 00617800 calls
    /// before <c>MenuSelection_MakeUniqueFromState</c> S 00615a10 resolves a ship to its route or site): the clicked ship stays
    /// marked as a ship though the box shows its route. None after a reset (<c>ResetSelection</c> clears the scene's cell).
    /// </summary>
    public SelectionTarget SceneTarget { get; private set; } = SelectionTarget.None;

    /// <summary>
    /// +0x8c / +0x90: the cell of the last click (<see cref="MapPos.None"/> none).
    /// </summary>
    public MapPos Cell { get; private set; } = MapPos.None;

    /// <summary>
    /// The actions on buttons 1..4 (0 hidden).
    /// </summary>
    public IReadOnlyList<int> Actions => actions;

    /// <summary>
    /// The street placement mode while one exists (it may outlive mode 3 until the simulation answers its cancel).
    /// </summary>
    public StreetBuildMode? Street { get; private set; }

    /// <summary>
    /// The action whose confirmation is open (0 none).
    /// </summary>
    public int PendingConfirmation { get; private set; }

    /// <summary>
    /// The selection kind or the selected object changed (the info box and the buttons follow).
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// <c>SetSelectionKind</c> with <c>refreshPanel</c>: the action panel opens at the cursor.
    /// </summary>
    public event Action? PanelRequested;

    /// <summary>
    /// The action panel closes (<c>ResetSelection</c>, unless a confirmation is open).
    /// </summary>
    public event Action? PanelClosed;

    /// <summary>
    /// The selection picture follows the selection (<c>UpdatePreviewImage</c> S 00615990): a click's
    /// <c>RefreshFromGameSelection</c> S 00617800 raises it with the object selected (none when the click selected nothing),
    /// <c>ResetSelection</c> S 00615d10 with none (the layout's <c>noSelectionTexture</c>).
    /// </summary>
    public event Action<SelectionTarget>? PreviewRequested;

    /// <summary>
    /// A sound of the interface (<c>uiClick0</c>, <c>uiCancel</c>), by name; the match plays it on the interface bus
    /// (<c>UiResourceManager::PlaySoundByName</c> S 00494180).
    /// </summary>
    public event Action<string>? Sound;

    /// <summary>
    /// The commands sent, in order (the last <see cref="MaxSent"/>), for the tests and the debug output.
    /// </summary>
    public List<IGameCommand> Sent { get; } = new();

    const int MaxSent = 64;

    /// <summary>
    /// A left click on the world in mode 1 (<c>HandleClick</c> S 00617910 after <c>Cursor::SelectAtCursor</c>): the object on
    /// the cell is selected (<see cref="SelectionRules.Pick(IWorldView, int, MapPos, WorldHits, Func{EntityId, bool})"/>, with what
    /// the mouse ray hit and whether a building has a render instance), resolved as <c>RefreshFromGameSelection</c> S 00617800
    /// resolves the game's selection (<see cref="SelectionRules.Resolve"/>: a ship on a route selects the route) and its kind set
    /// with the panel; true when an info box or an object is selected now, so the click goes no further (the build controller
    /// then reads the cell's construction flags).
    /// </summary>
    public bool SelectAt(MapPos c, WorldHits hits, Func<EntityId, bool>? drawn = null)
    {
        Cell = c;
        var w = world();
        // Cursor::SelectAtCursor S 00788370: the game's selection reset (Selection::ResetHandles S 00535040) and given the object
        // picked, then RefreshFromGameSelection takes it as the target
        GameTarget = SelectionRules.Pick(w, Local, c, hits, drawn);
        RefreshFromGame(refreshPanel: true);
        return !Target.IsNone || Kind != SelectionKind.None;
    }

    /// <summary>
    /// <see cref="SelectAt(MapPos, WorldHits, Func{EntityId, bool})"/> with nothing hit by the mouse ray (a click given as a cell).
    /// </summary>
    public bool SelectAt(MapPos c) => SelectAt(c, WorldHits.None);

    /// <summary>
    /// <c>RefreshFromGameSelection(refreshPanel, focusCell = 0)</c> S 00617800 after the game's selection was given an object
    /// directly rather than picked at a cell (<c>SacrificePanel::OnItemClicked</c> S 00624bd0: <c>Selection::SelectBuilding</c>):
    /// the object becomes the target, the selection picture follows it, and its kind is set (<c>MenuSelection_ComputeSelectionKind</c>
    /// S 006156a0), with the action panel when <paramref name="refreshPanel"/>. The cell is left as it is.
    /// </summary>
    public void RefreshFrom(SelectionTarget target, bool refreshPanel)
    {
        GameTarget = target;
        RefreshFromGame(refreshPanel);
    }

    /// <summary>
    /// The game's own selection (<c>ai::game::Selection</c>, <c>g_pGameSystem->selection</c>: its kind and object reference), held
    /// apart from the menu selection's <see cref="Target"/>: <c>ResetSelection</c> S 00615d10 and <c>MenuSelection::Cancel</c>
    /// S 006162e0 leave it; <c>Cursor::SelectAtCursor</c> S 00788370 (a left click in mode 1) and
    /// <c>SacrificePanel::OnItemClicked</c> S 00624bd0 (in every mode, <see cref="SelectGame"/>) replace it. Its readers:
    /// <c>RefreshFromGameSelection</c> S 00617800 (<see cref="ResetAndRefresh"/>), <c>SendStartAttack</c> S 00781a00,
    /// <c>SendToggleGoodFlag</c> S 00781720 and <c>InfoBox::UpdateHelpText</c> S 006316e0.
    /// </summary>
    public SelectionTarget GameTarget { get; private set; } = SelectionTarget.None;

    /// <summary>
    /// <c>Selection::ResetHandles</c> S 00535040 then <c>Selection::SelectBuilding</c> S 005351b0 (kind 1, the building's
    /// reference): the game's selection becomes <paramref name="target"/>; the menu selection is not touched.
    /// </summary>
    public void SelectGame(SelectionTarget target) => GameTarget = target;

    /// <summary>
    /// <c>RefreshFromGameSelection(refreshPanel, focusCell = 0)</c> S 00617800: the game's selection (<see cref="GameTarget"/>)
    /// becomes the target (an object that no longer exists gives none and kind −1), the selection picture follows it and its kind
    /// is set, with the panel when <paramref name="refreshPanel"/>.
    /// </summary>
    public void RefreshFromGame(bool refreshPanel)
    {
        // PushSelectionToScene S 00615bb0 marks the game's selection before MenuSelection_MakeUniqueFromState S 00615a10 resolves
        // a ship on a route to the route, one on its slipway to its site, and makes that the game's selection
        SceneTarget = GameTarget;
        GameTarget = SelectionRules.Resolve(world(), GameTarget);
        var target = GameTarget;
        if (target.IsNone || !Exists(target)) target = SelectionTarget.None;
        Target = target;
        PreviewRequested?.Invoke(Target);
        SetKind(Target.IsNone ? SelectionKind.None : SelectionRules.Compute(world(), Local, Target), refreshPanel);
    }

    /// <summary>
    /// Sets the menu selection's cell (<c>+0x8c</c>/<c>+0x90</c>) without selecting anything (<c>SacrificePanel::OnItemClicked</c>
    /// S 00624bd0 writes it after the refresh).
    /// </summary>
    public void SetCell(MapPos c) => Cell = c;

    /// <summary>
    /// <c>SelectCell</c> S 00617770: the cell becomes the menu selection's cell and gets the cell box, 0x12 (street) in street
    /// placement, else 0x13 (create flag).
    /// </summary>
    public void SelectCell(MapPos c)
    {
        Cell = c;
        SetKind(Mode == 3 ? SelectionKind.Street : SelectionKind.CreateFlag, refreshPanel: true);
    }

    /// <summary>
    /// <c>BeginBuildPlacement</c> S 006176d0's part here: mode 2 and the create-building box (0xc) for the cell.
    /// </summary>
    public void BeginBuildPlacement(MapPos c)
    {
        Cell = c;
        Mode = 2;
        SetKind(SelectionKind.CreateBuilding, refreshPanel: true);
    }

    /// <summary>
    /// <c>SetSelectionKind</c> S 00616f40: the attack slider hidden, the four actions of the kind (kind 6 binds the attack slider
    /// to the selected building, updates its labels and shows it); the box changes with the kind; with
    /// <paramref name="refreshPanel"/> the panel opens.
    /// </summary>
    public void SetKind(int kind, bool refreshPanel)
    {
        AttackSlider.Hide();
        if (kind == SelectionKind.Attack) AttackSlider.Bind(Target.Kind == GameSelection.Building ? Target.Id : EntityId.None);
        Kind = kind;
        IBuildingView? target = null;
        if (Target.Kind == GameSelection.Building && world().TryGet<IBuildingView>(Target.Id, out var t)) target = t;
        int soldierKind = target is not null && world().TryGet<IMilitaryBuildingView>(Target.Id, out var m) ? m.SoldierKind : 0;
        var a = SelectionRules.Actions(kind, CellInMap(Cell), target?.ProductionEnabled ?? true, target?.Upgrading ?? false, soldierKind);
        a.CopyTo(actions, 0);
        Changed?.Invoke();
        if (refreshPanel && kind != SelectionKind.None) PanelRequested?.Invoke();
    }

    /// <summary>
    /// <c>ResetSelection</c> S 00615d10: no target, kind −1, the confirmation closed, the panel closed, the actions 0, the cell
    /// −1. The mode stays.
    /// </summary>
    public void Reset()
    {
        Target = SelectionTarget.None;
        SceneTarget = SelectionTarget.None;
        Kind = SelectionKind.None;
        PendingConfirmation = 0;
        Array.Clear(actions);
        Cell = MapPos.None;
        PanelClosed?.Invoke();
        PreviewRequested?.Invoke(Target);
        Changed?.Invoke();
    }

    /// <summary>
    /// <c>MenuSelection::Cancel</c> S 006162e0: the sound <c>uiCancel</c> unless silent, mode 1, the street mode cancelled when
    /// it has waypoints and is not cancelled yet (deferred when silent), the selection reset.
    /// </summary>
    public void Cancel(bool silent)
    {
        if (!silent) Sound?.Invoke("uiCancel");
        Mode = 1;
        if (Street is { Cancelled: false, Ended: false } s && s.Waypoints.Count > 0)
        {
            s.Cancel(silent, outbox);
            Flush();
        }
        Reset();
    }

    /// <summary>
    /// A left click in street placement (mode 3): with no street mode it is consumed; else
    /// <see cref="StreetBuildMode.HandleClick"/> and its result: accepted → <c>uiClick0</c> and the panel closed; refused →
    /// <c>uiCancel</c>; the last waypoint again → reset and the street box for the cell (0x12); the start → cancel.
    /// </summary>
    public StreetClick? ClickInStreetMode(MapPos c)
    {
        Cell = c;
        if (Street is not { Ended: false } s) return null;
        var r = s.HandleClick(c, outbox);
        Flush();
        switch (r)
        {
            case StreetClick.Accepted:
                Sound?.Invoke("uiClick0");
                PanelClosed?.Invoke();
                break;
            case StreetClick.Refused:
                Sound?.Invoke("uiCancel");
                break;
            case StreetClick.LastWaypoint:
                Reset();
                SelectCell(c);
                break;
            case StreetClick.Start:
                Cancel(false);
                break;
        }
        return r;
    }

    /// <summary>
    /// A right click on the world (<c>HandleRightClick</c> S 00617bc0) in modes 1 and 3 [known] (mode 2, the build placement,
    /// is the build controller's, which owns the box it shows again):
    /// <list type="bullet">
    /// <item>mode 3 with no street mode: consumed, nothing else happens;</item>
    /// <item>mode 3 with a street plan that cannot be completed (<see cref="StreetBuildMode.PlanCanComplete"/>, S 0078b180: the
    /// planner's construction active and <c>CanComplete</c>): cancelled (<see cref="Cancel"/>, which resets the selection and so
    /// closes the panel), consumed;</item>
    /// <item>mode 3 with a plan that can be completed: the mode stays (<see cref="Update"/> ends it on the next frame), the action
    /// panel closes (<c>CloseUnlessConfirming</c> S 005f0510), not consumed;</item>
    /// <item>any other mode: the selection resets and the panel closes, not consumed. The original's mode 4 takes this path with
    /// the mode set to 1 first; the remake has no mode 4.</item>
    /// </list>
    /// </summary>
    /// <returns>
    /// whether the press is consumed (the original's return value: <c>nMenu::Game::OnMouseButton1Down</c> S 005eab40 hands it to
    /// the widget tree, which then stops offering the press to the widgets behind the game screen; the camera's look-around
    /// starts either way, S 00786e70, and the window layer ignores it, S 00401f30)
    /// </returns>
    public bool RightClick()
    {
        if (Mode != 3)
        {
            Reset();
            return false;
        }
        if (Street is not { } s) return true;
        if (!s.PlanCanComplete)
        {
            Cancel(false);
            return true;
        }
        PanelClosed?.Invoke();
        return false;
    }

    /// <summary>
    /// Once a frame (<c>MenuSelection::Update</c> S 006163f0): street placement stays only while the street mode exists, has
    /// waypoints, is valid, its plan cannot be completed yet and it was not cancelled; otherwise it is cancelled (with its
    /// sound). An info box whose object is gone closes (the boxes' per-frame update).
    /// </summary>
    public void Update()
    {
        if (Mode == 3)
        {
            if (Street is not { Ended: false, Cancelled: false } s || s.Waypoints.Count == 0 || !s.IsValid || s.PlanCanComplete)
                Cancel(false);
        }
        if (!Target.IsNone && !Exists(Target)) Reset();
        else if (Mode == 1 && !BoxKeepsTarget()) ResetAndRefresh(refreshPanel: false);
        RefreshSacrificeKind();
        if (Street is { Ended: true }) Street = null;
    }

    /// <summary>
    /// <c>MenuSelection::ResetAndRefresh</c> S 00617db0: <see cref="Reset"/> (<c>ResetSelection</c> S 00615d10), then in mode 1
    /// <c>RefreshFromGameSelection(refreshPanel, focusCell = 0)</c> S 00617800: the game's selection, which the reset leaves
    /// alone (<c>ai::game::Selection</c>, <see cref="GameTarget"/>), becomes the target again, the selection
    /// picture follows it and its kind is set (<c>SetSelectionKind</c>), with the panel when <paramref name="refreshPanel"/>.
    /// The cell stays −1.
    /// </summary>
    public void ResetAndRefresh(bool refreshPanel)
    {
        Reset();
        if (Mode != 1) return;
        RefreshFromGame(refreshPanel);
    }

    /// <summary>
    /// The building boxes' per-frame updates close their box with <see cref="ResetAndRefresh"/>(0) when the selected building no
    /// longer fits it, so the box of its new kind opens:
    /// <list type="bullet">
    /// <item><description>construction (<c>InfoBoxConstruction::Update</c> S 006397e0): the effective construction
    /// (<c>Building::GetConstruction</c> S 0055bf90, the upgrade's while one runs) has no work left and no upgrade runs
    /// (<c>Building+0x104 → +8</c>): the site is finished, or an upgrade ended;</description></item>
    /// <item><description>territory building (<c>InfoBoxTerritoryBuilding::Update</c> S 0063a4b0): an upgrade runs (the construction
    /// box takes over);</description></item>
    /// <item><description>catapult (<c>InfoBoxCatapult::Update</c> S 006329f0): the type is no catapult (property <c>+0xb0</c>);</description></item>
    /// <item><description>fight (<c>InfoBoxFight::Update</c> S 006382e0): the building's fight is gone or no longer active
    /// (<see cref="FightBoxKeepsTarget"/>);</description></item>
    /// <item><description>production and mine (<c>InfoBoxProduction::Update</c> S 00635c50): the type has no product
    /// (<c>HasGoods(0)</c>) and no planted deposit (<c>PropertyKeyD4_GetField3C</c> −1).</description></item>
    /// </list>
    /// A gone target is <see cref="Update"/>'s own test (the boxes' invalid-selection branch). True when the box stays.
    /// </summary>
    bool BoxKeepsTarget()
    {
        if (Target.Kind != GameSelection.Building || !world().TryGet<IBuildingView>(Target.Id, out var b)) return true;
        var def = b.Type?.Definition as BuildingDef;
        return Kind switch
        {
            SelectionKind.Construction => b.Upgrading || b.RemainingA > 0f || b.RemainingB > 0f,
            SelectionKind.TerritoryBuilding => !b.Upgrading,
            SelectionKind.Fight => FightBoxKeepsTarget(),
            SelectionKind.Catapult => def is { Military.Catapult: true },
            SelectionKind.Production or SelectionKind.ProductionPlain or SelectionKind.Mine => def is null
                || def.Production.Product.Good is { IsResolved: true }
                || def.Production.PlantingDeposit is { IsResolved: true } d && d.Definition.Good is { IsResolved: true },
            _ => true,
        };
    }

    bool Exists(SelectionTarget t)
    {
        var w = world();
        return t.Kind switch
        {
            GameSelection.Flag => w.TryGet<IFlagView>(t.Id, out _),
            GameSelection.Building => w.TryGet<IBuildingView>(t.Id, out _),
            GameSelection.Street => w.View<IStreetNetView>()?.Street(t.Id) is not null,
            // InfoBoxShip::Update S 0063c100 and InfoBoxShipRoute::Update S 0063cb70 close their box once the reference is invalid
            GameSelection.Ship => w.TryGet<IShipView>(t.Id, out _),
            GameSelection.ShipRoute => w.TryGet<IShipRouteView>(t.Id, out _),
            _ => true,
        };
    }

    /// <summary>
    /// An event of a published tick record: the local player's planner changes and refused street commands reach the street
    /// mode (the original executors' direct calls). A mode that ends leaves street placement at the next
    /// <see cref="Update"/>, as <c>MenuSelection::Update</c> cancels once the mode is gone.
    /// </summary>
    public void Apply(SimEvent e)
    {
        if (Street is not { Ended: false } s) return;
        if (e is StreetPlannerChanged p && p.Player == Local) s.OnPlannerChanged(p);
        else if (e is CommandResolved { Result.Accepted: false } r && r.Sender == Local) s.OnRefused(r.Command);
    }

    // ── actions ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Whether an action button can be pressed and the failure code otherwise (<c>RefreshAvailability</c> S 00623da0,
    /// game-commands.md §5.1), for the actions the remake has; an action whose command is not built is unavailable with code
    /// −1. The script override (<c>menu.allowActions</c>) is not built.
    /// </summary>
    public (bool Available, int Code) Availability(int action)
    {
        var w = world();
        switch (action)
        {
            case GameActions.ShipRouteStartExpedition:
            case GameActions.ShipRouteStopExpedition:
            case GameActions.ShipRouteFinishExpedition:
                return RouteAvailability(action);
            case GameActions.FlagDestroy:
                int reason = w.View<IStreetNetQueries>()?.GetRemoveBlockReason(Target.Id) ?? -1;
                return (reason == 0, reason);
            case GameActions.FlagBuildStreet:
            case GameActions.StreetDestroy:
                return (true, 0);
            case GameActions.FlagCreate:
                return (CellInMap(Cell) && (flags(Cell) & ConstructionBits.Flag) != 0, 0);
            case GameActions.BuildingDestroy:
                if (Original(action) is not { } destroy || commands is null || !commands.TryGetByOriginal(destroy, out _)) return (false, -1);
                int block = w.TryGet<IBuildingView>(Target.Id, out var site) ? SelectionRules.DestroyBlockReason(site) : -1;
                return (block == 0, block);
            case GameActions.BuildingUpgrade:
                // Upgrade::GetBlockReason S 005670c0 through the village's pure query
                if (Original(action) is not { } upgrade || commands is null || !commands.TryGetByOriginal(upgrade, out _)) return (false, -1);
                int upgradeBlock = w.View<IUpgradeQueries>()?.GetUpgradeBlockReason(Target.Id) ?? -1;
                return (upgradeBlock == 0, upgradeBlock);
            case GameActions.ConstructionPause:
            case GameActions.ConstructionResume:
            case GameActions.ProductionPause:
            case GameActions.ProductionResume:
            case GameActions.UpgradeCancel:
                return Original(action) is { } original && commands is not null && commands.TryGetByOriginal(original, out _) ? (true, 0) : (false, -1);
            default:
                return MilitaryAvailability(action) ?? SacrificeAvailability(action) ?? (false, -1);
        }
    }

    /// <summary>
    /// The action a button shows now: 6 / 7 swap by the selected site (resume when it is paused, S 00622f10).
    /// </summary>
    public int ShownAction(int button)
    {
        int a = actions[button];
        if (a is GameActions.ConstructionPause or GameActions.ConstructionResume)
            return Target.Kind == GameSelection.Building && world().TryGet<IBuildingView>(Target.Id, out var b) && b.Paused
                ? GameActions.ConstructionResume : GameActions.ConstructionPause;
        return ShownMilitaryAction(a);
    }

    /// <summary>
    /// A button pressed (or its hotkey 1..4): an available action that needs a confirmation opens it; any other runs
    /// (<c>ExecuteAction</c>). Returns the action, 0 when nothing happened.
    /// </summary>
    public int Press(int button)
    {
        if (button < 0 || button > 3) return 0;
        int action = ShownAction(button);
        if (action == 0 || !Availability(action).Available) return 0;
        if (GameActions.NeedsConfirmation(action))
        {
            PendingConfirmation = action;
            Changed?.Invoke();
            return action;
        }
        Execute(action);
        return action;
    }

    /// <summary>
    /// The confirmation's answer: yes runs the pending action once.
    /// </summary>
    public void Confirm(bool yes)
    {
        int action = PendingConfirmation;
        PendingConfirmation = 0;
        if (yes && action != 0) Execute(action);
        Changed?.Invoke();
    }

    /// <summary>
    /// <c>nMenu::ActionButton::ExecuteAction</c> S 00623730 for the actions the remake has.
    /// </summary>
    public void Execute(int action)
    {
        var w = world();
        switch (action)
        {
            case GameActions.ShipRouteStartExpedition:
            case GameActions.ShipRouteStopExpedition:
            case GameActions.ShipRouteFinishExpedition:
                ExecuteRoute(action);
                break;
            case GameActions.BuildingDestroy:
                // only the local player's own building (the owner test of the original)
                if (w.TryGet<IBuildingView>(Target.Id, out var b) && b.Owner == Local && SelectionRules.DestroyBlockReason(b) == 0)
                    SendOriginal(0x20003, Target.Id);
                break;
            case GameActions.ConstructionPause:
                SendOriginal(0x20029, Target.Id);
                break;
            case GameActions.ConstructionResume:
                SendOriginal(0x2002A, Target.Id);
                break;
            case GameActions.BuildingUpgrade:
                // SendStartUpgrade S 00781470: no test of its own, the executor tests the block reason
                SendOriginal(0x2000F, Target.Id);
                break;
            case GameActions.UpgradeCancel:
                SendOriginal(0x20010, Target.Id);
                break;
            case GameActions.FlagDestroy:
                if (w.View<IStreetNetQueries>()?.GetRemoveBlockReason(Target.Id) == 0) Send(new RemoveFlag(Target.Id.Value));
                break;
            case GameActions.FlagBuildStreet:
                BeginStreetBuild();
                break;
            case GameActions.ProductionPause:
            case GameActions.ProductionResume:
            case GameActions.CatapultPause:
            case GameActions.CatapultResume:
                SendOriginal(0x2000A, Target.Id);
                break;
            case GameActions.StreetDestroy:
                if (Mode == 3) Cancel(false);
                else Send(new RemoveStreet(Target.Id.Value));
                break;
            case GameActions.FlagCreate:
                Send(new CreateFlag(Cell.X, Cell.Y));
                if (Mode == 3) Cancel(true);
                break;
            default:
                if (!ExecuteMilitary(action)) ExecuteSacrifice(action);
                break;
        }
    }

    /// <summary>
    /// A store box's good button (<c>InfoBoxDepot::OnChildClicked</c> S 00632e40): <c>0x2001E</c> for the selected building and
    /// the good (<c>nGame::System::SendToggleGoodFlag</c> S 00781720 sends only while a building is selected).
    /// </summary>
    public void ToggleGoodFlag(Sadk.Engine.Registry.RegistryEntry good)
    {
        // SendToggleGoodFlag reads the game's selection (GameTarget)
        int id = good.Id;
        if (GameTarget.Kind != GameSelection.Building || id == 0 || id == -1) return;
        Send(new Core.Game.Village.ToggleGoodFlag(GameTarget.Id.Value, id));
    }

    /// <summary>
    /// <c>MenuSelection::BeginStreetBuild</c> S 00615e30 (action 9): mode 3, a street mode at the selected flag's cell
    /// (<c>nGame::System::BeginStreetBuildMode</c> S 00784220), the selection reset.
    /// </summary>
    public void BeginStreetBuild()
    {
        var w = world();
        if (!w.TryGet<IFlagView>(Target.Id, out var flag) || w.View<IStreetNetQueries>() is not { } queries) return;
        Mode = 3;
        Street = new StreetBuildMode(w, queries, Local, flag.Cell);
        Reset();
    }

    /// <summary>
    /// <c>RefreshAvailability</c> S 00623da0, cases 1..3, for the selected sea route and the local player: 1 available when
    /// <c>CanAssignShip</c> S 005baa90, the code <c>GetAssignShipBlockReason</c> S 005ba970; 2 when the player has an active
    /// expedition on the route (<c>HasActivePlayerExpeditionBool</c> S 005baa30), the code 1 when not
    /// (<c>HasNoActivePlayerExpedition</c> S 005baa10); 3 when <c>CanFoundColony</c> S 005baab0, the code
    /// <c>GetFoundColonyBlockReason</c> S 005baa50. Unavailable with code −1 without a selected route or the navy's queries.
    /// </summary>
    (bool Available, int Code) RouteAvailability(int action)
    {
        // the game's selection's route (gameSelection->shipRoute)
        var route = GameTarget;
        if (route.Kind != GameSelection.ShipRoute || world().View<INavyQueries>() is not { } navy) return (false, -1);
        switch (action)
        {
            case GameActions.ShipRouteStartExpedition:
                int assign = navy.AssignShipBlockReason(route.Id, Local);
                return (assign == 0, assign);
            case GameActions.ShipRouteStopExpedition:
                bool active = navy.HasActivePlayerExpedition(route.Id, Local);
                return (active, active ? 0 : 1);
            default:
                int found = navy.FoundColonyBlockReason(route.Id, Local);
                return (found == 0, found);
        }
    }

    /// <summary>
    /// <c>ExecuteAction</c> S 00623730, cases 1..3: <c>nGame::System::SendCommand_2001A</c> S 00782d80, <c>_2001B</c> S 00782e40 and
    /// <c>_2001C</c> S 00782f00 with the local player's index: each sends only while the game's selection is a sea route with a
    /// valid id (<c>EventInt64_1Integer</c>: the route's unique, the player), <c>0x2001A</c> start, <c>0x2001B</c> stop,
    /// <c>0x2001C</c> found the colony. No test of the availability here; the executors test it.
    /// </summary>
    void ExecuteRoute(int action)
    {
        if (GameTarget.Kind != GameSelection.ShipRoute || !GameTarget.Id.IsValid) return;
        long route = GameTarget.Id.Value;
        Send(action switch
        {
            GameActions.ShipRouteStartExpedition => new AssignShipToRoute(route, Local),
            GameActions.ShipRouteStopExpedition => new AbortExpedition(route, Local),
            _ => (IGameCommand)new FoundColony(route, Local),
        });
    }

    static uint? Original(int action) => action switch
    {
        GameActions.BuildingDestroy => 0x20003,
        GameActions.ConstructionPause => 0x20029,
        GameActions.ConstructionResume => 0x2002A,
        GameActions.ProductionPause or GameActions.ProductionResume => 0x2000A,
        GameActions.BuildingUpgrade => 0x2000F,
        GameActions.UpgradeCancel => 0x20010,
        _ => null,
    };

    void SendOriginal(uint original, EntityId id)
    {
        if (OriginalCommands.ForEntity(commands, original, id.Value) is { } c) Send(c);
    }

    void Send(IGameCommand c)
    {
        outbox.Add(c);
        Flush();
    }

    void Flush()
    {
        foreach (var c in outbox)
        {
            Sent.Add(c);
            if (Sent.Count > MaxSent) Sent.RemoveAt(0);
            submit(c);
        }
        outbox.Clear();
    }

    bool CellInMap(MapPos c) => world().Map is { } m && m.InMap(c);

}

/// <summary>
/// Commands by the original's id (game-commands.md §3.4), made from the mod set's command registry for commands whose record
/// types belong to another part of core.game: a command whose record takes one 64-bit unique id (the original's
/// <c>EventInt64</c>: destroy building 0x20003, toggle production 0x2000A, pause and continue construction 0x20029 / 0x2002A,
/// start and cancel an upgrade 0x2000F / 0x20010).
/// </summary>
public static class OriginalCommands
{
    /// <summary>
    /// The command with the original id for one entity, or null when the registry has none of that shape.
    /// </summary>
    public static IGameCommand? ForEntity(CommandRegistry? registry, uint original, long id)
    {
        if (registry is null || !registry.TryGetByOriginal(original, out var type)) return null;
        foreach (var ctor in type.Type.GetConstructors())
        {
            var ps = ctor.GetParameters();
            if (ps.Length == 1 && ps[0].ParameterType == typeof(long)) return ctor.Invoke(new object[] { id }) as IGameCommand;
        }
        return null;
    }
}
