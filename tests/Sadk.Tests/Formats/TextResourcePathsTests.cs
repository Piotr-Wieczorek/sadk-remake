using Sadk.Formats.Resources;
using Xunit;

namespace Sadk.Tests.Formats;

public class TextResourcePathsTests
{
    const string Material = """
        [gd_resource type="ShaderMaterial" load_steps=4 format=3]

        [ext_resource type="Shader" path="../shaders/rock.gdshader" id="1_s"]
        [ext_resource type="Texture2D" uid="uid://b1x" path="textures/rock.dds" id="2_t"]
        [ext_resource type="Texture2D" path="vfs://textures/other.dds" id="3_t"]
        [ext_resource type="Texture2D" path="res://icon.png" id="4_t"]

        [resource]
        shader = ExtResource("1_s")
        """;

    [Fact]
    public void RelativePathsAreJoinedToTheFolder()
    {
        var text = TextResourcePaths.MakeAbsolute(Material, "vfs://mods/rocks/materials", out var changed);
        Assert.Equal(2, changed);
        Assert.Contains("""path="vfs://mods/rocks/shaders/rock.gdshader" id="1_s"]""", text);
        Assert.Contains("""uid="uid://b1x" path="vfs://mods/rocks/materials/textures/rock.dds" id="2_t"]""", text);
    }

    [Fact]
    public void PathsWithASchemeStay()
    {
        var text = TextResourcePaths.MakeAbsolute(Material, "vfs://mods/rocks/materials", out _);
        Assert.Contains("""path="vfs://textures/other.dds" id="3_t"]""", text);
        Assert.Contains("""path="res://icon.png" id="4_t"]""", text);
        Assert.Contains("""shader = ExtResource("1_s")""", text);
    }

    [Fact]
    public void APathThatLeavesTheRootStays()
    {
        const string t = """[ext_resource type="Texture2D" path="../../../x.dds" id="1"]""";
        Assert.Equal(t, TextResourcePaths.MakeAbsolute(t, "vfs://mods/a", out var changed));
        Assert.Equal(0, changed);
    }

    [Theory]
    [InlineData("vfs://a/b", "./c/../d.png", "vfs://a/b/d.png")]
    [InlineData("vfs://a/b", "../c.png", "vfs://a/c.png")]
    [InlineData("vfs://", "c.png", "vfs://c.png")]
    [InlineData("vfs://a", "../../c.png", null)]
    public void Join(string folder, string relative, string? expected) => Assert.Equal(expected, TextResourcePaths.Join(folder, relative));

    [Theory]
    [InlineData("x.png", true)]
    [InlineData("../x.png", true)]
    [InlineData("res://x.png", false)]
    [InlineData("vfs://x.png", false)]
    [InlineData("uid://abc", false)]
    [InlineData("/abs/x.png", false)]
    [InlineData("C:\\x.png", false)]
    public void IsRelative(string path, bool relative) => Assert.Equal(relative, TextResourcePaths.IsRelative(path));

    [Fact]
    public void ShaderIncludesAreJoinedToTheFolder()
    {
        const string code = "shader_type spatial;\n#include \"../sadk/light.gdshaderinc\"\n  #include \"globals.gdshaderinc\"\n#include \"vfs://shaders/other.gdshaderinc\"\nvoid fragment() {}\n";
        var result = ShaderIncludeLines.MakeAbsolute(code, "vfs://shaders/terrain", out var changed);
        Assert.Equal(2, changed);
        Assert.Contains("#include \"vfs://shaders/sadk/light.gdshaderinc\"\n", result);
        Assert.Contains("  #include \"vfs://shaders/terrain/globals.gdshaderinc\"\n", result);
        Assert.Contains("#include \"vfs://shaders/other.gdshaderinc\"\n", result);
        Assert.EndsWith("void fragment() {}\n", result);
    }
}
