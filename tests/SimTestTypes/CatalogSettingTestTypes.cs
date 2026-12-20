using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A source whose code declares its own settings by attribute (docs/remake/mods.md §6.2; CatalogSettingsTests): a catalog built
// from it declares them by the mod set's path, with a mod set's settings or without.

/// <summary>
/// A system that declares a startup, a match and a slot setting on its own properties and adds them up every tick.
/// </summary>
[SimSystem("declared.sum")]
public sealed class DeclaredSum : SimSystem
{
    [StartupSetting("depth", Default = 3, Min = 0, Max = 9)] public int Depth { get; set; }
    [MatchSetting("weight", Default = 2, Min = 0, Max = 9)] public int Weight { get; set; }

    [SlotSetting("share", Default = 10, Min = 0, Max = 100)]
    public IReadOnlyList<int> Share { get; set; } = Array.Empty<int>();

    /// <summary>
    /// The sum of the depth, the weight and slot 1's share over the ticks so far.
    /// </summary>
    [Saved] public int Total;

    public override void Update() => Total += Depth + Weight + Share[1];
}

/// <summary>
/// A second class of the same source that declares the slot setting <c>share</c> once more: a setting has one declaration.
/// </summary>
[SimSystem("declared.again")]
public sealed class DeclaredAgain : SimSystem
{
    [SlotSetting("share", Default = 20, Min = 0, Max = 100)]
    public IReadOnlyList<int> Share { get; set; } = Array.Empty<int>();

    public override void Update() { }
}
