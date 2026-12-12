using System.Reflection;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Engine.Data;

/// <summary>
/// The reference for modders, written into a folder of the player's own (docs/remake/mods.md §14.1, §13 decision 2) from the
/// mod set that is loaded, with all its changes in:
/// <code>
/// README.txt            what is here and how to use it
/// fields.md             every definition type and field (<see cref="DefinitionGuide"/>), the loaded mods' types too
/// defs/building.xml …   every entry of a kind with all its values (<see cref="DefinitionWriter"/>), to copy from
/// documents/game/…      every XML document of the game, merged and patched as the game reads it, for patches/*.xml
/// </code>
/// The entries and documents are the player's installation's data: the folder is never shipped.
/// </summary>
[ModApi(Since = "0.3")]
public static class ModdingReference
{
    /// <summary>
    /// The folder's name in the user folder.
    /// </summary>
    public const string FolderName = "reference";

    /// <summary>
    /// What was written.
    /// </summary>
    public sealed record Result(string Folder, int Entries, int Documents, IReadOnlyList<string> Problems);

    /// <summary>
    /// The introduction of the guide to the fields.
    /// </summary>
    public const string GuideIntroduction = """
        # XML definitions: every kind and field

        All a mod's `defs/*.xml` can state, made from the code's own types. How the files work (a new entry with `key` and `parent`,
        `<Update>`, lists with `<Add>` and `<Remove>`) is in the [mod guide](README.md#content-in-xml).

        - A field that takes text, a number, `true`/`false`, a value by name or a key is an attribute (or a child with that text);
          everything else is a child element. Names are compared without case.
        - What is not stated stays: the parent's or the updated entry's value, for a new entry without a parent the default here.
        - "S 00552c00" and "+0x14" in a description are addresses in the original's program, for whoever compares the two.
        """;

    /// <summary>
    /// Writes the reference into <paramref name="folder"/>: the files it wrote there before are replaced, others stay.
    /// </summary>
    /// <param name="registry">the loaded set's registry, frozen</param>
    /// <param name="vfs">the loaded set's file system</param>
    /// <param name="documents">the loaded set's documents</param>
    /// <param name="folder">the folder, made when it is not there</param>
    public static Result Write(Registry.Registry registry, VirtualFileSystem vfs, PresentationDocuments documents, string folder)
    {
        var problems = new List<string>();
        foreach (var part in new[] { "defs", "documents" })
            if (Directory.Exists(Path.Combine(folder, part))) Directory.Delete(Path.Combine(folder, part), recursive: true);
        Directory.CreateDirectory(Path.Combine(folder, "defs"));

        File.WriteAllText(Path.Combine(folder, "fields.md"),
            new DefinitionGuide(registry, Assemblies(registry)).Write(GuideIntroduction.Replace("[mod guide](README.md#content-in-xml)", "mod guide (sdk/README.md, \"Content in XML\")")));
        var writer = new DefinitionWriter(registry);
        int entries = 0;
        foreach (var kind in registry.Kinds)
        {
            if (kind.Entries.Count == 0) continue;
            entries += kind.Entries.Count;
            File.WriteAllText(Path.Combine(folder, "defs", $"{kind.Name}.xml"),
                writer.File(kind, $"Every {kind.Name} of the loaded game with all its values. Copy an <Update> into your mod's defs/*.xml and keep only what you change; the fields are in ../fields.md."));
        }

        int written = 0;
        foreach (var path in vfs.EnumerateFiles().Select(e => e.Path).Where(IsDocument).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal))
        {
            try
            {
                if (documents.Get(path) is not { } doc) continue;
                var to = Path.Combine(folder, "documents", path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                doc.Save(to);
                written++;
            }
            catch (Exception e) when (e is XmlException or InvalidDataException or IOException) { problems.Add($"{path}: {e.Message}"); }
        }
        File.WriteAllText(Path.Combine(folder, "README.txt"), Readme(entries, written));
        return new Result(folder, entries, written, problems);
    }

    // the documents patches reach: not a mod's own manifest, wiring, definitions and patches, which the loader reads itself
    static bool IsDocument(string path) =>
        path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
        && !path.StartsWith("defs/", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("patches/", StringComparison.OrdinalIgnoreCase)
        && !path.Equals("mod.xml", StringComparison.OrdinalIgnoreCase) && !path.Equals(Intents.IntentTable.FileName, StringComparison.OrdinalIgnoreCase);

    // where the definitions of the loaded set come from: the engine, core.game, the mods with kinds, types or sections of their own
    static IEnumerable<Assembly> Assemblies(Registry.Registry registry) =>
        registry.Kinds.Select(k => k.DefinitionType.Assembly)
            .Concat(registry.Kinds.SelectMany(k => k.Entries).SelectMany(e => e.Definition.Attached.Select(s => s.GetType().Assembly).Append(e.Definition.GetType().Assembly)))
            .Distinct();

    static string Readme(int entries, int documents) => $"""
        Reference for mods, written by the game ({EngineInfo.Version}) from your installation and the mods that are on.
        It is made anew each time; change nothing here, the game does not read it. It holds data of the game: do not pass it on.

        fields.md    every kind of definition with every field, what it takes, its default and its meaning
        defs/        the {entries} entries of the loaded game with all their values, one file per kind
        documents/   the {documents} XML documents of the game, with every mod's patches in, under the path a patch names

        To change an entry, copy its <Update> into defs/<any name>.xml of your mod, inside <Defs>, and keep only what you change:

            <Defs>
              <Update kind="building" key="bakery">
                <Production ProductionTime="250"/>
              </Update>
            </Defs>

        A list you keep is replaced whole; <Add> and <Remove> change single items. A new entry is <Building key="mymod.bakery"
        parent="bakery"> with what differs.

        To change a document (menus, graphics settings, sounds), write patches/<any name>.xml in your mod, with the document's path
        and an XPath.

        The mod guide (sdk/README.md) explains both.

        """;
}
