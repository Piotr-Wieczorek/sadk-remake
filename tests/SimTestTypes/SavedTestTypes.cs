using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// The [Saved] layer's test types (SavedFieldsTests), as a mod of owner "test" brings them: apart from Sadk.Tests, whose
// assembly is a built-in test mod's simulation code, where every [SimSystem] would join the catalog.

/// <summary>
/// What a mod's state holds, one member of each kind of value.
/// </summary>
public sealed class SavedBag
{
    [Saved] public int Count;
    [Saved] public long Big;
    [Saved] public bool Flag;
    [Saved] public double Ratio;
    [Saved] public float Half;
    [Saved] public string? Text;
    [Saved] public DayOfWeek Day;
    [Saved] public EntityId Target;
    [Saved] public MapPos Cell;
    [Saved] public List<int> Numbers = new();
    [Saved] public int[] Fixed = Array.Empty<int>();
    [Saved] public HashSet<string> Names = new();
    [Saved] public Dictionary<EntityId, int> PerBuilding = new();
    [Saved] public SavedInner? Inner;
    [Saved(Name = "renamed")] public int NewName { get; set; }
    public int NotSaved;
}

/// <summary>
/// A class a saved member holds.
/// </summary>
public sealed class SavedInner
{
    [Saved] public int Level;
    [Saved] public List<string> Tags = new();
}

/// <summary>
/// An older version of <see cref="SavedBag"/>'s mod: fewer members, one the newer one lacks.
/// </summary>
public sealed class SavedBagOld
{
    [Saved] public int Count;
    [Saved] public int Gone;
}

/// <summary>
/// A mod's system that keeps its state only in [Saved] members: no ISaveSection, no WriteChecksum of its own.
/// </summary>
[SimSystem("test.savedCounter")]
public sealed class SavedCounter : SimSystem
{
    [Saved] public int Ticks;
    [Saved] public Dictionary<EntityId, int> PerBuilding = new();
    [Saved] public RegistryEntry? Last;

    public override void Update() => Ticks++;
}
