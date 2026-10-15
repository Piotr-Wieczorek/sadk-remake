namespace Sadk.Convert.Jobs;

/// [stub] A map package (.sadkmap) from a .s2m and its companions.
sealed class MapJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(_ => false, (_, _) => null);

    MapJob(string path) : base("map:" + path, new[] { path }) { }

    public override string Kind => "map";

    public override void Run(ConversionContext ctx) => throw new NotImplementedException();
}
