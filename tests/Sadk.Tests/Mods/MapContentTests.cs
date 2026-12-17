using System.Xml.Linq;
using Core.Game;
using Core.Game.Editing;
using Core.MapEditor;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// A map with content of mods that are not loaded (docs/remake/map-editor.md §6.3): what it notes of it, what the world leaves out and what
/// keeps a match from starting.
/// </summary>
public sealed class MapContentTests
{
    const int Vikings = 0x5f0c21aa, Tree = 0x11223344;

    static readonly MapContent Noted = new(
    [
        new(BaseKinds.Tribe, Vikings, "vikings", "Viking", "vikings", 1),
        new(BaseKinds.Doodad, Tree, "totem", "totem", "vikings", 3) { Lifetime = true },
        new(MapContent.SectionKind, 0, "beacons.map", "beacons.map", "beacons", 1),
    ]);

    [Fact]
    public void TheManifestKeepsIt()
    {
        var read = MapContent.Read(new XElement("Map", Noted.ToXml()));
        Assert.Equal(Noted.Rows, read.Rows);
        Assert.Null(MapContent.None.ToXml());
        Assert.Empty(MapContent.Read(XElement.Parse("<Map><ModContent><Type kind='tribe' id='x' key='a'/><Type key='a'/></ModContent></Map>")).Rows);
    }

    [Fact]
    public void ADoodadOfAMissingModReadsWhereTheMapSaysItHasALifetime()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_4P_icicles").Map;
        var first = map.Doodads.First(l => l.Count > 0)[0];
        first.PropertyId = Tree;
        first.Lifetime = 700;
        var bytes = S2mWriter.Write(map);
        var read = MatchMaps.Parse(bytes, MatchKit.Registry, Noted);
        Assert.Equal(700, read.Doodads.SelectMany(d => d).Single(d => d.PropertyId == Tree).Lifetime);
        Assert.Equal(map.Doodads.Sum(d => d.Count), read.Doodads.Sum(d => d.Count));
        Assert.ThrowsAny<Exception>(() => MatchMaps.Parse(bytes, MatchKit.Registry));
        // in the world it is left out, and said
        var world = MatchKit.Build(new LoadedMap(new MapRef("maps/x.sadkmap", ""), read, false) { Content = Noted });
        Assert.Contains(world.BuildWarnings, w => w.Contains("11223344"));
        Assert.Equal(new[] { "totem", "beacons.map" }, Noted.LeftOut(world).Select(r => r.Key));
    }

    [Fact]
    public void AMatchWithAPlayerOfAMissingTribeDoesNotStartAndOneWithoutDoes()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_4P_icicles");
        var slots = MatchSetups.MapSlots(map.Map).ToArray();
        slots[2] = slots[2] with { Kind = SlotKind.Computer, Tribe = Vikings };
        var setup = MatchSetups.ForMap(map, MatchKit.Registry) with { Slots = slots };
        var e = Assert.Throws<MissingTribeException>(() => MatchKit.Build(map, setup));
        Assert.Equal((2, Vikings), Assert.Single(e.Players));
        // nobody plays the slot: the match starts
        slots[2] = slots[2] with { Kind = SlotKind.Closed };
        Assert.False(MatchKit.Build(map, setup).System<PlayerTable>()[2].Active);
        // the editor shows the map either way: its world has no players
        Assert.NotNull(EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, map));
    }

    [Fact]
    public void SaveNotesWhatIsStillThereOfAMissingMod()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_4P_icicles");
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, map);
        var written = EditorWorlds.ExportMap(s.World, s.Opened);
        var ground = new MapContentRow(BaseKinds.Pattern, 0x77, "lava", "lava", "vikings", 9);
        written.Patterns[0] = written.Patterns[1] = 0x77;
        written.Info.PlayerController[1] = 1;
        written.Info.Players[1] = written.Info.Players[1] with { Tribe = Vikings };
        var note = ModUses.ToNote(s.Edit, MatchKit.Catalog(), written, new MapContent([.. Noted.Rows, ground]));
        Assert.Equal(new[] { ("lava", 2), ("vikings", 1) }, note.Rows.Select(r => (r.Key, r.Count)));
    }

    /// <summary>
    /// What a map holds of a mod that is not loaded is counted over the same kinds the format survey looks at: a harbour of the
    /// missing mod's type keeps its row (it stays in the map), as the patterns and doodads do.
    /// </summary>
    [Fact]
    public void SaveKeepsTheRowOfAMissingModsHarbour()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_6P_ship_ahoi"));
        var harbours = s.Edit.ObjectsIn(Sadk.Engine.Simulation.EntityKind.Harbour, s.Edit.Map.All).Where(h => h.Type is not null).ToList();
        Assert.NotEmpty(harbours);
        var type = harbours[0].Type!;
        int n = harbours.Count(h => h.Type!.Id == type.Id);
        var row = new MapContentRow(type.Kind.Name, type.Id, "gone_harbour", "gone_harbour", "vikings", 5);
        var written = EditorWorlds.ExportMap(s.World, s.Opened);
        var note = ModUses.ToNote(s.Edit, MatchKit.Catalog(), written, new MapContent([row]));
        Assert.Contains(note.Rows, r => r.Key == "gone_harbour" && r.Count == n);
    }
}
