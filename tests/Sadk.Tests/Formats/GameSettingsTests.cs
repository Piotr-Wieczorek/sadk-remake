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
                  <Enviroment><Cubemap texture="[data]\enviroment\cube_1.dds"/><Skydome name="Clouds" texture="[data]\enviroment\sky.dds" rotation="90"/><Sun texture="[data]\enviroment\sun.tga" size="30.0"/><Moon texture="[data]\enviroment\moon.dds" size="9"/></Enviroment>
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
        Assert.Equal((@"[data]\enviroment\sun.tga", 30f), s.Sun);
        Assert.Equal((@"[data]\enviroment\moon.dds", 9f), s.Moon);
        Assert.Equal("Default", s.WaterPresets.Single().Name);
        Assert.Equal(new[] { 0.1f, 0.2f, 0.3f }, s.WaterPresets.Single().WaterColor);
        // a second <Pattern> of a known name is ignored (TerrainPatterns_RegisterFromXml S 006bade0); file order = rank
        Assert.Equal(new[] { "meadow", "ice" }, s.Patterns.Select(p => p.Name));
        Assert.Equal(new[] { 0, 1 }, s.Patterns.Select(p => p.Rank));
        Assert.Equal(@"[data]\map\textures\m.dds", s.Patterns[0].Texture);
    }

    [Fact]
    public void WhatTheFilesDoNotGiveStaysAbsent()
    {
        var s = Load(("graphics.xml", "<Graphics/>"));
        Assert.Null(s.MapScaling);
        Assert.Null(s.EnvironmentCube);
        Assert.Null(s.DefaultEnvironment);
        Assert.Null(s.StreetWidth);
        Assert.Empty(s.Patterns);
        Assert.Contains("graphics.xml: <Map scaling>", s.Problems);
        Assert.Equal(new[] { "terrain_static_data.xml", "map_objects.xml", "animals.xml", "buildings.xml", "local_enviroment.xml" }, s.Missing);
    }

    [Fact]
    public void AnIncompletePresetKeepsOnlyTheExecutablesDefaults()
    {
        var s = Load(("graphics.xml", """<Graphics><Water><WaterProperty name="Thin" opacity="0.5 1"/></Water></Graphics>"""));
        var p = s.WaterPresets.Single();
        Assert.False(p.IsComplete);
        Assert.Null(p.WaterColor);
        Assert.Equal(new[] { 0.5f, 1f }, p.Opacity);
        // Gfx_Water_LoadFromXml S 006a93c0: absent shallow and deep colours take the globals S 00881ae0 and S 00881af0
        Assert.Equal(new[] { 0f, 0.8f, 0.3f }, p.ShallowColor);
        Assert.Equal(new[] { 0f, 0f, 0.05f }, p.DeepColor);
        Assert.Contains("graphics.xml: WaterProperty Thin: waterColor", s.Problems);
    }

    [Fact]
    public void APatternWithoutTypeOrTransitionKeepsTheConstructorsValues()
    {
        var s = Load(("graphics.xml", "<Graphics/>"), ("terrain_static_data.xml", """<T><Pattern name="bare" texture="x.dds"/></T>"""));
        var p = s.Patterns.Single();
        // TerrainPatternDef::ctor S 006ba3f0: transition 0, type 0, specularIntensity 0, specularPower 1
        Assert.Equal(0, p.Type);
        Assert.Equal(0, p.Transition);
        Assert.Equal(0f, p.SpecularIntensity);
        Assert.Equal(1f, p.SpecularPower);
        Assert.Equal(new[] { 1f, 1f }, p.TexScale);           // the parser's default (S 006bade0)
        Assert.DoesNotContain(s.Problems, x => x.Contains("Pattern bare"));
    }

    [Fact]
    public void ADefaultEnvironmentNeedsEveryValue()
    {
        var full = """<l><Enviroment skydomeindex="1" lightelevation="40" lightheading="30" background="1 1 1" lightambient="0.5 0.5 0.5" lightcolor="1 0.9 0.8" shadowIntensity="0.7" fog="10 20"/></l>""";
        var s = Load(("graphics.xml", "<Graphics/>"), ("local_enviroment.xml", full));
        Assert.Equal(30, s.DefaultEnvironment!.Heading);
        Assert.Equal(new[] { 10f, 20f }, s.DefaultEnvironment.Fog);
        var partial = Load(("graphics.xml", "<Graphics/>"), ("local_enviroment.xml", """<l><Enviroment skydomeindex="1"/></l>"""));
        Assert.Null(partial.DefaultEnvironment);
        Assert.Contains(partial.Problems, p => p.StartsWith("local_enviroment.xml: <Enviroment> lightheading"));
    }

    [Fact]
    public void ALandscapeElementsPriorityIsZeroWhenAbsent()
    {
        var s = Load(("map_objects.xml", """
            <map_objects><LandscapeElements>
              <LandscapeElement name="tree" mesh="t.KEX" shader="tree_shader.fx" type="tree"/>
              <LandscapeElement name="grass" mesh="g.KEX" shader="doodads_shader.fx" priority= "3"/>
            </LandscapeElements></map_objects>
            """));
        Assert.Equal(0, s.Elements["tree"].Priority);
        Assert.Equal(3, s.Elements["grass"].Priority);
    }
}
