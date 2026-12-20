using System.Text;
using Core.Game.Navy;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

using Registry = Sadk.Engine.Registry.Registry;

/// <summary>
/// The ship types (docs/remake/mods.md §14.6): the base game's one is the converted ship configuration; a mod's second type
/// (<see cref="ShipTypeDef"/>, here <c>fleet.cog</c>: another cargo, speed, wait and sinking time) is built by the shipyard it
/// names, carries its own values in every rule that read the configuration, and a match with it saves and loads in step.
/// Skipped without a conversion.
/// </summary>
public sealed class ShipTypeTests
{
    const string Cog = "fleet.cog";

    // a harbour of Ship Ahoi with a water exit (ShipConstructionTests)
    static readonly EntityId Harbour = new(155019);

    [Fact]
    public void TheBaseTypeIsTheConvertedConfiguration()
    {
        if (!MatchKit.Available) return;
        var navy = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi")).System<NavySystem>();
        var type = Assert.Single(navy.Types);
        Assert.Same(navy.BaseType, type);
        Assert.Same(navy.Config, type.Values);
        Assert.Equal((BaseKinds.ShipConfigKey, 0, true), (type.Name, type.Number, type.IsBase));
        var harbour = navy.HarbourById(Harbour)!;
        Assert.Same(type, navy.CreateShip(0, harbour.Exits[0].Cell).Type);
    }

    [Fact]
    public void AModsTypeStartsFromTheBaseTypesValuesInXml()
    {
        if (!MatchKit.Available) return;
        string yard = "";
        var registry = MatchKit.RegistryWith(r =>
        {
            yard = r.Entries(BaseKinds.Building).First(e => e.Key.Contains("ship", StringComparison.OrdinalIgnoreCase)).Key;
            string xml = $"""
                <Defs>
                  <Config key="fleet.cog" type="ShipTypeDef" parent="ship" StockLimit="4" SinkingTime="90">
                    <Shipyards><Item>{yard}</Item></Shipyards>
                  </Config>
                </Defs>
                """;
            Assert.Empty(XmlDefinitions.Apply(r, "fleet", DataSubStage.Definitions, new[] { ("defs/fleet.xml", Encoding.UTF8.GetBytes(xml)) },
                name => name == nameof(ShipTypeDef) ? typeof(ShipTypeDef) : null));
        })!;
        var ship = (ShipConfigDef)registry.Get(BaseKinds.Config, BaseKinds.ShipConfigKey).Definition!;
        var cog = Assert.IsType<ShipTypeDef>(registry.Get(BaseKinds.Config, Cog).Definition);
        Assert.Equal((4, 90, ship.WaitTime, ship.ConstructTime), (cog.StockLimit, cog.SinkingTime, cog.WaitTime, cog.ConstructTime));
        Assert.Equal(ship.Speed.Select(p => (p.Key.Key, p.Value)), cog.Speed.Select(p => (p.Key.Key, p.Value)));
        Assert.Equal(yard, Assert.Single(cog.Shipyards).Entry!.Key);
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_6P_ship_ahoi");
        var navy = new World(MatchKit.Catalog(), MatchKit.WithoutComputers(map), new WorldInputs(registry, map.Map)).System<NavySystem>();
        Assert.Equal(Cog, navy.TypeBuiltBy(registry.Get(BaseKinds.Building, yard)).Name);
        Assert.Same(navy.BaseType, navy.TypeBuiltBy(registry.Entries(BaseKinds.Building).First(e => e.Key != yard)));
    }

    /// <summary>
    /// The registry with the mod's cog: the base ship's values with a cargo of four, twice the speed, a wait of ten ticks and a
    /// sinking time of ninety; built by the shipyards of no tribe (it is made by the test).
    /// </summary>
    static readonly Lazy<Registry?> CogRegistry = new(() => MatchKit.RegistryWith(r =>
    {
        var ship = (ShipConfigDef)r.Get(BaseKinds.Config, BaseKinds.ShipConfigKey).Definition!;
        var cog = new ShipTypeDef { StockLimit = 4, WaitTime = 10, SinkingTime = 90, ConstructTime = ship.ConstructTime, Size = ship.Size };
        foreach (var (tribe, speed) in ship.Speed) cog.Speed[tribe] = speed * 2f;
        foreach (var (tribe, building) in ship.ExpeditionBuilding) cog.ExpeditionBuilding[tribe] = building;
        r.Define(BaseKinds.Config, Cog, cog, "fleet");
    }));

    static (World World, NavySystem Navy, Ship Base, Ship Cog)? Open()
    {
        if (CogRegistry.Value is not { } registry) return null;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_6P_ship_ahoi");
        var world = new World(MatchKit.Catalog(), MatchKit.WithoutComputers(map), new WorldInputs(registry, map.Map));
        var navy = world.System<NavySystem>();
        var harbour = navy.HarbourById(Harbour)!;
        var cog = navy.TypeNamed(Cog)!;
        var a = navy.CreateShip(0, harbour.Exits[0].Cell);
        var b = navy.CreateShip(0, harbour.Exits[^1].Cell, cog);
        return (world, navy, a, b);
    }

    static void Step(World world, int ticks = 1)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }

    [Fact]
    public void AModsTypeCarriesItsCargoSpeedAndSinkingTime()
    {
        if (Open() is not { } o) return;
        var (world, navy, a, b) = o;
        Assert.Equal(2, navy.Types.Count);
        Assert.Equal((Cog, 1, false), (b.Type.Name, b.Type.Number, b.Type.IsBase));
        Assert.Same(navy.BaseType, a.Type);

        // the cargo: the base ship is full at twelve packages (sh_setStockLimit), the cog at four
        for (int i = 0; i < 4; i++)
        {
            a.Packages.Add(new EntityId(-1 - i));
            b.Packages.Add(new EntityId(-1 - i));
        }
        Assert.False(navy.Cargo.IsFull(a));
        Assert.True(navy.Cargo.IsFull(b));
        a.Packages.Clear();
        b.Packages.Clear();

        // the speed: both sail one cell from where they lie, the cog's step rate twice the base ship's
        foreach (var s in new[] { a, b })
        {
            var from = s.Movement.Cell;
            var to = Enumerable.Range(0, HexGrid.Directions).Select(d => HexGrid.Step(from, d))
                .First(c => navy.Coast.IsFreeWaterCell(c) && navy.FindShipAtPosition(c) is null);
            s.MoveTo(to);
        }
        for (int i = 0; i < 40 && (a.Movement.Interpolator.StepRate == 0f || b.Movement.Interpolator.StepRate == 0f); i++) Step(world);
        Assert.True(a.Movement.Interpolator.StepRate > 0f);
        Assert.Equal(2f * a.Movement.Interpolator.StepRate, b.Movement.Interpolator.StepRate, 4);
        Step(world, 60);

        // the sinking: each lies still and sinks over its type's time
        navy.ScheduleSinkingNoDelay(a);
        navy.ScheduleSinkingNoDelay(b);
        for (int i = 0; i < 20 && (a.State != ShipStates.Sinking || b.State != ShipStates.Sinking); i++) Step(world);
        Assert.Equal((ShipStates.Sinking, navy.Config.SinkingTime), (a.State, a.SinkTimerInitial));
        Assert.Equal((ShipStates.Sinking, 90), (b.State, b.SinkTimerInitial));
    }

    [Fact]
    public void AMatchWithAModsTypeSavesItAndLoadsInStep()
    {
        if (Open() is not { } o) return;
        var (world, navy, a, b) = o;
        Step(world, 30);
        var save = world.Save(world.CurrentClock);
        Assert.True(save.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Cog)) >= 0, "the ship's type is not in the save");
        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(save, world.Registry!));
        Assert.Empty(loaded.BuildWarnings);
        var other = loaded.System<NavySystem>();
        Assert.Equal(Cog, other.ShipById(b.Id)!.Type.Name);
        Assert.True(other.ShipById(a.Id)!.Type.IsBase);
        Assert.Equal(save, loaded.Save(loaded.CurrentClock));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        for (int i = 0; i < 100; i++)
        {
            Step(world);
            Step(loaded);
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        }
    }

    [Fact]
    public void AnOwnersChangeKeepsTheType()
    {
        if (Open() is not { } o) return;
        var (_, navy, _, b) = o;
        var cell = b.Movement.Cell;
        navy.TransferShipsOfPlayer(0, 1);
        var moved = navy.Ships.Single(s => s.Owner == 1 && s.Movement.Cell == cell);
        Assert.Equal(Cog, moved.Type.Name);
    }
}
