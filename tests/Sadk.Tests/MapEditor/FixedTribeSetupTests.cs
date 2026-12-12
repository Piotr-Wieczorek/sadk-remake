using Core.Game;
using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Rendering.FreeGame;
using Core.Game.Rendering.Lobby;
using Core.MapEditor;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The tribe a map fixes for a start position (docs/remake/map-editor.md §6) in the match setups: the free game's rows and a
/// room's show it and keep the player's own choice under it, and a slot list that asks for another is told so.
/// </summary>
public sealed class FixedTribeSetupTests
{
    const string MapName = "MP_4P_icicles";

    static int Tribe(string key) => MatchKit.Registry.Get(BaseKinds.Tribe, key).Id;

    // the map with start position 1 (the second) fixed to a tribe
    static LoadedMap Fixed(string tribe)
    {
        var map = MatchKit.Map(MapName);
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, map);
        s.Edit.Begin("tribe");
        s.Edit.SetPlayerTribe(1, Tribe(tribe));
        Assert.True(s.Edit.SetTribeFixed(1, true));
        s.Edit.End();
        return map with { Map = EditorWorlds.ExportMap(s.World, s.Opened) };
    }

    [Fact]
    public void TheFreeGameShowsItAndChangesNothing()
    {
        if (!MatchKit.Available) return;
        var map = Fixed("egyptians");
        var setup = new FreeGameSetup(MatchKit.Registry);
        setup.SetTribe(0, 1);                                                  // the player's own choice: the Scots
        setup.SetMap(map.Ref.Path, map.Map);
        Assert.Equal([null, Tribe("egyptians"), null, null], Enumerable.Range(0, 4).Select(setup.FixedTribe));
        Assert.Equal(Tribe("egyptians"), setup.TribeOf(setup.TribeEntry(1)));
        setup.SetTribe(1, 0);
        Assert.Equal(Tribe("egyptians"), setup.TribeOfRow(1));

        // the lock is the start position's: the player on it plays the map's tribe, and gets their own back elsewhere
        setup.CycleStart(0);
        Assert.Equal(1, setup.StartOf(0));
        Assert.Equal((Tribe("egyptians"), 2), (setup.TribeOfRow(0), setup.TribeEntry(0)));
        Assert.Equal(Tribe("egyptians"), setup.Slots()[1].Tribe);
        setup.CycleStart(0);
        Assert.Equal((null, Tribe("scots"), 1), (setup.FixedTribe(0), setup.TribeOfRow(0), setup.TribeEntry(0)));

        // another map frees the row
        setup.SetMap(MapName, MatchKit.Map(MapName).Map);
        Assert.Null(setup.FixedTribe(1));
        setup.SetTribe(1, 1);
        Assert.Equal(Tribe("scots"), setup.TribeOfRow(1));
    }

    [Fact]
    public void ARoomShowsItForTheSlotOnTheStartPosition()
    {
        if (!MatchKit.Available) return;
        var map = FixedTribes.Of(Fixed("scots").Map);
        Assert.Equal(Tribe("scots"), RoomTribes.Fixed(new SessionSlot { PlayerIndex = 1 }, map));
        Assert.Null(RoomTribes.Fixed(new SessionSlot { PlayerIndex = 0 }, map));
        Assert.Null(RoomTribes.Fixed(new SessionSlot { PlayerIndex = 0xff }, map));
        Assert.Equal((1, null), RoomTribes.EntryOf(Tribe("scots"), MatchKit.Registry));
        Assert.Equal((2, null), RoomTribes.EntryOf(Tribe("egyptians"), MatchKit.Registry));
        Assert.Equal((3, "?"), RoomTribes.EntryOf(12345, MatchKit.Registry));   // a tribe no mod here has
    }

    /// <summary>
    /// A slot list (headless runs, <c>core.game.match?slots=</c>) that names another tribe: the player gets the map's, and the
    /// build says so; one that names the map's, or closes the slot, is not worth a word. Test play names the map's.
    /// </summary>
    [Fact]
    public void ASlotListIsToldAboutIt()
    {
        if (!MatchKit.Available) return;
        var map = Fixed("egyptians");
        (int, string[]) Run(string slots)
        {
            var world = MatchKit.Build(map, MatchSetups.ForMap(map, MatchKit.Registry, slots));
            return (world.System<PlayerTable>()[1].TribeId, world.BuildWarnings.Where(w => w.Contains("fixes its tribe")).ToArray());
        }
        var (tribe, said) = Run("human:bavarians,computer:scots");
        Assert.Equal(Tribe("egyptians"), tribe);
        Assert.Equal(["slot 1: the map fixes its tribe to egyptians; the setup's scots is not used"], said);
        (tribe, said) = Run("human:bavarians,computer:egyptians");
        Assert.Equal(Tribe("egyptians"), tribe);
        Assert.Empty(said);
        Assert.Empty(Run("human:bavarians,closed:scots").Item2);
    }
}
