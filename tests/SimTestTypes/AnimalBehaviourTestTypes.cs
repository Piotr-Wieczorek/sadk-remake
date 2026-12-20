using Core.Game.Entities;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's animal that forwards every step to the one below (AnimalBehaviourTests): a match with it must tick as one without.
/// </summary>
[SlotImplementation(AnimalBehaviourNames.Wild)]
public sealed class ForwardingAnimal(IAnimalBehaviour below) : WildAnimal(below);

/// <summary>
/// A mod's animal that counts the calls it gets and forwards each to the one below (AnimalBehaviourTests): the base game's
/// direct path, taken while no mod layers the animal, must not pass a layer by.
/// </summary>
[SlotImplementation(AnimalBehaviourNames.Wild)]
public sealed class CountingAnimal(IAnimalBehaviour below) : WildAnimal(below)
{
    public int Updates { get; private set; }
    public int States { get; private set; }
    public int Idles { get; private set; }

    public override bool Update(in AnimalContext c)
    {
        Updates++;
        return base.Update(c);
    }

    protected override bool UpdateState(in AnimalContext c, int state)
    {
        States++;
        return base.UpdateState(c, state);
    }

    protected override void OnIdle(in AnimalContext c)
    {
        Idles++;
        base.OnIdle(c);
    }
}

/// <summary>
/// A mod's animal with a state of its own: when a walk ends it grazes (<see cref="Grazing"/>) for the ticks it would have
/// idled, then idles one tick and roams as before. Its state lives on the animal (its state and counter).
/// </summary>
[SlotImplementation(AnimalBehaviourNames.Wild)]
public sealed class GrazingAnimal(IAnimalBehaviour below) : WildAnimal(below)
{
    public static readonly ModState Grazing = new("test.animal.grazing");

    protected override void OnWalking(in AnimalContext c)
    {
        base.OnWalking(c);
        if (c.Animal.State == AnimalStates.Idle) c.Resources.SetAnimalState(c.Animal, Grazing);
    }

    protected override bool UpdateState(in AnimalContext c, int state)
    {
        if (state != Grazing) return base.UpdateState(c, state);
        if (--c.Animal.Counter < 0)
        {
            c.Animal.Counter = 0;
            c.Animal.State = AnimalStates.Idle;
        }
        return false;
    }
}

/// <summary>
/// A mod's animal behaviour of its own name, which an animal type names (<c>AnimalDef.Behaviour</c>): it does nothing at all.
/// </summary>
[SlotImplementation(Name)]
public sealed class StatueAnimal : WildAnimal
{
    public const string Name = "test.animal.statue";

    protected override bool UpdateState(in AnimalContext c, int state) => false;
}
