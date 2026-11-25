using Sadk.Convert.Jobs;

namespace Sadk.Convert;

/// <summary>
/// The converters of the base game's formats, in claim order (docs/remake/assets.md §6.1).
/// </summary>
static class BuiltInJobs
{
    public static List<IJobFactory> Factories() => new()
    {
        MapJob.Factory,          // a map with its companions: .s2m, .bin, preview, script, cutscene paths
        FontJob.Factory,         // a .fnt with its page
        TextureJob.Factory,      // .dds
        ImageJob.Factory,        // .tga, .bmp → .png
        ModelJob.Factory,        // .kex → .glb
        SoundJob.Factory,        // .ogg, .wav
        TextJob.Factory,         // language text tables, to UTF-8
        EffectJob.Factory,       // .pfx → .pfx.json
        NpcJob.Factory,          // game/npc/*.npc → .xml (the avatars)
        XmlJob.Factory,          // settings XML, layouts, lobby data
        CopyJob.Factory,         // ini files and the lobby tables, as they are
        LuaJob.Factory,          // scripts and menu.cfg
        SelfCheckJob.Factory,    // checks that need no source file of their own
    };

    public static List<Func<string, string?>> Ignored() => new()
    {
        IgnoreList.Reason,
    };
}

/// <summary>
/// A factory that claims single files by a predicate.
/// </summary>
sealed class PerFileFactory : IJobFactory
{
    readonly Func<string, bool> match;
    readonly Func<Installation, string, ConversionJob?> make;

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

    public static bool HasExtension(string path, params string[] extensions) =>
        extensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
}
