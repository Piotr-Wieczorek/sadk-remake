using Core.Game.Work;
using System.Text;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Registry;

namespace Sadk.Tests.Registry;

using Registry = Sadk.Engine.Registry.Registry;

/// <summary>
/// A mod's XML definitions (mods.md §14.1): entries with a parent, updates of existing entries, every member form
/// (scalars, references, sections, records, lists, maps, slot uses, a mod's subclass), and errors that name file, line,
/// entry and member.
/// </summary>
public sealed class XmlDefinitionsTests
{
    /// <summary>
    /// A mod's own building class with a field of its own.
    /// </summary>
    public class SaltworksDef : BuildingDef
    {
        int evaporation = 1;

        public int Evaporation { get => evaporation; set => Set(ref evaporation, value); }
    }

    /// <summary>
    /// A few base-game entries as core.game's data stage leaves them: goods, a building with a product, a cost and a door
    /// direction, a tribe that lists it.
    /// </summary>
    static Registry Base()
    {
        var r = new Registry();
        BaseKinds.Register(r, "engine");
        r.Define(BaseKinds.Good, "saltBav", new GoodDef { Name = "Salt" }, "core.game", 0x301);
        r.Define(BaseKinds.Good, "cow", new GoodDef { Name = "Cow" }, "core.game", 0x302);
        r.Define(BaseKinds.Good, "plank", new GoodDef { Name = "Plank" }, "core.game", 0x303);
        var tribe = r.Define(BaseKinds.Tribe, "bavarian", new TribeDef { Name = "Bavarian" }, "core.game", 0x101);
        var ox = new BuildingDef { Name = "Oxen Breeding", Size = 6, GfxName = "Bavarian_Donkeybreeding" };
        ox.Production.Product = new GoodAmount(Ref<GoodDef>.ByKey("cow"), 1);
        ox.Production.WorkingRadius = 5;
        ox.Construction.Cost.AddAmount(Ref<GoodDef>.ByKey("plank"), 3);
        ox.Construction.DoorOffsetDirection[Ref<TribeDef>.To(tribe)] = 3;
        var oxEntry = r.Define(BaseKinds.Building, "oxenBreeding", ox, "core.game", 0x201);
        // as a property script names it: by original id, resolved at the freeze
        tribe.As<TribeDef>().Buildings.Add(Ref<BuildingDef>.ById(BaseKinds.Building, 0x201));
        _ = oxEntry;
        return r;
    }

    static IReadOnlyList<string> Apply(Registry r, DataSubStage stage, string xml, string name = "defs/test.xml") =>
        XmlDefinitions.Apply(r, "salzfeld", stage, new[] { (name, Encoding.UTF8.GetBytes(xml)) },
            n => n is "SaltworksDef" or "Sadk.Tests.Registry.XmlDefinitionsTests+SaltworksDef" ? typeof(SaltworksDef) : null)
            .Select(d => $"{d.Source}: {d.Message}").ToList();

    const string Salzfeld = """
        <Defs>
          <Building key="salzfeld.saltworks" parent="oxenBreeding" Name="Salzfeld">
            <Production WorkingRadius="7">
              <Product Good="saltBav"/>
              <Behaviour use="salzfeld.saltWork" fetchTicks="30" workTicks="3500"/>
            </Production>
            <Construction>
              <Cost><Add Good="plank" Amount="2"/><Add Good="saltBav" Amount="1"/></Cost>
            </Construction>
            <Placement>
              <Rules><Rule use="placement.nearWater" distance="6"/></Rules>
            </Placement>
          </Building>
          <Update kind="tribe" key="bavarian">
            <Buildings><Add>salzfeld.saltworks</Add></Buildings>
          </Update>
        </Defs>
        """;

    [Fact]
    public void AnEntryWithAParentIsADeepCopyWithWhatItStates()
    {
        var r = Base();
        Assert.Empty(Apply(r, DataSubStage.Definitions, Salzfeld));
        var entry = r.Get(BaseKinds.Building, "salzfeld.saltworks");
        Assert.Equal("salzfeld", entry.Owner);
        Assert.Null(entry.OriginalId);
        var s = entry.As<BuildingDef>();
        var ox = r.Get<BuildingDef>(BaseKinds.Building, "oxenBreeding");
        // stated
        Assert.Equal("Salzfeld", s.Name);
        Assert.Equal(7, s.Production.WorkingRadius);
        Assert.Equal("saltBav", s.Production.Product.Good!.Key);
        // the record keeps what the element leaves out
        Assert.Equal(1, s.Production.Product.Amount);
        // the merging append of the original's cost lists
        Assert.Equal(new[] { ("plank", 5), ("saltBav", 1) }, s.Construction.Cost.Select(c => (c.Good!.Key!, c.Amount)));
        var rule = Assert.Single(s.Placement.Rules);
        Assert.Equal("placement.nearWater", rule.Use);
        Assert.Equal(6, rule.Int("distance", 0));
        Assert.Equal("salzfeld.saltWork", s.Production.Behaviour.Use);
        Assert.Equal((30, 3500), (s.Production.Behaviour.Int("fetchTicks", 0), s.Production.Behaviour.Int("workTicks", 0)));
        Assert.Equal("salzfeld.saltWork", WorkBehaviourNames.Of(s));
        // copied from the parent
        Assert.Equal((6, "Bavarian_Donkeybreeding"), (s.Size, s.GfxName));
        Assert.Equal(3, s.Construction.DoorOffsetDirection[Ref<TribeDef>.ByKey("bavarian")]);
        // a deep copy: the parent is as it was
        Assert.NotSame(ox.Production, s.Production);
        Assert.NotSame(ox.Construction.Cost, s.Construction.Cost);
        Assert.Equal(("Oxen Breeding", 5, "cow"), (ox.Name, ox.Production.WorkingRadius, ox.Production.Product.Good!.Key));
        Assert.Equal(new[] { 3 }, ox.Construction.Cost.Select(c => c.Amount));
        Assert.Empty(ox.Placement.Rules);
        Assert.Equal("", ox.Production.Behaviour.Use);
        Assert.NotSame(ox.Production.Behaviour, s.Production.Behaviour);
        // the updates wait for their sub-stage
        Assert.Single(r.Get<TribeDef>(BaseKinds.Tribe, "bavarian").Buildings);
    }

    /// <summary>
    /// The final fixes (<c>&lt;FinalFixes&gt;</c>, mods.md §14.1): their updates wait for the third sub-stage and then see what
    /// every update did; anything but an update in them is an error with its line.
    /// </summary>
    [Fact]
    public void AFinalFixRunsInTheThirdSubStageAfterTheUpdates()
    {
        const string fixes = """
            <Defs>
              <Update kind="building" key="oxenBreeding" Name="Updated"/>
              <FinalFixes>
                <Update kind="building" key="oxenBreeding" Size="9"/>
                <Update kind="tribe" key="bavarian"><Buildings><Remove>oxenBreeding</Remove></Buildings></Update>
              </FinalFixes>
            </Defs>
            """;
        var r = Base();
        Assert.Empty(Apply(r, DataSubStage.Definitions, fixes));
        Assert.Empty(Apply(r, DataSubStage.Updates, fixes));
        var ox = r.Get<BuildingDef>(BaseKinds.Building, "oxenBreeding");
        Assert.Equal(("Updated", 6), (ox.Name, ox.Size));
        Assert.Empty(Apply(r, DataSubStage.FinalFixes, fixes));
        Assert.Equal(("Updated", 9), (ox.Name, ox.Size));
        r.Freeze();
        Assert.Empty(r.Get<TribeDef>(BaseKinds.Tribe, "bavarian").Buildings);

        var wrong = Apply(Base(), DataSubStage.FinalFixes, "<Defs>\n  <FinalFixes>\n    <Building key=\"late\"/>\n  </FinalFixes>\n</Defs>");
        Assert.Equal("defs/test.xml:3: Building: <FinalFixes> holds <Update> elements only: an entry is defined in the definitions", Assert.Single(wrong));
    }

    [Fact]
    public void AnUpdateAddsToATribesBuildingsAndTheFreezeResolvesIt()
    {
        var r = Base();
        Assert.Empty(Apply(r, DataSubStage.Definitions, Salzfeld));
        Assert.Empty(Apply(r, DataSubStage.Updates, Salzfeld));
        r.Freeze();
        var tribe = r.Get<TribeDef>(BaseKinds.Tribe, "bavarian");
        Assert.Equal(new[] { "oxenBreeding", "salzfeld.saltworks" }, tribe.Buildings.Select(b => b.Entry!.Key));
        // the freeze gave the mod's entry the id of its key
        Assert.Equal(Registry.IdFromKey("salzfeld.saltworks"), r.Get(BaseKinds.Building, "salzfeld.saltworks").Id);
    }

    [Fact]
    public void AnUpdateRemovesByKeyAnItemMadeByOriginalIdAndSetsMapsAndMembers()
    {
        var r = Base();
        Assert.Empty(Apply(r, DataSubStage.Updates, """
            <Defs>
              <Update kind="tribe" key="bavarian" Name="Bayern">
                <Buildings><Remove>oxenBreeding</Remove></Buildings>
              </Update>
              <Update kind="building" key="oxenBreeding">
                <Construction>
                  <Cost><Remove Good="plank"/></Cost>
                  <DoorOffsetDirection><Add key="bavarian">1</Add></DoorOffsetDirection>
                  <IdlePositions><Item key="bavarian"><Item X="1.5" Y="-2"/><Item X="0" Y="1"/></Item></IdlePositions>
                </Construction>
              </Update>
            </Defs>
            """));
        var tribe = r.Get<TribeDef>(BaseKinds.Tribe, "bavarian");
        Assert.Equal("Bayern", tribe.Name);
        Assert.Empty(tribe.Buildings);
        var ox = r.Get<BuildingDef>(BaseKinds.Building, "oxenBreeding");
        Assert.Empty(ox.Construction.Cost);
        Assert.Equal(1, ox.Construction.DoorOffsetDirection[Ref<TribeDef>.ByKey("bavarian")]);
        Assert.Equal(new[] { new Position(1.5f, -2), new Position(0, 1) }, ox.Construction.IdlePositions[Ref<TribeDef>.ByKey("bavarian")]);
    }

    [Fact]
    public void ListItemsReplaceTheListAndAModsSubclassKeepsItsOwnMembers()
    {
        var r = Base();
        Assert.Empty(Apply(r, DataSubStage.Definitions, """
            <Defs>
              <Building key="salzfeld.pan" parent="oxenBreeding" type="SaltworksDef" Evaporation="12">
                <Construction><Cost><Item Good="saltBav" Amount="4"/></Cost></Construction>
              </Building>
              <Building key="salzfeld.plain" type="SaltworksDef">
                <Production ProducedSettler="good:cow" WorkingMode="AnimalBreeding" ProductionTime="2.5"/>
              </Building>
            </Defs>
            """));
        var pan = Assert.IsType<SaltworksDef>(r.Get(BaseKinds.Building, "salzfeld.pan").Definition);
        Assert.Equal((12, 6), (pan.Evaporation, pan.Size));
        Assert.Equal(new[] { ("saltBav", 4) }, pan.Construction.Cost.Select(c => (c.Good!.Key!, c.Amount)));
        var plain = Assert.IsType<SaltworksDef>(r.Get(BaseKinds.Building, "salzfeld.plain").Definition);
        Assert.Equal((1, "cow", BuildingWorkingMode.AnimalBreeding, 2.5f),
            (plain.Size, plain.Production.ProducedSettler!.Key, plain.Production.WorkingMode, plain.Production.ProductionTime));
        Assert.Equal(new[] { BaseKinds.Good }, plain.Production.ProducedSettler.Kinds);
    }

    [Fact]
    public void ASlotUsesChildElementsAreItsChildrenInOrderWithWhereTheyStand()
    {
        var r = Base();
        Assert.Empty(Apply(r, DataSubStage.Definitions, """
            <Defs>
              <Building key="salzfeld.saltworks" parent="oxenBreeding">
                <Production>
                  <Behaviour use="work.steps">
                    <Find shore="radius"/>
                    <Act kind="work" ticks="3500"><Note text="nested"/></Act>
                    <Otherwise/>
                  </Behaviour>
                </Production>
              </Building>
              <Building key="salzfeld.copy" parent="salzfeld.saltworks"/>
            </Defs>
            """, "defs/steps.xml"));
        var b = r.Get<BuildingDef>(BaseKinds.Building, "salzfeld.saltworks").Production.Behaviour;
        Assert.Equal(("work.steps", "defs/steps.xml:4"), (b.Use, b.Source));
        Assert.Empty(b.Parameters);
        Assert.Equal(new[] { "<Find shore=\"radius\"/>", "<Act kind=\"work\" ticks=\"3500\"/>", "<Otherwise/>" }, b.Children.Select(c => c.ToElement()));
        Assert.Equal(new[] { "defs/steps.xml:5", "defs/steps.xml:6", "defs/steps.xml:7" }, b.Children.Select(c => c.Source));
        Assert.Equal("radius", b.Children[0].Get("shore"));
        var nested = Assert.Single(b.Children[1].Children);
        Assert.Equal(("Note", "nested"), (nested.Use, nested.Get("text")));
        // a parent's use is copied deeply, children and all (without where it was written)
        var copy = r.Get<BuildingDef>(BaseKinds.Building, "salzfeld.copy").Production.Behaviour;
        Assert.NotSame(b, copy);
        Assert.Equal(b.Children.Select(c => c.ToElement()), copy.Children.Select(c => c.ToElement()));
        Assert.NotSame(b.Children[1], copy.Children[1]);
        Assert.Single(copy.Children[1].Children);
        Assert.Null(copy.Source);
        // text is no part of a use
        Assert.Contains(Apply(Base(), DataSubStage.Definitions, """
            <Defs><Building key="x" parent="oxenBreeding"><Production><Behaviour use="work.steps">text</Behaviour></Production></Building></Defs>
            """), e => e.StartsWith("defs/test.xml:1: ") && e.Contains("no text"));
    }

    [Fact]
    public void ErrorsNameTheFileLineEntryAndMember()
    {
        var r = Base();
        var errors = Apply(r, DataSubStage.Definitions, """
            <Defs>
              <Building key="a" parent="later"/>
              <Building key="later"/>
              <Bulding key="x"/>
              <Building key="b"><Sise>3</Sise></Building>
              <Building key="c" Size="big"/>
              <Building key="d"><Production Worker="nosuchgood"/></Building>
              <Building key="e"><Placement><Rules><Rule distance="1"/></Rules></Placement></Building>
              <Building key="oxenBreeding"/>
              <Building key="f"><Construction><Cost><Item Good="plank" Amount="1"/><Add Good="plank" Amount="1"/></Cost></Construction></Building>
              <Building parent="oxenBreeding"/>
            </Defs>
            """, "defs/bad.xml");
        void Has(int line, params string[] parts) =>
            Assert.Contains(errors, e => e.StartsWith($"defs/bad.xml:{line}: ") && parts.All(e.Contains));
        Has(2, "building 'a'", "unknown parent building 'later'");
        Has(4, "unknown registry kind 'Bulding'");
        Has(5, "building 'b'", "Sise", "no such member of BuildingDef");
        Has(6, "building 'c'", "Size", "\"big\" is not a valid int");
        Has(7, "building 'd'", "Production.Worker", "unknown GoodDef 'nosuchgood'");
        Has(8, "building 'e'", "Placement.Rules[0]", "use attribute");
        Has(9, "building 'oxenBreeding'", "already defined by core.game");
        Has(10, "building 'f'", "Construction.Cost", "items and <Add>/<Remove>");
        Has(11, "an entry needs a key");
        Assert.Equal(9, errors.Count);

        var updates = Apply(r, DataSubStage.Updates, """
            <Defs>
              <Update kind="tribe" key="vikings"/>
              <Update kind="tribe" key="bavarian">
                <Buildings><Remove>nothere</Remove></Buildings>
              </Update>
              <Update kind="nokind" key="x"/>
            </Defs>
            """, "defs/upd.xml");
        Assert.Contains(updates, e => e.StartsWith("defs/upd.xml:2: ") && e.Contains("unknown tribe 'vikings'"));
        Assert.Contains(updates, e => e.StartsWith("defs/upd.xml:4: ") && e.Contains("tribe 'bavarian'") && e.Contains("Buildings") && e.Contains("matches no item"));
        Assert.Contains(updates, e => e.StartsWith("defs/upd.xml:6: ") && e.Contains("unknown registry kind 'nokind'"));
        Assert.Contains(Apply(r, DataSubStage.Definitions, "<Defs><Building"), e => e.StartsWith("defs/test.xml:1: not well-formed XML"));
        Assert.Contains(Apply(r, DataSubStage.Definitions, "<Things/>"), e => e.Contains("the root element must be <Defs>"));
    }
}
