using Sadk.Formats.Gltf;
using Sadk.Formats.Kex;

namespace Sadk.Convert.Jobs;

/// <summary>
/// <c>.kex</c> → <c>.glb</c> at the same logical path (assets.md §6.1, §6.3): the reader with the client's load-time bake
/// (a file that does not parse to its last byte fails the job: the self-check), KexToModel, GlbWriter.
/// Texture references are resolved as the original resolves them and stored with the material (the <c>SADK_kex</c>
/// extension); the report lists the ones resolved only with the extension swapped to <c>.dds</c>, the ones resolved
/// through a duplicate file name, and the ones not found.
/// </summary>
sealed class ModelJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".kex"),
        (install, p) => new ModelJob(p) { Weight = install.Get(p)!.Size });

    ModelJob(string path) : base("model:" + path, new[] { path }) { }

    public override string Kind => "model";

    /// <summary>
    /// Meshes whose texture names the installation does not hold, because the game draws them with other data:
    /// settler meshes (808 references) and lobby avatars (1,155). Counted per folder instead of listed.
    /// </summary>
    static readonly string[] ReplacedAtRunTime = { "game/character/meshes", "lobby/avatars" };

    public const string TopicSwapped = "model textures: resolved with the extension swapped to .dds";
    public const string TopicDuplicate = "model textures: resolved through a duplicate file name";
    public const string TopicMissing = "model textures: not found";
    public const string TopicReplaced = "model textures: not found, replaced at run time by other data (references per folder)";
    public const string TopicRepaired = "model: repaired for glTF";

    public override void Run(ConversionContext ctx)
    {
        var path = Sources[0];
        var kex = KexReader.Parse(ctx.Read(path), bake: true);
        int slash = path.LastIndexOf('/');
        var dir = slash >= 0 ? path[..slash] : "";
        var log = new List<string>();
        var model = KexToModel.Convert(kex, bare => Texture(ctx, path, dir, bare), log);
        foreach (var line in log) ctx.Report.Add(TopicRepaired, $"{path}: {line}");
        ctx.Write(this, path[..path.LastIndexOf('.')] + ".glb", GlbWriter.Write(model));
    }

    /// <summary>
    /// The request the original makes for a material's texture is the mesh file's folder plus the bare file name
    /// (<c>Mesh_AppendSubsetsFromKMesh</c> S 0076d010 keeps only the name), resolved by the bare-name rule (§5.4).
    /// </summary>
    static string? Texture(ConversionContext ctx, string kexPath, string dir, string bare)
    {
        var folder = dir.Length > 0 ? dir.Replace('/', '\\') + "\\" : "";
        var found = ctx.Names.Resolve(folder + bare, out int candidates);
        if (found is not null)
        {
            if (candidates > 1) ctx.Report.Add(TopicDuplicate, $"{kexPath}: {bare} → {found} ({candidates} files of that name)");
            return found;
        }
        var dds = Path.ChangeExtension(bare, ".dds");
        if (!dds.Equals(bare, StringComparison.OrdinalIgnoreCase))
        {
            found = ctx.Names.Resolve(folder + dds, out candidates);
            if (found is not null)
            {
                ctx.Report.Add(TopicSwapped, $"{kexPath}: {bare} → {found}{(candidates > 1 ? $" ({candidates} files of that name)" : "")}");
                return found;
            }
        }
        var replaced = ReplacedAtRunTime.FirstOrDefault(f => kexPath.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase));
        if (replaced is not null) ctx.Report.Tally(TopicReplaced, replaced);
        else ctx.Report.Add(TopicMissing, $"{kexPath}: {bare}");
        return null;
    }
}
