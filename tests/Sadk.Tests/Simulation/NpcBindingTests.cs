using System.Text;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Settlers;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The map scripts' NPC bindings (lua-runtime.md §3.6 "Settlers / NPCs", S 005ae160..S 005ae660) driven from Lua on the
/// converted data: <c>se_createSettler</c> makes the good's settler for an active player only, the others find the player's NPC
/// of the profession at its cell and act on it, <c>se_isSettlerOnPosition</c> asks the first settler on the cell.
/// </summary>
public sealed class NpcBindingTests
{
    const string Script = """
        function onLogicTick(t)
          if t == 0 then
            logic.se_createSettler(0, npc, cx, cy)
            logic.se_createSettler(7, npc, cx, cy)
            logic.se_createSettler(8, npc, cx, cy)
            logic.se_createSettler(0, npc, -1, cy)
          elseif t == 1 then
            onPos = logic.se_isSettlerOnPosition(0, npc, nx, ny)
            otherPlayer = logic.se_isSettlerOnPosition(1, npc, nx, ny)
            otherGood = logic.se_isSettlerOnPosition(0, other, nx, ny)
            outside = logic.se_isSettlerOnPosition(0, npc, -1, ny)
            logic.se_activateNPC(1, npc, nx, ny)
          elseif t == 2 then
            logic.se_activateNPC(0, npc, nx, ny)
            logic.se_NPCLookAt(0, npc, nx, ny, lx, ly)
            logic.se_NPCLookAt(0, npc, nx, ny, -1, ly)
          elseif t == 3 then
            logic.se_deactivateNPC(1, npc, nx, ny)
          elseif t == 4 then
            logic.se_deactivateNPC(0, npc, nx, ny)
            logic.se_moveNPCTo(0, other, nx, ny, tx, ty)
          elseif t == 5 then
            logic.se_moveNPCTo(0, npc, nx, ny, tx, ty)
          elseif t == 6 then
            logic.se_moveNPCToFine(0, npc, nx, ny, 100000, 0)
            logic.se_moveNPCToFine(0, npc, nx, ny, fx, fy)
          end
        end
        """;

    [Fact]
    public void EachBindingActsOnThePlayersNpcOfTheProfessionAtTheCell()
    {
        if (!MatchKit.Available) return;
        var goods = MatchKit.Registry.Entries(BaseKinds.Good);
        var npcGood = goods.First(e => e.Definition is GoodDef { SettlerType: SettlerType.Npc });
        var otherGood = goods.First(e => e.Definition is GoodDef { SettlerType: SettlerType.Npc } && e != npcGood);

        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = new World(MatchKit.Catalog(), MatchKit.WithoutComputers(loaded),
            new WorldInputs(MatchKit.Registry, loaded.Map,
                new MapScriptSource(new MapScriptFile("script/test.lua", Encoding.Latin1.GetBytes(Script)), MatchKit.Vfs, MatchKit.ScriptSupport)));
        var map = world.System<MapSystem>();
        var settlers = world.System<SettlerSystem>();
        // a land cell with no settler within 8 cells
        var cell = Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width))
            .First(c => c.X > 8 && c.Y > 8 && map.ContinentAt(c) >= 0 && !map.HasBits(c, GridBits.Water) && settlers.FindNearest(c, 8) is null);
        var lua = world.System<MapScriptSystem>().Lua!;
        lua.SetGlobal("npc", (double)npcGood.Id);
        lua.SetGlobal("other", (double)otherGood.Id);
        lua.SetGlobal("cx", (double)cell.X);
        lua.SetGlobal("cy", (double)cell.Y);
        lua.SetGlobal("lx", (double)(cell.X + 2));
        lua.SetGlobal("ly", (double)cell.Y);
        lua.SetGlobal("tx", (double)(cell.X + 3));
        lua.SetGlobal("ty", (double)(cell.Y + 1));
        var fine = HexGrid.SampleVertex(new MapPos(cell.X - 2, cell.Y));
        lua.SetGlobal("fx", (double)fine.X);
        lua.SetGlobal("fy", (double)fine.Y);
        var host = MatchKit.Host(world);
        host.Flush();
        int before = settlers.Of(SettlerType.Npc).Count;
        host.Step(1);

        // only the active player below 8 with a cell in the map gets one (player 7 has no slot on a 2-player map)
        var made = settlers.Of(SettlerType.Npc).Skip(before).ToList();
        var npc = Assert.IsType<Npc>(Assert.Single(made));
        Assert.Equal(0, npc.Player);
        Assert.Equal(npcGood, npc.Profession);

        void Step()
        {
            lua.SetGlobal("nx", (double)npc.Cell.X);
            lua.SetGlobal("ny", (double)npc.Cell.Y);
            host.Step(1);
        }

        Step();
        Assert.Equal(true, lua.GetGlobal("onPos"));
        Assert.Equal(false, lua.GetGlobal("otherPlayer"));
        Assert.Equal(false, lua.GetGlobal("otherGood"));
        Assert.Null(lua.GetGlobal("outside"));
        Assert.False(npc.ActiveFlag);   // another player's call

        Step();
        Assert.True(npc.ActiveFlag);
        Assert.Equal(new MapPos(cell.X + 2, cell.Y), npc.LookAt);   // the second call's target is outside the map

        Step();
        Assert.True(npc.ActiveFlag);
        Step();
        Assert.False(npc.ActiveFlag);
        Assert.Equal(MapPos.None, npc.TargetCell);   // another profession's call

        Step();
        Assert.Equal(new MapPos(cell.X + 3, cell.Y + 1), npc.TargetCell);
        Assert.Equal(MapPos.None, npc.LookAt);   // SetMoveTargetCell clears the look-at cell

        Step();
        Assert.Equal(fine, npc.TargetFine);
    }
}
