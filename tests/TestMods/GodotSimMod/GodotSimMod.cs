using Sadk.Engine.Mods;

namespace GodotSimMod;

/// A simulation entry point that uses Godot: refused, simulation code must run headless (mods.md §7.1).
public sealed class Entry : IMod
{
    public void OnLoad(ModContext ctx) => _ = new Godot.Vector3(1, 2, 3).Length();
}
