using Sadk.Convert.Jobs;

namespace Sadk.Convert;

/// <summary>
/// The converters of the base game's formats, in claim order, with their versions (docs/remake/assets.md §6.1): the
/// engine's kinds of <see cref="ConversionKinds.Base"/>. A version goes up whenever a kind's output changes.
/// </summary>
static class BuiltInJobs
{
    public static readonly IReadOnlyList<ConversionKind> Kinds = new ConversionKind[]
    {
        // a map with its companions: .s2m, .bin, preview, script, cutscene paths
        // 2: packages inside the converted tree (maps/<name>.sadkmap), not beside it
        // 3: the environment, script and cutscenes found by the map's internal name, as the original finds them
        new("map", 3, MapJob.Factory),
        // a .fnt with its page; 2: pages with the wrapped border for glyphs past the edge (BmFont.WrapBorder)
        new("font", 2, FontJob.Factory),
        // .dds; 2: BC1 with alpha → BC7 (was BC3), uncompressed normal maps → BC5 where the rules allow
        // 3: terrain-only normal maps → BC5 regardless of their stored z, BC7 chains completed with the alpha weight
        new("texture", 3, TextureJob.Factory),
        new("image", 1, ImageJob.Factory),          // .tga, .bmp → .png
        new("model", 1, ModelJob.Factory),          // .kex → .glb
        new("sound", 1, SoundJob.Factory),          // .ogg, .wav
        new("text", 1, TextJob.Factory),            // language text tables, to UTF-8
        new("effect", 1, EffectJob.Factory),        // .pfx → .pfx.json
        new("npc", 1, NpcJob.Factory),              // game/npc/*.npc → .xml (the avatars)
        new("xml", 1, XmlJob.Factory),              // settings XML, layouts, lobby data
        new("copy", 1, CopyJob.Factory),            // ini files and the lobby tables, as they are
        new("lua", 1, LuaJob.Factory),              // scripts and menu.cfg
        new("selfcheck", 1, SelfCheckJob.Factory),  // checks that need no source file of their own
    };

    public static IReadOnlyList<IgnoreRule> Ignored => IgnoreList.Rules;
}

/// <summary>
/// A factory that claims single files by a predicate (<see cref="IJobFactory"/>): what most kinds of one format need.
/// <code><![CDATA[
/// new PerFileFactory(p => PerFileFactory.HasExtension(p, ".lep"), (install, p) => new PresetJob(p))
/// ]]></code>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class PerFileFactory : IJobFactory
{
    readonly Func<string, bool> match;
    readonly Func<Installation, string, ConversionJob?> make;

    /// <summary>
    /// A factory offering every unclaimed file that <paramref name="match"/> takes to <paramref name="make"/>, which makes its
    /// job or returns null to leave the file to the next kind.
    /// </summary>
    public PerFileFactory(Func<string, bool> match, Func<Installation, string, ConversionJob?> make)
    {
        this.match = match;
        this.make = make;
    }

    public IEnumerable<ConversionJob> Claim(Installation install, ISet<string> unclaimed)
    {
        foreach (var path in unclaimed.Where(match).ToList())
            if (make(install, path) is { } job) yield return job;
    }

    /// <summary>
    /// Whether a path ends with one of the extensions, ignoring case.
    /// </summary>
    public static bool HasExtension(string path, params string[] extensions) =>
        extensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
}
