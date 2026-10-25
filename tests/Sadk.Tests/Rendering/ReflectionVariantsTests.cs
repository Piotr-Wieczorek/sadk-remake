using System.Xml.Linq;
using Core.Game.Rendering;
using Core.Game.Rendering.Objects;
using Core.Game.Rendering.Terrain;

namespace Sadk.Tests.Rendering;

/// <summary>
/// One reflection setting for every reflective material (docs/remake/renderer.md §8.3): which shader a material of a
/// data table draws with in each mode, and what happens without a variant for the mode.
/// </summary>
public sealed class ReflectionVariantsTests
{
    static ReflectionVariants Read(string xml, List<string>? problems = null) =>
        ReflectionVariants.Read(XElement.Parse(xml), "test", problems ?? new List<string>());

    [Fact]
    public void WithoutVariantsTheOwnShaderDrawsInEveryMode()
    {
        var v = Read("<Type solid='own.gdshader'/>");
        Assert.Same(ReflectionVariants.None, v);
        Assert.Equal("own.gdshader", v.ShaderFor("solid", ReflectionMode.Planar, "own.gdshader", out var fb1));
        Assert.False(fb1);
        Assert.Equal("own.gdshader", v.ShaderFor("solid", ReflectionMode.Off, "own.gdshader", out var fb2));
        Assert.False(fb2);                       // the own shader's planar lookup finds nothing: the no-mirror path
        Assert.Equal("own.gdshader", v.ShaderFor("solid", ReflectionMode.ScreenSpace, "own.gdshader", out var fb3));
        Assert.True(fb3);                        // drawn without reflection, reported by the layer
    }

    [Fact]
    public void AModesVariantReplacesTheRolesItNames()
    {
        var v = Read("<Type><Reflection mode='ScreenSpace' solid='ssr.gdshader' blend='ssr_blend.gdshader'/></Type>");
        Assert.Equal("ssr.gdshader", v.ShaderFor("solid", ReflectionMode.ScreenSpace, "own.gdshader", out var fb));
        Assert.False(fb);
        Assert.Equal("ssr_blend.gdshader", v.ShaderFor("blend", ReflectionMode.ScreenSpace, "own_blend.gdshader", out _));
        Assert.Equal("own.gdshader", v.ShaderFor("solid", ReflectionMode.Planar, "own.gdshader", out _));
        Assert.True(v.Has(ReflectionMode.ScreenSpace));
        Assert.False(v.Has(ReflectionMode.Off));
    }

    [Fact]
    public void TheOffVariantStandsInForAMissingScreenSpaceOne()
    {
        var v = Read("<Water><Reflection mode='Off' shader='plain.gdshader'/></Water>");
        Assert.Equal("plain.gdshader", v.ShaderFor("shader", ReflectionMode.Off, "own.gdshader", out var off));
        Assert.False(off);
        Assert.Equal("plain.gdshader", v.ShaderFor("shader", ReflectionMode.ScreenSpace, "own.gdshader", out var ssr));
        Assert.True(ssr);
        Assert.Equal("own.gdshader", v.ShaderFor("shader", ReflectionMode.Planar, "own.gdshader", out _));
    }

    [Fact]
    public void AnUnknownModeIsAProblemAndLeftOut()
    {
        var problems = new List<string>();
        var v = Read("<Type><Reflection mode='Raytraced' solid='x.gdshader'/><Reflection mode='Off' solid='off.gdshader'/></Type>", problems);
        Assert.Single(problems);
        Assert.Contains("Raytraced", problems[0]);
        Assert.Equal(new[] { ReflectionMode.Off }, v.Modes.ToArray());
    }

    [Fact]
    public void TerrainTypesCarryTheirVariants()
    {
        var types = TerrainTypes.Read(XDocument.Parse("""
            <TerrainTypes>
              <Type id="0" name="plain" solid="plain.gdshader" blend="plain_blend.gdshader"/>
              <Type id="6" name="ice" solid="ice.gdshader" blend="ice_blend.gdshader" mirror="true">
                <Reflection mode="ScreenSpace" solid="ice_ssr.gdshader" blend="ice_ssr_blend.gdshader"/>
              </Type>
            </TerrainTypes>
            """));
        Assert.Empty(types.Problems);
        var ice = types.Get(6)!;
        Assert.True(ice.Mirror);
        Assert.Equal("ice_ssr_blend.gdshader", ice.ShaderFor("blend", ReflectionMode.ScreenSpace, out _));
        Assert.Equal("ice.gdshader", ice.ShaderFor("solid", ReflectionMode.Off, out var fb));
        Assert.False(fb);
        Assert.Equal("plain.gdshader", types.Get(0)!.ShaderFor("solid", ReflectionMode.ScreenSpace, out _));
    }

    [Fact]
    public void ShaderMapEntriesPickTheirModesVariantPerState()
    {
        var map = ShaderMap.Parse(XDocument.Parse("""
            <ShaderMap>
              <Fx id="glass.fx" mirror="true" opaque="glass.gdshader" cutout="glass_cutout.gdshader">
                <Reflection mode="ScreenSpace" cutout="glass_cutout_ssr.gdshader"/>
              </Fx>
            </ShaderMap>
            """));
        Assert.Empty(map.Problems);
        var fx = map.Find("GLASS.FX", null)!;
        Assert.Equal("glass_cutout_ssr.gdshader", fx.ShaderFor(ObjectPass.Cutout, ReflectionMode.ScreenSpace, out var fb1));
        Assert.False(fb1);
        // the opaque state has its own shader but no variant: drawn without reflection
        Assert.Equal("glass.gdshader", fx.ShaderFor(ObjectPass.Opaque, ReflectionMode.ScreenSpace, out var fb2));
        Assert.True(fb2);
        Assert.Equal("glass_cutout.gdshader", fx.ShaderFor(ObjectPass.Cutout, ReflectionMode.Planar, out _));
        // a blended state falls back to the cutout state, and with it to its variant
        Assert.Equal("glass_cutout_ssr.gdshader", fx.ShaderFor(ObjectPass.Blend, ReflectionMode.ScreenSpace, out _));
    }

    [Fact]
    public void ShippedTablesNameAVariantForEveryReflectingMaterial()
    {
        static string Asset(string path)
        {
            var dir = AppContext.BaseDirectory;
            while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Base", "core.game", "assets"))) dir = Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            return Path.Combine(dir!, "src", "Base", "core.game", "assets", path);
        }
        var water = XDocument.Load(Asset("shaders/water/water.xml")).Root!;
        var problems = new List<string>();
        var wv = ReflectionVariants.Read(water, "water.xml", problems);
        Assert.Empty(problems);
        Assert.True(wv.Has(ReflectionMode.ScreenSpace) && wv.Has(ReflectionMode.Off));
        var types = TerrainTypes.Read(XDocument.Load(Asset("shaders/terrain/types.xml")));
        Assert.Empty(types.Problems);
        foreach (var t in types.ById.Values.Where(t => t.Mirror))
            Assert.True(t.Reflections?.Has(ReflectionMode.ScreenSpace) == true, $"{t.Name} has no ScreenSpace variant");
        var shaders = ShaderMap.Parse(XDocument.Load(Asset("shaders/fx-map.xml")));
        Assert.Empty(shaders.Problems);
    }
}
