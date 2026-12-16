using Core.Game.AI;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace AiImprovements;

/// <summary>
/// One grain per completed farm, added to the output stock of the player's first completed depot the way FreeGoods does:
/// every <c>egyptEvery</c> ticks (default 3000) for Egyptians (good <c>egyptCorn</c>), every <c>every</c> ticks (default 1000)
/// for the other nations (good <c>corn</c>). A farm is a building whose key contains "farm" (not the Egyptian goat farm).
/// </summary>
[AiTask("aiimprovements.farmGrain", After = AiTaskNames.Economy)]
public sealed class FarmGrain : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        var p = c.Player;
        if (p.Tribe is not { } tribe) return;
        bool egypt = (tribe.Entry?.Key ?? "").Contains("egypt", StringComparison.OrdinalIgnoreCase);
        if (!c.Every(egypt ? c.Use.Int("egyptEvery", 3000) : c.Use.Int("every", 1000))) return;
        if (p.Village.FindCompletedDepotOf(p.Slot) is not { } depot) return;

        string key = egypt ? "egyptCorn" : "corn";
        if (tribe.Goods.FirstOrDefault(g => g.Entry?.Key == key)?.Entry is not { } grain) return;

        int farms = 0;
        foreach (var b in p.Village.Buildings)
            if (b.Owner == p.Slot && b.Finished && b.Definition.Entry?.Key is { } k
                && k.Contains("farm", StringComparison.OrdinalIgnoreCase) && !k.Contains("goat", StringComparison.OrdinalIgnoreCase))
                farms++;
        if (farms == 0) return;

        for (int i = 0; i < farms; i++) depot.OutputStock.AddOne(grain);
        p.World.Emit(new BuildingStockChanged(depot.Id));
    }
}
