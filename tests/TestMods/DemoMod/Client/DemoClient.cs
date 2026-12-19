using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Mods;

namespace Demo;

/// <summary>
/// The demo's client part: idea 4 shown on the store box (the castle's and the storehouse's box, the original's one action
/// "destroy"): four actions of the demo after it, so the action menu has five buttons and grows its half circle past the
/// original's four (<see cref="ActionPanelRules.Geometry"/>). Each only writes its number to the log; hotkeys 2..5 press them.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    /// <summary>
    /// The demo actions' tooltip.
    /// </summary>
    public const string Tooltip = "!demo.more";

    /// <summary>
    /// Their icons in core.game's action table: the arrows and the chest of row 0, the letter (unused by the original).
    /// </summary>
    static readonly (int, int)[] Icons = { (4, 0), (5, 0), (6, 0), (8, 0) };

    public void OnLoad(ModContext ctx)
    {
        for (int i = 0; i < Icons.Length; i++)
        {
            int n = i + 1;
            SelectionActions.Add(ctx.Registrar, new SelectionAction($"demo.more{n}")
            {
                Tooltip = Tooltip, Icon = Icons[i], Run = _ => GD.Print($"demo: action {n} of the store box pressed"),
            }, SelectionKind.Depot);
        }
    }

    public void OnUnload(ModContext ctx) { }
}
