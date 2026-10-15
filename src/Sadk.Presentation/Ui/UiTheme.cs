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
        problems.Clear();
        var used = new List<string>();
        var merged = new Theme();
        foreach (var entry in vfs.FindAll(Path))
        {
            if (loader.LoadLayerFile(entry) is Theme layer)
            {
                merged.MergeWith(layer);
                used.Add(entry.Layer.Name);
            }
            else problems.Add($"{entry}: not a Theme resource; left out");
        }
        // the layers are read before the shown theme is touched; Clear leaves the defaults, so those go back by hand
        Current.Clear();
        Current.DefaultFont = null;
        Current.DefaultFontSize = -1;
        Current.DefaultBaseScale = 0;
        Current.MergeWith(merged);
        Layers = used;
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
