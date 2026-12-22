using Core.Game.AI;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace AiImprovements;

/// <summary>
/// One grain per completed farm, added to the output stock of the player's first completed depot the way FreeGoods does:
/// every 3000 ticks for Egyptians (good <c>egyptCorn</c>) and 1000 for the other nations (good <c>corn</c>); on Nightmare
/// 1500 and 500. A farm is a building whose key contains "farm" (not the Egyptian goat farm).
/// </summary>
[AiTask("aiimprovements.farmGrain")]
[AiTaskAfter(AiTaskNames.Economy)]
public sealed class FarmGrain : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        var p = c.Player;
        if (p.Tribe is not { } tribe) return;
        bool egypt = (tribe.Entry?.Key ?? "").Contains("egypt", StringComparison.OrdinalIgnoreCase);
        bool nightmare = p.Profile?.Name == "Nightmare";
        int period = egypt ? (nightmare ? 1500 : 3000) : (nightmare ? 500 : 1000);
        if (!c.Every(period)) return;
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
