using System.Collections.Concurrent;
using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// Keeps the Godot script of the engine's and the base game's node types alive once an instance was made. Godot makes the
/// script of a C# type when its first instance is made (<c>ScriptManagerBridge.GetOrLoadOrCreateScriptForType</c>, which reads
/// the type's methods, properties and signals by reflection, <c>UpdateScriptClassInfo</c>) and frees it with the type's last
/// instance; a type whose instances all go between two uses (the goods lists of an info box, which die with the box) has its
/// script made again, and read again by reflection, at the next one (the allocation bench, 2026-12-21: 138 KB of the frame
/// a construction site's box is built in, again in every build, while the widget types with a living instance are not read
/// again). Types of a collectible assembly (a mod's code) are not kept: a kept script would keep the mod's code loaded.
/// </summary>
internal static class ScriptHold
{
    static readonly ConcurrentDictionary<Type, Script> held = new();

    /// <summary>
    /// Keeps the script of <paramref name="node"/>'s type, once per type.
    /// </summary>
    public static void Keep(GodotObject node)
    {
        var type = node.GetType();
        if (held.ContainsKey(type) || type.Assembly.IsCollectible) return;
        using var script = node.GetScript();
        if (script.AsGodotObject() is Script s) held.TryAdd(type, s);
    }
}
