using Core.Game.ReadModel.Queries;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The world-click state machine of the game screen (<c>nMenu::MenuSelection</c>, ingame-ui.md §2.9, §3.5-§3.7) without its
/// views: the mode (1 normal, 2 build placement, 3 street placement), the selected object and its selection kind, the clicked
/// cell, the actions on the buttons (the original's four, more when mods add them) with their availability, the pending confirmation and the street placement mode
/// (<see cref="StreetBuildMode"/>). Everything here is presentation state (sim-boundary.md §7); it reaches the simulation only
/// through the commands it hands to <c>submit</c>. The build menu's part of mode 2 is the build controller's.
/// <para>
/// It reads nothing of the live world on the main thread (sim-boundary.md §4.4). What a click selects, the kind and the buttons
/// of a selection are questions asked once (<see cref="SelectionPick"/>, <see cref="SelectionChoice"/>), whose answers change
/// the selection with the frame they come with; what it tests every frame is a standing question
/// (<see cref="SelectionFacts"/>). Both are worked out by the thread that holds the world with a copy of the selection
/// (<see cref="Reader"/>), whose <see cref="World"/> is the live world: there the boxes' and the actions' reading functions run
/// (<see cref="IInfoBox.Actions"/>, <see cref="IInfoBox.Keeps"/>, <see cref="SelectionAction.Availability"/>,
/// <see cref="SelectionAction.Shown"/>). Without a simulation thread every answer comes at once, so a click has selected when
/// its call returns.
/// </para>
/// </summary>
public sealed class MenuSelection
{
    readonly Func<IWorldView> world;
    readonly Func<MapPos, uint> flags;
    readonly Func<IGameCommand, bool> submit;
    readonly List<string?> actions = new(new string?[MinButtons]);
    readonly List<ActionFact> buttons = new(new ActionFact[MinButtons]);
    readonly List<IGameCommand> outbox = new();
    readonly Questions questions;
    // counts the selection's changes: an answer asked before the last one is dropped (the selection moved on)
    int epoch;
    // the changes asked and not answered yet: while one is under way, Update tests nothing (the facts are of a selection that
    // is about to be replaced)
    int changing;
    // a copy on the thread that holds the world: how it reads the live world, and its state as the question gave them
    Reading? reading;
    SelectionState? readerState;

    // what a copy on the thread that holds the world does where the main thread's selection shows a frame's answers
    abstract class Reading
    {
        public abstract IWorldView World { get; }

        public abstract TResult Answer<TResult>(IWorldQuery<TResult> query);

        public abstract (bool Available, int Code) Availability(MenuSelection reader, string action);

        public abstract string? Failure(MenuSelection reader, string action);

        public abstract string? Shown(MenuSelection reader, string? action);

        public abstract uint FlagsAt(MapPos c, int local);
    }

    [ReadsWorld]
    sealed class LiveReading : Reading
    {
        public IWorldView Live = null!;

        public override IWorldView World => Live;

        public override TResult Answer<TResult>(IWorldQuery<TResult> query) => query.Answer(Live);

        public override (bool Available, int Code) Availability(MenuSelection reader, string action) =>
            SelectionActions.Find(action) is { } a ? a.AvailableFor(reader) : (false, -1);

        public override string? Failure(MenuSelection reader, string action) => SelectionReads.Fact(reader, action, action).Failure;

        public override string? Shown(MenuSelection reader, string? action) => SelectionReads.Button(reader, action).Shown;

        public override uint FlagsAt(MapPos c, int local) => Live.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, local) : 0;
    }

    /// <param name="world">the world's views (valid between two advances)</param>
    /// <param name="local">the local player</param>
    /// <param name="flags">the local player's construction flags of a cell</param>
    /// <param name="submit">sends a command of the local player; false when it was dropped</param>
    /// <param name="host">the host whose simulation thread answers the selection's questions (<see cref="Answer{TResult}"/>), null:
    /// they are answered against <paramref name="world"/> at once</param>
    /// <param name="decisions">the mod set's decisions of the box and the actions (<see cref="SelectionDecisions.From"/>), null:
    /// the base game's</param>
    public MenuSelection(Func<IWorldView> world, int local, Func<MapPos, uint> flags, Func<IGameCommand, bool> submit,
                         Func<IMatchHost?>? host = null, SelectionDecisions? decisions = null)
    {
        this.world = world;
        Local = local;
        this.flags = flags;
        this.submit = submit;
        Decisions = decisions ?? SelectionDecisions.Base;
        answers = new StandingAnswers(host ?? (static () => null), world);
        questions = new Questions(host ?? (static () => null), world);
    }

    /// <summary>
    /// A copy of a selection for the thread that holds the world (<see cref="Load"/> gives it a question's state): what the
    /// boxes' and the actions' reading functions are called with. It sends nothing and raises no event.
    /// </summary>
    internal static MenuSelection Reader(SelectionDecisions decisions) =>
        new(static () => throw new InvalidOperationException("a reader has no world before Load"), 0, static _ => 0, static _ => false, null, decisions);

    /// <summary>
    /// The decisions the selection's box and its actions are chosen by (<see cref="ISelectionBoxRule"/>,
    /// <see cref="ISelectionActionsRule"/>), the same for its copies on the thread that holds the world.
    /// </summary>
    public SelectionDecisions Decisions { get; }

    /// <summary>
    /// The copy takes the question's state and the live world it reads.
    /// </summary>
    [ReadsWorld]
    internal void Load(IWorldView live, SelectionState state)
    {
        if (reading is LiveReading had) had.Live = live;
        else reading = new LiveReading { Live = live };
        readerState = state;
        Local = state.Local;
        Mode = state.Mode;
        Target = state.Target;
        GameTarget = state.GameTarget;
        SceneTarget = state.SceneTarget;
        Cell = state.Cell;
        Kind = state.Kind;
        PendingConfirmation = null;
        actions.Clear();
        actions.AddRange(state.Actions);
    }

    // the copy's selection as RefreshFromGameSelection leaves it, before its kind is set
    internal void Assume(SelectionTarget scene, SelectionTarget game, SelectionTarget target)
    {
        SceneTarget = scene;
        GameTarget = game;
        Target = target;
    }

    // the copy's kind (SetSelectionKind), before its box's actions are asked
    internal void AssumeKind(string? kind)
    {
        Kind = kind;
        actions.Clear();
    }

    // the copy's selection as ResetSelection leaves it
    internal void AssumeReset()
    {
        Target = SelectionTarget.None;
        SceneTarget = SelectionTarget.None;
        Kind = SelectionKind.None;
        Cell = MapPos.None;
        actions.Clear();
    }

    /// <summary>
    /// Whether this is a copy on the thread that holds the world (<see cref="Reader"/>): its <see cref="World"/> is the live
    /// world, it sends nothing.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool IsReader => readerState is not null;

    // the selection's state as a question carries it
    SelectionState State() => new(Local, Mode, Target, GameTarget, SceneTarget, Cell, flags(Cell), Kind, actions.ToArray(), ChoosesSacrificeTargets);

    readonly StandingAnswers answers;
    (SelectionTarget Target, SelectionTarget Game) answersFor = (SelectionTarget.None, SelectionTarget.None);

    /// <summary>
    /// A question about the selection (an action's availability, a block reason: docs/remake/sim-boundary.md §4.4): a standing
    /// query that <paramref name="ask"/> makes from the selection the first time it is asked for the selected target and game
    /// target, answered by the thread that holds the world with every frame until the selection changes. Pass a static lambda or
    /// method: it is the question's key, so asking every frame makes nothing anew. Core.game's actions and a mod's ask the same way
    /// (<c>s.Answer(static s => new UpgradeBlockReason(s.Target.Id))</c>).
    /// </summary>
    [ModApi]
    public TResult Answer<TResult>(Func<MenuSelection, IWorldQuery<TResult>> ask)
    {
        // a copy on the thread that holds the world answers from the live world
        if (reading is { } live) return live.Answer(ask(this));
        if (answersFor != (Target, GameTarget))
        {
            answers.Reset();
            answersFor = (Target, GameTarget);
        }
        return answers.Answer(this, ask);
    }

    /// <summary>
    /// Asks the thread that holds the world <paramref name="query"/> once; <paramref name="then"/> runs with the answer on the
    /// main thread, with the frame the answer comes with (at once without a simulation thread). For what an action's step
    /// (<see cref="SelectionAction.Run"/>) needs of the world.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void Ask<TResult>(IWorldQuery<TResult> query, Action<TResult> then) => questions.Ask(query, then);

    /// <summary>
    /// <see cref="Ask{TResult}(IWorldQuery{TResult}, Action{TResult})"/> for a question written as a function of the world; it
    /// runs on the thread that holds the world and returns plain data.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void Ask<TResult>(Func<IWorldView, TResult> read, Action<TResult> then) => questions.Ask(read, then);

    /// <summary>
    /// The local player.
    /// </summary>
    [ModApi]
    public int Local { get; private set; }

    /// <summary>
    /// The world. For a copy on the thread that holds the world (<see cref="IsReader"/>: an action's availability, a box's
    /// actions and keep test) it is the live world with all its views. On the main thread it is the world as the main thread
    /// may read it (the match's fixed values and the grids, <see cref="Sadk.Engine.Simulation.ReadModel.ShownWorld"/>): a
    /// view read there throws while the simulation runs on its own thread; ask instead
    /// (<see cref="Answer{TResult}"/>, <see cref="Ask{TResult}(IWorldQuery{TResult}, Action{TResult})"/>).
    /// </summary>
    [ModApi]
    public IWorldView World => reading?.World ?? world();

    /// <summary>
    /// +0x88: 1 normal, 2 build placement, 3 street placement.
    /// </summary>
    [ModApi]
    public int Mode { get; set; } = 1;

    /// <summary>
    /// +0x40: the selection kind, the name of the info box shown (<see cref="InfoBoxes"/>, the base game's
    /// <see cref="SelectionKind"/>), null none (−1).
    /// </summary>
    [ModApi]
    public string? Kind { get; private set; } = SelectionKind.None;

    /// <summary>
    /// The info box of <see cref="Kind"/>, null for none.
    /// </summary>
    [ModApi]
    public IInfoBox? Box => InfoBoxes.Find(Kind);

    /// <summary>
    /// The game's selection (<c>ai::game::Selection</c>).
    /// </summary>
    [ModApi]
    public SelectionTarget Target { get; private set; } = SelectionTarget.None;

    /// <summary>
    /// The object the scene marks (<c>PushSelectionToScene</c> S 00615bb0, which <c>RefreshFromGameSelection</c> S 00617800 calls
    /// before <c>MenuSelection_MakeUniqueFromState</c> S 00615a10 resolves a ship to its route or site): the clicked ship stays
    /// marked as a ship though the box shows its route. None after a reset (<c>ResetSelection</c> clears the scene's cell).
    /// </summary>
    [ModApi(Since = "0.4")]
    public SelectionTarget SceneTarget { get; private set; } = SelectionTarget.None;

    /// <summary>
    /// +0x8c / +0x90: the cell of the last click (<see cref="MapPos.None"/> none).
    /// </summary>
    [ModApi]
    public MapPos Cell { get; private set; } = MapPos.None;

    /// <summary>
    /// The original's buttons (<c>btAction1..4</c>, <c>ActionButtonPanel +0x288</c>): <see cref="Actions"/> has at least as many.
    /// </summary>
    public const int MinButtons = 4;

    /// <summary>
    /// The actions on the buttons by name (<see cref="SelectionActions"/>), from button 1 on without gaps, then null (hidden)
    /// up to <see cref="MinButtons"/>: the original's four, and more when a mod adds actions past them.
    /// </summary>
    [ModApi]
    public IReadOnlyList<string?> Actions => actions;

    /// <summary>
    /// The street placement mode while one exists (it may outlive mode 3 until the simulation answers its cancel).
    /// </summary>
    public StreetBuildMode? Street { get; private set; }

    /// <summary>
    /// The action whose confirmation is open, null none.
    /// </summary>
    public string? PendingConfirmation { get; private set; }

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
    /// A sound of the interface by role (<see cref="Sadk.Presentation.Audio.UiSounds.Click"/>, <see cref="Sadk.Presentation.Audio.UiSounds.Cancel"/>:
    /// <c>uiClick0</c>, <c>uiCancel</c> in core.game's <c>audio/ui.xml</c>); the match plays it on the interface bus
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
        bool? selected = null;
        SelectAt(c, hits, drawn, r => selected = r);
        return selected ?? throw new InvalidOperationException("the click's answer comes with the next frame while the simulation runs on its "
            + "own thread: use MenuSelection.SelectAt with a continuation (docs/remake/sim-boundary.md §4.4)");
    }

    /// <summary>
    /// <see cref="SelectAt(MapPos, WorldHits, Func{EntityId, bool})"/> for a match whose simulation runs on its own thread: the
    /// pick is asked of it (<see cref="SelectionPick"/>), and <paramref name="then"/> runs when the selection has changed, with
    /// whether an info box or an object is selected now. It does not run when the selection moved on before the answer came
    /// (a reset, another click).
    /// </summary>
    public void SelectAt(MapPos c, WorldHits hits, Func<EntityId, bool>? drawn, Action<bool> then)
    {
        Cell = c;
        int asked = ++epoch;
        changing++;
        questions.Ask(new SelectionPickQuery(State(), c, hits, Decisions), pick =>
        {
            changing--;
            if (asked != epoch) return;
            // Cursor::SelectAtCursor S 00788370: the game's selection reset (Selection::ResetHandles S 00535040) and given the
            // object picked, then RefreshFromGameSelection takes it as the target
            Apply(pick.Candidate.IsValid && !(drawn?.Invoke(pick.Candidate) ?? true) ? pick.IfNot : pick.IfDrawn, refreshPanel: true);
            then(!Target.IsNone || Kind != SelectionKind.None);
        });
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
    [ModApi]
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
        int asked = ++epoch;
        changing++;
        questions.Ask(new SelectionRefreshQuery(State(), Decisions), choice =>
        {
            changing--;
            if (asked == epoch) Apply(choice, refreshPanel);
        });
    }

    // RefreshFromGameSelection S 00617800 with its answer: PushSelectionToScene S 00615bb0 marks the game's selection before
    // MenuSelection_MakeUniqueFromState S 00615a10 resolves a ship on a route to the route, one on its slipway to its site, and
    // makes that the game's selection; an object that no longer exists gives no target
    void Apply(SelectionChoice choice, bool refreshPanel)
    {
        SceneTarget = choice.Scene;
        GameTarget = choice.Game;
        Target = choice.Target;
        PreviewRequested?.Invoke(Target);
        ApplyKind(choice, refreshPanel);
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
    /// <c>SetSelectionKind</c> S 00616f40: the attack slider hidden, the box of the kind chosen (<see cref="IInfoBox.Selected"/>:
    /// kind 6 binds the attack slider to the selected building, updates its labels and shows it) and its actions on the buttons
    /// from button 1 on without gaps (the original fills its four so); the box changes with the kind; with
    /// <paramref name="refreshPanel"/> the panel opens. The actions mods added to the box follow the box's own
    /// (<see cref="SelectionActions.Add"/>), on the buttons past the original's four as well [the remake's own: the original
    /// has four buttons; a fifth action is shown on the growing half circle, <see cref="ActionPanelRules.Geometry"/>].
    /// </summary>
    public void SetKind(string? kind, bool refreshPanel)
    {
        int asked = ++epoch;
        // the kind stands at once; its buttons come with the answer (at once without a simulation thread)
        AttackSlider.Hide();
        Kind = kind;
        ClearActions();
        bool answered = false;
        changing++;
        questions.Ask(new SelectionKindQuery(State(), kind, Decisions), choice =>
        {
            changing--;
            answered = true;
            if (asked == epoch) ApplyKind(choice, refreshPanel);
        });
        if (!answered) Changed?.Invoke();
    }

    // SetSelectionKind S 00616f40 with the kind's buttons as the thread that holds the world worked them out
    void ApplyKind(SelectionChoice choice, bool refreshPanel)
    {
        AttackSlider.Hide();
        Kind = choice.Kind;
        actions.Clear();
        buttons.Clear();
        foreach (var b in choice.Buttons)
        {
            actions.Add(b.Action);
            buttons.Add(b);
        }
        InfoBoxes.Find(Kind)?.Selected(this);
        Changed?.Invoke();
        if (refreshPanel && Kind != SelectionKind.None) PanelRequested?.Invoke();
    }

    /// <summary>
    /// <c>ResetSelection</c> S 00615d10: no target, no kind (−1), the confirmation closed, the panel closed, the buttons
    /// hidden, the cell −1. The mode stays.
    /// </summary>
    public void Reset()
    {
        epoch++;
        Target = SelectionTarget.None;
        SceneTarget = SelectionTarget.None;
        Kind = SelectionKind.None;
        PendingConfirmation = null;
        ClearActions();
        Cell = MapPos.None;
        PanelClosed?.Invoke();
        PreviewRequested?.Invoke(Target);
        Changed?.Invoke();
    }

    /// <summary>
    /// <c>MenuSelection::Cancel</c> S 006162e0: the sound <c>uiCancel</c> (the role <see cref="Sadk.Presentation.Audio.UiSounds.Cancel"/>) unless silent, mode 1, the street mode cancelled when
    /// it has waypoints and is not cancelled yet (deferred when silent), the selection reset.
    /// </summary>
    public void Cancel(bool silent)
    {
        if (!silent) Sound?.Invoke(Sadk.Presentation.Audio.UiSounds.Cancel);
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
        if (Street is not { Ended: false }) return null;
        // the clicks wait in order while one's plan is asked of the thread that holds the world (sim-boundary.md §4.4)
        streetClicks.Enqueue(c);
        HandleStreetClicks();
        return streetClicks.Count == 0 ? LastStreetClick : StreetClick.Pending;
    }

    /// <summary>
    /// Whether a street click waits for its plan (<see cref="StreetClick.Pending"/>): it is handled, in the order of the clicks,
    /// with the frame its answer comes with (<see cref="TakeAnswers"/>); <see cref="LastStreetClick"/> then tells how.
    /// </summary>
    [ModApi]
    public bool StreetClickPending => streetClicks.Count > 0;

    /// <summary>
    /// The result of the street click handled last, null when none was or the waiting clicks were dropped (the mode ended).
    /// </summary>
    [ModApi]
    public StreetClick? LastStreetClick { get; private set; }

    readonly Queue<MapPos> streetClicks = new();

    // the waiting street clicks, in order, until one's plan is not answered yet
    void HandleStreetClicks()
    {
        while (streetClicks.Count > 0)
        {
            if (Street is not { Ended: false } s)
            {
                streetClicks.Clear();
                LastStreetClick = null;
                return;
            }
            var c = streetClicks.Peek();
            Cell = c;
            var r = s.HandleClick(c, outbox);
            if (r == StreetClick.Pending) return;
            streetClicks.Dequeue();
            LastStreetClick = r;
            Flush();
            switch (r)
            {
                case StreetClick.Accepted:
                    Sound?.Invoke(Sadk.Presentation.Audio.UiSounds.Click);
                    PanelClosed?.Invoke();
                    break;
                case StreetClick.Refused:
                    Sound?.Invoke(Sadk.Presentation.Audio.UiSounds.Cancel);
                    break;
                case StreetClick.LastWaypoint:
                    Reset();
                    SelectCell(c);
                    break;
                case StreetClick.Start:
                    Cancel(false);
                    break;
            }
            // the mode changed: clicks still waiting were meant for the street, which no longer takes them
            if (r is StreetClick.LastWaypoint or StreetClick.Start) streetClicks.Clear();
        }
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
    /// sound). Then the boxes' per-frame updates: an info box whose object is gone closes; in mode 1 a box whose object no longer
    /// fits it closes with <see cref="ResetAndRefresh"/>(0), so the box of its new kind opens (<see cref="IInfoBox.Keeps"/>); a box
    /// that chooses again (<see cref="IInfoBox.Rechooses"/>) switches to its object's box now.
    /// </summary>
    public void Update()
    {
        if (Mode == 3)
        {
            if (Street is not { Ended: false, Cancelled: false } s || s.Waypoints.Count == 0 || !s.IsValid || s.PlanCanComplete)
                Cancel(false);
        }
        // the facts of the selection as it stands (none in the frame after it changed, with a simulation thread); a selection
        // whose change is asked and not answered yet is not tested
        if (changing == 0 && Facts() is { } facts)
        {
            TakeButtons(facts);
            if (!Target.IsNone && !facts.Exists) Reset();
            else if (Mode == 1 && Box is not null && !facts.Keeps)
            {
                // ResetAndRefresh(0) S 00617db0
                Reset();
                Apply(facts.Refreshed, refreshPanel: false);
            }
        }
        Rechoose();
        if (Street is { Ended: true }) Street = null;
    }

    readonly WatchedAnswer<SelectionFactsQuery, SelectionFacts> watchedFacts = new();
    SelectionFactsQuery? factsQuestion;

    // the standing question's answer for the selection as it is now; null when there is nothing to ask (no selection, no box)
    // or the answer is not there yet
    SelectionFacts? Facts()
    {
        if (Target.IsNone && Kind == SelectionKind.None)
        {
            watchedFacts.Dispose();
            factsQuestion = null;
            return null;
        }
        uint cellFlags = flags(Cell);
        bool chooses = ChoosesSacrificeTargets;
        if (factsQuestion?.State is not { } asked || asked.Mode != Mode || asked.Target != Target || asked.GameTarget != GameTarget
            || asked.SceneTarget != SceneTarget || asked.Cell != Cell || asked.CellFlags != cellFlags || asked.Kind != Kind
            || asked.ChoosesTargets != chooses || !asked.Actions.SequenceEqual(actions))
            factsQuestion = new SelectionFactsQuery(State(), Decisions);
        return watchedFacts.TryAnswer(answers.Host, world(), factsQuestion, out var facts) ? facts : null;
    }

    // the buttons as the frame's facts give them
    void TakeButtons(SelectionFacts facts)
    {
        buttons.Clear();
        buttons.AddRange(facts.Buttons);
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
    /// The sacrifice boxes' per-frame test (S 00637340, S 00636d80), for a box that chooses again (<see cref="IInfoBox.Rechooses"/>)
    /// with a building selected: when the building's box is another now (an order made the select box's site busy, a finished
    /// sacrifice made the running box's site ready), <c>ResetAndRefresh</c> S 00617db0 closes the confirmation and the action
    /// panel and sets the kind of the game's selection again, without opening the panel.
    /// </summary>
    void Rechoose()
    {
        if (changing != 0 || Box is not { Rechooses: true } || Target.Kind != GameSelection.Building) return;
        if (Facts() is not { Rechosen: true } facts) return;
        PendingConfirmation = null;
        PanelClosed?.Invoke();
        ApplyKind(facts.Rechoice, refreshPanel: false);
    }

    void ClearActions()
    {
        actions.Clear();
        buttons.Clear();
        while (actions.Count < MinButtons)
        {
            actions.Add(null);
            buttons.Add(default);
        }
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
    /// Whether an action can be pressed and the failure code otherwise (<c>RefreshAvailability</c> S 00623da0, game-commands.md
    /// §5.1, <see cref="SelectionAction.Availability"/>), as the thread that holds the world found it for the frame shown: the
    /// action a button shows (<see cref="ShownAction"/>). An action on no button is asked at once where no simulation thread
    /// runs, and is unavailable with code −1 otherwise; so is an action that is not registered.
    /// </summary>
    public (bool Available, int Code) Availability(string? action)
    {
        if (action is null) return (false, -1);
        if (reading is { } live) return live.Availability(this, action);
        if (answers.Host is { Threaded: true })
        {
            foreach (var b in buttons)
                if (b.Shown == action) return (b.Available, b.Code);
            return (false, -1);
        }
        ActionFact now = default;
        questions.Ask(new SelectionAvailabilityQuery(State(), action, Decisions), fact => now = fact);
        return (now.Available, now.Code);
    }

    /// <summary>
    /// The failure text of an unavailable action's code that the layout's texts lack (<see cref="SelectionAction.FailureOf"/>: a
    /// mod's check code with its text), as the thread that holds the world found it with <see cref="Availability"/>; null for
    /// none or an available action.
    /// </summary>
    [ModApi(Since = "0.4")]
    public string? FailureText(string? action)
    {
        if (action is null) return null;
        if (reading is { } live) return live.Failure(this, action);
        if (answers.Host is { Threaded: true })
        {
            foreach (var b in buttons)
                if (b.Shown == action) return b.Failure;
            return null;
        }
        ActionFact now = default;
        questions.Ask(new SelectionAvailabilityQuery(State(), action, Decisions), fact => now = fact);
        return now.Failure;
    }

    /// <summary>
    /// The action a button shows now (<see cref="SelectionAction.Shown"/>: 6 / 7 by the selected site, S 00622f10; the barracks'
    /// toggles by their switches), null when the button is hidden.
    /// </summary>
    public string? ShownAction(int button)
    {
        if (button < 0 || button >= actions.Count) return null;
        if (reading is { } live) return live.Shown(this, actions[button]);
        if (answers.Host is { Threaded: true }) return button < buttons.Count ? buttons[button].Shown : actions[button];
        ActionFact now = default;
        questions.Ask(new SelectionButtonQuery(State(), actions[button], Decisions), fact => now = fact);
        return now.Shown;
    }

    /// <summary>
    /// A button pressed (0 the first; or its hotkey 1..4, and 5..0 for the buttons past the original's four): an available action
    /// that needs a confirmation opens it; any other runs (<c>ExecuteAction</c>). Returns the action, null when nothing happened
    /// (no such button among <see cref="Actions"/>).
    /// </summary>
    public string? Press(int button)
    {
        if (button < 0 || button >= actions.Count) return null;
        var action = ShownAction(button);
        if (action is null || !Availability(action).Available) return null;
        if (SelectionActions.Find(action) is { Confirm: true })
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
        var action = PendingConfirmation;
        PendingConfirmation = null;
        if (yes && action is not null) Execute(action);
        Changed?.Invoke();
    }

    /// <summary>
    /// <c>nMenu::ActionButton::ExecuteAction</c> S 00623730: the action's step or command (<see cref="SelectionAction.Execute"/>).
    /// </summary>
    public void Execute(string? action) => SelectionActions.Find(action)?.Execute(this);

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
        var flag = Target.Id;
        int asked = epoch;
        Ask(w => w.TryGet<IFlagView>(flag, out var f) && w.View<IStreetNetQueries>() is not null ? f.Cell : (MapPos?)null, cell =>
        {
            if (cell is not { } start || asked != epoch) return;
            Mode = 3;
            Street = new StreetBuildMode(world(), answers.Host, Local, start);
            streetClicks.Clear();
            Reset();
        });
    }

    /// <summary>
    /// Sends a command of the local player (and keeps it in <see cref="Sent"/>).
    /// </summary>
    [ModApi]
    public void Send(IGameCommand c)
    {
        if (reading is not null)
            throw new InvalidOperationException("a selection's reading function (an action's availability, a box's actions) runs on the "
                + "simulation's thread and sends nothing: send from SelectionAction.Command or SelectionAction.Run");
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

    /// <summary>
    /// Whether a cell lies in the map.
    /// </summary>
    public bool CellInMap(MapPos c) => World.Map is { } m && m.InMap(c);

    /// <summary>
    /// The local player's construction flags of a cell (<see cref="ConstructionBits"/>).
    /// </summary>
    public uint ConstructionFlags(MapPos c)
    {
        // a copy on the thread that holds the world: the question's flags for its cell, the live grid for another
        if (readerState is { } state)
            return c == state.Cell ? state.CellFlags : reading?.FlagsAt(c, Local) ?? 0;
        return flags(c);
    }

    AttackSlider? attackSlider;

    /// <summary>
    /// The action panel's attack slider (<c>ActionButtonPanel+0x2b30</c>).
    /// </summary>
    public AttackSlider AttackSlider => attackSlider ??= new AttackSlider(() => World, Local, () => answers.Host);

    // ── the sacrifice boxes' buttons and target chooser ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Action 22 on a sacrifice that targets other players (<c>sf_setTarget</c> not <c>Target_Owner</c>): the target chooser
    /// opens (<c>SacrificeTargetPanel::ShowTargetChoice</c>, ingame-ui.md §3.8.9) for the building and the ordered definition.
    /// </summary>
    public event Action<EntityId, RegistryEntry>? SacrificeTargetRequested;

    /// <summary>
    /// A target chooser handles <see cref="SacrificeTargetRequested"/>.
    /// </summary>
    public bool ChoosesSacrificeTargets => readerState?.ChoosesTargets ?? SacrificeTargetRequested is not null;

    /// <summary>
    /// Opens the target chooser for the building and the ordered definition (<see cref="SacrificeTargetRequested"/>).
    /// </summary>
    public void RequestSacrificeTarget(EntityId building, RegistryEntry definition) => SacrificeTargetRequested?.Invoke(building, definition);

    /// <summary>
    /// The target chooser's choice (<c>SacrificeTargetPanel::OnChildClicked</c> S 00626c20): <c>0x20026</c> for the building and the
    /// chosen player.
    /// </summary>
    public void StartSacrificeAgainst(EntityId building, int player) => Send(new StartOrderedSacrifice(building.Value, player));

    /// <summary>
    /// A sacrifice button of the selected site clicked (<c>SacrificeButton::OnClicked</c> S 0062f390): <c>0x20024</c> when the
    /// sacrifice can be ordered (<c>CheckCanOrder</c> = 0), else <c>0x20027</c> when its research can start
    /// (<c>GetResearchState</c> = 0), else nothing.
    /// </summary>
    public void SacrificeButtonClicked(RegistryEntry def)
    {
        if (Target.Kind != GameSelection.Building) return;
        // asked on the click by the thread that holds the world (sim-boundary.md §4.4): answered at once without the thread; else
        // the command goes out with the answer, a frame later (TakeAnswers)
        var click = new AskedAnswer<SacrificeOrderCheck, (int CanOrder, int Research)>();
        click.Ask(answers.Host, world(), new SacrificeOrderCheck(Target.Id, def));
        sacrificeClicks.Add(click);
        TakeAnswers();
    }

    readonly List<AskedAnswer<SacrificeOrderCheck, (int CanOrder, int Research)>> sacrificeClicks = new();

    /// <summary>
    /// Per frame: the one-shot questions of a click (a sacrifice button) whose answers were handed over act on them.
    /// </summary>
    public void TakeAnswers()
    {
        questions.Take();
        if (Street is { Ended: false } street) street.TakeAnswers();
        HandleStreetClicks();
        // the sacrifice clicks in their order, each once its answer is there
        while (sacrificeClicks.Count > 0 && sacrificeClicks[0].Take() && sacrificeClicks[0].Answered is { } q)
        {
            var (canOrder, research) = sacrificeClicks[0].Last;
            sacrificeClicks.RemoveAt(0);
            if (canOrder == 0) Send(new OrderSacrifice(q.Building.Value, q.Definition.Id));
            else if (research == 0) Send(new StartSacrificeResearch(q.Building.Value, q.Definition.Id));
        }
    }
}
