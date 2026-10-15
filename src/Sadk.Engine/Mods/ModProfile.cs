using System.Xml.Linq;

namespace Sadk.Engine.Mods;

/// <summary>
/// A named set of enabled mods (docs/remake/mods.md §4), kept in <c>&lt;game folder&gt;/profiles/&lt;name&gt;.xml</c> next to the
/// game's settings (the maintainer keeps the game's choices in the game folder). Mod settings are stored here too
/// once the settings stage has them. Elements this version does not know are kept.
/// <code><![CDATA[
/// <Profile><Mod id="english"/><Mod id="brewery-yeast"/><Disabled id="core.lobby"/></Profile>
/// ]]></code>
/// <para>
/// A mod that is on by default (<c>&lt;EnabledByDefault&gt;</c>, the core mods) is listed only when the player switched it off.
/// </para>
/// </summary>
public sealed class ModProfile
{
    readonly XDocument doc;

    public string Name { get; }
    public string Path { get; }

    ModProfile(string name, string path, XDocument doc)
    {
        Name = name;
        Path = path;
        this.doc = doc;
    }

    public static string FileOf(string profilesFolder, string name) => System.IO.Path.Combine(profilesFolder, name + ".xml");

    public static ModProfile Load(string profilesFolder, string name = "default")
    {
        var path = FileOf(profilesFolder, name);
        XDocument doc;
        try { doc = File.Exists(path) ? XDocument.Load(path) : new XDocument(new XElement("Profile")); }
        catch (System.Xml.XmlException) { doc = new XDocument(new XElement("Profile")); }
        return new ModProfile(name, path, doc);
    }

    /// <summary>
    /// The enabled mods in the order they are listed (the load order is computed, not taken from here).
    /// </summary>
    public IReadOnlyList<string> Enabled => doc.Root!.Elements("Mod").Select(e => (string?)e.Attribute("id")).OfType<string>().ToList();

    /// <summary>
    /// Mods on by default that the player switched off.
    /// </summary>
    public IReadOnlyList<string> Disabled => doc.Root!.Elements("Disabled").Select(e => (string?)e.Attribute("id")).OfType<string>().ToList();

    /// <summary>
    /// The mods to load: the profile's own and the catalog's mods that are on by default, unless switched off.
    /// </summary>
    public IReadOnlyList<string> EnabledIn(ModCatalog catalog)
    {
        var off = Disabled;
        return Enabled.Concat(catalog.Mods.Where(m => m.Manifest.EnabledByDefault && m.Origin != ModOrigin.Received && !off.Contains(m.Id))
                                          .Select(m => m.Id))
                      .Distinct().ToList();
    }

    public void SetEnabled(IEnumerable<string> ids, ModCatalog? catalog = null)
    {
        var on = ids.Distinct().ToList();
        var byDefault = catalog?.Mods.Where(m => m.Manifest.EnabledByDefault && m.Origin != ModOrigin.Received).Select(m => m.Id).ToHashSet()
                        ?? new HashSet<string>();
        doc.Root!.Elements("Mod").Remove();
        doc.Root.Elements("Disabled").Remove();
        foreach (var id in on.Where(id => !byDefault.Contains(id))) doc.Root.Add(new XElement("Mod", new XAttribute("id", id)));
        foreach (var id in byDefault.Where(id => !on.Contains(id)).Order(StringComparer.Ordinal)) doc.Root.Add(new XElement("Disabled", new XAttribute("id", id)));
    }

    public bool TrySave()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            doc.Save(Path + ".tmp");
            File.Move(Path + ".tmp", Path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
