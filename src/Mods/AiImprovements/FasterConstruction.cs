using Core.Game.AI;
using Sadk.Engine.Content;

namespace AiImprovements;

[AiTask(AiTaskNames.Construction)]
public sealed class NoBackoff(IAiTask below) : AiTask(below)
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Player.Profile?.Name == "Strong")
            c.Player.Construction.SetBackoff(0, 0);
        base.Run(c);
    }
}
