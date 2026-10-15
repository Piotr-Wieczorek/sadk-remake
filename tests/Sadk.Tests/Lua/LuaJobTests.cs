using Sadk.Convert;

namespace Sadk.Tests.Lua;

/// <summary>
/// The Lua job in the conversion pipeline, on a small fake installation with plain scripts.
/// </summary>
public sealed class LuaJobTests : IDisposable
{
    readonly string root = Path.Combine(AppContext.BaseDirectory, "lua-job-" + Guid.NewGuid().ToString("N"));
    string Install => Path.Combine(root, "install");
    string Output => Path.Combine(root, "out");

    public LuaJobTests()
    {
        Write("game/scripts/mapTools/tools.lua", "function getn(t)\r\n  local max = 0\r\n  for i, _ in t do\r\n    max = i\r\n  end\r\n  return max\r\nend\r\n");
        Write("game/scripts/menu.cfg", "menu.setLanguage(\"de\")\t\t-- ISO3166, a2\r\n");
        Write("game/scripts/info/bad.lua", "x = 7 % 3\r\n");
    }

    void Write(string path, string text)
    {
        var p = Path.Combine(Install, "data", path);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, System.Text.Encoding.Latin1.GetBytes(text));
    }

    string Read(string path) => File.ReadAllText(Path.Combine(Output, "data", path), System.Text.Encoding.Latin1);

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    [Fact]
    public async Task ConvertsWritesTheOriginalAndFailsOnLua50Errors()
    {
        var result = await Converter.RunAsync(Installation.Open(Install), Output);

        Assert.Contains("for i, _ in next, t do", Read("game/scripts/mapTools/tools.lua"));
        Assert.Contains("for i, _ in t do", Read("game/scripts/mapTools/tools.lua.orig"));
        Assert.Equal(Read("game/scripts/menu.cfg.orig"), Read("game/scripts/menu.cfg"));
        Assert.Equal(new[] { "game/scripts/mapTools/tools.lua:3: ForInTable: for i, _ in t do → for i, _ in next, t do" },
            result.Report.Topics.Single(t => t.Topic == "lua rewrites").Lines);

        var bad = ConversionRecord.Load(Output)!.Jobs.Single(j => j.Name == "lua:game/scripts/info/bad.lua");
        Assert.Contains("game/scripts/info/bad.lua:1: unexpected symbol (no modulo operator '%' in Lua 5.0) near '%'", bad.Error);
        Assert.False(File.Exists(Path.Combine(Output, "data/game/scripts/info/bad.lua")));
        // a failed job leaves nothing behind (Converter.RunAsync); the error and the line are in the record and report
        Assert.False(File.Exists(Path.Combine(Output, "data/game/scripts/info/bad.lua.orig")));
        Assert.Contains(result.Report.Topics.Single(t => t.Topic == "failed jobs").Lines, l => l.StartsWith("lua:game/scripts/info/bad.lua: not Lua 5.0"));
    }
}
