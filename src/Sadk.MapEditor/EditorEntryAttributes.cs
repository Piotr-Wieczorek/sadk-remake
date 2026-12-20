using System.Reflection;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.MapEditor;

/// <summary>
/// Declares a mod's class as an editing mode (<see cref="MapEditorParts.Modes"/>, <see cref="EditorModeType"/>): when the mod set
/// loads, the class is registered for its mod (<see cref="RegistryEntryAttribute"/>), made for each open editor with its
/// constructor that takes the <see cref="EditorContext"/>. A mode that keeps its options between sessions
/// (<see cref="EditorModeType.Keep"/>) is registered in the mod's <c>OnLoad</c> instead.
/// <code><![CDATA[
/// [EditorMode("mymod.paint", "!mymod.paint", Order = 900, Icon = "mymod/icons/paint.svg")]
/// public sealed class PaintMode(EditorContext c) : EditorMode(c) { … }
/// ]]></code>
/// core.mapeditor registers its own modes in its entry point (<see cref="MapEditorMod.RegisterEntries"/>), the door a tool or a
/// test without a mod set calls too: the attribute is for mods.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class EditorModeAttribute(string id, string text) : RegistryEntryAttribute
{
    /// <summary>The mode's id.</summary>
    public string Id { get; } = id;

    /// <summary>The mode's name (a text key).</summary>
    public string Text { get; } = text;

    /// <summary>The key that chooses the mode (no modifier), or <see cref="Godot.Key.None"/>.</summary>
    public Key Key { get; set; }

    /// <summary>The icon's path in the virtual file system, or null.</summary>
    public string? Icon { get; set; }

    /// <summary>Whether only a format with every remake addition offers the mode (<see cref="MapFormat.Full"/>).</summary>
    public bool RemakeOnly { get; set; }

    public override void Register(RegistrySet scope, Type type, string owner, Func<object> create)
    {
        var made = EditorEntryAttributes.Maker<IEditorMode>(type);
        scope.Register(MapEditorParts.Modes, Id, new EditorModeType(Id, Text, Order, made) { Key = Key, Icon = Icon, RemakeOnly = RemakeOnly },
            owner, Order);
    }
}

/// <summary>
/// Declares a mod's class as a dialog of the Edit or Generate menu (<see cref="MapEditorParts.Dialogs"/>,
/// <see cref="EditorDialogType"/>): registered for its mod when the mod set loads, made with its constructor that takes the
/// <see cref="EditorContext"/>.
/// <code><![CDATA[
/// [EditorDialog("mymod.noise", "!mymod.noise.title", Order = 900)]
/// public sealed class NoiseDialog(EditorContext c) : EditDialog(c, "!mymod.noise.title") { … }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class EditorDialogAttribute(string id, string text) : RegistryEntryAttribute
{
    /// <summary>The dialog's id (what <c>core.mapeditor.dialog</c> names).</summary>
    public string Id { get; } = id;

    /// <summary>The dialog's name (a text key).</summary>
    public string Text { get; } = text;

    /// <summary>Whether only a format with every remake addition offers the dialog (<see cref="MapFormat.Full"/>).</summary>
    public bool RemakeOnly { get; set; }

    public override void Register(RegistrySet scope, Type type, string owner, Func<object> create)
    {
        var made = EditorEntryAttributes.Maker<Dialogs.EditDialog>(type);
        scope.Register(MapEditorParts.Dialogs, Id, new EditorDialogType(Id, Text, Order, made) { RemakeOnly = RemakeOnly }, owner, Order);
    }
}

static class EditorEntryAttributes
{
    // what makes an object of a declared class for an open editor: its constructor (EditorContext)
    internal static Func<EditorContext, T> Maker<T>(Type type) where T : class
    {
        if (!typeof(T).IsAssignableFrom(type)) throw new InvalidOperationException($"{type.FullName} is not a {typeof(T).Name}");
        var ctor = type.GetConstructor(BindingFlags.Public | BindingFlags.Instance, [typeof(EditorContext)])
                   ?? throw new InvalidOperationException($"{type.FullName} has no public constructor taking the EditorContext");
        return c => (T)ctor.Invoke([c]);
    }
}
