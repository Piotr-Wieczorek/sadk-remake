using Core.Game.AI;
using Sadk.Engine.Content;

namespace AiImprovements;

/// <summary>
/// Runs right after the base construction task for the players whose profile names it. ConstructionSystem.Tick starts a new
/// order only every 50 ticks and doubles a back-off after each placed building (limit 2n + 2), reset only every 600 ticks, so a
/// busy AI sits idle most of each window; clearing it every tick lets the next poll start at once.
/// </summary>
[AiTask("aiimprovements.noBackoff")]
[AiTaskAfter(AiTaskNames.Construction)]
public sealed class NoBackoff : AiTask
{
    public override void Run(in AiTaskContext c) => c.Player.Construction.SetBackoff(0, 0);
}
