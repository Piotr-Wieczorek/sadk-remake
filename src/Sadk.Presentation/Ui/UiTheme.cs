using Godot;
using Sadk.Engine.Assets;
using Sadk.Presentation.Assets;

namespace Sadk.Presentation.Ui;

/// <summary>
/// The game's UI theme: one Godot <c>Theme</c> for every screen, made from each layer's <see cref="Path"/>
/// (<c>ui/theme.tres</c>), merged bottom to top: the engine's own (the base: its type variations,
/// <see cref="ThemeVariations"/>, and the controls' looks), then the mods' in load order, each over what lies below it
/// (<c>Theme.MergeWith</c>). A mod's file therefore holds only what it changes or adds: a colour of a variation, a
/// stylebox of <c>Button</c>, a variation of its own. The files are Godot text resources (made and edited in Godot's theme
/// editor); a relative path in one names a file next to it in the virtual file system.
/// <para>
/// The theme is one object for the life of the game: <see cref="Rebuild"/> refills it when the layers change (a mod set
/// loaded or unloaded), and every control under a <see cref="Root"/> follows at once. Godot passes a theme down only
/// through controls and windows, not through a <c>CanvasLayer</c>, so every layer of controls starts with a root: the
/// game's for its screens and overlays, a mod's own for the layers it makes (a world's HUD).
/// </para>
/// </summary>
public static class UiTheme
{
    /// <summary>
    /// The logical path of each layer's theme.
    /// </summary>
    public const string Path = "ui/theme.tres";

    static readonly List<string> problems = new();

    /// <summary>
    /// The merged theme.
    /// </summary>
    public static Theme Current { get; } = new();

    /// <summary>
    /// The files of the last <see cref="Rebuild"/> that were left out, and why.
    /// </summary>
    public static IReadOnlyList<string> Problems => problems;

    /// <summary>
    /// The files it was made from, bottom to top (their layers' names).
    /// </summary>
    public static IReadOnlyList<string> Layers { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// Refills <see cref="Current"/> from the layers' themes (on the main thread). A file that is no theme is a problem
    /// and left out; the others still apply.
    /// </summary>
    public static void Rebuild(VirtualFileSystem vfs, VfsResourceLoader loader)
    {
        files = vfs;
        layerLoader = loader;
        problems.Clear();
        var used = new List<string>();
        var merged = Merge(vfs, loader, Path, problems, used);
        // the layers are read before the shown theme is touched; Clear leaves the defaults, so those go back by hand
        Clear(Current);
        Current.MergeWith(merged);
        Layers = used;
    }

    static VirtualFileSystem? files;
    static VfsResourceLoader? layerLoader;

    /// <summary>
    /// A theme of a screen's own, made as <see cref="Current"/> is from every layer's file of <paramref name="path"/>, bottom to top,
    /// each over what lies below it: the map editor's look (<c>ui/mapeditor.tres</c>), which its screen's root lays over the game's
    /// theme. A file that is no theme is named in <paramref name="problems"/> and left out. Empty before the first
    /// <see cref="Rebuild"/>, which names the file system.
    /// </summary>
    public static Theme Layered(string path, ICollection<string>? problems = null) =>
        files is not null && layerLoader is not null ? Merge(files, layerLoader, path, problems, null) : new Theme();

    static Theme Merge(VirtualFileSystem vfs, VfsResourceLoader loader, string path, ICollection<string>? problems, List<string>? used)
    {
        var merged = new Theme();
        foreach (var entry in vfs.FindAll(path))
        {
            if (loader.LoadLayerFile(entry) is Theme layer)
            {
                merged.MergeWith(layer);
                used?.Add(entry.Layer.Name);
            }
            else problems?.Add($"{entry}: not a Theme resource; left out");
        }
        return merged;
    }

    /// <summary>
    /// Empties a theme to be filled again, its defaults too (<c>Theme.Clear</c> leaves those), so the controls that show it follow
    /// the refill.
    /// </summary>
    public static void Clear(Theme theme)
    {
        theme.Clear();
        theme.DefaultFont = null;
        theme.DefaultFontSize = -1;
        theme.DefaultBaseScale = 0;
    }

    /// <summary>
    /// A control that fills its layer, lets the input through and carries the theme to the controls added under it.
    /// </summary>
    public static Control Root(string name)
    {
        var root = new Control { Name = name, Theme = Current, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        return root;
    }
}
