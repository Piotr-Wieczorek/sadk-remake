using Core.Game.AI;
using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace AiImprovements;

/// <summary>
/// The AI's cheats, done the way LockSmith.Update hands out the free tool (S 0058d130): a good is added to the output stock of
/// the player's first completed depot (<c>OutputStock.AddOne</c>) and <see cref="BuildingStockChanged"/> is emitted.
/// <list type="bullet">
/// <item>Both levels: 1 log (Bavarians, Scots; only with a finished woodcutter) or 1 water (Egyptians) every 450 ticks.</item>
/// <item>Nightmare only: the same every 150 ticks; the worker tool never below 5 (checked every 25 ticks); every 3000 ticks one
/// first-tier (level 0) melee soldier, one first-tier ranged soldier and one coin.</item>
/// </list>
/// </summary>
[AiTask("aiimprovements.freeGoods", After = AiTaskNames.Economy)]
public sealed class FreeGoods : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        var p = c.Player;
        if (p.Tribe is not { } tribe) return;
        if (p.Village.FindCompletedDepotOf(p.Slot) is not { } depot) return;
        bool nightmare = p.Profile?.Name == "Nightmare";
        bool changed = false;

        // Nightmare: the tool stock never falls below 5
        if (nightmare && c.Every(25) && tribe.WorkerToolGood?.Entry is { } tool)
            for (int missing = 5 - p.Stock(p.ToolGood); missing > 0; missing--)
            {
                depot.OutputStock.AddOne(tool);
                changed = true;
            }

        // logs or water
        if (c.Every(nightmare ? 150 : 450))
        {
            string name = tribe.Entry?.Key ?? "";
            bool egypt = name.Contains("egypt", StringComparison.OrdinalIgnoreCase);
            string goodKey = egypt ? "water" : "wood";
            bool allowed = egypt || HasFinished(p, "woodcutter");
            if (allowed && tribe.Goods.FirstOrDefault(g => g.Entry?.Key == goodKey)?.Entry is { } good)
            {
                depot.OutputStock.AddOne(good);
                changed = true;
            }
        }

        // Nightmare: first-tier soldiers of both kinds and a coin
        if (nightmare && c.Every(3000))
        {
            if (p.System.MilitaryConfig is { } config && p.GamePlayer.Tribe is { } tribeEntry)
                for (int kind = 0; kind < 2; kind++)
                    if (SoldierTable.GetSoldier(config, tribeEntry, kind, 0)?.Entry is { } soldier)
                    {
                        depot.OutputStock.AddOne(soldier);
                        changed = true;
                    }
            if (tribe.SoldierUpgradeGood?.Entry is { } coin)
            {
                depot.OutputStock.AddOne(coin);
                changed = true;
            }
        }

        if (changed) p.World.Emit(new BuildingStockChanged(depot.Id));
    }

    static bool HasFinished(AiPlayer p, string keyPart)
    {
        foreach (var b in p.Village.Buildings)
            if (b.Owner == p.Slot && b.Finished && b.Definition.Entry?.Key is { } k && k.Contains(keyPart, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
