using Sadk.Engine.Simulation;
using Core.Game.Work;
using Sadk.Engine.Content;

namespace SimTestTypes;

// Work behaviours for the named behaviours' tests (WorkBehaviourTests), one broken on purpose: apart from Sadk.Tests, whose
// assembly is a built-in test mod's simulation code, where every [SlotImplementation] would join the catalog.

/// <summary>
/// A mod's own behaviour: its worker never starts a work, so it rests; the starts are counted.
/// </summary>
[SlotImplementation("test.neverWorks")]
public sealed class NeverWorks : WorkBehaviour
{
    static int starts;

    public static int Starts => Volatile.Read(ref starts);

    public override bool Start(in WorkContext job)
    {
        Interlocked.Increment(ref starts);
        return false;
    }
}

/// <summary>
/// A mod's replacement of a base behaviour under the base name.
/// </summary>
[SlotImplementation(WorkBehaviourNames.Idling)]
public sealed class TestIdling : WorkBehaviour
{
    public override bool IsScholar => true;
}

/// <summary>
/// Not a work behaviour: it implements no named contract.
/// </summary>
[SlotImplementation("test.loose")]
public sealed class LooseBehaviour;
