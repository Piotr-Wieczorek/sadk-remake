using Core.Game;
using Core.Game.Navy;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The map part's sections of a save (<see cref="MapPartSections"/>): each <see cref="IMapPartSource"/> names the ones it
/// writes, and a section no system of the mod set writes is the one the world was built with.
/// </summary>
public sealed class MapPartSectionTests
{
    /// <summary>
    /// The base game writes every section itself, so its saves hold nothing copied from the input map: the map part is its
    /// systems' state alone.
    /// </summary>
    [Fact]
    public void TheBaseGameWritesEveryMapPartSection()
    {
        var claims = MatchKit.Catalog().Systems
            .Where(s => typeof(IMapPartSource).IsAssignableFrom(s.Type))
            .SelectMany(s => ((IMapPartSource)Activator.CreateInstance(s.Type)!).MapSections.Select(name => (name, s.Id)))
            .ToList();
        Assert.Equal(MapPartSections.All.Select(s => s.Name).OrderBy(n => n, StringComparer.Ordinal),
            claims.Select(c => c.name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal("core.game.navy", Assert.Single(claims, c => c.name == MapPartSections.Navy).Id);
    }

    /// <summary>
    /// A mod set without the navy system keeps the map's sea routes and harbours in its saves.
    /// </summary>
    [Fact]
    public void ASectionNoSystemWritesIsTheMapsOwn()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.FreeGameMaps.Select(MatchKit.Map).First(m => m.Map.Routes.Count > 0 && m.Map.Harbors.Count > 0);
        var withoutNavy = SimulationCatalog.Build(new[]
        {
            new SimulationSource("core.game", Array.Empty<System.Reflection.Assembly>(),
                typeof(PlayerTable).Assembly.GetTypes().Where(t => t != typeof(NavySystem)).Append(typeof(SimTestTypes.NoNavy)).ToList(), BuiltIn: true),
        });
        Assert.False(withoutNavy.Diagnostics.HasErrors, string.Join("\n", withoutNavy.Diagnostics));
        Assert.DoesNotContain(withoutNavy.Systems, s => s.Type == typeof(NavySystem));
        var world = MatchKit.Build(map, catalog: withoutNavy);
        var part = world.ExportMapPart(world.StartClock);
        Assert.Equal(map.Map.Routes, part.Routes);
        Assert.Equal(map.Map.Harbors, part.Harbors);
        // the sections the mod set's systems write are theirs, not the map's again
        Assert.Equal(map.Map.Spawns.Count, part.Spawns.Count);
    }
}
