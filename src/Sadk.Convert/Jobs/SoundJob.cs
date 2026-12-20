using Sadk.Engine.Assets;

namespace Sadk.Convert.Jobs;

/// <summary>
/// <c>.ogg</c> and PCM16 <c>.wav</c> unchanged; IMA ADPCM and float <c>.wav</c> (16 and 7 files, audio.md §6) as PCM16 <c>.wav</c>,
/// which every loader reads (assets.md §6.1, <see cref="SoundImporter"/>).
/// </summary>
sealed class SoundJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".ogg", ".wav"),
        (install, p) => new SoundJob(p) { Weight = install.Get(p)!.Size });

    SoundJob(string path) : base("sound:" + path, new[] { path }) { }

    public override string Kind => "sound";

    public override void Run(ConversionContext ctx)
    {
        var path = Sources[0];
        var bytes = ctx.Read(path);
        if (path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
        {
            if (bytes.Length < 4 || !bytes.AsSpan(0, 4).SequenceEqual("OggS"u8)) throw new InvalidDataException("not an Ogg file");
            ctx.Write(this, path, bytes);
            return;
        }
        var source = ctx.Source(path);
        if (!BaseImporters.Sound.Applies(source)) { ctx.Write(this, path, bytes); return; }
        ctx.Write(this, BaseImporters.Sound.Import(source));
    }
}
