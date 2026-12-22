namespace Sadk.Engine.Simulation;

/// <summary>
/// Reads what an older version of a mod saved in another form: a public class with a constructor without parameters in the
/// mod's simulation code is found by this interface, made anew for every load and called once, after every section, component
/// and grid layer of the save was read and before the sections' <see cref="ISaveSection.Relink"/>. It runs on every load, a
/// save of the present version too, so it changes only what it finds in the old form.
/// <para>
/// The old section comes from <see cref="SaveLoad.Former"/>; old <c>[Saved]</c> members are read by
/// <see cref="SavedFields.Load"/> into an object that still has them. As in every load, no new unique id and no random number
/// may be taken. A save this cannot read (<see cref="SaveFormatException"/>) drops the section with a warning; the match loads.
/// </para>
/// <code><![CDATA[
/// // version 1 kept the loaves in the section of a system "mymod.bakery"; version 2 keeps them on the building
/// public sealed class LoavesOfVersion1 : ISaveUpgrade
/// {
///     [Saved] public Dictionary<EntityId, int> Loaves = new();
///
///     public void Upgrade(SaveLoad load)
///     {
///         if (load.Former("mymod.bakery") is not { } old) return;       // a save of version 2
///         SavedFields.Load(this, old, load);
///         foreach (var (bakery, n) in Loaves.OrderBy(l => l.Key.Value))
///             if (load.World.Components.Ensure<Oven>(bakery, Oven.Name) is { } oven) oven.Loaves = n;
///     }
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public interface ISaveUpgrade
{
    /// <summary>
    /// Brings what the save has in an older form into the world.
    /// </summary>
    void Upgrade(SaveLoad load);
}
