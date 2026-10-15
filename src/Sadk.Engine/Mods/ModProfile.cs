using System.Xml.Linq;

namespace Sadk.Engine.Mods;

/// A named set of enabled mods (docs/remake/mods.md §4), kept in `<game folder>/profiles/<name>.xml` next to the
/// game's settings (the maintainer keeps the game's choices in the game folder). Mod settings are stored here too
/// once the settings stage has them. Elements this version does not know are kept.
///
/// ```xml
/// <Profile><Mod id="english"/><Mod id="brewery-yeast"/></Profile>
/// ```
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

    /// The enabled mods in the order they are listed (the load order is computed, not taken from here).
    public IReadOnlyList<string> Enabled => doc.Root!.Elements("Mod").Select(e => (string?)e.Attribute("id")).OfType<string>().ToList();

    public void SetEnabled(IEnumerable<string> ids)
    {
        doc.Root!.Elements("Mod").Remove();
        foreach (var id in ids.Distinct()) doc.Root.Add(new XElement("Mod", new XAttribute("id", id)));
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
