using System.Text;
using Core.Game.Military;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Registry;

namespace Sadk.Tests.Simulation;

using Registry = Sadk.Engine.Registry.Registry;

/// <summary>
/// How a soldier fights (mods.md §14.6): its good's <see cref="SoldierSection.Reach"/>, by its kind (<see cref="ISoldierKind.Ranged"/>)
/// as the original when the data names none (the bow from afar); a mod's soldier names it in XML. The default is left out of
/// the registry checksum, so the original's goods keep theirs; a named reach is in it.
/// </summary>
public sealed class SoldierReachTests
{
    [Fact]
    public void TheReachFollowsTheKindUnlessTheDataNamesOne()
    {
        var swords = new SoldierKind(SoldierKindNames.Sword, new CoreGameSwordSoldiers());
        var bows = new SoldierKind(SoldierKindNames.Bow, new CoreGameBowSoldiers());
        var sword = new SoldierSection { Kind = SoldierKind.Sword };
        var bow = new SoldierSection { Kind = SoldierKind.Bow };
        Assert.False(swords.FightsFromAfar(sword));
        Assert.True(bows.FightsFromAfar(bow));
        sword.Reach = SoldierReach.Ranged;
        bow.Reach = SoldierReach.Melee;
        Assert.True(swords.FightsFromAfar(sword));
        Assert.False(bows.FightsFromAfar(bow));
    }

    [Fact]
    public void AModsSoldierNamesItsReachInXml()
    {
        var r = new Registry();
        BaseKinds.Register(r, "engine");
        r.Define(BaseKinds.Good, "bowman", new GoodDef { Name = "Bowman", Type = GoodType.Settler, SettlerType = SettlerType.Soldier, Soldier = { Kind = SoldierKind.Bow } }, "core.game", 0x301);
        const string xml = """
            <Defs>
              <Good key="spears.javelin" Name="Javelin thrower" Type="Settler" SettlerType="Soldier">
                <Soldier Kind="0" Reach="Ranged" BowRange="4"/>
              </Good>
            </Defs>
            """;
        Assert.Empty(XmlDefinitions.Apply(r, "spears", DataSubStage.Definitions, new[] { ("defs/spears.xml", Encoding.UTF8.GetBytes(xml)) }));
        r.Freeze();
        var javelin = r.Get<GoodDef>("spears.javelin").Soldier;
        Assert.Equal(SoldierKind.Sword, javelin.Kind);
        Assert.True(new SoldierKind(SoldierKindNames.Sword, new CoreGameSwordSoldiers()).FightsFromAfar(javelin));
        Assert.True(new SoldierKind(SoldierKindNames.Bow, new CoreGameBowSoldiers()).FightsFromAfar(r.Get<GoodDef>("bowman").Soldier));
    }

    [Fact]
    public void OnlyANamedReachIsInTheChecksum()
    {
        static string Checksum(SoldierReach reach)
        {
            var r = new Registry();
            BaseKinds.Register(r, "engine");
            r.Define(BaseKinds.Good, "bowman", new GoodDef { Name = "Bowman", Soldier = { Kind = SoldierKind.Bow, Reach = reach } }, "core.game", 0x301);
            r.Freeze();
            return r.Checksum;
        }
        Assert.NotEqual(Checksum(SoldierReach.OfKind), Checksum(SoldierReach.Melee));
        Assert.NotEqual(Checksum(SoldierReach.Melee), Checksum(SoldierReach.Ranged));
    }
}
