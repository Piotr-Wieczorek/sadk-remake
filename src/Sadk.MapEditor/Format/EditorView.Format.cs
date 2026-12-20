using Godot;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// What Check map reads of the format (docs/remake/map-editor.md §6.4), and the original's preview of Save's render
/// (<see cref="OriginalFiles.Saving"/>).
/// </summary>
public sealed partial class EditorView
{
    /// <summary>
    /// What Check map's checks read (<see cref="MapCheckInput"/>): the world, the map as Save writes it, the registry, and for the
    /// rules of a format the original loads the format, the name, the catalog, the other maps' identities and the package's files.
    /// </summary>
    internal static MapCheckInput CheckInput(EditorContext c)
    {
        var s = c.Session;
        var vfs = c.Render.Vfs;
        bool original = s.Format.OriginalClients;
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
