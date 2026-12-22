using System.Xml.Linq;
using Sadk.Engine.Settings;

namespace Sadk.Engine;

/// <summary>
/// <c>settings.xml</c> in the game's own folder (next to the executable): the player's settings of this copy of the
/// remake (docs/remake/assets.md §3): the installation of the original it reads, where the converted files are kept, the
/// language, and the sections the game binds (<see cref="Bind(SettingsSection)"/>: the window, the graphics; a mod's
/// sections under its <c>&lt;Mod id&gt;</c>, <see cref="Follow"/>). A section keeps the settings the player chose and no
/// other (<see cref="SettingsSection.IsChosen"/>), so a default a later version changes reaches an untouched setting.
/// Elements and attributes this version does not know are kept when the file is saved, and so is the element of a mod that
/// is not loaded; a value the file has wrong is reported (<see cref="Problems"/>), the setting runs at its default and the
/// next save takes the value out.
/// <code><![CDATA[
/// <Settings>
///   <Installation path="E:\Program Files (x86)\Ubisoft\Die Siedler - Aufbruch der Kulturen"/>
///   <Conversion folder="D:\SAdK Remake\converted"/>
///   <Language code="de"/>
///   <Window mode="Windowed" width="1920" height="1080"/>
///   <Graphics>
///     <Reflections mode="Planar" strength="1"/>
///     <Shadows mapSize="8192"/>
///     ...
///   </Graphics>
///   <Mod id="mymod">
///     <Mist density="0.5"/>
///   </Mod>
/// </Settings>
/// ]]></code>
/// </summary>
public sealed class GameFolderSettings
{
    public const string FileName = "settings.xml";

    readonly XDocument doc;
    // the bound sections with their owners, and the handler each followed one calls on a change
    readonly List<(SettingsSection Section, string Owner, Action? Changed)> sections = new();

    /// <summary>
    /// The file; a game folder that is not writable moves it to the user folder (<see cref="Relocate"/>).
    /// </summary>
    public string Path { get; private set; }

    /// <summary>
    /// What the file has wrong (a value that does not parse or is out of range), one line each; those settings have their
    /// defaults.
    /// </summary>
    public List<string> Problems { get; } = new();

    GameFolderSettings(string path, XDocument doc)
    {
        Path = path;
        this.doc = doc;
    }

    /// <summary>
    /// The settings of a game folder; empty when the file does not exist yet. A file that is not readable XML is
    /// replaced by empty settings (the first start asks again) and kept as <c>settings.xml.bad</c>.
    /// </summary>
    public static GameFolderSettings Load(string gameFolder) => LoadFile(System.IO.Path.Combine(gameFolder, FileName));

    /// <summary>
    /// The settings in a file of any name (the game's <c>--settings=&lt;file&gt;</c>), as <see cref="Load"/> reads a game
    /// folder's.
    /// </summary>
    public static GameFolderSettings LoadFile(string path)
    {
        if (File.Exists(path))
        {
            try { return new GameFolderSettings(path, XDocument.Load(path)); }
            catch (System.Xml.XmlException) { File.Copy(path, path + ".bad", overwrite: true); }
        }
        return new GameFolderSettings(path, new XDocument(new XElement("Settings")));
    }

    /// <summary>
    /// The original's installation folder (the one that holds <c>data</c>).
    /// </summary>
    public string? InstallationPath
    {
        get => Attr("Installation", "path");
        set => SetAttr("Installation", "path", value);
    }

    /// <summary>
    /// The folder the converted installations go into, one subfolder per installation (<c>&lt;install id&gt;</c>).
    /// </summary>
    public string? ConversionFolder
    {
        get => Attr("Conversion", "folder");
        set => SetAttr("Conversion", "folder", value);
    }

    /// <summary>
    /// The player's language (a folder name under <c>game/language/</c>); null: the installation's language
    /// (docs/remake/assets.md §8).
    /// </summary>
    public string? Language
    {
        get => Attr("Language", "code");
        set => SetAttr("Language", "code", value);
    }

    /// <summary>
    /// Writes the file. False when the game folder is not writable (a read-only install location); the caller then
    /// keeps the settings in the user folder instead.
    /// </summary>
    public bool TrySave()
    {
        foreach (var (section, owner, _) in sections) Write(section, owner);
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var tmp = Path + ".tmp";
            doc.Save(tmp);
            File.Move(tmp, Path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether the file holds an engine section's element: false on the first start (no file yet, or one written before the
    /// section existed); every save writes the element of each bound section, with no attribute while every setting is
    /// untouched.
    /// </summary>
    public bool Holds(Type section) => doc.Root!.Element(SettingsSchema.Of(section).Element) is not null;

    /// <summary>
    /// Keeps an engine section in this file, its element under the root: its values are read from the file now (what the
    /// file does not have keeps the section's value, what it has wrong is reported in <see cref="Problems"/>), and the chosen
    /// ones written back on every save.
    /// </summary>
    public void Bind(SettingsSection section) => Bind(section, OptionsRegistry.Engine);

    /// <summary>
    /// Keeps a section of an owner in this file, as <see cref="Bind(SettingsSection)"/>: an engine section's element under the
    /// root, another owner's under the owner's <c>&lt;Mod id&gt;</c>, so two mods' sections of one element stay apart.
    /// </summary>
    public void Bind(SettingsSection section, string owner) => Bind(section, owner, null);

    void Bind(SettingsSection section, string owner, Action? changed)
    {
        var schema = SettingsSchema.Of(section.GetType());
        var problems = new List<string>();
        schema.Read(Parent(owner, create: false)?.Element(schema.Element), section, problems);
        Problems.AddRange(problems.Select(p => owner == OptionsRegistry.Engine ? $"{FileName}: {p}" : $"{FileName} <Mod id=\"{owner}\">: {p}"));
        sections.Add((section, owner, changed));
        if (changed is not null) section.Changed += changed;
    }

    /// <summary>
    /// Lets a bound section go: its chosen values go into the file's document now (written with the next save), its element
    /// stays when nothing changes it again, and the file keeps no reference to it (a mod that unloads). False when it was not
    /// bound.
    /// </summary>
    public bool Unbind(SettingsSection section)
    {
        int i = sections.FindIndex(b => ReferenceEquals(b.Section, section));
        if (i < 0) return false;
        var (_, owner, changed) = sections[i];
        Write(section, owner);
        sections.RemoveAt(i);
        if (changed is not null) section.Changed -= changed;
        return true;
    }

    /// <summary>
    /// Keeps the sections other owners than the engine register in <paramref name="registry"/> in this file (the mods' sections,
    /// <see cref="Mods.ModContext.AddSettingsSection"/>): each bound under its owner when it is registered, and when it is taken
    /// away (its mod unloads) let go with its values kept (<see cref="Unbind"/>), so a mod disabled and enabled again, or
    /// loaded at the next start, finds them. <paramref name="changed"/> is called on a change of such a section and when one
    /// goes (the host saves the file shortly after). The engine's own sections are bound by the host itself.
    /// </summary>
    public void Follow(SettingsSections registry, Action? changed = null)
    {
        foreach (var e in registry.Entries.Where(e => e.Owner != OptionsRegistry.Engine)) Bind(e.Section, e.Owner, changed);
        registry.Registered += e =>
        {
            if (e.Owner != OptionsRegistry.Engine) Bind(e.Section, e.Owner, changed);
        };
        registry.Removed += e =>
        {
            if (e.Owner == OptionsRegistry.Engine || !Unbind(e.Section)) return;
            changed?.Invoke();
        };
    }

    // a section's chosen values into its element (made when missing)
    void Write(SettingsSection section, string owner)
    {
        var schema = SettingsSchema.Of(section.GetType());
        var parent = Parent(owner, create: true)!;
        var e = parent.Element(schema.Element);
        if (e is null) parent.Add(e = new XElement(schema.Element));
        schema.Write(e, section);
    }

    // where an owner's sections are kept: the root for the engine, the owner's <Mod id> element for another
    XElement? Parent(string owner, bool create)
    {
        var root = doc.Root!;
        if (owner == OptionsRegistry.Engine) return root;
        var mod = root.Elements("Mod").FirstOrDefault(m => (string?)m.Attribute("id") == owner);
        if (mod is null && create) root.Add(mod = new XElement("Mod", new XAttribute("id", owner)));
        return mod;
    }

    /// <summary>
    /// The file moves to another folder with everything it holds (a game folder that is not writable: the user folder).
    /// </summary>
    public void Relocate(string folder) => Path = System.IO.Path.Combine(folder, FileName);

    string? Attr(string element, string attribute) =>
        doc.Root?.Element(element)?.Attribute(attribute)?.Value is { Length: > 0 } v ? v : null;

    void SetAttr(string element, string attribute, string? value)
    {
        var root = doc.Root!;
        var e = root.Element(element);
        if (value is null) { e?.Remove(); return; }
        if (e is null) root.Add(e = new XElement(element));
        e.SetAttributeValue(attribute, value);
    }
}
