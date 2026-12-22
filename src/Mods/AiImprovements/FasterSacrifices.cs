using Core.Game.AI;
using Sadk.Engine.Content;

namespace AiImprovements;

/// <summary>
/// Runs the sacrifice manager's whole update (state refresh, best scored order, favourite or random order, start of the ready
/// ones) every <c>every</c> ticks (default 150) instead of only every 647 ticks, while the player's sacrifices are on.
/// </summary>
[AiTask("aiimprovements.fasterSacrifices")]
[AiTaskAfter(AiTaskNames.Sacrifices)]
public sealed class FasterSacrifices : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Player.SacrificesEnabled && c.Every(c.Use.Int("every", 150))) c.Player.SacrificeManager.Update();
    }
}
