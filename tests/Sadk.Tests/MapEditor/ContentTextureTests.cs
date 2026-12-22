using Core.MapEditor;
using Core.MapEditor.Content;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Formats.Images;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The map's own textures and sounds without a screen (docs/remake/map-editor.md §4.4, §4.2): the relief maps generated as
/// renderer.md §25 item 3 makes them, the BC4 depth codec, the stored maps, and the content mod written and read back to the same
/// bytes.
/// </summary>
public sealed class ContentTextureTests
{
    // a tiling picture: soft stones on a ground, every texel its own value
    internal static RgbaImage Stones(int side, int seed = 7)
    {
        var img = new RgbaImage(side, side);
        var rnd = new Random(seed);
        var centres = Enumerable.Range(0, 12).Select(_ => (X: rnd.NextDouble() * side, Y: rnd.NextDouble() * side, R: side * (0.06 + rnd.NextDouble() * 0.08))).ToList();
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                double h = 0;
                foreach (var c in centres)
                {
                    double dx = Math.Abs(x - c.X), dy = Math.Abs(y - c.Y);
                    dx = Math.Min(dx, side - dx);
                    dy = Math.Min(dy, side - dy);
                    double d = Math.Sqrt(dx * dx + dy * dy) / c.R;
                    if (d < 1) h = Math.Max(h, Math.Sqrt(1 - d * d));
                }
                int i = (y * side + x) * 4;
                img.Pixels[i] = (byte)(90 + 110 * h);
                img.Pixels[i + 1] = (byte)(80 + 100 * h);
                img.Pixels[i + 2] = (byte)(60 + 80 * h);
                img.Pixels[i + 3] = 255;
            }
        return img;
    }

    [Fact]
    public void Bc4KeepsAChannel()
    {
        var img = Stones(64);
        var dds = DdsFile.Create(DdsFormat.Bc4, 64, 64, [DdsFile.EncodeLevel(DdsFormat.Bc4, img)]).ToArray();
        var back = DdsFile.Parse(dds);
        Assert.Equal(DdsFormat.Bc4, back.Format);
        var decoded = back.DecodeLevel(0);
        int worst = 0;
        long sum = 0;
        for (int i = 0; i < 64 * 64; i++)
        {
            int d = Math.Abs(decoded.Pixels[i * 4] - img.Pixels[i * 4]);
            worst = Math.Max(worst, d);
            sum += d;
        }
        // eight steps over a block's range: at most half a step off
        Assert.True(worst <= 8 && sum / (64.0 * 64) < 2, $"largest error {worst}, mean {sum / (64.0 * 64):F2}");
    }

    [Fact]
    public void ANormalMapIntegratesToTheHeightItWasMadeFrom()
    {
        var picture = Stones(128);
        var height = ReliefMaps.HeightFromPicture(picture);
        var normals = ReliefMaps.Normals(height, 128, 128, 16, green: 1);
        var (back, green) = ReliefMaps.HeightFromNormals(normals);
        Assert.Equal(1, green);
        // the integrated height correlates with the one the normals were made from (it is the same up to an offset and smoothing)
        double ma = height.Average(), mb = back.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < height.Length; i++)
        {
            ab += (height[i] - ma) * (back[i] - mb);
            aa += (height[i] - ma) * (height[i] - ma);
            bb += (back[i] - mb) * (back[i] - mb);
        }
        Assert.True(ab / Math.Sqrt(aa * bb) > 0.9, $"correlation {ab / Math.Sqrt(aa * bb):F3}");
        // and the other sense of green is found as well
        var flipped = new RgbaImage(128, 128, (byte[])normals.Pixels.Clone());
        for (int i = 0; i < 128 * 128; i++) flipped.Pixels[i * 4 + 1] = (byte)(255 - flipped.Pixels[i * 4 + 1]);
        Assert.Equal(-1, ReliefMaps.HeightFromNormals(flipped).Green);
    }

    /// <summary>
    /// The base game's terrain normal maps integrate best with green +1 (<see cref="TextureMaking.Green"/>).
    /// </summary>
    [Heavy]
    [Fact]
    public void TheBaseGamesNormalMapsHaveGreenUp()
    {
        if (!MatchKit.Available) return;
        int checkedMaps = 0;
        foreach (var name in new[] { "z_meadow_00_n.dds", "l_meadow_00_n.dds", "h_rock_00_n.dds", "l_rock_00_n.dds", "s_rock_00_n.dds" })
        {
            if (MatchKit.Vfs.Resolve($"game/map/textures/{name}", AssetKinds.Texture) is not { } e) continue;
            var dds = DdsFile.Parse(MatchKit.Vfs.ReadAllBytes(e));
            if (!ReliefMaps.IsPowerOfTwo(dds.Width) || !ReliefMaps.IsPowerOfTwo(dds.Height)) continue;
            var (_, green) = ReliefMaps.HeightFromNormals(dds.DecodeLevel(0), rebuildZ: dds.Format == DdsFormat.Bc5);
            Assert.True(green == TextureMaking.Green, $"{name}: green {green}");
            checkedMaps++;
        }
        Assert.True(checkedMaps >= 3, $"{checkedMaps} maps found");
    }

    [Fact]
    public void GeneratedMapsComeFromWhatIsGiven()
    {
        var picture = Stones(64);
        var none = TextureMaking.Maps(picture, ReliefSource.None, null, ReliefSource.None, null, 8);
        Assert.Null(none.Normal);
        Assert.Null(none.Depth);
        var both = TextureMaking.Maps(picture, ReliefSource.Generated, null, ReliefSource.Generated, null, 8);
        Assert.Equal((64, 64), (both.Normal!.Width, both.Depth!.Height));
        // a depth from a given normal map; a normal map from a given depth map
        var fromNormal = TextureMaking.Maps(picture, ReliefSource.Given, both.Normal, ReliefSource.Generated, null, 8);
        Assert.Same(both.Normal, fromNormal.Normal);
        Assert.NotNull(fromNormal.Depth);
        var fromDepth = TextureMaking.Maps(picture, ReliefSource.Generated, null, ReliefSource.Given, both.Depth, 8);
        Assert.Same(both.Depth, fromDepth.Depth);
        Assert.NotNull(fromDepth.Normal);
        Assert.Throws<ArgumentException>(() => TextureMaking.Maps(picture, ReliefSource.Given, Stones(32), ReliefSource.None, null, 8));
        Assert.Equal((256, 512, 1024, 1024, 4), (TextureMaking.SideFor(300), TextureMaking.SideFor(384), TextureMaking.SideFor(900), TextureMaking.SideFor(4000), TextureMaking.SideFor(1)));
    }

    [Fact]
    public void AStoredTextureHasItsFormatsAndChains()
    {
        var picture = Stones(64);
        var maps = TextureMaking.Maps(picture, ReliefSource.Generated, null, ReliefSource.Generated, null, 8);
        var t = TextureMaking.Make(new OwnTexture { Key = "stones", Picture = [] }, maps);
        foreach (var (bytes, format) in new[] { (t.Picture, DdsFormat.Bc7), (t.Normal!, DdsFormat.Bc5), (t.DepthMap!, DdsFormat.Bc4) })
        {
            var dds = DdsFile.Parse(bytes);
            Assert.Equal(format, dds.Format);
            Assert.Equal(MipChain.FullLength(64, 64), dds.Faces[0].Count);
        }
        Assert.Equal(TextureMaking.Colour(picture), t.Picture);
    }

    internal static OwnContent Sample()
    {
        var id = OwnContent.IdOf(new Guid("0123456789abcdef0123456789abcdef"));
        var maps = TextureMaking.Maps(Stones(32), ReliefSource.Generated, null, ReliefSource.Generated, null, 8);
        var stones = TextureMaking.Make(new OwnTexture
        {
            Key = "stones", Names = new SortedDictionary<string, string> { ["de"] = "Steine", ["en"] = "Stones" },
            ForBuilding = true, ForPlanting = true, MiniMapColor = new Rgba(120, 100, 80, 255), TexScale = 0.1f, NrmScale = 0.05f, Depth = 0.5f,
            Type = 0, Transition = 1, Picture = [],
        }, maps);
        var flat = TextureMaking.Make(new OwnTexture { Key = "flat", Blocked = true, Picture = [] }, maps with { Normal = null, Depth = null });
        var wind = new OwnSound
        {
            Key = "wind", Names = new SortedDictionary<string, string> { ["en"] = "Wind" }, Audio = WavTone(), Extension = "wav",
            Range = 40, Volume = 80, Priority = 100,
        };
        return new OwnContent(id, [stones, flat], [wind]);
    }

    internal static byte[] WavTone()
    {
        var samples = new short[800];
        for (int i = 0; i < samples.Length; i++) samples[i] = (short)(8000 * Math.Sin(i * 2 * Math.PI / 40));
        return Sadk.Formats.Audio.WavFile.WritePcm16(samples, 1, 8000);
    }

    [Fact]
    public void TheContentModIsTheSameBytesAndReadsBack()
    {
        var content = Sample();
        var files = content.Files();
        Assert.Equal(files.Keys, Sample().Files().Keys);
        Assert.All(files, f => Assert.Equal(f.Value, Sample().Files()[f.Key]));
        Assert.Contains($"assets/game/map/textures/{content.ModId}/stones_n.dds", files.Keys);
        Assert.DoesNotContain($"assets/game/map/textures/{content.ModId}/flat_n.dds", files.Keys);

        using var layer = new MemoryLayer("test", files);
        var back = OwnContent.Read(content.ModId, layer);
        var again = back.Files();
        Assert.Equal(files.Keys, again.Keys);
        Assert.All(files, f => Assert.Equal(f.Value, again[f.Key]));
        var stones = back.Texture("stones")!;
        Assert.Equal(("Steine", true, false, 0.1f, 0.05f, 0.5f, 1), (stones.Names["de"], stones.ForBuilding, stones.Blocked, stones.TexScale, stones.NrmScale, stones.Depth, stones.Transition));
        Assert.Equal((40f, 80, "wav"), (back.Sound("wind")!.Range, back.Sound("wind")!.Volume, back.Sound("wind")!.Extension));

        // carried by the map as any mod: the package's copy gives the content back, the same bytes for the same content
        var mods = content.ApplyTo(MapMods.None);
        Assert.Equal(MapModUse.Carried, mods.UseOf(content.ModId));
        Assert.Equal(mods.Files.Values.Single(), Sample().ApplyTo(MapMods.None).Files.Values.Single());
        Assert.False(mods.Brings.Mods.Single().Source.HasCode);
        var read = OwnContent.Of(mods)!;
        Assert.Equal(files.Keys, read.Files().Keys);
        Assert.True(content.Without("stones").Without("flat").Without("wind").ApplyTo(mods).IsEmpty);
    }

    /// <summary>
    /// A picture changed changes the mod's content hash (mod.xml names the digest of its files), so the map's mod set is loaded again.
    /// </summary>
    [Fact]
    public void AChangedPictureChangesTheContentHash()
    {
        var content = Sample();
        var other = content.With(content.Texture("stones")! with { Picture = TextureMaking.Colour(Stones(32, seed: 9)) });
        Assert.Equal(content.Files()["defs/content.xml"], other.Files()["defs/content.xml"]);
        Assert.NotEqual(content.Source().ContentHash, other.Source().ContentHash);
        Assert.Equal(content.Source().ContentHash, Sample().Source().ContentHash);
    }

    [Fact]
    public void KeysAreMadeFromNames()
    {
        var c = Sample();
        Assert.Equal(("stones_2", "rough_gravel", "texture", "texture2nd"),
            (c.FreeKey("Stones", "texture"), c.FreeKey("Rough Gravel!", "texture"), c.FreeKey("€€", "texture"), c.FreeKey("2nd", "texture")));
        Assert.True(OwnContent.IsOwnId(c.ModId));
        Assert.False(OwnContent.IsOwnId("map.mine"));
    }
}
