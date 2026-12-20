using Sadk.Engine.Assets;

namespace Sadk.Convert.Jobs;

/// <summary>
/// Converts the original's Lua 5.0 scripts for MoonSharp (docs/remake/lua.md §3, <see cref="LuaImporter"/>): every <c>.lua</c> and <c>menu.cfg</c>
/// (a Lua chunk) that the map packager left, written at its own logical path, with the original's plain text beside
/// it as <c>&lt;path&gt;.orig</c> for error reports (§3.1). Map scripts and cutscene paths go into the map packages through
/// <c>ConvertScript</c>.
/// </summary>
sealed class LuaJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".lua", ".cfg"),
        (install, p) => new LuaJob(p) { Weight = install.Get(p)!.Size });

    LuaJob(string path) : base("lua:" + path, new[] { path }) { }

    public override string Kind => "lua";

    public override void Run(ConversionContext ctx) => ctx.Import(this, BaseImporters.Lua, Sources[0]);

    /// <summary>
    /// Converts one chunk (<c>path</c> is its chunk name in error messages), reports every rewrite under "lua rewrites",
    /// and throws <c>InvalidDataException</c> with the compile errors when the chunk is not valid Lua 5.0: the original
    /// would not have run it either (lua.md §2.7).
    /// </summary>
    public static byte[] ConvertScript(ConversionContext ctx, byte[] plain, string path)
    {
        var notes = new List<ImportNote>();
        try { return LuaImporter.Convert(plain, path, notes); }
        finally
        {
            foreach (var n in notes) ctx.Report.Add(n.Topic, n.Line);
        }
    }
}
