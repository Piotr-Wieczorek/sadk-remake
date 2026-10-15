using MoonSharp.Interpreter;
using Sadk.Convert;
using Sadk.Formats.Container;
using Sadk.Formats.Lua;

namespace Sadk.Tests.Lua;

/// <summary>
/// A fact that needs the reference installation at <c>~/sadk_game</c>; skipped where it is absent.
/// </summary>
public sealed class InstallationFactAttribute : FactAttribute
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "sadk_game");

    public InstallationFactAttribute()
    {
        if (!Directory.Exists(Path.Combine(Root, "data", "game"))) Skip = "no installation at ~/sadk_game";
    }
}

/// <summary>
/// The converter over every script of the reference installation: the counts of lua.md §3.1/§3.2 [data], and every
/// converted chunk compiles on MoonSharp.
/// </summary>
public sealed class ShippedScriptsTests
{
    static List<(string Path, string Source)> Scripts()
    {
        var data = Path.Combine(InstallationFactAttribute.Root, "data");
        return Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
            .Select(f => (Path.GetRelativePath(data, f).Replace('\\', '/'), Lua50Lexer.DecodeLatin1(SadkContainer.ReadFile(f))))
            .OrderBy(s => s.Item1, StringComparer.Ordinal)
            .ToList();
    }

    [InstallationFact]
    public void TheShippedDataIsWhatTheDocumentCounted()
    {
        var scripts = Scripts();
        Assert.Equal(356, scripts.Count);
        Assert.Equal(355, scripts.Count(s => s.Path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)));
        Assert.Contains(scripts, s => s.Path == "game/scripts/menu.cfg");
        Assert.Equal(20913, scripts.Sum(s => s.Source.Count(c => c == '\n')));
        // all CRLF: no line feed without a carriage return before it, no lone carriage return
        Assert.All(scripts, s => Assert.Equal(s.Source.Count(c => c == '\n'), s.Source.Split("\r\n").Length - 1));
        Assert.All(scripts, s => Assert.Equal(s.Source.Count(c => c == '\r'), s.Source.Count(c => c == '\n')));

        int dashStrings = 0, afterCall = 0, afterCallBuildings = 0, newlineEscapes = 0, highByteStrings = 0;
        var escapes = new SortedSet<char>();
        foreach (var (path, source) in scripts)
        {
            var tokens = Lua50Lexer.Tokenize(source, path, out var error);
            Assert.Null(error);
            for (int i = 0; i < tokens.Count; i++)
            {
                var t = tokens[i];
                if (t.Kind == LuaTokenKind.LongString || t.Kind == LuaTokenKind.LongComment) Assert.Fail($"{path}:{t.Line}: long bracket");
                if (t.Kind == LuaTokenKind.String)
                {
                    if (t.Text.Contains("--")) dashStrings++;
                    if (t.Text.Any(c => c > 0x7F)) highByteStrings++;
                    for (int j = 1; j < t.Text.Length - 1; j++)
                        if (t.Text[j] == '\\')
                        {
                            escapes.Add(t.Text[++j]);
                            if (t.Text[j] == 'n') newlineEscapes++;
                        }
                }
                // a trailing comment right after the `)` of a call, with no space between
                if (t.Kind == LuaTokenKind.LineComment && i > 0 && tokens[i - 1].Is(")") && tokens[i - 1].End == t.Start)
                {
                    afterCall++;
                    if (path.EndsWith("/buildings.lua", StringComparison.Ordinal)) afterCallBuildings++;
                }
            }
        }
        Assert.Equal(41, dashStrings);
        Assert.Equal(new SortedSet<char> { '\\', 'n' }, escapes);
        Assert.Equal(13, newlineEscapes);
        Assert.Equal(7, highByteStrings);
        // lua.md §3.2 says 91: that is buildings.lua; deposits, remains and tribes add 7 more
        Assert.Equal(98, afterCall);
        Assert.Equal(91, afterCallBuildings);
    }

    [InstallationFact]
    public void EveryScriptConvertsWithTheExpectedRewritesAndCompilesOnMoonSharp()
    {
        var kinds = new Dictionary<LuaRewriteKind, List<string>>();
        var notCompiled = new List<string>();
        int identical = 0;
        foreach (var (path, source) in Scripts())
        {
            var r = Lua50Converter.Convert(System.Text.Encoding.Latin1.GetBytes(source), path);
            Assert.True(r.Success, string.Join("\n", r.Errors));
            foreach (var w in r.Rewrites)
            {
                if (!kinds.TryGetValue(w.Kind, out var l)) kinds[w.Kind] = l = new();
                l.Add($"{path}:{w.Line}");
            }
            var output = Lua50Lexer.DecodeLatin1(r.Output!);
            Assert.Equal(source.Count(c => c == '\n'), output.Count(c => c == '\n'));
            if (r.Rewrites.Count == 0)
            {
                Assert.Equal(source, output);
                identical++;
            }
            try
            {
                new Script(CoreModules.Preset_SoftSandbox).LoadString(output, null, path);
            }
            catch (InterpreterException e)
            {
                notCompiled.Add($"{path}: {e.DecoratedMessage ?? e.Message}");
            }
        }
        Assert.Empty(notCompiled);
        Assert.Equal(new[] { LuaRewriteKind.ForInTable, LuaRewriteKind.StringLiteral }, kinds.Keys.Order());
        Assert.Equal(new[] { "game/scripts/mapTools/tools.lua:19" }, kinds[LuaRewriteKind.ForInTable]);
        Assert.Equal(7, kinds[LuaRewriteKind.StringLiteral].Count);
        Assert.All(kinds[LuaRewriteKind.StringLiteral], s => Assert.StartsWith("game/scripts/properties/patterns.lua:", s));
        Assert.Equal(354, identical);
    }

    /// <summary>
    /// The Lua job through the converter's plan: the map packager takes the 11 campaign scripts and their 186
    /// cutscene paths, the Lua job the 159 others.
    /// </summary>
    [InstallationFact]
    public void TheLuaJobsWriteConvertedScriptsAndOriginals()
    {
        var output = Path.Combine(AppContext.BaseDirectory, "lua-job-" + Guid.NewGuid().ToString("N"));
        try
        {
            var install = Installation.Open(InstallationFactAttribute.Root);
            var report = new ConversionReport();
            var jobs = Converter.Plan(install).Where(j => j.Kind == "lua").ToList();
            Assert.Equal(159, jobs.Count);
            var ctx = new ConversionContext(install, output, report);
            foreach (var job in jobs) job.Run(ctx);

            Assert.Equal(8, report.Count("lua rewrites"));
            Assert.Contains("game/scripts/mapTools/tools.lua:19: ForInTable: for i, _ in t do → for i, _ in next, t do",
                report.Topics.Single(t => t.Topic == "lua rewrites").Lines);
            var tools = File.ReadAllText(Path.Combine(ctx.DataRoot, "game/scripts/mapTools/tools.lua"), System.Text.Encoding.Latin1);
            Assert.Contains("for i, _ in next, t do", tools);
            Assert.Equal(install.Read("game/scripts/menu.cfg"), File.ReadAllBytes(Path.Combine(ctx.DataRoot, "game/scripts/menu.cfg.orig")));
            Assert.Equal(install.Read("game/scripts/menu.cfg"), File.ReadAllBytes(Path.Combine(ctx.DataRoot, "game/scripts/menu.cfg")));
            // every script of game/scripts enters the build checksum
            Assert.Equal(jobs.Count(j => CompatRecord.Applies(j.Sources[0])), ctx.CompatCrcs.Count);
        }
        finally
        {
            if (Directory.Exists(output)) Directory.Delete(output, true);
        }
    }
}
