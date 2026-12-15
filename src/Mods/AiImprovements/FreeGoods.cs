using Core.Game.AI;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace AiImprovements;

/// <summary>
/// The AI's cheats, done the way LockSmith.Update hands out the free tool (S 0058d130): a good is added to the output stock of
/// the player's first completed depot (<c>OutputStock.AddOne</c>) and <see cref="BuildingStockChanged"/> is emitted.
/// <list type="bullet">
/// <item>The worker tool never falls below <c>toolFloor</c> (default 5), checked every <c>toolEvery</c> ticks (default 25);
/// the base free tool only comes at exactly 0.</item>
/// <item>Every <c>every</c> ticks (default 450 = 45 s) <c>amount</c> (default 1) logs for Bavarians and Scots, or water for
/// Egyptians.</item>
/// </list>
/// Runs after the base economy task for the players whose profile names it.
/// </summary>
[AiTask("aiimprovements.freeGoods", After = AiTaskNames.Economy)]
public sealed class FreeGoods : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        var p = c.Player;
        if (p.Tribe is not { } tribe) return;
        if (p.Village.FindCompletedDepotOf(p.Slot) is not { } depot) return;
        bool changed = false;

        if (c.Every(c.Use.Int("toolEvery", 25)) && tribe.WorkerToolGood?.Entry is { } tool)
        {
            int floor = c.Use.Int("toolFloor", 5);
            for (int missing = floor - p.Stock(p.ToolGood); missing > 0; missing--)
            {
                depot.OutputStock.AddOne(tool);
                changed = true;
            }
        }

        if (c.Every(c.Use.Int("every", 450)))
        {
            string name = tribe.Entry?.Key ?? "";
            string? goodKey = name.Contains("egypt", StringComparison.OrdinalIgnoreCase) ? "water"
                : name.Contains("scot", StringComparison.OrdinalIgnoreCase) || name.Contains("bav", StringComparison.OrdinalIgnoreCase) ? "wood"
                : null;
            if (goodKey is not null && tribe.Goods.FirstOrDefault(g => g.Entry?.Key == goodKey)?.Entry is { } good)
            {
                for (int i = c.Use.Int("amount", 1); i > 0; i--) depot.OutputStock.AddOne(good);
                changed = true;
            }
        }

        if (changed) p.World.Emit(new BuildingStockChanged(depot.Id));
    }
}
