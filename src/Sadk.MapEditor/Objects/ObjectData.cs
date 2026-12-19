using System.Xml.Linq;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;

namespace Core.MapEditor.Objects;

/// <summary>
/// A biome of the object list (docs/remake/map-editor.md §4.2): its id, its name (a text key), and how its entries are found: by
/// the prefixes of the original's display names (the original names its highland, Mediterranean (the editor's desert), snow
/// and lava entries <c>__Highland …</c>, <c>!!!MED …</c>, <c>--Snow …</c>, <c>((00 LAVA …</c>), by explicit entries, and
/// whether it takes the entries no rule names (<c>Default</c>: the original's common set, which maps of every landscape use).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record Biome(string Id, string Text, IReadOnlyList<string> Prefixes, bool Default);

/// <summary>
/// The object list's data (<c>mapeditor/objects.xml</c>, an asset of core.mapeditor; every mod's file of that path is read too,
/// in load order, so a mod adds biomes, entries of a biome and ground resources): the biomes, which entries belong to each, and
/// the goods the Resources section lists.
/// <code><![CDATA[
/// <Objects>
///   <Resources><Good key="gold"/><Good key="fish" textures="pattern_seaground"/></Resources>
///   <Biome id="highland" text="!core.mapeditor.biome.highland"><Name prefix="__Highland"/></Biome>
///   <Entry kind="deposit" key="tree_cypress_a" biomes="desert"/>
/// </Objects>
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ObjectData
{
    /// <summary>
    /// The data file in the virtual file system.
    /// </summary>
    public const string File = "mapeditor/objects.xml";

    readonly List<Biome> biomes = new();
    readonly List<string> resources = new();
    readonly Dictionary<string, Color> colours = new();
    readonly Dictionary<string, HashSet<string>> grounds = new();
    readonly Dictionary<(string Kind, string Key), HashSet<string>> explicitBiomes = new();
    readonly HashSet<(string Kind, string Key)> obsolete = new();

    /// <summary>
    /// The biomes, in their order.
    /// </summary>
    public IReadOnlyList<Biome> Biomes => biomes;

    /// <summary>
    /// The keys of the goods the Resources section lists, in their order.
    /// </summary>
    public IReadOnlyList<string> Resources => resources;

    /// <summary>
    /// The colour the editor shows a ground resource in (the overlays, their legend, the object list's swatch): the good's
    /// <c>colour</c> in the file (<c>#rrggbb</c>; a later file's replaces it), null when no file gives one.
    /// </summary>
    public Color? ColourOf(string good) => colours.TryGetValue(good, out var c) ? c : null;

    /// <summary>
    /// The keys of the ground textures a ground resource lies on (the good's <c>textures</c> in the file; a later file's replaces
    /// it), or null when no file names any: painting another texture over a cell of the good takes the resource away, painting one
    /// of these keeps it (<see cref="Core.Game.Editing.MapEditing.ResourceGround"/>).
    /// </summary>
    public IReadOnlySet<string>? GroundOf(string good) => grounds.TryGetValue(good, out var g) ? g : null;

    /// <summary>
    /// The entries the object list does not offer and an import leaves off the map (<c>&lt;Obsolete kind="…" key="…"/&gt;</c>):
    /// their registry kinds and keys.
    /// </summary>
    public IReadOnlySet<(string Kind, string Key)> Obsolete => obsolete;

    /// <summary>
    /// Whether an entry is obsolete (<see cref="Obsolete"/>).
    /// </summary>
    /// <param name="kind">the registry kind (<c>doodad</c>, …)</param>
    /// <param name="key">the entry's key</param>
    public bool IsObsolete(string kind, string key) => obsolete.Contains((kind, key));

    /// <summary>
    /// Reads every layer's file, the lowest first.
    /// </summary>
    public static ObjectData Read(VirtualFileSystem vfs)
    {
        var data = new ObjectData();
        foreach (var entry in vfs.FindAll(File))
        {
            try
            {
                using var s = vfs.Open(entry);
                data.Add(XDocument.Load(s).Root);
            }
            catch (Exception e) when (e is IOException or System.Xml.XmlException)
            {
                GD.PushWarning($"core.mapeditor: {File}: {e.Message}");
            }
        }
        return data;
    }

    /// <summary>
    /// Adds a file's content (a later biome of an id replaces the earlier).
    /// </summary>
    public void Add(XElement? root)
    {
        if (root is null) return;
        foreach (var g in root.Elements("Resources").Elements("Good"))
        {
            if ((string?)g.Attribute("key") is not { Length: > 0 } key) continue;
            if (!resources.Contains(key)) resources.Add(key);
            if ((string?)g.Attribute("colour") is { Length: > 0 } html && Color.HtmlIsValid(html)) colours[key] = Color.FromHtml(html);
            if ((string?)g.Attribute("textures") is { } textures)
                grounds[key] = textures.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        }
        foreach (var b in root.Elements("Biome"))
        {
            if ((string?)b.Attribute("id") is not { Length: > 0 } id) continue;
            var biome = new Biome(id, (string?)b.Attribute("text") ?? id,
                b.Elements("Name").Select(n => (string?)n.Attribute("prefix")).OfType<string>().Where(p => p.Length > 0).ToList(),
                (bool?)b.Attribute("default") ?? false);
            int at = biomes.FindIndex(x => x.Id == id);
            if (at >= 0) biomes[at] = biome;
            else biomes.Add(biome);
        }
        foreach (var o in root.Elements("Obsolete"))
        {
            if ((string?)o.Attribute("kind") is not { Length: > 0 } kind || (string?)o.Attribute("key") is not { Length: > 0 } key) continue;
            if ((bool?)o.Attribute("remove") ?? false) obsolete.Remove((kind, key));
            else obsolete.Add((kind, key));
        }
        foreach (var e in root.Elements("Entry"))
        {
            if ((string?)e.Attribute("kind") is not { } kind || (string?)e.Attribute("key") is not { } key) continue;
            var set = (string?)e.Attribute("biomes") is { } list
                ? list.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet()
                : new HashSet<string>();
            explicitBiomes[(kind, key)] = set;
        }
    }

    /// <summary>
    /// The biomes of an entry: those an explicit entry names; else the first biome one of whose prefixes starts the display
    /// name; else every biome marked default.
    /// </summary>
    /// <param name="kind">the registry kind (<c>pattern</c>, <c>deposit</c>, …)</param>
    /// <param name="key">the entry's key</param>
    /// <param name="name">its display name</param>
    public IReadOnlySet<string> BiomesOf(string kind, string key, string name)
    {
        if (explicitBiomes.TryGetValue((kind, key), out var set)) return set;
        foreach (var b in biomes)
            foreach (var p in b.Prefixes)
                if (name.StartsWith(p, StringComparison.Ordinal)) return new HashSet<string> { b.Id };
        return biomes.Where(b => b.Default).Select(b => b.Id).ToHashSet();
    }
}
