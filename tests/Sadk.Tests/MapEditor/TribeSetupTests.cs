using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Core.MapEditor;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Sacrifices and starting goods (docs/remake/map-editor.md §3.8): the map's two per-tribe lists changed through the set-up mode,
/// undone and saved, used by a match on the map; what a tribe can be given; a new map's defaults.
/// </summary>
[Collection(EditKindsCollection.Name)]
public sealed class TribeSetupTests
{
    // the shipped mapeditor/newmap.xml
    static TribeSetup Shipped()
    {
        var setup = new TribeSetup();
        setup.Add(XDocument.Load(Path.Combine(LogicTests.Repo(), "src", "Base", "core.mapeditor", "assets", "mapeditor", "newmap.xml")).Root, Assert.Fail);
        return setup;
    }

    static RegistryEntry Entry(string kind, string key) => MatchKit.Registry.Get(kind, key);

    /// <summary>
    /// Both lists are set, refused when they name what is not there or a thing twice, kept in the saved map, and undone to the
    /// byte; a match on the saved map starts with the goods and offers the sacrifices.
    /// </summary>
    [Fact]
    public void TheListsAreSavedAndPlayed()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, map);
        var edit = new MapEditing(world);
        var before = LogicTests.Export(world);
        int wood = Entry(BaseKinds.Good, "wood").Id, water = Entry(BaseKinds.Good, "water").Id;
        edit.Begin("tribes");
        foreach (var tribe in TribeSetup.Tribes(MatchKit.Registry))
        {
            Assert.True(edit.SetInitialGoods(tribe.Id, [(wood, 77), (water, 3)]));
            Assert.False(edit.SetInitialGoods(tribe.Id, [(wood, 77), (water, 3)]));
            Assert.False(edit.SetInitialGoods(tribe.Id, [(wood, 1), (wood, 2)]));
            Assert.False(edit.SetInitialGoods(tribe.Id, [(wood, -1)]));
            Assert.False(edit.SetInitialGoods(tribe.Id, [(12345, 1)]));
            var two = tribe.As<TribeDef>().Sacrifices.Select(s => s.Entry!.Id).TakeLast(2).ToList();
            Assert.True(edit.SetSacrifices(tribe.Id, two));
            Assert.False(edit.SetSacrifices(tribe.Id, two));
            Assert.False(edit.SetSacrifices(tribe.Id, [two[0], two[0]]));
            Assert.False(edit.SetSacrifices(tribe.Id, [12345]));
        }
        Assert.False(edit.SetInitialGoods(12345, []));
        var record = edit.End();
        Assert.False(record.IsEmpty);
        var after = LogicTests.Export(world);

        var saved = S2mReader.Parse(S2mWriter.Write(EditorWorlds.ExportMap(world, map.Map)), StoredDoodads);
        var played = map with { Map = saved };
        var match = MatchKit.Build(played, MatchSetups.ForMap(played, MatchKit.Registry));
        var players = match.System<PlayerTable>();
        int seen = 0;
        foreach (var hq in match.System<VillageSystem>().Buildings.Where(b => VillageSystem.IsHeadquartersType(b.Definition)))
        {
            var player = players[hq.Owner];
            var tribe = player.TribeDef!;
            var stock = ((IBuildingView)hq).OutputStock.ToDictionary(e => e.Key.Id, e => e.Value);
            int Bonus(int good) => player.GetsStartBonus ? tribe.BonusResources.Where(g => g.Good?.Entry?.Id == good).Sum(g => g.Amount) : 0;
            Assert.Equal(77 + Bonus(wood), stock[wood]);
            Assert.Equal(3 + Bonus(water), stock[water]);
            Assert.Equal(tribe.Sacrifices.Select(s => s.Entry!.Id).TakeLast(2), match.System<SacrificeSystem>().OfferedTo(hq.Owner));
            seen++;
        }
        Assert.Equal(2, seen);

        edit.Undo(record);
        Assert.Equal(before, LogicTests.Export(world));
        edit.Redo(record);
        Assert.Equal(after, LogicTests.Export(world));
    }

    static readonly Func<int, bool> StoredDoodads = id =>
        MatchKit.Registry.TryGetById(BaseKinds.Doodad, id, out var e) && e.Definition is DoodadDef { LifeTime: >= 0 };

    /// <summary>
    /// A new map gives every tribe its own lists, but the Egyptians 12 wood (the maintainer's tester, 2026-12-12) where their
    /// list says 11, as every shipped free map does; what another mod's file adds counts after it.
    /// </summary>
    [Fact]
    public void ANewMapsDefaults()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        int wood = Entry(BaseKinds.Good, "wood").Id, ground = NewMaps.Grounds(registry)[0].Id;
        var plain = NewMaps.Create(registry, "plain", 16, 16, ground).Info;
        var setup = Shipped();
        var made = NewMaps.Create(registry, "made", 16, 16, ground, setup: setup).Info;
        Assert.Equal(plain.Sacrifices.OrderBy(s => s.Key), made.Sacrifices.OrderBy(s => s.Key));
        foreach (var tribe in TribeSetup.Tribes(registry))
        {
            Assert.Equal(TribeSetup.DefaultSacrifices(tribe), made.Sacrifices[tribe.Id]);
            var expected = plain.InitialGoods[tribe.Id];
            if (tribe.Key == "egyptians")
            {
                Assert.Contains((wood, 11), expected);
                expected = expected.Select(g => g.Good == wood ? (wood, 12) : g).ToList();
            }
            Assert.Equal(expected, made.InitialGoods[tribe.Id]);
        }
        foreach (var name in new[] { "MP_2P_steinfjord", "MP_4P_icicles" })
            Assert.Contains((wood, 11), MatchKit.Map(name).Map.Info.InitialGoods[Entry(BaseKinds.Tribe, "egyptians").Id]);

        var warnings = new List<string>();
        setup.Add(XElement.Parse("""<NewMap><StartGood tribe="egyptians" good="wood" amount="20"/><StartGood tribe="scots" good="plank" amount="x"/></NewMap>"""), warnings.Add);
        Assert.Single(warnings);
        Assert.Contains((wood, 20), setup.DefaultGoods(registry, Entry(BaseKinds.Tribe, "egyptians")));
    }

    /// <summary>
    /// What a tribe can be given holds its defaults and what the shipped maps give it, each thing once, and no group of goods;
    /// one amount changed keeps the others and their order.
    /// </summary>
    [Fact]
    public void WhatATribeCanBeGiven()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        var setup = Shipped();
        foreach (var map in new[] { "MP_2P_steinfjord", "C08" })
        {
            var info = MatchKit.Map(map).Map.Info;
            foreach (var tribe in TribeSetup.Tribes(registry))
            {
                var onMap = info.InitialGoods[tribe.Id].Select(g => g.Good).ToList();
                var goods = setup.Goods(registry, tribe, onMap);
                Assert.Equal(goods.Count, goods.Distinct().Count());
                Assert.All(goods, g => Assert.True(g.As<GoodDef>().Type is GoodType.Ware or GoodType.Settler));
                Assert.Empty(onMap.Concat(setup.DefaultGoods(registry, tribe).Select(g => g.Good)).Except(goods.Select(g => g.Id)));
                var sacrifices = TribeSetup.Sacrifices(registry, tribe, info.Sacrifices[tribe.Id]);
                Assert.Equal(sacrifices.Count, sacrifices.Distinct().Count());
                Assert.Empty(info.Sacrifices[tribe.Id].Concat(TribeSetup.DefaultSacrifices(tribe)).Except(sacrifices.Select(s => s.Id)));
                var (atOnce, researched) = TribeSetup.Rows(registry, sacrifices.Select(s => s.Id));
                Assert.Equal(sacrifices.Count, atOnce + researched);
            }
        }
        List<(int, int)> list = [(1, 5), (2, 0), (3, 7)];
        Assert.Equal([(1, 6), (2, 0), (3, 7)], TribeSetup.With(list, 1, 6));
        Assert.Equal([(2, 0), (3, 7)], TribeSetup.With(list, 1, 0));
        Assert.Equal(list, TribeSetup.With(list, 2, 0));
        Assert.Equal(list, TribeSetup.With(list, 4, 0));
        Assert.Equal([.. list, (4, 1)], TribeSetup.With(list, 4, 1));
    }
}
