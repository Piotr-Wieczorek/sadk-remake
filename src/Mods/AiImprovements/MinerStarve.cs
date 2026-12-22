using Core.Game.AI;
using Sadk.Engine.Content;

namespace AiImprovements;

/// <summary>
/// With <c>goldMines</c> (default 5) or more finished gold mines, orders the miner-starve sacrifice through the sacrifice
/// manager's public steps (<c>TryOrder</c>: its research, its needs, then the order), every <c>every</c> ticks (default 331),
/// only while the player's sacrifices are on and a sacrifice building is idle.
/// </summary>
[AiTask("aiimprovements.minerStarve")]
[AiTaskAfter(AiTaskNames.Sacrifices)]
public sealed class MinerStarve : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        var p = c.Player;
        if (!p.SacrificesEnabled || !c.Every(c.Use.Int("every", 331))) return;

        int mines = 0;
        foreach (var b in p.Village.Buildings)
            if (b.Owner == p.Slot && b.Finished && b.Definition.Entry?.Key is { } k && k.Contains("goldmine", StringComparison.OrdinalIgnoreCase))
                mines++;
        if (mines < c.Use.Int("goldMines", 5)) return;

        var manager = p.SacrificeManager;
        manager.State.Refresh();
        if (manager.State.IdleBuilding is not { } building) return;
        foreach (int id in manager.State.MapSacrifices)
            if (manager.State.Def(id) is { } def && (def.Name ?? "").Contains("minerstarve", StringComparison.OrdinalIgnoreCase)
                && manager.State.CanUse(id))
            {
                manager.TryOrder(id, building);
                return;
            }
    }
}
