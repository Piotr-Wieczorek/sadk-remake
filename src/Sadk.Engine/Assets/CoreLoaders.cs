using System.Xml.Linq;
using Sadk.Formats.Effects;
using Sadk.Formats.Text;

namespace Sadk.Engine.Assets;

/// <summary>
/// Lua source as the host gets it: the converted text (Latin-1, one byte per character, lua.md §3.2) and its
/// logical path for error reports.
/// </summary>
/// <param name="Path">The file's logical path.</param>
/// <param name="Text">The source text.</param>
[ModApi(Since = "0.4")]
public sealed record LuaSource(string Path, string Text);

/// <summary>
/// A text table: key → value (formats-inventory.md §3.9). A missing key shows the key, as in the original.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class TextTableAsset
{
    /// <summary>
    /// The table's texts by key.
    /// </summary>
    public IReadOnlyDictionary<string, string> Entries { get; }

    /// <summary>
    /// A table of the texts given.
    /// </summary>
    public TextTableAsset(IReadOnlyDictionary<string, string> entries) => Entries = entries;

    /// <summary>
    /// The text of a key; the key itself when the table has none.
    /// </summary>
    public string Get(string key) => Entries.TryGetValue(key, out var v) ? v : key;
}

/// <summary>
/// The loaders that need no engine: XML documents, text tables, Lua source, particle effects, shader text; and the
/// importers of the original's formats (<see cref="BaseImporters.Runtime"/>), which every host applies to mods' raw files.
/// </summary>
public static class CoreLoaders
{
    public static void Register(AssetLoaders loaders)
    {
        BaseImporters.Register(loaders);
        loaders.Register(new AssetLoader<XDocument>(AssetKinds.Xml, ".xml", s =>
        {
            using var stream = s.Open();
            return XDocument.Load(stream);
        }));
        loaders.Register(new AssetLoader<TextTableAsset>(AssetKinds.TextTable, ".txt",
            s => new TextTableAsset(TextTable.Parse(System.Text.Encoding.UTF8.GetString(s.ReadAllBytes())))));
        loaders.Register(new AssetLoader<LuaSource>(AssetKinds.Lua, ".lua",
            s => new LuaSource(s.Path, System.Text.Encoding.Latin1.GetString(s.ReadAllBytes()))));
        loaders.Register(new AssetLoader<PfxFile>(AssetKinds.Effect, ".pfx.json",
            s => PfxJson.Read(System.Text.Encoding.UTF8.GetString(s.ReadAllBytes()))));
        loaders.Register(new AssetLoader<PfxFile>(AssetKinds.Effect, ".pfx", s => PfxFile.Parse(s.ReadAllBytes())));
        // a map package with its overlays; the whole map must read: the manifest and the world's MapInfo
        loaders.Register(new AssetLoader<MapPackage>(AssetKinds.Map, ".sadkmap", s =>
        {
            var map = MapPackage.Open(s.Vfs, s.Entry);
            var world = map.Files.Find($"world/{map.Name}.s2m") ?? throw new InvalidDataException($"{s.Path}: no world/{map.Name}.s2m");
            Sadk.Formats.Map.S2mReader.ReadInfo(map.Files.ReadAllBytes(world));
            return map;
        }));
        foreach (var (kind, ext) in new[] { (AssetKinds.Shader, ".gdshader"), (AssetKinds.ShaderInclude, ".gdshaderinc"), (AssetKinds.Glsl, ".glsl") })
            loaders.Register(new AssetLoader<string>(kind, ext, s => System.Text.Encoding.UTF8.GetString(s.ReadAllBytes())));
    }
}
