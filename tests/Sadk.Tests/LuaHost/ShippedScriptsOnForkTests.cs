using Sadk.Engine.Lua;
using Sadk.Formats.Container;
using Sadk.Formats.Lua;
using Sadk.Tests.Lua;

namespace Sadk.Tests.LuaHost;

/// <summary>
/// The reference installation's scripts on the fork, through the host (lua.md §11 "converter round trip").
/// </summary>
public sealed class ShippedScriptsOnForkTests
{
    static IEnumerable<(string Path, byte[] Bytes)> Scripts()
    {
        var data = Path.Combine(InstallationFactAttribute.Root, "data");
        return Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
            .Select(f => (Path.GetRelativePath(data, f).Replace('\\', '/'), SadkContainer.ReadFile(f)))
            .OrderBy(s => s.Item1, StringComparer.Ordinal);
    }

    /// <summary>
    /// Every one of the 356 chunks converts and compiles in an <c>original</c> state; nothing is run.
    /// </summary>
    [InstallationFact]
    public void EveryShippedChunkCompilesOnTheFork()
    {
        var log = new List<string>();
        using var state = LuaState.Create(LuaContext.Match, LuaProfile.Original, null, log.Add);
        var failed = new List<string>();
        int count = 0;
        foreach (var (path, bytes) in Scripts())
        {
            count++;
            var converted = Lua50Converter.Convert(bytes, path);
            Assert.True(converted.Success, string.Join("\n", converted.Errors));
            try
            {
                state.Script.LoadString(System.Text.Encoding.Latin1.GetString(converted.Output!), null, path);
            }
            catch (MoonSharp.Interpreter.InterpreterException e)
            {
                failed.Add(e.DecoratedMessage ?? e.Message);
            }
        }
        Assert.Equal(356, count);
        Assert.Empty(failed);
        Assert.Empty(log);
    }

    /// <summary>
    /// <c>menu</c> as <c>menu.cfg</c> sees it in a recording state (lua.md §6.2): the calls are recorded.
    /// </summary>
    [LuaLibrary("menu")]
    sealed class MenuRecorder : LuaLibrary
    {
        public readonly List<string> Calls = new();

        [LuaFunction("setLanguage", Class = BindingClass.Ui)]
        public LuaResult SetLanguage(LuaArgs a)
        {
            Calls.Add($"setLanguage({a.String(0)})");
            return LuaResult.None;
        }

        [LuaFunction("setVideoVoiceStream", Class = BindingClass.Ui)]
        public LuaResult SetVideoVoiceStream(LuaArgs a)
        {
            Calls.Add($"setVideoVoiceStream({a.String(0)}, {a.Int(1)})");
            return LuaResult.None;
        }

        [LuaFunction("setPlayerColor", Class = BindingClass.Ui)]
        public LuaResult SetPlayerColor(LuaArgs a)
        {
            Calls.Add(FormattableString.Invariant($"setPlayerColor({a.Int(0)}, {a.Float(1)}, {a.Float(2)}, {a.Float(3)})"));
            return LuaResult.None;
        }
    }

    [InstallationFact]
    public void MenuCfgRunsInARecordingState()
    {
        var menu = new MenuRecorder();
        var libraries = new LuaLibraries();
        libraries.Add(LuaContext.Recording, new LuaLibraryEntry("menu", "engine", s => s.Install(menu)));
        var log = new List<string>();
        using var state = LuaState.Create(LuaContext.Recording, LuaProfile.Original, libraries, log.Add);

        var (path, bytes) = Scripts().Single(s => s.Path == "game/scripts/menu.cfg");
        var converted = Lua50Converter.Convert(bytes, path);
        var r = state.RunChunk(converted.Output!, path);
        Assert.True(r.Ok, r.Error);
        Assert.Empty(log);
        Assert.Equal(new[]
        {
            "setLanguage(de)",
            "setVideoVoiceStream(de, 1)",
            "setVideoVoiceStream(gb, 2)",
            "setVideoVoiceStream(fr, 3)",
            "setPlayerColor(0, 0.01, 0.1, 0.6)",
            "setPlayerColor(1, 0.6, 0, 0)",
            "setPlayerColor(2, 0.2, 0.5, 0)",
            "setPlayerColor(3, 0.75, 0.46, 0.05)",
            "setPlayerColor(4, 0.65, 0.65, 0.65)",
            "setPlayerColor(5, 0.29, 0.29, 0.29)",
            "setPlayerColor(6, 0.45, 0, 0.35)",
            "setPlayerColor(7, 0.2, 0.6, 0.6)",
        }, menu.Calls);
    }
}
