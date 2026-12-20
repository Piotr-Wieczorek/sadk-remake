using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What <see cref="ISelectionBoxRule"/> is asked: the local player's selected object, on the thread that holds the world.
/// </summary>
/// <param name="World">the live world (valid while the question is answered)</param>
/// <param name="Local">the local player</param>
/// <param name="Target">the selected object, resolved (<see cref="SelectionRules.Resolve"/>) and existing</param>
[ModApi(Since = "0.4")]
public readonly record struct SelectionBoxQuery(IWorldView World, int Local, SelectionTarget Target);

/// <summary>
/// <c>selection.box</c>: the info box a selected object opens, by its name in <see cref="InfoBoxes.Registry"/> (null: none,
/// the selection is dropped), as <c>MenuSelection_ComputeSelectionKind</c> S 006156a0 computes the selection kind. Asked on the
/// thread that holds the world when a click selects, when the game's selection is taken again and while a box that is chosen
/// again (<see cref="IInfoBox.Rechooses"/>) is shown. The base game's (core.game, <see cref="CoreGameSelectionBox"/>): the
/// original's rule, <see cref="SelectionRules.Compute"/>. A presentation rule (<see cref="SlotAttribute.Presentation"/>):
/// resolved per mod set, never recorded. A mod that opens a box of its own for some objects wraps it:
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class Wells(ISelectionBoxRule below) : SelectionBoxLayer(below)
/// {
///     public override string? Box(in SelectionBoxQuery q) => IsWell(q.World, q.Target) ? "mymod.well" : base.Box(q);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("selection.box", Presentation = true)]
[ReadsWorld]
public interface ISelectionBoxRule
{
    /// <summary>
    /// The box's name, null for none.
    /// </summary>
    [ReadsWorld]
    string? Box(in SelectionBoxQuery query);
}

/// <summary>
/// What <see cref="ISelectionActionsRule"/> is asked: a base game's box and the selection on the thread that holds the world
/// (a copy of the menu selection, <see cref="MenuSelection.IsReader"/>, whose <see cref="MenuSelection.World"/> is the live
/// world).
/// </summary>
/// <param name="Box">the box's name (the selection kind, <see cref="SelectionKind"/>)</param>
/// <param name="Selection">the selection: its target, cell and world</param>
[ModApi(Since = "0.4")]
public readonly record struct SelectionActionsQuery(string? Box, MenuSelection Selection);

/// <summary>
/// <c>selection.actions</c>: the actions a base game's box puts on the action buttons 1.. (<see cref="SelectionActions"/> by
/// name, null a hidden button), as <c>SetSelectionKind</c> S 00616f40 sets them for a selection kind; the buttons of the
/// actions mods add to a box (<see cref="SelectionActions.BoxActions"/>) come after them. Asked on the thread that holds the
/// world. The base game's (core.game, <see cref="CoreGameSelectionActions"/>): <see cref="SelectionRules.ActionsFor"/>, the
/// original's table with the remake's upgrade on a mod's upgradable type. A box of a mod's own gives its actions itself
/// (<see cref="InfoBox.ActionsOf"/>). A presentation rule: resolved per mod set, never recorded.
/// </summary>
[ModApi(Since = "0.4")]
[Slot("selection.actions", Presentation = true)]
[ReadsWorld]
public interface ISelectionActionsRule
{
    /// <summary>
    /// The actions on the buttons from button 1 on.
    /// </summary>
    [ReadsWorld]
    IReadOnlyList<string?> Actions(in SelectionActionsQuery query);
}

/// <summary>
/// The base game's <c>selection.box</c> (<see cref="ISelectionBoxRule"/>): <c>MenuSelection_ComputeSelectionKind</c> S 006156a0,
/// <see cref="SelectionRules.Compute"/>.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameSelectionBox : ISelectionBoxRule
{
    /// <inheritdoc/>
    [ReadsWorld]
    public virtual string? Box(in SelectionBoxQuery query) => SelectionRules.Compute(query.World, query.Local, query.Target);
}

/// <summary>
/// The base game's <c>selection.actions</c> (<see cref="ISelectionActionsRule"/>): <c>SetSelectionKind</c> S 00616f40,
/// <see cref="SelectionRules.ActionsFor"/>.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameSelectionActions : ISelectionActionsRule
{
    /// <inheritdoc/>
    [ReadsWorld]
    public virtual IReadOnlyList<string?> Actions(in SelectionActionsQuery query) => SelectionRules.ActionsFor(query.Box, query.Selection);
}

/// <summary>
/// The selection's decisions of one mod set (<see cref="ISelectionBoxRule"/>, <see cref="ISelectionActionsRule"/>), fetched once
/// when a match's build mode is made (<see cref="From"/>) and handed to its menu selection, whose copies on the thread that holds
/// the world ask them.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SelectionDecisions(ISelectionBoxRule box, ISelectionActionsRule actions)
{
    /// <summary>
    /// <c>selection.box</c>'s top layer.
    /// </summary>
    public ISelectionBoxRule Box { get; } = box;

    /// <summary>
    /// <c>selection.actions</c>' top layer.
    /// </summary>
    public ISelectionActionsRule Actions { get; } = actions;

    /// <summary>
    /// The base game's decisions alone: a menu selection made without a mod set's (a test, a tool).
    /// </summary>
    public static SelectionDecisions Base { get; } = new(new CoreGameSelectionBox(), new CoreGameSelectionActions());

    /// <summary>
    /// The tops of a mod set's presentation rules; a rule that no mod of the set implements (a set without core.game's client
    /// code: a test, a tool) is the base game's.
    /// </summary>
    public static SelectionDecisions From(PresentationRules rules) =>
        new(rules.TryGet<ISelectionBoxRule>(out var box) ? box : Base.Box, rules.TryGet<ISelectionActionsRule>(out var actions) ? actions : Base.Actions);
}
