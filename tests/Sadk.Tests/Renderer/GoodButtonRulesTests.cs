using Core.Game.Rendering.Selection;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// What a good button's click focuses (<c>nMenu_FocusCameraOnUnique</c> S 00648de0): a package lying on a flag at the flag's
/// cell, in a hand at the carrier's cell, in a ship's cargo at the ship's cell; a settler at its cell or, aboard a ship, at the
/// ship's; nothing for no unique or an unknown one.
/// </summary>
public sealed class GoodButtonRulesTests
{
    sealed record Entity(EntityId Id, MapPos Cell) : IEntityView
    {
        public EntityKind Kind => default;
        public RegistryEntry? Type => null;
        public int Owner => 0;
        public FinePos FinePos => default;
    }

    sealed record Pkg(EntityId Id, MapPos Cell, bool PlacedOnFlag, EntityId Flag, EntityId Carrier, EntityId CargoShip) : IPackageView, IPackageCargoView
    {
        public EntityKind Kind => default;
        public RegistryEntry? Type => null;
        public int Owner => 0;
        public FinePos FinePos => default;
        public RegistryEntry Good => null!;
        public EntityId TargetBuilding => EntityId.None;
    }

    sealed record Settler(EntityId Id, MapPos Cell, bool AboardShip, EntityId Ship) : ISettlerView
    {
        public EntityKind Kind => default;
        public RegistryEntry? Type => null;
        public int Owner => 0;
        public FinePos FinePos => default;
        public RegistryEntry? Profession => null;
        public SettlerType SettlerType => default;
        public int State => 0;
        public EntityId Workplace => EntityId.None;
        public MapPos LookAt => MapPos.None;
        public RegistryEntry? CarriedGood => null;
        public MotionSample Motion => default;
        public int ActionKind => 0;
        public float ActionRemaining => 0;
        public float ActionTotal => 0;
    }

    sealed class Ship : IShipView
    {
        public EntityId Id { get; init; }
        public MapPos Cell { get; init; }
        public EntityKind Kind => default;
        public RegistryEntry? Type => null;
        public int Owner => 0;
        public FinePos FinePos => default;
        public int State => 0;
        public bool Finished => true;
        public float RemainingFrame => 0;
        public float RemainingMain => 0;
        public MapPos BuildCell => MapPos.None;
        public bool CargoEmpty => true;
        public int ShipNumber => 0;
        public int Condition => 0;
        public EntityId Route => EntityId.None;
        public EntityId Shipyard => EntityId.None;
        public bool LyingStill => false;
        public bool ExpeditionActive => false;
        public int ExpeditionState => 0;
        public bool MilitaryActive => false;
        public IReadOnlyList<EntityId> Packages => Array.Empty<EntityId>();
        public IReadOnlyList<EntityId> CargoSettlers => Array.Empty<EntityId>();
        public IReadOnlyList<EntityId> MilitarySoldiers => Array.Empty<EntityId>();
        public IReadOnlyList<EntityId> ExpeditionUnits => Array.Empty<EntityId>();
        public IReadOnlyList<RegistryEntry> ExpeditionOrders => Array.Empty<RegistryEntry>();
    }

    sealed class FakeWorld : IWorldView
    {
        public Dictionary<EntityId, object> Entities { get; } = new();
        public int Tick => 0;
        public ISessionView Session => null!;
        public RuleSet Rules => null!;
        public MatchSettings MatchSettings => null!;
        public IMapView? Map => null;
        public TView? View<TView>() where TView : class => null;
        public bool TryGet<TView>(EntityId id, out TView view) where TView : class
        {
            if (Entities.TryGetValue(id, out var e) && e is TView v) { view = v; return true; }
            view = null!;
            return false;
        }
        public void Query(EntityKind kind, GridRect cells, List<EntityId> into) { }
        public MatchSetup Setup => null!;
        public Sadk.Engine.Registry.Registry? Registry => null;
        public T? Config<T>(string key) where T : Sadk.Engine.Registry.Def => null;
    }

    static EntityId Id(long v) => new(v);

    static FakeWorld World()
    {
        var w = new FakeWorld();
        w.Entities[Id(0)] = new Entity(Id(0), new MapPos(1, 1)); // a flag, id 0: a valid unique
        w.Entities[Id(1)] = new Ship { Id = Id(1), Cell = new MapPos(30, 31) };
        w.Entities[Id(2)] = new Settler(Id(2), new MapPos(5, 6), false, EntityId.None);
        w.Entities[Id(3)] = new Settler(Id(3), new MapPos(7, 8), true, Id(1));
        w.Entities[Id(4)] = new Settler(Id(4), new MapPos(9, 9), false, Id(1)); // rides a ship, not aboard yet: its own cell
        w.Entities[Id(10)] = new Pkg(Id(10), new MapPos(99, 99), true, Id(0), EntityId.None, EntityId.None);
        w.Entities[Id(11)] = new Pkg(Id(11), new MapPos(99, 99), false, EntityId.None, Id(2), EntityId.None);
        w.Entities[Id(12)] = new Pkg(Id(12), new MapPos(99, 99), false, EntityId.None, EntityId.None, Id(1));
        w.Entities[Id(13)] = new Pkg(Id(13), new MapPos(99, 99), false, EntityId.None, EntityId.None, EntityId.None);
        return w;
    }

    [Theory]
    [InlineData(10, 1, 1)]   // on a flag: the flag's cell (not the package's own snapshot)
    [InlineData(11, 5, 6)]   // in a carrier's hands: the carrier's cell
    [InlineData(12, 30, 31)] // in a ship's cargo: the ship's cell
    [InlineData(2, 5, 6)]    // a settler: its cell
    [InlineData(3, 30, 31)]  // a settler aboard a ship: the ship's cell
    [InlineData(4, 9, 9)]    // a settler on its way to a ship: its own cell
    public void FocusesTheUniquesCell(long unit, int x, int y)
    {
        Assert.True(GoodButtonRules.TryResolveCell(World(), Id(unit), out var cell));
        Assert.Equal(new MapPos(x, y), cell);
    }

    [Theory]
    [InlineData(-1)] // the default entry's unique: no focus (the panel still closes)
    [InlineData(99)] // no package and no settler with the id
    [InlineData(13)] // a package on no flag, in no hand, in no ship: cell stays (-1, -1)
    [InlineData(0)]  // a flag is neither a package nor a settler
    public void FocusesNothing(long unit)
    {
        Assert.False(GoodButtonRules.TryResolveCell(World(), Id(unit), out _));
    }

    [Fact]
    public void FocusesNothingForAnEntryWithoutAUnique() => Assert.False(GoodButtonRules.TryResolveCell(World(), null, out _));
}
