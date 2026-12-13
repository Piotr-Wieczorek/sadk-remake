using System.Xml.Linq;
using Core.MapEditor.Logic;
using Sadk.Engine;
using Sadk.Engine.Assets;

namespace Core.MapEditor.Import;

/// <summary>
/// What the DnG import does beyond reading the map (docs/remake/map-editor.md §6.5), as data a mod changes:
/// <c>mapeditor/import/dng.xml</c>, every layer's file read in turn.
/// <code><![CDATA[
/// <DngImport>
///   <!-- a texture swapped on every cell before the cells' flags are derived (Swap objects' line, §3.6) -->
///   <Swap kind="core.mapeditor.logic.textures" from="pattern_pavement" to="pattern_sand1"/>
///   <!-- a swap preset (mapeditor/presets/swap/) the report offers after the import -->
///   <Offer preset="core.mapeditor.swap.preset.dng.gems"/>
/// </DngImport>
/// ]]></code>
/// A later file's <c>Swap</c> of the same <c>from</c> replaces an earlier one, <c>remove="true"</c> takes it away; its
/// <c>Offer</c>s come after the earlier ones (<c>remove="true"</c> takes one away). The import takes texture lines only: the other
/// kinds are Swap objects' after the import, through an offered preset.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record DngImportRules
{
    /// <summary>
    /// The data file in the virtual file system.
    /// </summary>
    public const string File = "mapeditor/import/dng.xml";

    /// <summary>
    /// The texture swaps the import makes, in their order.
    /// </summary>
    public IReadOnlyList<SwapLine> Swaps { get; init; } = Array.Empty<SwapLine>();

    /// <summary>
    /// The ids of the swap presets the report offers.
    /// </summary>
    public IReadOnlyList<string> Offers { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The entries the import leaves off the map, by registry kind and key: the object list's obsolete ones
    /// (<see cref="Objects.ObjectData.Obsolete"/>, <c>mapeditor/objects.xml</c>), which the editor sets.
    /// </summary>
    public IReadOnlySet<(string Kind, string Key)> Obsolete { get; init; } = new HashSet<(string Kind, string Key)>();

    /// <summary>
    /// Every layer's file, in the order of the layers; a file that does not read is reported through <paramref name="log"/> and
    /// left out.
    /// </summary>
    public static DngImportRules Read(VirtualFileSystem vfs, Action<string>? log = null)
    {
        var rules = new DngImportRules();
        foreach (var entry in vfs.FindAll(File))
        {
            try
            {
                using var s = vfs.Open(entry);
                rules = rules.With(XDocument.Load(s).Root);
            }
            catch (Exception e) when (e is IOException or System.Xml.XmlException)
            {
                log?.Invoke($"{File}: {e.Message}");
            }
        }
        return rules;
    }

    /// <summary>
    /// These rules with a file's (its root element) laid over them.
    /// </summary>
    public DngImportRules With(XElement? root)
    {
        if (root is null) return this;
        var swaps = Swaps.ToList();
        var offers = Offers.ToList();
        foreach (var x in root.Elements())
        {
            bool remove = (bool?)x.Attribute("remove") == true;
            switch (x.Name.LocalName)
            {
                case "Swap":
                    var line = SwapLine.FromXml(x);
                    int at = swaps.FindIndex(l => l.FromKind == line.FromKind && l.From == line.From);
                    if (remove) { if (at >= 0) swaps.RemoveAt(at); }
                    else if (at >= 0) swaps[at] = line;
                    else swaps.Add(line);
                    break;
                case "Offer":
                    var id = (string?)x.Attribute("preset") ?? "";
                    offers.Remove(id);
                    if (!remove && id.Length > 0) offers.Add(id);
                    break;
            }
        }
        return this with { Swaps = swaps, Offers = offers };
    }
}
