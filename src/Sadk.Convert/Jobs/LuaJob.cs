namespace Sadk.Convert.Jobs;

/// [stub] Converts .lua, .cfg files.
sealed class LuaJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".lua", ".cfg"),
        (install, p) => new LuaJob(p) { Weight = install.Get(p)!.Size });

    LuaJob(string path) : base("lua:" + path, new[] { path }) { }

    public override string Kind => "lua";

    public override void Run(ConversionContext ctx) => throw new NotImplementedException();
}
