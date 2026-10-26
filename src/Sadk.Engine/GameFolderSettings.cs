using System.Xml.Linq;
using Sadk.Engine.Settings;

namespace Sadk.Engine;

/// <summary>
/// <c>settings.xml</c> in the game's own folder (next to the executable): the player's settings of this copy of the
/// remake (docs/remake/assets.md §3): the installation of the original it reads, where the converted files are kept, the
/// language, and the sections the game binds (<see cref="Bind"/>: the window, the graphics). Elements and attributes this
/// version does not know are kept when the file is saved; a value it has wrong is reported (<see cref="Problems"/>) and
/// replaced by the default.
/// <code><![CDATA[
/// <Settings>
///   <Installation path="E:\Program Files (x86)\Ubisoft\Die Siedler - Aufbruch der Kulturen"/>
///   <Conversion folder="D:\SAdK Remake\converted"/>
///   <Language code="de"/>
///   <Window mode="Windowed" width="1600" height="900" screen="-1" vsync="On" maxFps="0"/>
///   <Graphics>
///     <Reflections mode="Planar" strength="1" resolution="0.5" range="1000" rate="1" objects="true" shadows="false" minDepth="20"/>
///     <Shadows enabled="true" mapSize="4096" splits="Two" filter="Hard" range="2.5" darkness="1" softness="0" blur="1"/>
///     ...
///   </Graphics>
/// </Settings>
/// ]]></code>
/// </summary>
public sealed class GameFolderSettings
{
    public const string FileName = "settings.xml";

    readonly XDocument doc;
    readonly List<SettingsSection> sections = new();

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
        foreach (var section in sections)
        {
            var schema = SettingsSchema.Of(section.GetType());
            var root = doc.Root!;
            var e = root.Element(schema.Element);
            if (e is null) root.Add(e = new XElement(schema.Element));
            schema.Write(e, section);
        }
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
    /// Whether the file holds a section's element: false on the first start (no file yet, or one written before the section
    /// existed); every save writes the element of each bound section.
    /// </summary>
    public bool Holds(Type section) => doc.Root!.Element(SettingsSchema.Of(section).Element) is not null;

    /// <summary>
    /// Keeps a section in this file: its values are read from the file now (what the file does not have keeps the
    /// section's value, what it has wrong is reported in <see cref="Problems"/>), and written back on every save.
    /// </summary>
    public void Bind(SettingsSection section)
    {
        var schema = SettingsSchema.Of(section.GetType());
        var problems = new List<string>();
        schema.Read(doc.Root!.Element(schema.Element), section, problems);
        Problems.AddRange(problems.Select(p => $"{FileName}: {p}"));
        sections.Add(section);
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
