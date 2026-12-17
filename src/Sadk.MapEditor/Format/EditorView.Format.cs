using Godot;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// Save in the Original format (docs/remake/map-editor.md §6.4): beside the package, the original's files of the same map
/// (<see cref="OriginalFiles"/>), with the preview Save rendered.
/// </summary>
public sealed partial class EditorView
{
    // the original's files of the package just written, into <user data>/maps/original/<name>/
    // made in memory first (it can refuse a map), written inside the package's own write (EditorMaps.Write): the returned action
    Action PrepareOriginal(EditorContext c, string name, byte[] package, Image? picture)
    {
        var preview = PreviewOf(picture);
        if (preview is null) c.Say("!core.mapeditor.format.nopreview");
        var files = OriginalFiles.Of(name, package, preview, c.Session.Opened.Info.Name);
        return () =>
        {
            var folder = OriginalFiles.Write(name, files);
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.format.written"), name, folder));
            GD.Print($"core.mapeditor: wrote the original files of {name} ({string.Join(", ", files.Keys)}) to {folder}");
        };
    }

    /// <summary>
    /// What Check map's checks read (<see cref="MapCheckInput"/>): the world, the map as Save writes it, the registry, and for the
    /// Original format's rules the format, the name, the catalog, the other maps' identities and the package's files.
    /// </summary>
    internal static MapCheckInput CheckInput(EditorContext c)
    {
        var s = c.Session;
        var vfs = c.Render.Vfs;
        bool original = s.Format == MapFormat.Original;
        byte[]? package = s.PackagePath is { } path && vfs.Find(path) is { } entry ? vfs.ReadAllBytes(entry) : null;
        return new MapCheckInput(s.World, c.Snapshot, c.Registry)
        {
            Format = s.Format,
            Name = s.Name,
            Catalog = c.Mod.Simulation,
            OtherMaps = original ? OriginalChecks.OtherMaps(vfs, s.PackagePath, TestPlayMaps.LayerName) : [],
            Package = package,
            Mods = s.Mods,
            Installed = c.Mod.Maps?.Installed() ?? Sadk.Engine.Mods.InstalledMods.None,
            Scripts = s.ReadScriptFolder(),
            ScriptBuild = c.Mod.MatchScripts?.Code,
        };
    }

    /// <summary>
    /// A rendered picture as the original's preview: the size of the shipped previews (<see cref="MapPicture.PreviewSide"/>
    /// square, frontend-screens.md §3.4), RGBA; null without a picture.
    /// </summary>
    internal static Preview? PreviewOf(Image? picture)
    {
        if (picture is null || picture.IsEmpty()) return null;
        var image = (Image)picture.Duplicate();
        if (image.IsCompressed()) image.Decompress();
        image.Convert(Image.Format.Rgba8);
        int side = MapPicture.PreviewSide;
        if (image.GetWidth() != side || image.GetHeight() != side) image.Resize(side, side, Image.Interpolation.Lanczos);
        return new Preview(side, side, image.GetData());
    }
}
