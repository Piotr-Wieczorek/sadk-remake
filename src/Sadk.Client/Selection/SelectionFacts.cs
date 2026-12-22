using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Selection;

// What the menu selection knows of the world (docs/remake/sim-boundary.md §4.4, "The interface's reads"): plain data that the
// thread holding the world works out with a copy of the selection (MenuSelection.Reader), so the boxes' and the actions' own
// functions (IInfoBox.Actions, IInfoBox.Keeps, SelectionAction.Availability, SelectionAction.Shown: the base game's and a mod's
// alike) read the live world there and the main thread reads none of it.

/// <summary>
/// An action button as the selection shows it: the action on the button, the one it shows instead (a toggle,
/// <see cref="SelectionAction.Shown"/>) and whether that one can be pressed, with the failure code
/// (<see cref="SelectionAction.Availability"/>). A hidden button has no action.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct ActionFact(string? Action, string? Shown, bool Available, int Code)
{
    /// <summary>
    /// The failure text of an unavailable action's code that the layout's texts lack (<see cref="SelectionAction.FailureOf"/>),
    /// null for none.
    /// </summary>
    [ModApi(Since = "0.4")]
    public string? Failure { get; init; }
}

/// <summary>
/// What the menu selection becomes for a game selection (<c>RefreshFromGameSelection</c> S 00617800 with
/// <c>SetSelectionKind</c> S 00616f40): the object the scene marks, the resolved target, its kind and the buttons of the kind's
/// box.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SelectionChoice
{
    /// <summary>
    /// The game's selection before it was resolved (<c>PushSelectionToScene</c> S 00615bb0 marks it).
    /// </summary>
    public SelectionTarget Scene { get; internal set; } = SelectionTarget.None;

    /// <summary>
    /// The game's selection resolved (<see cref="SelectionRules.Resolve"/>: a ship on a route is the route).
    /// </summary>
    public SelectionTarget Game { get; internal set; } = SelectionTarget.None;

    /// <summary>
    /// The menu selection's target: <see cref="Game"/>, none when the object does not exist.
    /// </summary>
    public SelectionTarget Target { get; internal set; } = SelectionTarget.None;

    /// <summary>
    /// The selection kind, the name of the info box (<see cref="ISelectionBoxRule"/>), null for none.
    /// </summary>
    public string? Kind { get; internal set; }

    /// <summary>
    /// The buttons: the box's actions from button 1 on without gaps and the ones mods added to it, then hidden ones up to
    /// <see cref="MenuSelection.MinButtons"/>.
    /// </summary>
    public List<ActionFact> Buttons { get; } = new();
}

/// <summary>
/// A world click's answer (<c>Cursor::SelectAtCursor</c> S 00788370): the building on or next to the cell whose render instance
/// decides the pick (<see cref="Candidate"/>; none when no such building matters), and the selection the click makes with and
/// without it. The main thread, which knows what is drawn, takes one of the two.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SelectionPick
{
    public EntityId Candidate { get; internal set; } = EntityId.None;

    public SelectionChoice IfDrawn { get; internal set; } = new();

    public SelectionChoice IfNot { get; internal set; } = new();
}

/// <summary>
/// The selection's facts of one frame (<c>MenuSelection::Update</c> S 006163f0 and <c>ActionButton::RefreshAvailability</c>
/// S 00623da0): whether the selected object exists, whether its box keeps it, the buttons' shown actions and availability, and
/// what the selection becomes when the box does not keep it or chooses again.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SelectionFacts
{
    /// <summary>
    /// The selected object exists (true without one).
    /// </summary>
    public bool Exists { get; internal set; }

    /// <summary>
    /// The box keeps its object (<see cref="IInfoBox.Keeps"/>; true without a box).
    /// </summary>
    public bool Keeps { get; internal set; }

    /// <summary>
    /// The buttons of the selection's actions as they are now.
    /// </summary>
    public List<ActionFact> Buttons { get; } = new();

    /// <summary>
    /// When the box does not keep its object: what <c>ResetAndRefresh</c> S 00617db0 makes of the game's selection.
    /// </summary>
    public SelectionChoice Refreshed { get; } = new();

    /// <summary>
    /// A box that chooses again (<see cref="IInfoBox.Rechooses"/>) has another kind for its building now: <see cref="Rechoice"/>.
    /// </summary>
    public bool Rechosen { get; internal set; }

    /// <summary>
    /// The building's box now and its buttons, when <see cref="Rechosen"/>.
    /// </summary>
    public SelectionChoice Rechoice { get; } = new();

    // the copy of the selection the facts are worked out with, kept with the answer's slot
    internal MenuSelection? Reader;
}

/// <summary>
/// The menu selection's state as a question carries it to the thread that holds the world: plain values.
/// </summary>
/// <param name="Local">the local player</param>
/// <param name="Mode">the selection's mode (1 selection, 2 build menu, 3 street placement)</param>
/// <param name="Target">the selected object</param>
/// <param name="GameTarget">the game's selection</param>
/// <param name="SceneTarget">the object the scene marks</param>
/// <param name="Cell">the selection's cell</param>
/// <param name="CellFlags">the local player's construction flags of <paramref name="Cell"/></param>
/// <param name="Kind">the selection kind</param>
/// <param name="Actions">the actions on the buttons</param>
/// <param name="ChoosesTargets">a target chooser handles the sacrifice's start (<see cref="MenuSelection.ChoosesSacrificeTargets"/>)</param>
[ModApi(Since = "0.3")]
public sealed record SelectionState(int Local, int Mode, SelectionTarget Target, SelectionTarget GameTarget, SelectionTarget SceneTarget,
                                    MapPos Cell, uint CellFlags, string? Kind, IReadOnlyList<string?> Actions, bool ChoosesTargets);

/// <summary>
/// The selection's work on the thread that holds the world, with a copy of the selection (<see cref="MenuSelection.Reader"/>).
/// </summary>
[ReadsWorld]
static class SelectionReads
{
    /// <summary>
    /// <c>RefreshFromGameSelection</c> S 00617800 for the game selection <paramref name="game"/>: resolved, tested for
    /// existence, its kind chosen and the kind's buttons.
    /// </summary>
    public static void Choose(MenuSelection reader, SelectionTarget game, SelectionChoice into)
    {
        var live = reader.World;
        var resolved = SelectionRules.Resolve(live, game);
        var target = resolved.IsNone || !SelectionRules.Exists(live, resolved) ? SelectionTarget.None : resolved;
        reader.Assume(game, resolved, target);
        into.Scene = game;
        into.Game = resolved;
        into.Target = target;
        KindOf(reader, target.IsNone ? SelectionKind.None : reader.Decisions.Box.Box(new SelectionBoxQuery(live, reader.Local, target)), into);
    }

    /// <summary>
    /// <c>SetSelectionKind</c> S 00616f40 for the reader's selection: the box's own actions from button 1 on without gaps, the
    /// ones mods added to the box after them, hidden buttons up to the original's four; each with what it shows and whether it
    /// can be pressed.
    /// </summary>
    public static void KindOf(MenuSelection reader, string? kind, SelectionChoice into)
    {
        reader.AssumeKind(kind);
        into.Kind = kind;
        var actions = new List<string?>();
        if (InfoBoxes.Find(kind) is { } box)
        {
            foreach (var own in box.Actions(reader))
                if (own is not null) actions.Add(own);
            foreach (var added in SelectionActions.AddedTo(box.Name))
                if (!actions.Contains(added)) actions.Add(added);
        }
        while (actions.Count < MenuSelection.MinButtons) actions.Add(null);
        Buttons(reader, actions, into.Buttons);
    }

    /// <summary>
    /// The buttons of the actions for the reader's selection (<c>ActionButton::RefreshAvailability</c> S 00623da0).
    /// </summary>
    public static void Buttons(MenuSelection reader, IReadOnlyList<string?> actions, List<ActionFact> into)
    {
        into.Clear();
        for (int i = 0; i < actions.Count; i++) into.Add(Button(reader, actions[i]));
    }

    /// <summary>
    /// One button: what the action shows for the reader's selection, and that action's availability (an action that is not
    /// registered shows itself and is unavailable with code −1).
    /// </summary>
    public static ActionFact Button(MenuSelection reader, string? action)
    {
        if (action is null) return default;
        string shown = SelectionActions.Find(action) is { } a ? a.ShownFor(reader) : action;
        return Fact(reader, action, shown);
    }

    /// <summary>
    /// The availability of the action <paramref name="shown"/> on a button of <paramref name="action"/>, with the failure text
    /// of its own for an unavailable code (<see cref="SelectionAction.FailureOf"/>).
    /// </summary>
    public static ActionFact Fact(MenuSelection reader, string? action, string shown)
    {
        if (SelectionActions.Find(shown) is not { } s) return new ActionFact(action, shown, false, -1);
        var (available, code) = s.AvailableFor(reader);
        return new ActionFact(action, shown, available, code) { Failure = available ? null : s.FailureFor(reader, code) };
    }
}

/// <summary>
/// The selection's standing question (<see cref="SelectionFacts"/>), watched while something is selected or a box is shown.
/// A question is one state of the selection: it equals only itself.
/// </summary>
sealed class SelectionFactsQuery(SelectionState state, SelectionDecisions decisions) : IWorldRefill<SelectionFacts>, IEquatable<SelectionFactsQuery>
{
    public SelectionState State { get; } = state;

    public SelectionDecisions Decisions { get; } = decisions;

    public bool Equals(SelectionFactsQuery? other) => ReferenceEquals(this, other);

    public override bool Equals(object? obj) => ReferenceEquals(this, obj);

    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    public SelectionFacts Answer(IWorldView live, SelectionFacts? into)
    {
        var facts = into ?? new SelectionFacts();
        var reader = facts.Reader ??= MenuSelection.Reader(Decisions);
        reader.Load(live, State);
        var box = InfoBoxes.Find(State.Kind);
        facts.Exists = State.Target.IsNone || SelectionRules.Exists(live, State.Target);
        facts.Keeps = !facts.Exists || State.Mode != 1 || box is null || box.Keeps(reader);
        facts.Rechosen = false;
        SelectionReads.Buttons(reader, State.Actions, facts.Buttons);
        if (!facts.Exists) return facts;
        if (!facts.Keeps)
        {
            // ResetAndRefresh S 00617db0: the selection reset, then refreshed from the game's selection
            reader.AssumeReset();
            SelectionReads.Choose(reader, State.GameTarget, facts.Refreshed);
        }
        else if (box is { Rechooses: true } && State.Target.Kind == GameSelection.Building
                 && Decisions.Box.Box(new SelectionBoxQuery(live, State.Local, State.Target)) is var kind && kind != State.Kind)
        {
            facts.Rechosen = true;
            facts.Rechoice.Scene = State.SceneTarget;
            facts.Rechoice.Game = State.GameTarget;
            facts.Rechoice.Target = State.Target;
            SelectionReads.KindOf(reader, kind, facts.Rechoice);
        }
        return facts;
    }
}

/// <summary>
/// A world click's question (<see cref="SelectionPick"/>): <c>Cursor::SelectAtCursor</c> S 00788370 on the cell with what the
/// mouse ray hit, then <c>RefreshFromGameSelection</c> S 00617800.
/// </summary>
sealed record SelectionPickQuery(SelectionState State, MapPos Cell, WorldHits Hits, SelectionDecisions Decisions) : IWorldQuery<SelectionPick>
{
    public SelectionPick Answer(IWorldView live)
    {
        var reader = MenuSelection.Reader(Decisions);
        var with = SelectionRules.Pick(live, State.Local, Cell, Hits, static _ => true);
        var without = SelectionRules.Pick(live, State.Local, Cell, Hits, static _ => false);
        var pick = new SelectionPick();
        reader.Load(live, State);
        SelectionReads.Choose(reader, with, pick.IfDrawn);
        if (with == without)
        {
            pick.IfNot = pick.IfDrawn;
            return pick;
        }
        pick.Candidate = SelectionRules.BuildingAtOrAdjacent(live, Cell);
        reader.Load(live, State);
        SelectionReads.Choose(reader, without, pick.IfNot);
        return pick;
    }
}

/// <summary>
/// <c>RefreshFromGameSelection</c> S 00617800 for the state's game selection.
/// </summary>
sealed record SelectionRefreshQuery(SelectionState State, SelectionDecisions Decisions) : IWorldQuery<SelectionChoice>
{
    public SelectionChoice Answer(IWorldView live)
    {
        var reader = MenuSelection.Reader(Decisions);
        reader.Load(live, State);
        var choice = new SelectionChoice();
        SelectionReads.Choose(reader, State.GameTarget, choice);
        return choice;
    }
}

/// <summary>
/// <c>SetSelectionKind</c> S 00616f40 for a kind given: the buttons of its box for the state's selection.
/// </summary>
sealed record SelectionKindQuery(SelectionState State, string? Kind, SelectionDecisions Decisions) : IWorldQuery<SelectionChoice>
{
    public SelectionChoice Answer(IWorldView live)
    {
        var reader = MenuSelection.Reader(Decisions);
        reader.Load(live, State);
        var choice = new SelectionChoice { Scene = State.SceneTarget, Game = State.GameTarget, Target = State.Target };
        SelectionReads.KindOf(reader, Kind, choice);
        return choice;
    }
}

/// <summary>
/// One button of the state's selection: what <paramref name="Action"/> shows and whether that can be pressed
/// (<see cref="SelectionReads.Button"/>).
/// </summary>
sealed record SelectionButtonQuery(SelectionState State, string? Action, SelectionDecisions Decisions) : IWorldQuery<ActionFact>
{
    public ActionFact Answer(IWorldView live)
    {
        var reader = MenuSelection.Reader(Decisions);
        reader.Load(live, State);
        return SelectionReads.Button(reader, Action);
    }
}

/// <summary>
/// Whether <paramref name="Action"/> itself can be pressed for the state's selection, with its failure code
/// (<see cref="SelectionAction.Availability"/>; unavailable with code −1 when it is not registered).
/// </summary>
sealed record SelectionAvailabilityQuery(SelectionState State, string Action, SelectionDecisions Decisions) : IWorldQuery<ActionFact>
{
    public ActionFact Answer(IWorldView live)
    {
        var reader = MenuSelection.Reader(Decisions);
        reader.Load(live, State);
        return SelectionReads.Fact(reader, Action, Action);
    }
}
