using Core.Game.Rendering.Selection;
using NavalCombatFix.Invasion;

namespace NavalCombatFix.Client;

/// <summary>
/// "Prepare naval invasion" (<c>invasion.cpp</c>'s button hooks: <c>set_selection_kind</c>, <c>set_action</c>,
/// <c>set_availability</c>, <c>refresh_availability</c>, <c>execute_action</c>): a button on the sea route's box after the
/// game's three expedition buttons, so in the buoy's free 4th slot (<c>MenuSelection::SetSelectionKind</c> S 00616f40 kind 0
/// fills slots 1-3). Available as the simulation half answers (<see cref="IInvasionQueries.InvasionBlockReason"/>, for the
/// game's selected route and the local player); unavailable, its tooltip is the reason's failure text (the
/// <c>actionfailurecodes</c> entries <c>navalcombatfix.prepareInvasion_1</c> .. <c>_4</c> the mod's patch adds to the layout).
/// Clicked, it sends <see cref="PrepareInvasion"/> with the route and the local player, as the game's route buttons send
/// theirs (S 00782d80: only while the game's selection is a sea route with a valid id; the command tests the rest).
/// </summary>
public static class InvasionButton
{
    /// <summary>
    /// The button's name, its tooltip's text key (<c>!navalcombatfix.prepareInvasion</c>) and the prefix of its failure
    /// codes in the layout.
    /// </summary>
    public const string Name = "navalcombatfix.prepareInvasion";

    /// <summary>
    /// The icon in core.game's action table (<c>&lt;actionbuttons&gt;</c>): the attack button's (<c>Action_Attack_Begin</c>,
    /// action 11), which the original borrows. [TODO] an icon of its own (the mod's README, to do).
    /// </summary>
    public static readonly (int Column, int Row) Icon = (3, 3);

    /// <summary>
    /// Registers the button on the sea route's box for the registrar's owner (the mod's <c>ctx.Registrar</c>).
    /// </summary>
    public static void Register(Sadk.Engine.Mods.Registrar to) =>
        SelectionActions.Add(to, new SelectionAction(Name)
        {
            Tooltip = "!" + Name,
            Icon = Icon,
            Availability = Availability,
            Command = s => s.GameTarget.Kind == GameSelection.ShipRoute && s.GameTarget.Id.IsValid
                ? new PrepareInvasion(s.GameTarget.Id.Value, s.Local)
                : null,
        }, SelectionKind.ShipRoute);

    /// <summary>
    /// <c>invasion.cpp</c> <c>set_availability</c> / <c>refresh_availability</c>: the reason for the game's selected route and
    /// the local player; unavailable with code −1 without a selected route or the invasion's view.
    /// </summary>
    public static (bool Available, int Code) Availability(MenuSelection s)
    {
        var route = s.GameTarget;
        if (route.Kind != GameSelection.ShipRoute) return (false, -1);
        // a standing question of the selection, answered by the thread that holds the world (sim-boundary.md §4.4)
        int code = s.Answer(static s => new InvasionBlockReason(s.GameTarget.Id, s.Local));
        return (code == 0, code);
    }
}
