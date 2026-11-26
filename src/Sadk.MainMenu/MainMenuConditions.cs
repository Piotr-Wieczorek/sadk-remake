using Godot;
using Sadk.Engine;

namespace Core.MainMenu;

/// <summary>
/// The named conditions a main-menu entry is enabled by (<see cref="MenuItem.Enabled"/>): an entry stays plain data and names
/// the condition, the code that knows the state registers it. The open menu asks them every frame, so a condition is cheap
/// (a profile's field, a flag), never a file or a network query.
/// <para>
/// A mod registers its conditions in its <c>OnLoad</c> and disposes the registrations in its <c>OnUnload</c>:
/// </para>
/// <code><![CDATA[
/// online = MainMenuConditions.Register("vikings.online", () => VikingServer.Connected);
/// ]]></code>
/// <para>
/// An entry naming a condition nobody registers is shown disabled (and the menu says so once).
/// </para>
/// </summary>
[ModApi]
public static class MainMenuConditions
{
    /// <summary>
    /// core.mainmenu's own: the profile has a last save (<c>BtContinue</c>, S 005e1dfd).
    /// </summary>
    public const string LastSave = "core.mainmenu.lastsave";

    static readonly Dictionary<string, Func<bool>> conditions = new(StringComparer.Ordinal);
    static readonly HashSet<string> reported = new(StringComparer.Ordinal);

    /// <summary>
    /// Registers the condition of the name, or replaces the registered one; disposing the result takes it away again (only
    /// while it is still this registration).
    /// </summary>
    public static IDisposable Register(string name, Func<bool> holds)
    {
        conditions[name] = holds;
        reported.Remove(name);
        return new Registration(name, holds);
    }

    /// <summary>
    /// Whether the condition of the name holds; null when nobody registers it. A condition that throws does not hold.
    /// </summary>
    public static bool? Holds(string name)
    {
        if (!conditions.TryGetValue(name, out var holds)) return null;
        try { return holds(); }
        catch (Exception e)
        {
            if (reported.Add(name)) GD.PrintErr($"core.mainmenu: the condition {name} failed: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Whether an entry with the condition <paramref name="name"/> (none: null or empty) is enabled; a condition nobody
    /// registers is reported once.
    /// </summary>
    public static bool Enables(string? name)
    {
        if (name is not { Length: > 0 }) return true;
        if (Holds(name) is { } holds) return holds;
        if (reported.Add(name)) GD.PrintErr($"core.mainmenu: no mod registers the condition {name}; its entries stay disabled");
        return false;
    }

    sealed class Registration(string name, Func<bool> holds) : IDisposable
    {
        public void Dispose()
        {
            if (conditions.TryGetValue(name, out var current) && current == holds) conditions.Remove(name);
        }
    }
}
