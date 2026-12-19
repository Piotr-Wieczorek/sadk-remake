using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Core.Game.Rendering.Terrain;
using Core.MapEditor;
using Core.MapEditor.Content;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Formats.Settings;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// A ground look of the map's own (docs/remake/map-editor.md §4.5) the whole way without the game's data: the content mod's files of a look
/// (the types table's patch, the type part, the wrappers) to the same bytes and read back; the look and a texture that has it through a
/// saved package; the table and the textures as the game reads them from the mod: the look named, numbered after the base's, its
/// texture drawn through it. The table's numbering with two mods whose looks would meet by number. The dialog's parts: a look started
/// from a base look, its test shaders and an error's line in the type part.
/// </summary>
public sealed class ContentLookTests
{
    static readonly Guid MapId = new("00112233445566778899aabbccddeeff");

    static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Sadk.sln"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("the repository's root was not found");
        }
    }

    static string BaseTypes => File.ReadAllText(Path.Combine(Root, "src/Base/core.game/assets/shaders/terrain/types.xml"));

    const string GlowPart = """
        #include "vfs://shaders/terrain/common.gdshaderinc"

        vec2 terrain_uv(vec2 uv, vec3 p) { return uv; }

        vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
        	emission = sadk_lin(vec3(0.2, 0.8, 0.6)) * alpha;
        	return sadk_lin(rgb);
        }
        """;

    static OwnContent Content()
    {
        var id = OwnContent.IdOf(MapId);
        var glow = new OwnLook { Key = "glow", Title = "Glowing moss", Light = "specular", EnvironmentCube = true, Mirror = true, Part = GlowPart };
        var moss = new OwnTexture
        {
            Key = "moss", Names = new SortedDictionary<string, string> { ["en"] = "Moss" }, TexScale = 0.1f, NrmScale = 0.1f, Type = 3,
            Look = $"{id}.glow", Picture = [1, 2, 3],
        };
        return new OwnContent(id, [moss], [], [glow]);
    }

    [Fact]
    public void ALooksFilesAreTheSameBytesAndReadBack()
    {
        var content = Content();
        var files = content.Files();
        Assert.True(Same(files, Content().Files()));
        var folder = $"assets/shaders/terrain/{content.ModId}";
        Assert.Contains(OwnContent.LooksPatch, files.Keys);
        foreach (var name in new[] { "glow.gdshaderinc", "glow.gdshader", "glow_blend.gdshader", "glow_ssr.gdshader", "glow_ssr_blend.gdshader" })
            Assert.Contains($"{folder}/{name}", files.Keys);
        // the wrapper: shader_type first (TERRAIN_GPU is defined after it), the reflection, the part, the light, the pass
        var solid = Encoding.UTF8.GetString(files[$"{folder}/glow.gdshader"]);
        Assert.StartsWith("shader_type spatial;\n", solid);
        Assert.Contains($"#include \"vfs://shaders/terrain/{content.ModId}/glow.gdshaderinc\"", solid);
        Assert.Contains("#include \"vfs://shaders/sadk/reflection_planar.gdshaderinc\"", solid);
        Assert.Contains("#include \"vfs://shaders/terrain/light/specular.gdshaderinc\"", solid);
        Assert.Contains("#include \"vfs://shaders/terrain/passes/solid.gdshaderinc\"", solid);
        var blend = Encoding.UTF8.GetString(files[$"{folder}/glow_ssr_blend.gdshader"]);
        Assert.Contains("#define TERRAIN_BLEND_PASS", blend);
        Assert.Contains("reflection_ssr", blend);
        // the table's patch: a named type, no number
        var type = XDocument.Parse(Encoding.UTF8.GetString(files[OwnContent.LooksPatch])).Descendants("Type").Single();
        Assert.Equal(($"{content.ModId}.glow", null, "Glowing moss", "true", "true"),
            ((string?)type.Attribute("name"), (string?)type.Attribute("id"), (string?)type.Attribute("title"), (string?)type.Attribute("mirror"),
                (string?)type.Attribute("environmentCube")));

        using var layer = new MemoryLayer("test", files);
        var read = OwnContent.Read(content.ModId, layer);
        Assert.Equal(content.Looks.Single(), read.Looks.Single());
        Assert.Equal($"{content.ModId}.glow", read.Texture("moss")!.Look);
        Assert.True(Same(files, read.Files()));
    }

    /// <summary>
    /// A look travels in the map's package with the texture that has it; the game reads the table and the textures from the mod: the look
    /// named after the base's seven, its wrappers where the table says, the texture's pattern naming it and drawn through it.
    /// </summary>
    [Fact]
    public void ALookTravelsInTheMapsPackageAndItsTextureDrawsThroughIt()
    {
        var content = Content();
        var mods = MapMods.Read(Package(content.ApplyTo(MapMods.None)));
        var again = OwnContent.Of(mods)!;
        Assert.Equal(content.Looks.Single(), again.Looks.Single());
        Assert.True(Same(content.Files(), again.Files()));

        var files = again.Files();
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new MemoryLayer("core.game", new Dictionary<string, byte[]>
        {
            [TerrainTypes.Path] = Encoding.UTF8.GetBytes(BaseTypes),
            ["game/settings/terrain_static_data.xml"] = """<terrain_static_data><Patterns><Pattern name="meadow" texture="m.dds"/></Patterns></terrain_static_data>"""u8.ToArray(),
        }));
        // the mod as the game mounts one: its assets as a layer, its folder for the patches
        vfs.Mount(new MemoryLayer(again.ModId, files.Where(f => f.Key.StartsWith("assets/", StringComparison.Ordinal))
            .ToDictionary(f => f.Key["assets/".Length..], f => f.Value)));
        var docs = new PresentationDocuments(vfs, [(again.ModId, (VfsLayer)new MemoryLayer(again.ModId, files))], _ => { });
        docs.BuildPatched();
        Assert.False(docs.Problems.HasErrors, string.Join("\n", docs.Problems.Errors));

        var types = TerrainTypes.Read(docs.Get(TerrainTypes.Path));
        Assert.Empty(types.Problems);
        var look = types.Named($"{again.ModId}.glow")!;
        Assert.Equal((7, true, true, true, "Glowing moss"), (look.Id, look.Named, look.Mirror, look.EnvironmentCube, look.Shown));
        Assert.NotNull(vfs.Find(look.Solid));
        Assert.NotNull(vfs.Find(look.Blend));
        Assert.NotNull(vfs.Find(look.ShaderFor("solid", Sadk.Presentation.Rendering.ReflectionMode.ScreenSpace, out _)!));
        Assert.Equal(Enumerable.Range(0, 8), types.ById.Keys.Order());

        var settings = GameSettings.Load(name => docs.Get($"game/settings/{name}"));
        var moss = settings.Patterns.Single(p => p.Name == again.KeyOf("moss"));
        Assert.Equal((look.Name, -1), (moss.TypeName, moss.Type));
        Assert.Empty(types.Resolve(settings.Patterns));
        Assert.Equal(7, moss.Type);
        Assert.Equal(0, settings.Patterns.Single(p => p.Name == "meadow").Type);
    }

    /// <summary>
    /// The looks of two mods (or maps) never meet: a named look gets its number after the numbered ones, in the order of the names, whatever
    /// the mods' order; a mod's old numbered look (id 7) keeps its number; a look named as a numbered one is left out with a problem; a
    /// pattern names a look by number or by name, an unknown name is not drawn.
    /// </summary>
    [Fact]
    public void TwoModsLooksGetNumbersThatCannotMeet()
    {
        (List<int> Numbers, TerrainTypes Types) Load(bool swapped)
        {
            using var vfs = new VirtualFileSystem();
            vfs.Mount(new MemoryLayer("core.game", new Dictionary<string, byte[]> { [TerrainTypes.Path] = Encoding.UTF8.GetBytes(BaseTypes) }));
            // an old mod: a numbered type merged by its own file of the table
            vfs.Mount(new MemoryLayer("old", new Dictionary<string, byte[]>
            {
                [TerrainTypes.Path] = """<TerrainTypes><Type id="7" name="old.sand" solid="o.gdshader" blend="o_blend.gdshader"/></TerrainTypes>"""u8.ToArray(),
            }));
            var a = Patch("""<Type name="zeta.glow" title="Glow" solid="z.gdshader" blend="z_blend.gdshader"/><Type name="plain" solid="x" blend="y"/>""");
            var b = Patch("""<Type name="alpha.glow" title="Glow" solid="a.gdshader" blend="a_blend.gdshader"/>""");
            var mods = swapped ? new[] { ("alpha", b), ("zeta", a) } : new[] { ("zeta", a), ("alpha", b) };
            var docs = new PresentationDocuments(vfs, mods.Select(m => (m.Item1, (VfsLayer)m.Item2)), _ => { });
            var types = TerrainTypes.Read(docs.Get(TerrainTypes.Path));
            return ([types.NumberOf("alpha.glow") ?? -1, types.NumberOf("zeta.glow") ?? -1, types.NumberOf("old.sand") ?? -1], types);
        }
        var (numbers, t) = Load(false);
        Assert.Equal([8, 9, 7], numbers);
        Assert.Equal(numbers, Load(true).Numbers);
        Assert.Equal(("plain", false), (t.Get(0)!.Name, t.Get(0)!.Named));
        Assert.Single(t.Problems, p => p.Contains("\"plain\"", StringComparison.Ordinal));
        Assert.Equal("z.gdshader", t.Named("zeta.glow")!.Solid);
        Assert.Equal(2, t.NumberOf("2"));

        var patterns = new List<TerrainPattern>
        {
            new() { Name = "a", TypeName = "alpha.glow", Type = -1 }, new() { Name = "b", Type = 4 }, new() { Name = "c", TypeName = "gone.look", Type = -1 },
        };
        Assert.Equal(["c"], t.Resolve(patterns));
        Assert.Equal([8, 4, -1], patterns.Select(p => p.Type));
        Assert.Equal(["c"], t.Resolve(patterns));
        Assert.Equal(8, patterns[0].Type);
    }

    [Fact]
    public void APatternsTypeIsANumberOrALooksName()
    {
        var s = GameSettings.Load(name => name == "terrain_static_data.xml"
            ? XDocument.Parse("""<t><Patterns><Pattern name="a" type="2"/><Pattern name="b" type="mymod.glow"/><Pattern name="c"/></Patterns></t>""")
            : null);
        Assert.Equal([(2, null), (-1, "mymod.glow"), (0, null)], s.Patterns.Select(p => (p.Type, p.TypeName)));
    }

    // ── The dialog's parts ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A new look starts from a base look: the type part its solid wrapper includes (not its light, pass or reflection), with its relative
    /// includes made <c>vfs://</c> paths, its light part and its flags.
    /// </summary>
    [Fact]
    public void ANewLookStartsFromABaseLooksPartLightAndFlags()
    {
        var root = Path.Combine(Root, "src/Base/core.game/assets");
        string? Read(string logical) => File.Exists(Path.Combine(root, logical)) ? File.ReadAllText(Path.Combine(root, logical)) : null;
        var types = TerrainTypes.Read(XDocument.Parse(BaseTypes));

        var ice = From(types.Get(6)!, Read, out var problem)!;
        Assert.Null(problem);
        Assert.Equal(("diffuse", true, false, "ice"), (ice.Light, ice.Mirror, ice.EnvironmentCube, ice.Title));
        Assert.Contains("sadk_reflect", ice.Part);
        Assert.Contains("#include \"vfs://shaders/terrain/common.gdshaderinc\"", ice.Part);

        var specular = From(types.Get(3)!, Read, out _)!;
        Assert.Equal(("specular", false), (specular.Light, specular.Mirror));
        Assert.Equal(From(types.Get(0)!, Read, out _)!.Part, specular.Part);

        var swamp = From(types.Get(2)!, Read, out _)!;
        Assert.True(swamp.EnvironmentCube);
        Assert.Contains("#include \"vfs://shaders/water/tint.gdshaderinc\"", From(types.Get(1)!, Read, out _)!.Part);

        Assert.Null(From(types.Get(0)! with { Solid = "shaders/terrain/none.gdshader" }, Read, out problem));
        Assert.Contains("not found", problem);
        Assert.Equal(["diffuse", "specular"], GroundLooks.Lights(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))));
    }

    /// <summary>
    /// A test shader holds the type part itself, its relative includes written against the look's folder; the terrain on the graphics
    /// processor's has <c>TERRAIN_GPU</c> after the shader_type line; a line of the test shader is named by the part's own line.
    /// </summary>
    [Fact]
    public void ATestShaderHoldsThePartAndNamesItsLines()
    {
        var look = new OwnLook { Key = "", Part = "#include \"../common.gdshaderinc\"\nvec2 terrain_uv(vec2 uv, vec3 p) { return uv; }\nbad line\n" };
        var plain = GroundLooks.Test(look, LookWrapper.Solid, "vfs://shaders/terrain/map.x", gpu: false);
        var gpu = GroundLooks.Test(look, LookWrapper.Blend, "vfs://shaders/terrain/map.x", gpu: true);
        var lines = plain.Code.Split('\n');
        Assert.Equal("#include \"vfs://shaders/terrain/common.gdshaderinc\"", lines[plain.PartLine - 1]);
        Assert.Equal("bad line", lines[plain.PartLine + 1]);
        Assert.Equal(3, plain.PartLines);
        Assert.Equal(3, plain.PartLineOf(plain.PartLine + 2));
        Assert.Null(plain.PartLineOf(plain.PartLine + 3));
        Assert.Null(plain.PartLineOf(1));
        var g = gpu.Code.Split('\n');
        Assert.Equal(("shader_type spatial;", "#define TERRAIN_GPU"), (g[0], g[1]));
        Assert.Equal("bad line", g[gpu.PartLine + 1]);
        Assert.Contains("passes/blend.gdshaderinc", gpu.Code);
        Assert.DoesNotContain("reflection_", gpu.Code);
        Assert.Equal(2, GroundLooks.WrappersOf(look).Count());
        Assert.Equal("specular", GroundLooks.LightOf(GroundLooks.Wrapper(look with { Light = "specular" }, LookWrapper.Solid, "")));
    }

    [Fact]
    public void ALooksKeyIsFreeAmongTexturesSoundsAndLooks()
    {
        var content = Content();
        Assert.Equal("glow_2", content.FreeKey("Glow", "look"));
        Assert.Equal("moss_2", content.FreeKey("Moss", "look"));
        Assert.Equal("look", content.FreeKey("", "look"));
        Assert.Same(content.Looks.Single(), content.LookNamed($"{content.ModId}.glow"));
        Assert.Null(content.LookNamed("glow"));
        Assert.Equal(["moss"], OwnLookEdits.TexturesOf(content, "glow").Select(t => t.Key));
        Assert.Empty(content.Without("glow").Looks);
        Assert.False(new OwnContent(content.ModId, [], [], [content.Looks[0]]).IsEmpty);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────────────────────────

    static OwnLook? From(TerrainType t, Func<string, string?> read, out string? problem) =>
        GroundLooks.From(t.Solid, t.Shown, t.Mirror, t.EnvironmentCube, read, out problem);

    static MemoryLayer Patch(string types) => new("patch", new Dictionary<string, byte[]>
    {
        ["patches/looks.xml"] = Encoding.UTF8.GetBytes($"<Patches><Patch file=\"{TerrainTypes.Path}\"><Add xpath=\"/TerrainTypes\">{types}</Add></Patch></Patches>"),
    });

    static byte[] Package(MapMods mods)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, byte[] bytes)
            {
                using var s = zip.CreateEntry(path).Open();
                s.Write(bytes);
            }
            Add("map.xml", Encoding.UTF8.GetBytes($"<Map name=\"valley\">{mods.RequiredXml()}</Map>"));
            foreach (var (path, bytes) in mods.Files) Add(path, bytes);
        }
        return ms.ToArray();
    }

    static bool Same(IReadOnlyDictionary<string, byte[]> a, IReadOnlyDictionary<string, byte[]> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v.AsSpan().SequenceEqual(kv.Value));
}
