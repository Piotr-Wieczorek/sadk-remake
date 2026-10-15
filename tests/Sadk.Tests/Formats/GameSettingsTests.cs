using System.Xml.Linq;
using Sadk.Formats.Settings;

namespace Sadk.Tests.Formats;

/// <summary>
/// The original's presentation settings read from documents the caller hands over (the game passes its mod set's
/// merged and patched presentation documents).
/// </summary>
public class GameSettingsTests
{
    static GameSettings Load(params (string Name, string Xml)[] files)
    {
        var docs = files.ToDictionary(f => f.Name, f => XDocument.Parse(f.Xml));
        return GameSettings.Load(name => docs.GetValueOrDefault(name));
    }

    [Fact]
    public void ReadsTheDocumentsByName()
    {
        var s = Load(
            ("graphics.xml", """
                <Graphics>
                  <Map scaling="2 0.002 1.5"/>
                  <Landscape><Transitions><Transition texture="[data]\map\transitions\t0.dds"/></Transitions></Landscape>
                  <Enviroment><Cubemap texture="[data]\enviroment\cube_1.dds"/><Skydome name="Clouds" texture="[data]\enviroment\sky.dds" rotation="90"/></Enviroment>
                  <Water phaseSpeed0="0.1 0.2"><WaterProperty name="Default" waterColor="0.1 0.2 0.3" normalMap0="[data]\map\textures\w.dds"/></Water>
                </Graphics>
                """),
            ("terrain_static_data.xml", """
                <Terrain>
                  <Pattern name="meadow" texture="[data]\map\textures\m.dds" type="0"/>
                  <Pattern name="ice" texture="[data]\map\textures\i.dds" type="6"/>
                  <Pattern name="meadow" texture="[data]\map\textures\other.dds" type="3"/>
                </Terrain>
                """));
        Assert.Equal((2f, 0.002f, 1.5f), s.MapScaling);
        Assert.Equal(new[] { @"[data]\map\transitions\t0.dds" }, s.Transitions);
        Assert.Equal(@"[data]\enviroment\cube_1.dds", s.EnvironmentCube);
        Assert.Equal(("Clouds", @"[data]\enviroment\sky.dds", 90f), s.Skydomes.Single());
        Assert.Equal("Default", s.WaterPresets.Single().Name);
        Assert.Equal(new[] { 0.1f, 0.2f, 0.3f }, s.WaterPresets.Single().WaterColor);
        // a second <Pattern> of a known name is ignored (TerrainPatterns_RegisterFromXml S 006bade0); file order = rank
        Assert.Equal(new[] { "meadow", "ice" }, s.Patterns.Select(p => p.Name));
        Assert.Equal(new[] { 0, 1 }, s.Patterns.Select(p => p.Rank));
        Assert.Equal(@"[data]\map\textures\m.dds", s.Patterns[0].Texture);
    }

    [Fact]
    public void AMissingDocumentReadsAsEmptyWithItsDefaults()
    {
        var s = Load(("graphics.xml", "<Graphics/>"));
        Assert.Equal((1.5f, 0.001f, 1.2990375f), s.MapScaling);
        Assert.Equal(@"[data]\enviroment\cube_0.dds", s.EnvironmentCube);
        Assert.Empty(s.Patterns);
        Assert.Equal(55, s.DefaultEnvironment.Heading);
        Assert.Equal(new[] { "terrain_static_data.xml", "map_objects.xml", "animals.xml", "buildings.xml", "local_enviroment.xml" }, s.Missing);
    }
}
