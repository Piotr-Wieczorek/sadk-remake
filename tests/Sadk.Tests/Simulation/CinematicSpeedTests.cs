using System.Text;
using Core.Game;
using Core.Game.MapScript;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <c>logic.getSpeed</c> S 005ad6f0 around a cinematic: the original's cinematic screen sets the local speed to 1 for its pages
/// and gives the kept speed back when it closes (<c>nMenu::Cinematic::Update</c> S 005fb3e0, <c>OnHide</c> S 005faee0), so a
/// script reads 1.0 from <c>menu.startCinematic</c> to the cinematic's end and the session's speed again after it.
/// </summary>
public sealed class CinematicSpeedTests
{
    [Fact]
    public void GetSpeedReadsOneWhileACinematicRuns()
    {
        if (!MatchKit.Available) return;
        const string script = """
            function onLogicTick(t)
              if t == 1 then
                before = logic.getSpeed()
                menu.startCinematic()
                during = logic.getSpeed()
              elseif t == 3 then
                later = logic.getSpeed()
              elseif t == 5 then
                after = logic.getSpeed()
              end
            end
            """;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = new World(MatchKit.Catalog(), MatchKit.Setup(loaded),
            new WorldInputs(MatchKit.Registry, loaded.Map,
                new MapScriptSource(new MapScriptFile("script/test.lua", Encoding.Latin1.GetBytes(script)), MatchKit.Vfs, MatchKit.ScriptSupport)));
        var host = MatchKit.Host(world);
        host.Flush();
        Assert.True(host.Submit(new SetGameSpeed(2), force: true).Queued);
        host.Step(4);
        Assert.True(host.Submit(new CinematicFinished(), force: true).Queued);
        host.Step(2);
        var lua = world.System<MapScriptSystem>().Lua!;
        Assert.Equal(2.0, lua.GetGlobal("before"));
        Assert.Equal(1.0, lua.GetGlobal("during"));
        Assert.Equal(1.0, lua.GetGlobal("later"));
        Assert.Equal(2.0, lua.GetGlobal("after"));
        Assert.Equal(2, world.Session.GameSpeed);
    }
}
