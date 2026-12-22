using System.Xml.Linq;
using Core.Game;
using Core.Game.Rendering.Selection;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;
using Sadk.Tests.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The components on screen (docs/remake/mod-api.md §5.6): the panel of a holder's components (<see cref="ComponentPanelModel"/>,
/// the player's in the top bar's panel, the world's beside the quest log) asks for the sections only while it is open, one
/// standing question for as long as it shows the same holder; closed, it asks once whether there is anything to show after
/// the world's build and after each change of the holder's components, and nothing else, however many frames pass. Empty,
/// filled and emptied again, opened and closed, another player shown, a loaded match. The row kinds by their record types
/// (<see cref="ComponentRows"/>): the base four, a mod's row of its own, a row without a kind; and the info box's sections
/// of an entity of any kind with their holder.
/// </summary>
public sealed class ComponentPanelTests
{
    // core.game's village offers the component view the questions read
    static World Small() => new(SimKit.Catalog(SimKit.CoreGame, SimulationSource.Of("test", typeof(DescribedType), typeof(CounterType))),
        new MatchSetup { Players = new[] { 0, 1 } });

    static void Frames(ComponentPanelModel model, World world, int frames)
    {
        for (int i = 0; i < frames; i++) model.Update(null, world);
    }

    static void Note(ComponentPanelModel model, World world)
    {
        foreach (var e in world.TakeEvents()) model.Note(e);
    }

    [Fact]
    public void AClosedPanelAsksOnceAfterTheBuildAndAfterEachChangeOfItsHoldersComponentsAndNothingElse()
    {
        var world = Small();
        var model = new ComponentPanelModel(ComponentHolder.Player(0));
        Note(model, world);
        int described = DescribedState.Described;
        // empty: the one question after the build, nothing more over many frames
        Frames(model, world, 50);
        Assert.Equal(1, model.Questions);
        Assert.False(model.HasSections);
        Assert.Empty(model.Sections);
        // filled: the attach makes one question, which describes the component once
        world.Components.Attach(ComponentHolder.Player(0), DescribedType.Name);
        Note(model, world);
        Frames(model, world, 50);
        Assert.Equal(2, model.Questions);
        Assert.True(model.HasSections);
        Assert.Empty(model.Sections);
        Assert.Equal(described + 1, DescribedState.Described);
        // another holder's change asks nothing
        world.Components.Attach(ComponentHolder.Player(1), DescribedType.Name);
        Note(model, world);
        Frames(model, world, 20);
        Assert.Equal(2, model.Questions);
        Assert.Equal(described + 1, DescribedState.Described);
        // emptied again
        world.Components.Detach(ComponentHolder.Player(0), DescribedType.Name);
        Note(model, world);
        Frames(model, world, 20);
        Assert.Equal(3, model.Questions);
        Assert.False(model.HasSections);
        Assert.Equal(described + 1, DescribedState.Described);
    }

    [Fact]
    public void AnOpenPanelWatchesOneQuestionForItsHolderAndShowsItsSectionsEveryFrameUntilItCloses()
    {
        var world = Small();
        var model = new ComponentPanelModel(ComponentHolder.Player(0));
        Note(model, world);
        world.Components.Attach(ComponentHolder.Player(0), CounterType.Name);
        Note(model, world);
        Frames(model, world, 3);
        Assert.True(model.HasSections);
        int asked = model.Questions;
        model.Open();
        Assert.False(model.Answered);
        Frames(model, world, 10);
        Assert.True(model.Answered);
        // one standing question for the holder, however many frames
        Assert.Equal(asked + 1, model.Questions);
        var section = Assert.Single(model.Sections);
        Assert.Equal(CounterType.Name, section.Component);
        Assert.Equal("!COUNTER", section.Title);
        Assert.Equal(new[] { typeof(ComponentText), typeof(ComponentBar), typeof(ComponentButton) }, section.Rows.Select(r => r.GetType()));
        // the frame's state: the counter ticks, the next answer shows it
        var state = (CounterState)world.Components.Of(ComponentHolder.Player(0))!.Get(CounterType.Name)!.State;
        state.Count = 42;
        Frames(model, world, 1);
        Assert.Equal(42, ((ComponentBar)model.Sections[0].Rows[1]).Value);
        // removed while open: the next answer has no section
        world.Components.Detach(ComponentHolder.Player(0), CounterType.Name);
        Note(model, world);
        Frames(model, world, 1);
        Assert.Empty(model.Sections);
        Assert.False(model.HasSections);
        // closed: nothing shown, and the presence question the change made due is the only one
        model.Close();
        Assert.Empty(model.Sections);
        Assert.False(model.Answered);
        int open = model.Questions;
        Frames(model, world, 30);
        Assert.Equal(open + 1, model.Questions);
    }

    [Fact]
    public void AnotherPlayerShownIsAskedAnewAndTheWorldsPanelReadsTheWorld()
    {
        var world = Small();
        world.Components.Attach(ComponentHolder.Player(1), CounterType.Name);
        world.Components.Attach(ComponentHolder.World, DescribedType.Name);
        var model = new ComponentPanelModel(ComponentHolder.Player(0));
        Note(model, world);
        Frames(model, world, 5);
        Assert.False(model.HasSections);
        model.Open();
        Frames(model, world, 5);
        Assert.Empty(model.Sections);
        int asked = model.Questions;
        // the shown player changes: its sections from the next frame on, under a question of its own
        model.Show(ComponentHolder.Player(1));
        Assert.Equal(ComponentHolder.Player(1), model.Holder);
        Assert.False(model.Answered);
        Frames(model, world, 5);
        Assert.Equal(asked + 1, model.Questions);
        Assert.Equal(CounterType.Name, Assert.Single(model.Sections).Component);
        Assert.True(model.HasSections);
        // the same holder again changes nothing
        model.Show(ComponentHolder.Player(1));
        Assert.True(model.Answered);

        var worldPanel = new ComponentPanelModel(ComponentHolder.World);
        worldPanel.Open();
        Frames(worldPanel, world, 2);
        Assert.Equal(DescribedType.Name, Assert.Single(worldPanel.Sections).Component);
        Assert.Equal("!DESCRIBED_ROW", ((ComponentText)worldPanel.Sections[0].Rows[0]).Text);
    }

    [Fact]
    public void ALoadedMatchIsAskedAgainAndShowsTheComponentsItsSaveKept()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog(SimulationSource.Of("comptest", typeof(CounterType)));
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        var model = new ComponentPanelModel(ComponentHolder.Player(0));
        Note(model, world);
        Frames(model, world, 2);
        Assert.False(model.HasSections);
        ((CounterState)world.Components.Attach(ComponentHolder.Player(0), CounterType.Name).State).Count = 17;
        var host = MatchKit.Host(world);
        host.Step(3);
        var save = host.Save();
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(save, MatchKit.Registry));
        // the load restores the component without an attach: the world's build makes the panel ask again
        var events = loaded.TakeEvents();
        Assert.DoesNotContain(events, e => e is ComponentAttached);
        Assert.Contains(events, e => e is WorldBuildEnd);
        int asked = model.Questions;
        foreach (var e in events) model.Note(e);
        Frames(model, loaded, 3);
        Assert.Equal(asked + 1, model.Questions);
        Assert.True(model.HasSections);
        model.Open();
        Frames(model, loaded, 1);
        Assert.Equal(20, ((ComponentBar)Assert.Single(model.Sections).Rows[1]).Value);
    }

    sealed record ComponentStars(int Count) : ComponentRow;

    sealed record ComponentBigStars(int Count) : ComponentRow;

    sealed class StarsRow(float height) : ComponentRowKind(typeof(ComponentStars))
    {
        public override float Height(UiElement slot, ComponentRow row) => height;

        public override Action<ComponentRow> Build(ComponentRowPlace place, ComponentRow row) => _ => { };
    }

    [Fact]
    public void TheRowKindsDrawTheirRecordTypesAndAModsKindIsFoundForItsOwnRow()
    {
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        ComponentRows.Register(scope.For("core.game"));
        var kinds = scope.Get(ComponentRows.Registry);
        Assert.Equal(new[] { "core.game.text core.game 100", "core.game.bar core.game 200", "core.game.good core.game 300", "core.game.button core.game 400" },
            kinds.Dump());
        Assert.Equal(typeof(ComponentText), ComponentRows.KindOf(kinds.Entries, typeof(ComponentText))!.Row);
        Assert.Equal(typeof(ComponentButton), ComponentRows.KindOf(kinds.Entries, typeof(ComponentButton))!.Row);
        Assert.Null(ComponentRows.KindOf(kinds.Entries, typeof(ComponentStars)));

        var templates = new UiTemplates(XDocument.Parse("""
            <templates><componentSection top="4" bottom="6" titleHeight="20" rowHeight="22" goodHeight="30" buttonHeight="26"/></templates>
            """));
        var slot = templates.Element(XElement.Parse("""<ComponentSections template="componentSection"/>"""));
        var sections = new[]
        {
            new ComponentSection("a", "!A", new ComponentRow[] { new ComponentText("x"), new ComponentGood(default!, 3), new ComponentStars(2) }),
            new ComponentSection("b", "", new ComponentRow[] { new ComponentButton("!B", 1), new ComponentBigStars(5) }),
        };
        // a row without a kind stands as an empty line of the row height
        Assert.Equal(4 + 6 + 20 + 22 + 30 + 22 + 26 + 22, ComponentSectionsView.Height(slot, sections, kinds.Entries));
        // a mod's kind for its own row, by the record type; the latest registration of a type wins
        var stars = scope.Register(ComponentRows.Registry, "mymod.stars", new StarsRow(40), "mymod");
        Assert.Equal(4 + 6 + 20 + 22 + 30 + 40 + 26 + 22, ComponentSectionsView.Height(slot, sections, kinds.Entries));
        var taller = scope.Register(ComponentRows.Registry, "mymod.stars2", new StarsRow(50), "mymod");
        Assert.Equal(4 + 6 + 20 + 22 + 30 + 50 + 26 + 22, ComponentSectionsView.Height(slot, sections, kinds.Entries));
        taller.Dispose();
        stars.Dispose();
        Assert.Null(ComponentRows.KindOf(kinds.Entries, typeof(ComponentStars)));
        // the same shape twice is one shape; another row type is another
        Assert.Equal(ComponentSectionsView.Shape(sections), ComponentSectionsView.Shape(sections.ToArray()));
        Assert.NotEqual(ComponentSectionsView.Shape(sections), ComponentSectionsView.Shape(sections.Take(1).ToArray()));
        Assert.Equal(0, ComponentSectionsView.Shape(Array.Empty<ComponentSection>()));
        scope.RemoveOwner("core.game");
    }

    [Fact]
    public void AnInfoBoxReadsTheSectionsOfAnEntityOfAnyKindWithItsHolder()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog(SimulationSource.Of("comptest", typeof(CounterType)));
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        world.TakeEvents();
        var flag = world.System<Core.Game.Net.StreetNetSystem>().Flags.OrderBy(f => f.Id.Value).First();
        var target = new SelectionTarget(GameSelection.Flag, flag.Id);
        var before = BaseSelection.Read<InfoBoxPart>(world, SelectionKind.Flag, target);
        Assert.Empty(before.Sections);
        Assert.Equal("flag", before.Holder.Kind);
        world.Components.Attach(flag.Id, CounterType.Name);
        var part = BaseSelection.Read<InfoBoxPart>(world, SelectionKind.Flag, target);
        Assert.Equal(ComponentHolder.Entity(new EntityKind("flag"), flag.Id), part.Holder);
        Assert.Equal(CounterType.Name, Assert.Single(part.Sections).Component);
        // the command a section's button sends names the holder
        Assert.Equal(new Core.Game.Village.ComponentAction(flag.Id.Value, CounterType.Name, 1, "flag"),
            Core.Game.Village.ComponentAction.Of(part.Holder, part.Sections[0].Component, 1));
    }
}
