namespace Sadk.Convert.Jobs;

/// [stub] Converts .ogg, .wav files.
sealed class SoundJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".ogg", ".wav"),
        (install, p) => new SoundJob(p) { Weight = install.Get(p)!.Size });

    SoundJob(string path) : base("sound:" + path, new[] { path }) { }

    public override string Kind => "sound";

    public override void Run(ConversionContext ctx) => throw new NotImplementedException();
}
