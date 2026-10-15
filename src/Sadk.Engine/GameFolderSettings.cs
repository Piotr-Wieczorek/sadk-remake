using System.Xml.Linq;

namespace Sadk.Engine;

/// `settings.xml` in the game's own folder (next to the executable): the choices of the first start that belong to
/// this copy of the remake, the installation of the original it reads and where the converted files are kept
/// (docs/remake/assets.md §3). Elements this version does not know are kept when the file is saved.
///
/// ```xml
/// <Settings>
///   <Installation path="E:\Program Files (x86)\Ubisoft\Die Siedler - Aufbruch der Kulturen"/>
///   <Conversion folder="D:\SAdK Remake\converted"/>
/// </Settings>
/// ```
public sealed class GameFolderSettings
{
    public const string FileName = "settings.xml";

    readonly XDocument doc;

    public string Path { get; }

    GameFolderSettings(string path, XDocument doc)
    {
        Path = path;
        this.doc = doc;
    }

    /// The settings of a game folder; empty when the file does not exist yet. A file that is not readable XML is
    /// replaced by empty settings (the first start asks again) and kept as `settings.xml.bad`.
    public static GameFolderSettings Load(string gameFolder)
    {
        var path = System.IO.Path.Combine(gameFolder, FileName);
        if (File.Exists(path))
        {
            try { return new GameFolderSettings(path, XDocument.Load(path)); }
            catch (System.Xml.XmlException) { File.Copy(path, path + ".bad", overwrite: true); }
        }
        return new GameFolderSettings(path, new XDocument(new XElement("Settings")));
    }

    /// The original's installation folder (the one that holds `data`).
    public string? InstallationPath
    {
        get => Attr("Installation", "path");
        set => SetAttr("Installation", "path", value);
    }

    /// The folder the converted installations go into, one subfolder per installation (`<install id>`).
    public string? ConversionFolder
    {
        get => Attr("Conversion", "folder");
        set => SetAttr("Conversion", "folder", value);
    }

    /// Writes the file. False when the game folder is not writable (a read-only install location); the caller then
    /// keeps the settings in the user folder instead.
    public bool TrySave()
    {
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
