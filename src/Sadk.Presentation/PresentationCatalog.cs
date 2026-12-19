using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Sadk.Presentation;

/// <summary>
/// The presentation's registries of a loaded mod set (docs/remake/mods.md §14.5): the scope every open registry of the
/// presentation lives in (the world layers, the HUD widgets, the info boxes, the editor's parts, …), filled while the set
/// loads from what its mods register in their <c>OnLoad</c> (<c>ModContext.Register</c>) and from the classes their client
/// code marks (<see cref="RegistryEntryAttribute"/>), each entry owned by its mod. The host makes one before it loads a set,
/// hands its scope to the loader (<c>ModHost.Registries</c>) and disposes it after the set is unloaded; while it stands it is
/// the scope the presentation reads (<see cref="RegistrySet.Current"/>).
/// <para>
/// What lives shorter than the set registers in a scope inside it: a match, an open map editor, a screen
/// (<see cref="OpenScope"/>). Such a scope shows everything of the set's and takes its own registrations away when it ends,
/// so a registration made for one match cannot outlive it.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class PresentationCatalog : IDisposable
{
    /// <summary>
    /// The scope of a running match (<c>MatchContext.Registries</c>).
    /// </summary>
    public const string Match = "match";

    /// <summary>
    /// The scope of an open map editor (<c>EditorContext.Registries</c>).
    /// </summary>
    public const string Editor = "editor";

    /// <summary>
    /// The scope of a screen outside a match (the main menu, a lobby).
    /// </summary>
    public const string Screen = "screen";

    readonly IDisposable activation;

    /// <summary>
    /// The mod set's scope.
    /// </summary>
    public RegistrySet Registries { get; } = new("set");

    /// <summary>
    /// A catalog for the set about to be loaded, its scope the active one from now on.
    /// </summary>
    public PresentationCatalog() => activation = RegistrySet.Activate(Registries);

    /// <summary>
    /// The set is unloaded: the scope and everything still registered in it go.
    /// </summary>
    public void Dispose()
    {
        activation.Dispose();
        Registries.Dispose();
    }

    /// <summary>
    /// Opens a scope inside the current one and makes it the active scope until the result is disposed: a match's, an
    /// editor's or a screen's (<see cref="Match"/>, <see cref="Editor"/>, <see cref="Screen"/>, or a mod's own word). The
    /// one that opens it (the match's view, the editor's) disposes it when it closes.
    /// </summary>
    public static PresentationScope OpenScope(string kind) => new(RegistrySet.Current.OpenScope(kind));

    /// <summary>
    /// Every registry of the current scope with its entries, as text (<see cref="RegistrySet.Dump"/>): for a report or a test.
    /// </summary>
    public static IReadOnlyList<string> Dump() => RegistrySet.Current.Dump();
}

/// <summary>
/// A scope of the presentation that lives shorter than the mod set (<see cref="PresentationCatalog.OpenScope"/>): its
/// registries, the active ones while it stands.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class PresentationScope : IDisposable
{
    readonly IDisposable activation;

    /// <summary>
    /// The scope's registries: the set's entries with the scope's own over them.
    /// </summary>
    public RegistrySet Registries { get; }

    internal PresentationScope(RegistrySet registries)
    {
        Registries = registries;
        activation = RegistrySet.Activate(registries);
    }

    /// <summary>
    /// Ends the scope: its registrations go and the scope around it is the active one again.
    /// </summary>
    public void Dispose()
    {
        activation.Dispose();
        Registries.Dispose();
    }
}
