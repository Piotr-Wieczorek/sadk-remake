using Core.Game.AI;
using Sadk.Engine.Content;

namespace AiImprovements;

/// <summary>
/// Production limits, checked every <c>every</c> ticks (default 20): finished sawmills are switched off while the plank stock
/// is at <c>plankLimit</c> (default 50) or more and on again below it; finished locksmitheries (the tool producers) are
/// switched off at <c>toolLimit</c> (default 15) or more (the base LockSmith switches them on below 20 and off from 20, so
/// below 15 it is the base that keeps them on). Egypt has no plank good, so its brickyards are left alone.
/// </summary>
[AiTask("aiimprovements.productionLimits")]
[AiTaskAfter(AiTaskNames.Economy)]
public sealed class ProductionLimits : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (!c.Every(c.Use.Int("every", 20))) return;
        var p = c.Player;
        if (p.Tribe is not { } tribe) return;

        int planks = -1;
        if (tribe.Goods.FirstOrDefault(g => g.Entry?.Key == "plank") is { } plank) planks = p.Stock(AiData.IdOf(plank));
        int tools = p.Stock(p.ToolGood);
        int plankLimit = c.Use.Int("plankLimit", 50), toolLimit = c.Use.Int("toolLimit", 15);

        foreach (var b in p.Village.Buildings)
        {
            if (b.Owner != p.Slot || !b.Finished || b.Definition.Entry?.Key is not { } key) continue;
            if (planks >= 0 && key.Contains("sawmill", StringComparison.OrdinalIgnoreCase))
            {
                bool on = planks < plankLimit;
                if (b.Production.Enabled != on) p.Village.SetProductionEnabled(b, on);
            }
            else if (tools >= toolLimit && key.Contains("locksmith", StringComparison.OrdinalIgnoreCase) && b.Production.Enabled)
                p.Village.SetProductionEnabled(b, false);
        }
    }
}
