using System.Buffers.Binary;
using System.Text;
using Sadk.Convert;
using Sadk.Engine.Assets;
using Sadk.Formats.Images;
using Sadk.Tests.Images;

namespace Sadk.Tests.Assets;

/// <summary>
/// A raw file in one of the original's formats that a mod ships (a layer with <see cref="VfsLayer.Imports"/>) reaches its
/// loader imported by the conversion's own step (<see cref="IAssetImporter"/>, docs/remake/assets.md §5.2): for each
/// importer the asset cache applies, the bytes the loader of the import's extension reads equal the conversion's output
/// for the same source file; a file already in the remake's form, or one in a layer of the remake's formats, is read as
/// it is; an import is made once per content.
/// </summary>
public sealed class ImporterTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-import-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    /// <summary>
    /// The conversion of one source file (with its companions) in a fake installation: the converted files by logical path.
    /// </summary>
    async Task<Dictionary<string, byte[]>> Converted(params (string Path, byte[] Bytes)[] files)
    {
        var install = Path.Combine(root, "install-" + Guid.NewGuid().ToString("N"));
        foreach (var (path, bytes) in files)
        {
            var p = Path.Combine(install, "data", path);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllBytes(p, bytes);
        }
        var output = Path.Combine(root, "out-" + Guid.NewGuid().ToString("N"));
        await Converter.RunAsync(Installation.Open(install), output);
        var data = Path.Combine(output, "data");
        return Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(data, f).Replace('\\', '/'), File.ReadAllBytes, StringComparer.Ordinal);
    }

    /// <summary>
    /// A file system with a mod's layer holding the files, and a cache whose loader of <paramref name="extension"/> hands out
    /// the bytes it reads (with the importers the engine registers).
    /// </summary>
    static (VirtualFileSystem Vfs, AssetCache Cache) Mod(AssetKind kind, string extension, bool imports, params (string Path, byte[] Bytes)[] files)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new MemoryLayer("mod:testmod", files.Select(f => KeyValuePair.Create(f.Path, f.Bytes))) { Imports = imports });
        var loaders = new AssetLoaders();
        BaseImporters.Register(loaders);
        loaders.Register(new AssetLoader<Read>(kind, extension, s => new Read(s.Path, s.ReadAllBytes(), s)));
        return (vfs, new AssetCache(vfs, loaders));
    }

    sealed record Read(string Path, byte[] Bytes, AssetSource Source);

    static byte[] Tga(int width, int height, int bits, bool topLeft)
    {
        var b = new byte[18 + width * height * bits / 8];
        b[2] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(12), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(14), (ushort)height);
        b[16] = (byte)bits;
        b[17] = (byte)((bits == 32 ? 8 : 0) | (topLeft ? 0x20 : 0));
        for (int i = 18; i < b.Length; i++) b[i] = (byte)(i * 37);
        return b;
    }

    static byte[] Bmp() =>
        BmpWriter.WritePreview(3, 2, Enumerable.Range(0, 24).Select(i => (byte)(i * 11)).ToArray());

    // a 4 x 4 BC1 block in its three-colour mode (colour 0 below colour 1) whose index 3 is transparent: one-bit alpha
    static byte[] Bc1WithAlpha()
    {
        var block = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(block, 0x001f);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(2), 0xf800);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), 0b11_10_01_00_11_10_01_00_11_10_01_00_11_11_11_11);
        return DdsFile.Create(DdsFormat.Dxt1, 4, 4, new[] { block }).ToArray();
    }

    static byte[] FloatWav()
    {
        var samples = new[] { 0f, 0.5f, -0.5f, 1f, -1f, 0.25f };
        var w = new MemoryStream();
        var o = new BinaryWriter(w);
        o.Write("RIFF"u8); o.Write(36 + samples.Length * 4); o.Write("WAVE"u8);
        o.Write("fmt "u8); o.Write(16); o.Write((short)3); o.Write((short)1); o.Write(22050); o.Write(22050 * 4); o.Write((short)4); o.Write((short)32);
        o.Write("data"u8); o.Write(samples.Length * 4);
        foreach (var s in samples) o.Write(s);
        return w.ToArray();
    }

    static readonly Encoding Latin1 = Encoding.Latin1;

    // an original font: Windows-1252 ids (0xe4 is ä), padding, no unicode=1 and no page line
    static byte[] OriginalFont() => Latin1.GetBytes(
        "info face=\"Arial\" size=8 bold=0 italic=0 charset=\"ANSI\" stretchH=100 smooth=1 aa=2 padding=1,1,1,1 spacing=0,0\r\n" +
        "common lineHeight=8 base=6 scaleW=8 scaleH=8 pages=1\r\n" +
        "char id=65   x=0     y=0     width=3     height=4     xoffset=0     yoffset=1     xadvance=4     page=0\r\n" +
        "char id=228  x=4     y=4     width=3     height=3     xoffset=0     yoffset=2     xadvance=4     page=0\r\n");

    [Fact]
    public async Task APictureATextureASoundAFontAndATextTableLoadAsTheConversionMakesThem()
    {
        // .tga → .png, both origins and depths
        foreach (var (bits, topLeft) in new[] { (32, false), (24, true) })
        {
            var tga = Tga(3, 2, bits, topLeft);
            var converted = await Converted(("game/gfx/ramp.tga", tga));
            var (_, cache) = Mod(AssetKinds.Texture, ".png", imports: true, ("game/gfx/ramp.tga", tga));
            var read = cache.Load<Read>("game/gfx/ramp.tga", AssetKinds.Texture);
            Assert.Equal("game/gfx/ramp.png", read.Path);
            Assert.Equal(converted["game/gfx/ramp.png"], read.Bytes);
        }
        // .bmp → .png, found by a reference to the .png the conversion makes
        {
            var bmp = Bmp();
            var converted = await Converted(("game/gfx/picture.bmp", bmp));
            var (_, cache) = Mod(AssetKinds.Texture, ".png", imports: true, ("game/gfx/picture.bmp", bmp));
            Assert.Equal(converted["game/gfx/picture.png"], cache.Load<Read>("game/gfx/picture.png", AssetKinds.Texture).Bytes);
        }
        // .dds: BC1 with one-bit alpha → BC7 with its chain completed (a 3D texture's path)
        {
            var dds = Bc1WithAlpha();
            var converted = await Converted(("game/map/textures/spot.dds", dds));
            Assert.NotEqual(dds, converted["game/map/textures/spot.dds"]);
            var (_, cache) = Mod(AssetKinds.Texture, ".dds", imports: true, ("game/map/textures/spot.dds", dds));
            Assert.Equal(converted["game/map/textures/spot.dds"], cache.Load<Read>("game/map/textures/spot.dds", AssetKinds.Texture).Bytes);
            // the converted file in a mod's layer comes out unchanged, and the raw one in a layer of the remake's formats is read as it is
            (_, cache) = Mod(AssetKinds.Texture, ".dds", imports: true, ("game/map/textures/spot.dds", converted["game/map/textures/spot.dds"]));
            Assert.Equal(converted["game/map/textures/spot.dds"], cache.Load<Read>("game/map/textures/spot.dds", AssetKinds.Texture).Bytes);
            (_, cache) = Mod(AssetKinds.Texture, ".dds", imports: false, ("game/map/textures/spot.dds", dds));
            Assert.Equal(dds, cache.Load<Read>("game/map/textures/spot.dds", AssetKinds.Texture).Bytes);
        }
        // a float .wav → PCM16; a PCM16 one is not the importer's
        {
            var wav = FloatWav();
            var converted = await Converted(("game/sound/beep.wav", wav));
            var (_, cache) = Mod(AssetKinds.Sound, ".wav", imports: true, ("game/sound/beep.wav", wav), ("game/sound/pcm.wav", converted["game/sound/beep.wav"]));
            Assert.Equal(converted["game/sound/beep.wav"], cache.Load<Read>("game/sound/beep.wav", AssetKinds.Sound).Bytes);
            Assert.Null(cache.Load<Read>("game/sound/pcm.wav", AssetKinds.Sound).Source.Imported);
            Assert.Equal(1, cache.Imports.Imports);
        }
        // a .fnt with its _00.tga page → the converted font naming its .png page, the page read beside it from the import
        {
            var page = Tga(8, 8, 32, false);
            var converted = await Converted(("game/language/de/fonts/tiny.fnt", OriginalFont()), ("game/language/de/fonts/tiny_00.tga", page));
            var (_, cache) = Mod(AssetKinds.Font, ".fnt", imports: true, ("game/language/de/fonts/tiny.fnt", OriginalFont()), ("game/language/de/fonts/tiny_00.tga", page));
            var read = cache.Load<Read>("game/language/de/fonts/tiny.fnt", AssetKinds.Font);
            Assert.Equal(converted["game/language/de/fonts/tiny.fnt"], read.Bytes);
            Assert.Contains("unicode=1", Encoding.UTF8.GetString(read.Bytes));
            Assert.Equal(converted["game/language/de/fonts/tiny_00.png"], read.Source.ReadSibling("tiny_00.png"));
            // a converted font in a mod's layer is the remake's: read as it is
            (_, cache) = Mod(AssetKinds.Font, ".fnt", imports: true, ("game/language/de/fonts/tiny.fnt", converted["game/language/de/fonts/tiny.fnt"]));
            Assert.Null(cache.Load<Read>("game/language/de/fonts/tiny.fnt", AssetKinds.Font).Source.Imported);
        }
        // a Windows-1252 text table → UTF-8; one in UTF-8 (a mod's own) is not the importer's
        {
            var table = Latin1.GetBytes("key\tWärme\r\n");
            var converted = await Converted(("game/language/de/ui.txt", table));
            var (_, cache) = Mod(AssetKinds.TextTable, ".txt", imports: true, ("game/language/de/ui.txt", table), ("game/language/de/mine.txt", Encoding.UTF8.GetBytes("key\tKälte\r\n")));
            Assert.Equal(converted["game/language/de/ui.txt"], cache.Load<Read>("game/language/de/ui.txt", AssetKinds.TextTable).Bytes);
            Assert.Equal("key\tKälte\r\n", Encoding.UTF8.GetString(cache.Load<Read>("game/language/de/mine.txt", AssetKinds.TextTable).Bytes));
        }
    }

    /// <summary>
    /// An import is kept by its content: decoding the same file again imports nothing, a changed page imports the font again,
    /// and a cleared cache drops the imports.
    /// </summary>
    [Fact]
    public void AnImportIsMadeOncePerContentAndAgainWhenWhatItReadChanged()
    {
        var page = Tga(8, 8, 32, false);
        var (vfs, cache) = Mod(AssetKinds.Font, ".fnt", imports: true, ("fonts/tiny.fnt", OriginalFont()), ("fonts/tiny_00.tga", page));
        var entry = vfs.Find("fonts/tiny.fnt")!;
        var loader = cache.LoaderFor(entry, AssetKinds.Font);
        cache.Decode(loader, entry, AssetKinds.Font);
        cache.Decode(loader, entry, AssetKinds.Font);
        Assert.Equal(1, cache.Imports.Imports);
        // a layer on top with another page: the font's import asked for its page, so it is made again
        vfs.Mount(new MemoryLayer("mod:other", new[] { KeyValuePair.Create("fonts/tiny_00.tga", Tga(8, 8, 24, true)) }) { Imports = true });
        cache.Decode(loader, entry, AssetKinds.Font);
        Assert.Equal(2, cache.Imports.Imports);
        cache.Clear();
        Assert.Equal(0, cache.Imports.Count);
    }

    /// <summary>
    /// A mod's importer of an extension covers the engine's while it stands and goes with its owner.
    /// </summary>
    [Fact]
    public void AModsImporterCoversTheEnginesAndGoesWithIt()
    {
        var loaders = new AssetLoaders();
        BaseImporters.Register(loaders);
        Assert.Same(BaseImporters.Picture, loaders.Importer(".TGA"));
        var mine = new Upper();
        loaders.RegisterImporter(mine, "testmod");
        Assert.Same(mine, loaders.Importer(".tga"));
        Assert.Contains(loaders.Importers, i => i.Extension == ".tga" && i.Owner == "testmod");
        loaders.RemoveOwner("testmod");
        Assert.Same(BaseImporters.Picture, loaders.Importer(".tga"));
        Assert.Equal(new[] { ".bmp", ".dds", ".fnt", ".kex", ".pfx", ".tga", ".txt", ".wav" }, loaders.Importers.Select(i => i.Extension));
    }

    sealed class Upper : IAssetImporter
    {
        public string Name => "testmod.upper";
        public int Version => 1;
        public IReadOnlyList<string> Extensions { get; } = new[] { ".tga" };
        public ImportResult Import(ImportSource source) => new(source.Path, source.Bytes);
    }

    /// <summary>
    /// A particle effect and a model of the installation, shipped raw (as the installation holds them: encrypted containers),
    /// load as the conversion makes them: the effect's <c>.pfx.json</c>, the model's <c>.glb</c> with its textures resolved by the
    /// original's bare-name rule over the same files.
    /// </summary>
    [InstallFact]
    public void AnEffectAndAModelOfTheInstallationLoadAsTheConversionMakesThem()
    {
        var install = Installation.Open(InstallFactAttribute.Root!);
        var report = new ConversionReport();
        var jobs = Converter.Plan(install, report);
        var effect = jobs.First(j => j.Kind == "effect");
        var model = jobs.Where(j => j.Kind == "model").OrderBy(j => install.Get(j.Sources[0])!.Size).Skip(10).First();
        var output = Path.Combine(root, "out");
        var ctx = new ConversionContext(install, output, report);
        effect.Run(ctx);
        model.Run(ctx);
        byte[] Out(string path) => File.ReadAllBytes(Path.Combine(output, "data", path));

        // the installation's file names under the mod's layer (no bytes read from them), the raw files in the mod's layer
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", install.Data));
        vfs.Mount(new MemoryLayer("mod:testmod", new[] { effect.Sources[0], model.Sources[0] }
            .Select(p => KeyValuePair.Create(p, File.ReadAllBytes(install.FullPath(p))))) { Imports = true });
        var loaders = new AssetLoaders();
        BaseImporters.Register(loaders);
        loaders.Register(new AssetLoader<Read>(AssetKinds.Effect, ".pfx.json", s => new Read(s.Path, s.ReadAllBytes(), s)));
        loaders.Register(new AssetLoader<Read>(AssetKinds.Model, ".glb", s => new Read(s.Path, s.ReadAllBytes(), s)));
        var cache = new AssetCache(vfs, loaders);
        var pfx = cache.Load<Read>(effect.Sources[0], AssetKinds.Effect);
        Assert.Equal(effect.Sources[0] + ".json", pfx.Path);
        Assert.Equal(Out(effect.Sources[0] + ".json"), pfx.Bytes);
        var glb = cache.Load<Read>(model.Sources[0], AssetKinds.Model);
        var glbPath = model.Sources[0][..model.Sources[0].LastIndexOf('.')] + ".glb";
        Assert.Equal(glbPath, glb.Path);
        Assert.Equal(Out(glbPath), glb.Bytes);
    }
}
