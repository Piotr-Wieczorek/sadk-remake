using System.Text;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Registry;

namespace Sadk.Tests.Simulation;

using Registry = Sadk.Engine.Registry.Registry;

/// <summary>
/// Soldier kinds as data (mods.md §14.4): how a soldier fights is its good's <see cref="SoldierSection.Reach"/>, by its kind
/// as the original when the data names none (the bow from afar); a mod's soldier names it in XML. The default is left out of
/// the registry checksum, so the original's goods keep theirs; a named reach is in it.
/// </summary>
public sealed class SoldierReachTests
{
    [Fact]
    public void TheReachFollowsTheKindUnlessTheDataNamesOne()
    {
        var sword = new SoldierSection { SoldierType = SoldierType.Sword };
        var bow = new SoldierSection { SoldierType = SoldierType.Bow };
        Assert.False(sword.IsRanged);
        Assert.True(bow.IsRanged);
        sword.Reach = SoldierReach.Ranged;
        bow.Reach = SoldierReach.Melee;
        Assert.True(sword.IsRanged);
        Assert.False(bow.IsRanged);
    }

    [Fact]
    public void AModsSoldierNamesItsReachInXml()
    {
        var r = new Registry();
        BaseKinds.Register(r, "engine");
        r.Define(BaseKinds.Good, "bowman", new GoodDef { Name = "Bowman", Type = GoodType.Settler, SettlerType = SettlerType.Soldier, Soldier = { SoldierType = SoldierType.Bow } }, "core.game", 0x301);
        const string xml = """
            <Defs>
              <Good key="spears.javelin" Name="Javelin thrower" Type="Settler" SettlerType="Soldier">
                <Soldier SoldierType="Sword" Reach="Ranged" BowRange="4"/>
              </Good>
            </Defs>
            """;
        Assert.Empty(XmlDefinitions.Apply(r, "spears", DataSubStage.Definitions, new[] { ("defs/spears.xml", Encoding.UTF8.GetBytes(xml)) }));
        r.Freeze();
        var javelin = r.Get<GoodDef>("spears.javelin").Soldier;
        Assert.Equal(SoldierType.Sword, javelin.SoldierType);
        Assert.True(javelin.IsRanged);
        Assert.True(r.Get<GoodDef>("bowman").Soldier.IsRanged);
    }

    [Fact]
    public void OnlyANamedReachIsInTheChecksum()
    {
        static string Checksum(SoldierReach reach)
        {
            var r = new Registry();
            BaseKinds.Register(r, "engine");
            r.Define(BaseKinds.Good, "bowman", new GoodDef { Name = "Bowman", Soldier = { SoldierType = SoldierType.Bow, Reach = reach } }, "core.game", 0x301);
            r.Freeze();
            return r.Checksum;
        }
        Assert.NotEqual(Checksum(SoldierReach.OfKind), Checksum(SoldierReach.Melee));
        Assert.NotEqual(Checksum(SoldierReach.Melee), Checksum(SoldierReach.Ranged));
    }
}
