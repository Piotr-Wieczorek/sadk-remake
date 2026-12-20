using System.Runtime.CompilerServices;
using Core.Game.AI;
using Core.Game.AI.Expansion;
using Core.Game.AI.Needs;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A mod's expansion producer (ExpansionProducerKindTests), as a mod of owner "test" brings it.

/// <summary>
/// A mod's producer: once per player a request "anywhere" (kind 3) older than any of the base game's, then nothing; it
/// counts the results reported to it.
/// </summary>
[SlotImplementation(Name)]
public sealed class AnywhereProducer : IExpansionProducer
{
    public const string Name = "test.anywhere";

    public sealed class Request
    {
        public readonly ExpansionTarget Target = new();
        public bool Asked;
        public int Finished;
    }

    static readonly ConditionalWeakTable<AiPlayer, Request> requests = new();

    public static Request Of(AiPlayer player) => requests.GetOrCreateValue(player);

    public int Id => 5;

    public ExpansionTarget TargetOf(AiPlayer player)
    {
        var r = Of(player);
        if (!r.Asked)
        {
            r.Asked = true;
            r.Target.Set(3, Sadk.Engine.Simulation.MapPos.None, -1f);
        }
        return r.Target;
    }

    public void Finish(AiPlayer player, bool succeeded)
    {
        var r = Of(player);
        r.Finished++;
        r.Target.Kind = 0;
    }
}
