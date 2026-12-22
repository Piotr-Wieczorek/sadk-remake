namespace Sadk.Engine;

/// <summary>
/// Marks a method or property that runs every frame or every tick (a hot path): the game's analyzers
/// (<c>Sadk.Analyzers</c>, SADK1004 to SADK1011) then warn of what allocates in it, the garbage a frame makes and the
/// collector later pays for: a string looked up as a Godot name, LINQ, a capturing lambda or a delegate, <c>new</c> of a
/// reference type, boxing, a string made, <c>foreach</c> over an interface, reflection. Godot's per-frame overrides
/// (<c>_Process</c>, <c>_PhysicsProcess</c>, <c>_Draw</c>, <c>_Input</c>, <c>_UnhandledInput</c>,
/// <c>_UnhandledKeyInput</c>, <c>_ShortcutInput</c>, <c>_GuiInput</c>) are hot paths without the mark.
/// <para>
/// The mark reaches the lambdas and local functions inside the member, not the methods it calls: a method called from a
/// hot path carries the mark itself when it runs as often. Code on a throw path and under <c>#if DEBUG</c> is not
/// checked. A warning that is acceptable where it stands is suppressed with its reason,
/// <c>[SuppressMessage("Sadk.HotPath", "SADK1009", Justification = "…")]</c> or <c>#pragma warning disable SADK1009 // …</c>;
/// one without a reason is the warning SADK1012.
/// </para>
/// <code><![CDATA[
/// [HotPath]
/// void RefreshRows()
/// {
///     foreach (var row in rows)             // a List<T>: its own struct enumerator, nothing allocated
///     {
///         if (row.Count == row.Shown) continue;
///         row.Shown = row.Count;
/// #pragma warning disable SADK1009 // a count is formatted only when it changes
///         row.Label.Text = row.Count.ToString();
/// #pragma warning restore SADK1009
///     }
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property, Inherited = false)]
public sealed class HotPathAttribute : Attribute
{
}
