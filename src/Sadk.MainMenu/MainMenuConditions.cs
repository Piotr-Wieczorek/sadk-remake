using Godot;
using Sadk.Engine;

namespace Core.MainMenu;

/// <summary>
/// The named conditions a main-menu entry is enabled by (<see cref="MenuItem.Enabled"/>; docs/remake/mods.md §14.5): an entry
/// stays plain data and names the condition, the code that knows the state registers it. The open menu asks them every frame,
/// so a condition is cheap (a profile's field, a flag), never a file or a network query.
/// <para>
/// A mod registers its conditions in its <c>OnLoad</c>; they go with the mod:
/// </para>
/// <code><![CDATA[
/// ctx.Register(MainMenuConditions.Registry, "vikings.online", () => VikingServer.Connected);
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

    /// <summary>
    /// The conditions by name: an entry under a registered name replaces that condition while it stands.
    /// </summary>
    public static readonly Sadk.Engine.Mods.RegistryKey<Func<bool>> Registry = new("core.mainmenu.conditions");

    // the conditions already reported as failing or missing, each with the registration it was reported for (its sequence;
    // -1 for a missing one), so a name registered anew is reported anew and nothing of a mod is kept here
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> reported = new(StringComparer.Ordinal);

    static bool Report(string name, long registration)
    {
        if (reported.TryGetValue(name, out long before) && before == registration) return false;
        reported[name] = registration;
        return true;
    }

    /// <summary>
    /// Whether the condition of the name holds; null when nobody registers it. A condition that throws does not hold.
    /// </summary>
    public static bool? Holds(string name)
    {
        if (Sadk.Engine.Mods.RegistrySet.Current.Get(Registry).Find(name) is not { } condition) return null;
        try { return condition.Value(); }
        catch (Exception e)
        {
            if (Report(name, condition.Sequence)) GD.PrintErr($"core.mainmenu: the condition {name} failed: {e.Message}");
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
        if (Report(name, -1)) GD.PrintErr($"core.mainmenu: no mod registers the condition {name}; its entries stay disabled");
        return false;
    }
}
