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
/// <item>Every 450 ticks (Nightmare 225): 1 log for Bavarians and Scots with a finished woodcutter; 1 water for Egyptians and
/// Scots with a finished well ("spring").</item>
/// <item>Nightmare only: the worker tool never below 5 (checked every 25 ticks); every 3000 ticks (5 minutes) 1 gold
/// (Bavarians) or 1 gold and 1 coal (Scots, Egyptians) with a finished gold mine, so the mints' coins count in the statistics;
/// and, with a finished barracks, one first-tier (level 0) melee soldier, one first-tier ranged soldier and one coin.</item>
/// </list>
/// </summary>
[AiTask("aiimprovements.freeGoods")]
[AiTaskAfter(AiTaskNames.Economy)]
public sealed class FreeGoods : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        var p = c.Player;
        if (p.Tribe is not { } tribe) return;
        if (p.Village.FindCompletedDepotOf(p.Slot) is not { } depot) return;
        bool nightmare = p.Profile?.Name == "Nightmare";
        string name = tribe.Entry?.Key ?? "";
        bool egypt = name.Contains("egypt", StringComparison.OrdinalIgnoreCase);
        bool scots = name.Contains("scot", StringComparison.OrdinalIgnoreCase);
        bool changed = false;

        // Nightmare: the tool stock never falls below 5
        if (nightmare && c.Every(25) && tribe.WorkerToolGood?.Entry is { } tool)
            for (int missing = 5 - p.Stock(p.ToolGood); missing > 0; missing--)
            {
                depot.OutputStock.AddOne(tool);
                changed = true;
            }

        // the economy cheats, one cycle every 450 ticks (Nightmare 225)
        if (c.Every(nightmare ? 225 : 450))
        {
            if (!egypt && HasFinished(p, "woodcutter") && tribe.Goods.FirstOrDefault(g => g.Entry?.Key == "wood")?.Entry is { } wood)
            {
                depot.OutputStock.AddOne(wood);
                changed = true;
            }
            if ((egypt || scots) && HasFinished(p, "spring") && tribe.Goods.FirstOrDefault(g => g.Entry?.Key == "water")?.Entry is { } water)
            {
                depot.OutputStock.AddOne(water);
                changed = true;
            }
        }

        // Nightmare: first-tier soldiers of both kinds and a coin, once a barracks stands
        if (nightmare && c.Every(3000) && HasFinished(p, "goldmine"))
        {
            if (tribe.Goods.FirstOrDefault(g => Has(g.Entry?.Key, "gold"))?.Entry is { } gold)
            {
                depot.OutputStock.AddOne(gold);
                changed = true;
            }
            if ((egypt || scots) && tribe.Goods.FirstOrDefault(g => Has(g.Entry?.Key, "coal"))?.Entry is { } coal)
            {
                depot.OutputStock.AddOne(coal);
                changed = true;
            }
        }

        if (nightmare && c.Every(3000) && HasFinished(p, "casern"))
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

    static bool Has(string? key, string part) => key is not null && key.Contains(part, StringComparison.OrdinalIgnoreCase);

    static bool HasFinished(AiPlayer p, string keyPart)
    {
        foreach (var b in p.Village.Buildings)
            if (b.Owner == p.Slot && b.Finished && Has(b.Definition.Entry?.Key, keyPart))
                return true;
        return false;
    }
}
