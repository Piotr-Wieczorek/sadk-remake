using Sadk.Engine.Mods;

namespace GodotSimMod;

/// <summary>
/// A simulation entry point that uses Godot: refused, simulation code must run headless (mods.md §7.1).
/// </summary>
public sealed class Entry : IMod
{
    public void OnLoad(ModContext ctx) => _ = new Godot.Vector3(1, 2, 3).Length();
}
