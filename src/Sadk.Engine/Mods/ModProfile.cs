using System.Xml.Linq;

namespace Sadk.Engine.Mods;

/// <summary>
/// A named set of enabled mods (docs/remake/mods.md §4), kept in the user's folder beside the saves
/// (<c>&lt;user data&gt;/profiles/&lt;name&gt;.xml</c>, the maintainer's decision 2026-10-28; a game folder's <c>profiles/</c>
/// from before is taken over once), with the values of the mods' settings (mods.md §6.2) the player changed. Elements this version does not know are kept.
/// <code><![CDATA[
/// <Profile><Mod id="english"/><Mod id="brewery-yeast"/><Disabled id="core.lobby"/><Setting name="brewery-yeast.foam" value="true"/></Profile>
/// ]]></code>
/// <para>
/// A mod that is on by default (<c>&lt;EnabledByDefault&gt;</c>) is listed only when the player switched it off; the built-in
/// base game is never listed.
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
        return Enabled.Concat(catalog.Mods.Where(m => m.Origin == ModOrigin.BuiltIn
                                                     || m.Manifest.EnabledByDefault && m.Origin != ModOrigin.Received && !off.Contains(m.Id))
                                          .Select(m => m.Id))
                      .Distinct().ToList();
    }

    public void SetEnabled(IEnumerable<string> ids, ModCatalog? catalog = null)
    {
        // the built-in mods are always loaded: never stored, neither as on nor as off
        var builtIn = catalog?.Mods.Where(m => m.Origin == ModOrigin.BuiltIn).Select(m => m.Id).ToHashSet() ?? new HashSet<string>();
        var on = ids.Distinct().Where(id => !builtIn.Contains(id)).ToList();
        var byDefault = catalog?.Mods.Where(m => m.Manifest.EnabledByDefault && m.Origin != ModOrigin.Received).Select(m => m.Id).ToHashSet()
                        ?? new HashSet<string>();
        doc.Root!.Elements("Mod").Remove();
        doc.Root.Elements("Disabled").Remove();
        foreach (var id in on.Where(id => !byDefault.Contains(id))) doc.Root.Add(new XElement("Mod", new XAttribute("id", id)));
        foreach (var id in byDefault.Where(id => !on.Contains(id)).Order(StringComparer.Ordinal)) doc.Root.Add(new XElement("Disabled", new XAttribute("id", id)));
    }

    /// <summary>
    /// The stored values of mod settings (<c>&lt;mod id&gt;.&lt;name&gt;</c>, as text), for <c>ModHost.SettingValues</c>.
    /// </summary>
    public IReadOnlyList<(string Name, string Value)> SettingValues =>
        doc.Root!.Elements("Setting")
           .Select(e => ((string?)e.Attribute("name"), (string?)e.Attribute("value")))
           .Where(v => v.Item1 is not null && v.Item2 is not null)
           .Select(v => (v.Item1!, v.Item2!)).ToList();

    /// <summary>
    /// Keeps a mod setting's value; null removes it (the default applies again).
    /// </summary>
    public void SetSettingValue(string name, string? value)
    {
        var e = doc.Root!.Elements("Setting").FirstOrDefault(x => (string?)x.Attribute("name") == name);
        if (value is null) { e?.Remove(); return; }
        if (e is null) doc.Root.Add(e = new XElement("Setting", new XAttribute("name", name)));
        e.SetAttributeValue("value", value);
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
