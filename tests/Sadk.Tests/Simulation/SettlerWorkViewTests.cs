using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The work views are members every settler class answers (<see cref="Settler.WorkTarget"/>, <see cref="Settler.SiteTarget"/>,
/// <see cref="Settler.CarrierStreet"/>, <see cref="Settler.WorkAnimSpeed"/> and the members beside them; docs/remake/mod-api.md
/// §5.3): a mod's <see cref="NamedSettler"/> and a class derived from the base game's NPC answer what they override, through
/// <see cref="ISettlerWorkView"/> and in the render inputs the change stream announces, across a save, and a change written
/// without its mark is found by <see cref="World.CheckRenderInputMarks"/>.
/// </summary>
public sealed class SettlerWorkViewTests
{
    // one tick and its collection (the settlers' samples and render inputs, World.CollectMotion): the settler's announcements
    static List<SettlerRenderInputs> Announced(World world, EntityId settler)
    {
        world.BeginTick();
        world.UpdateSystems();
        world.CollectMotion(new List<MotionSample>());
        return Of(world.TakeEvents(), settler);
    }

    static List<SettlerRenderInputs> Of(IEnumerable<SimEvent> events, EntityId settler) =>
        events.OfType<SettlerRenderInputsChanged>().Where(e => e.Settler == settler).Select(e => e.Inputs).ToList();

    static World Open(Type settlerClass)
    {
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded), MatchKit.Catalog(SimulationSource.Of("test", settlerClass)));
        world.CheckRenderInputMarks = true;
        world.TakeEvents();
        return world;
    }

    [Fact]
    public void ANamedSettlerAnswersTheWorkViewsItOverrides()
    {
        if (!MatchKit.Available) return;
        var world = Open(typeof(SurveyorClass));
        var settlers = world.System<SettlerSystem>();
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Npc });
        var cell = HexGrid.Spiral(castle.Cell, 6).First(c => HexGrid.Distance(c, castle.Cell) >= 3);
        var surveyor = Assert.IsType<Surveyor>(settlers.CreateSettler(0, cell, good, false));
        var work = ((IWorldView)world).View<ISettlerWorkView>()!;
        Announced(world, surveyor.Id);
        Assert.Null(work.WorkTarget(surveyor.Id));
        Assert.Null(settlers.RenderInputsOf(surveyor).Work);

        var surveyed = new MapPos(cell.X + 2, cell.Y);
        var street = new EntityId(4711);
        surveyor.Survey(surveyed, street);
        var inputs = Assert.Single(Announced(world, surveyor.Id));
        var at = new FinePos(surveyed.X * 64, surveyed.Y * 64);
        var site = new FinePos((surveyed.X + 1) * 64, surveyed.Y * 64);
        Assert.Equal((at, site, street, 1.5f), (inputs.Work!.Value, inputs.Site!.Value, inputs.CarrierStreet, inputs.WorkAnimSpeed!.Value));
        Assert.Equal(EntityId.None, inputs.WorkDeposit);
        Assert.Equal(at, work.WorkTarget(surveyor.Id));
        Assert.Equal(site, work.SiteTarget(surveyor.Id));
        Assert.Equal(street, work.CarrierStreet(surveyor.Id));
        Assert.Equal(1.5f, work.WorkAnimSpeed(surveyor.Id));
        Assert.Equal(EntityId.None, work.WorkDeposit(surveyor.Id));
        Assert.Empty(Announced(world, surveyor.Id));                     // unchanged: nothing announced

        // a loaded save's settler answers the same, and its world's build announces it
        var again = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(world.Save(world.CurrentClock), world.Registry!));
        var loadedSurveyor = Assert.IsType<Surveyor>(again.System<SettlerSystem>().ById(surveyor.Id));
        Assert.Equal(surveyed, loadedSurveyor.Surveyed);
        Assert.Equal(at, ((IWorldView)again).View<ISettlerWorkView>()!.WorkTarget(surveyor.Id));
        Assert.Contains(Of(again.TakeEvents(), surveyor.Id), i => i.Work == at && i.Site == site && i.CarrierStreet == street);

        // written without its mark: the check compares every settler and throws
        surveyor.Unmarked = true;
        surveyor.Survey(cell, EntityId.None);
        var thrown = Assert.Throws<InvalidOperationException>(() => Announced(world, surveyor.Id));
        Assert.Contains("unmarked", thrown.Message);
    }

    [Fact]
    public void AClassDerivedFromTheBaseGamesNpcAnswersWhatItOverrides()
    {
        if (!MatchKit.Available) return;
        var world = Open(typeof(PointingNpcClass));
        var settlers = world.System<SettlerSystem>();
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Npc });
        var cell = HexGrid.Spiral(castle.Cell, 6).First(c => HexGrid.Distance(c, castle.Cell) >= 3);
        var npc = Assert.IsType<PointingNpc>(settlers.CreateSettler(0, cell, good, false));
        var work = ((IWorldView)world).View<ISettlerWorkView>()!;
        Announced(world, npc.Id);
        var pointed = new MapPos(cell.X, cell.Y + 2);
        npc.Point(pointed);
        var inputs = Assert.Single(Announced(world, npc.Id));
        var site = new FinePos(pointed.X * 64, pointed.Y * 64);
        Assert.Equal(site, inputs.Site);
        Assert.Equal(site, work.SiteTarget(npc.Id));
        // what it does not override is the NPC's: none
        Assert.Null(inputs.Work);
        Assert.Null(work.WorkTarget(npc.Id));
        Assert.Equal(EntityId.None, work.CarrierStreet(npc.Id));
        Assert.Null(work.WorkAnimSpeed(npc.Id));
        Assert.False(inputs.PresentInBuilding);
        Assert.Null(inputs.Opponent);
    }
}
