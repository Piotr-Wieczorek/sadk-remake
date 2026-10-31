using System.Text;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Tests.Renderer;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Panel sections written as data (mods.md §14.4, <see cref="ComponentSectionDef"/>): core.game's woodcutter given a plain
/// counter, whose state describes nothing, and the counter of BuildingComponentTests, whose state describes its own rows. The
/// XML sections bind their rows to the states' properties and the uses' parameters, show and hide rows by a binding, and take
/// the place of the rows the counter's state describes; the load refuses sections that name no component type, unknown row
/// kinds and parameters, missing parameters, unclosed bindings, an action that is no number and a good that is none.
/// </summary>
public sealed class ComponentSectionTests
{
    const string Sections = """
        <Defs>
          <ComponentSection key="test.plainCounter" Title="{Count} of {limit}">
            <Rows>
              <Text text="!PLAIN"/>
              <Bar label="!COUNT" value="{Count}" max="{limit}"/>
              <Good good="weissbeer" count="{Count}"/>
              <Button text="!RESET" action="1" if="{Full}"/>
              <Text text="!COUNTING {Count}, {Missing}" unless="{Full}"/>
            </Rows>
          </ComponentSection>
          <ComponentSection key="test.counter" Title="!XML_COUNTER">
            <Rows><Text text="{Count} by {Step}"/></Rows>
          </ComponentSection>
        </Defs>
        """;

    const string Components = """
        <Defs>
          <Update kind="building" key="woodCutter">
            <Components>
              <Component use="test.plainCounter" limit="4"/>
              <Component use="test.counter" step="2"/>
            </Components>
          </Update>
        </Defs>
        """;

    static readonly Lazy<Sadk.Engine.Registry.Registry?> Shared = new(() => MatchKit.RegistryWith(r =>
    {
        Assert.Empty(XmlDefinitions.Apply(r, "comptest", DataSubStage.Definitions, new[] { ("defs/sections.xml", Encoding.UTF8.GetBytes(Sections)) }));
        Assert.Empty(XmlDefinitions.Apply(r, "comptest", DataSubStage.Updates, new[] { ("defs/comptest.xml", Encoding.UTF8.GetBytes(Components)) }));
    }));

    static SimulationCatalog Catalog => MatchKit.Catalog(SimulationSource.Of("comptest", typeof(CounterType), typeof(PlainCounterType)));

    [Fact]
    public void AWrittenSectionBindsItsRowsShowsThemByABindingAndTakesThePlaceOfTheDescribedOne()
    {
        if (Shared.Value is not { } registry) return;
        var problems = new Diagnostics();
        ComponentTypes.Check(Catalog, registry, problems);
        Assert.False(problems.HasErrors, string.Join("\n", problems.Errors));

        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var world = new World(Catalog, MatchKit.WithoutComputers(map), new WorldInputs(registry, map.Map));
        var cutter = registry.Get(BaseKinds.Building, "woodCutter");
        Assert.True(world.Execute(new PlaceBuilding(cutter.OriginalId!.Value, 51, 60), 0).Accepted);
        var village = world.System<VillageSystem>();
        var building = village.BuildingAt(new MapPos(51, 60))!;
        village.CompleteFromScript(building);
        var host = MatchKit.Host(world);
        host.Step(3);

        var view = ((IWorldView)world).View<IComponentView>()!;
        var beer = registry.Get(BaseKinds.Good, "weissbeer");
        var sections = view.SectionsOf(building.Id);
        Assert.Equal(new[] { PlainCounterType.Name, CounterType.Name }, sections.Select(s => s.Component));
        // the plain counter: bound to its state's count, its use's limit; a binding that names nothing stays as written
        Assert.Equal("3 of 4", sections[0].Title);
        Assert.Equal(new ComponentRow[]
        {
            new ComponentText("!PLAIN"), new ComponentBar("!COUNT", 3, 4), new ComponentGood(beer, 3), new ComponentText("!COUNTING 3, {Missing}"),
        }, sections[0].Rows);
        // the counter's own rows are replaced by the written ones
        Assert.Equal("!XML_COUNTER", sections[1].Title);
        Assert.Equal(new ComponentRow[] { new ComponentText("6 by 2") }, sections[1].Rows);

        // full: the button shows, the counting line goes; the button's command reaches the type
        host.Step(1);
        sections = view.SectionsOf(building.Id);
        Assert.Equal(new ComponentRow[] { new ComponentText("!PLAIN"), new ComponentBar("!COUNT", 4, 4), new ComponentGood(beer, 4), new ComponentButton("!RESET", 1) },
            sections[0].Rows);
        Assert.True(world.Execute(new ComponentAction(building.Id.Value, PlainCounterType.Name, 1), 0).Accepted);
        Assert.Equal(0, building.Component<PlainCounterState>(PlainCounterType.Name)!.Count);
    }

    [Fact]
    public void TheLoadRefusesBadSections()
    {
        static IReadOnlyList<string> Problems(string key, params SlotUse[] rows)
        {
            var r = new Sadk.Engine.Registry.Registry();
            BaseKinds.Register(r, "engine");
            r.Define(BaseKinds.Good, "flour", new GoodDef(), "comptest");
            var section = new ComponentSectionDef { Title = "!T" };
            foreach (var row in rows) section.Rows.Add(row);
            r.Define(ComponentSections.Kind, key, section, "comptest");
            var problems = new Diagnostics();
            ComponentTypes.Check(Catalog, r, problems);
            return problems.Texts().ToList();
        }

        Assert.Empty(Problems(PlainCounterType.Name, new SlotUse("Text", ("text", "{Count}")), new SlotUse("Good", ("good", "flour"), ("count", "1")),
            new SlotUse("Good", ("good", "{Good}"), ("count", "1")), new SlotUse("Button", ("text", "!B"), ("action", "2"), ("if", "{Full}"))));
        Assert.Contains("names no component type 'test.nope'", Assert.Single(Problems("test.nope")));
        Assert.Contains("no row kind 'Gauge'", Assert.Single(Problems(PlainCounterType.Name, new SlotUse("Gauge"))));
        Assert.Contains("needs max", Assert.Single(Problems(PlainCounterType.Name, new SlotUse("Bar", ("value", "1")))));
        Assert.Contains("no parameter colour", Assert.Single(Problems(PlainCounterType.Name, new SlotUse("Text", ("text", "x"), ("colour", "red")))));
        Assert.Contains("unclosed binding", Assert.Single(Problems(PlainCounterType.Name, new SlotUse("Text", ("text", "{Count")))));
        Assert.Contains("unclosed binding", Assert.Single(Problems(PlainCounterType.Name, new SlotUse("Text", ("text", "{}")))));
        Assert.Contains("is not a number", Assert.Single(Problems(PlainCounterType.Name, new SlotUse("Button", ("text", "!B"), ("action", "{Count}")))));
        Assert.Contains("names no good", Assert.Single(Problems(PlainCounterType.Name, new SlotUse("Good", ("good", "salt"), ("count", "1")))));
    }

    [Fact]
    public void SectionsStayOutOfTheRegistryChecksum()
    {
        static string Sum(bool section)
        {
            var r = new Sadk.Engine.Registry.Registry();
            BaseKinds.Register(r, "engine");
            if (section) r.Define(ComponentSections.Kind, PlainCounterType.Name, new ComponentSectionDef { Title = "!T" }, "comptest");
            r.Freeze();
            return r.Checksum;
        }
        Assert.Equal(Sum(false), Sum(true));
    }
}
