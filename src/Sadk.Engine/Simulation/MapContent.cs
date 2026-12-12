using System.Globalization;
using System.Xml.Linq;
using Sadk.Engine.Content;
using Sadk.Engine.Text;

namespace Sadk.Engine.Simulation;

/// <summary>
/// Content of a mod that a map uses, as the map notes it (<see cref="MapContent"/>): enough to name it where the mod is not loaded.
/// </summary>
/// <param name="Kind">the registry kind (<see cref="BaseKinds"/>), or <see cref="MapContent.SectionKind"/> for a section of the mod's</param>
/// <param name="Id">the id the map's world part stores for it; 0 for a section</param>
/// <param name="Key">its registry key, or the section's id</param>
/// <param name="Name">a tribe's name; for anything else the key</param>
/// <param name="Mod">the mod's id</param>
/// <param name="Count">how often the map uses it</param>
[ModApi(Since = "0.3")]
public sealed record MapContentRow(string Kind, int Id, string Key, string Name, string Mod, int Count)
{
    /// <summary>
    /// A doodad type whose records in the world part store a lifetime (<see cref="MatchMaps.Parse(byte[], Registry.Registry, MapContent?)"/>):
    /// without the mod nothing else says so, and the file would not read.
    /// </summary>
    public bool Lifetime { get; init; }

    /// <summary>
    /// The line for the player, in the game's language.
    /// </summary>
    public string Text => Kind == MapContent.SectionKind ? Locale.Format("!engine.map.content.section", Key, Mod)
        : Locale.Format("!engine.map.content.row", Count, Name, Mod);
}

/// <summary>
/// What a map uses of its mods' content: <c>ModContent</c> in <c>map.xml</c>, written by the map editor (docs/remake/map-editor.md §6.3).
/// The world part stores bare ids; this says what they are when their mod is not loaded, before the map is entered or because its code
/// was declined.
/// <code><![CDATA[
/// <ModContent>
///   <Type kind="tribe" id="5f0c21aa" key="vikings" name="Viking" mod="vikings" count="2"/>
///   <Type kind="section" key="beacons.map" mod="beacons" count="1"/>
/// </ModContent>
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MapContent
{
    /// <summary>
    /// The manifest's element.
    /// </summary>
    public const string ElementName = "ModContent";

    /// <summary>
    /// The <see cref="MapContentRow.Kind"/> of a section.
    /// </summary>
    public const string SectionKind = "section";

    /// <summary>
    /// A map that uses no mod's content, or does not say.
    /// </summary>
    public static MapContent None { get; } = new([]);

    public MapContent(IEnumerable<MapContentRow> rows) => Rows = rows.ToList();

    /// <summary>
    /// The content, in the manifest's order.
    /// </summary>
    public IReadOnlyList<MapContentRow> Rows { get; }

    /// <summary>
    /// The content a manifest notes; rows that do not read are left out.
    /// </summary>
    /// <param name="manifest">the root of <c>map.xml</c>, or null</param>
    public static MapContent Read(XElement? manifest)
    {
        if (manifest?.Element(ElementName) is not { } element) return None;
        var rows = new List<MapContentRow>();
        foreach (var e in element.Elements("Type"))
        {
            string Of(string name) => (string?)e.Attribute(name) ?? "";
            var (kind, key) = (Of("kind"), Of("key"));
            uint id = 0;
            if (kind.Length == 0 || key.Length == 0) continue;
            if (kind != SectionKind && !uint.TryParse(Of("id"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id)) continue;
            rows.Add(new MapContentRow(kind, unchecked((int)id), key, Of("name") is { Length: > 0 } name ? name : key, Of("mod"),
                int.TryParse(Of("count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 1) { Lifetime = Of("lifetime") == "true" });
        }
        return new MapContent(rows);
    }

    /// <summary>
    /// The manifest's element; null when there is nothing to note.
    /// </summary>
    public XElement? ToXml() => Rows.Count == 0 ? null : new XElement(ElementName, Rows.Select(r => new XElement("Type",
        new XAttribute("kind", r.Kind),
        r.Kind == SectionKind ? null : new XAttribute("id", unchecked((uint)r.Id).ToString("x8", CultureInfo.InvariantCulture)),
        new XAttribute("key", r.Key),
        r.Name == r.Key ? null : new XAttribute("name", r.Name),
        new XAttribute("mod", r.Mod),
        new XAttribute("count", r.Count),
        r.Lifetime ? new XAttribute("lifetime", "true") : null)));

    /// <summary>
    /// The row of a stored id, or null.
    /// </summary>
    public MapContentRow? Find(string kind, int id) => Rows.FirstOrDefault(r => r.Kind == kind && r.Id == id);

    /// <summary>
    /// What of it a world does not have, since the mods it belongs to are not loaded: the things the world left out of the map. The tribes
    /// are not among them: a player's keeps the match from starting (<see cref="MissingTribeException"/>).
    /// </summary>
    public IReadOnlyList<MapContentRow> LeftOut(World world) =>
        world.Registry is { } registry ? LeftOut(registry, section => world.SectionOwner(section) is not null) : [];

    /// <summary>
    /// <see cref="LeftOut(World)"/> where there is a registry and no world.
    /// </summary>
    /// <param name="registry">the loaded mods' registry</param>
    /// <param name="reads">whether a section has a loaded mod that reads it</param>
    public IReadOnlyList<MapContentRow> LeftOut(Registry.Registry registry, Func<string, bool> reads) => Rows.Where(r => r.Kind switch
    {
        BaseKinds.Tribe => false,
        SectionKind => !reads(r.Key),
        _ => !registry.TryGet(r.Kind, r.Key, out _),
    }).ToList();
}

/// <summary>
/// A match cannot start: a player's tribe is not in the registry, the tribe of a mod that is not loaded. Whatever else of a map's content is
/// missing is left out of the world with a warning; a player without a people has nothing to build.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MissingTribeException(IReadOnlyList<(int Slot, int Tribe)> players) : Exception(
    string.Join("; ", players.Select(p => $"slot {p.Slot}: the tribe {(uint)p.Tribe:x8} is not in the registry")))
{
    /// <summary>
    /// The players' slots and the ids of their tribes.
    /// </summary>
    public IReadOnlyList<(int Slot, int Tribe)> Players { get; } = players;

    /// <summary>
    /// The reason in the game's language, a line for each player, the tribe and its mod as the map names them.
    /// </summary>
    public string Text(MapContent content) => string.Join("\n", Players.Select(p =>
        content.Find(BaseKinds.Tribe, p.Tribe) is { } tribe ? Locale.Format("!engine.map.content.tribe", p.Slot + 1, tribe.Name, tribe.Mod)
            : Locale.Format("!engine.map.content.tribeunknown", p.Slot + 1)));
}
