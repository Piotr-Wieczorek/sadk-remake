using System.Xml.Linq;

namespace Sadk.Engine;

/// <summary>
/// <c>settings.xml</c> in the game's own folder (next to the executable): the choices of the first start that belong to
/// this copy of the remake, the installation of the original it reads and where the converted files are kept
/// (docs/remake/assets.md §3). Elements this version does not know are kept when the file is saved.
/// <code><![CDATA[
/// <Settings>
///   <Installation path="E:\Program Files (x86)\Ubisoft\Die Siedler - Aufbruch der Kulturen"/>
///   <Conversion folder="D:\SAdK Remake\converted"/>
///   <Language code="de"/>
/// </Settings>
/// ]]></code>
/// </summary>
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

    /// <summary>
    /// The settings of a game folder; empty when the file does not exist yet. A file that is not readable XML is
    /// replaced by empty settings (the first start asks again) and kept as <c>settings.xml.bad</c>.
    /// </summary>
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
