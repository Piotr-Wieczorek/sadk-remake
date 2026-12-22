using Core.Game.AI;
using Sadk.Engine.Content;

namespace AiImprovements;

/// <summary>
/// Gets the gold mines and mints that the sacrifices and coins need on their way early: every <c>every</c> ticks (default 300),
/// once need creation has left its first two stages, the player wants gold (<c>AiPlayer.Want</c>, a need the build order
/// makes) while its gold mines plus its open gold needs are fewer than <c>goldMines</c> (default 5), and wants coin while its
/// mints plus open coin needs are fewer than <c>mints</c> (default 2).
/// </summary>
[AiTask("aiimprovements.goldFirst")]
[AiTaskAfter(AiTaskNames.NeedCreation)]
public sealed class GoldFirst : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        var p = c.Player;
        if (!c.Every(c.Use.Int("every", 300)) || p.NeedCreation.Stage < 2 || p.Tribe is not { } tribe) return;

        int mines = 0, mints = 0;
        foreach (var b in p.Village.Buildings)
        {
            if (b.Owner != p.Slot || b.Definition.Entry?.Key is not { } key) continue;
            if (key.Contains("goldmine", StringComparison.OrdinalIgnoreCase)) mines++;
            else if (key.Contains("mint", StringComparison.OrdinalIgnoreCase)) mints++;
        }

        if (tribe.Goods.FirstOrDefault(g => g.Entry?.Key?.Contains("gold", StringComparison.OrdinalIgnoreCase) == true)?.Entry is { } gold
            && mines + p.CountNeedsOfType(gold.Id) < c.Use.Int("goldMines", 5))
            p.Want(gold);

        if (tribe.SoldierUpgradeGood?.Entry is { } coin && mints + p.CountNeedsOfType(coin.Id) < c.Use.Int("mints", 2))
            p.Want(coin);
    }
}
