using Core.Game.Rendering.Buildings;
using Godot;
using Xunit;

namespace Sadk.Tests.Renderer;

/// <summary>
/// A ground decal's mesh seen from above as a picture (<see cref="DecalPicture"/>, renderer.md §13.1 "Ground decal"): the
/// picture a Godot <c>Decal</c> projects onto the terrain.
/// </summary>
public sealed class DecalPictureTests
{
    // a texture of w × h texels whose colour says where it was read: red = column, green = row (as bytes), blue 200, alpha 255
    static byte[] Gradient(int w, int h)
    {
        var b = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                b[o] = (byte)x; b[o + 1] = (byte)y; b[o + 2] = 200; b[o + 3] = 255;
            }
        return b;
    }

    // a square of side s at the model's origin as two triangles, its texture coordinates 0..1 with u along +x, v along +z
    static (Vector3[] P, Vector2[] Uv) Square(float s) => (
        new[] { new Vector3(0, 0, 0), new Vector3(s, 0, 0), new Vector3(0, 0, s), new Vector3(s, 0, 0), new Vector3(s, 0, s), new Vector3(0, 0, s) },
        new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });

    static (byte R, byte G, byte B, byte A) Texel(DecalPicture p, int x, int y)
    {
        int o = (y * p.Width + x) * 4;
        return (p.Rgba[o], p.Rgba[o + 1], p.Rgba[o + 2], p.Rgba[o + 3]);
    }

    [Fact]
    public void ASquareMappedOnceOverItsTextureGivesThatTextureAtItsDensity()
    {
        var (p, uv) = Square(4);
        var pic = DecalPicture.Bake(p, uv, 64, 64, Gradient(64, 64))!;
        // 64 texels over 4 units: 16 a unit, so 64 × 64
        Assert.Equal((64, 64), (pic.Width, pic.Height));
        Assert.Equal(new Vector2(0, 0), pic.Min);
        Assert.Equal(new Vector2(4, 4), pic.Max);
        // the top row is the box's −z edge (v = 0), the left column its −x edge (u = 0): the texel (x, y) reads the texture
        // near (x, y); every texel is covered whole
        foreach (var (x, y) in new[] { (5, 3), (40, 10), (60, 60), (12, 50) })
        {
            var t = Texel(pic, x, y);
            Assert.InRange(t.R, x - 1, x + 1);
            Assert.InRange(t.G, y - 1, y + 1);
            Assert.Equal(200, t.B);
            Assert.Equal(255, t.A);
        }
    }

    [Fact]
    public void WhatTheMeshDoesNotCoverIsClearAndTakesTheColourBesideIt()
    {
        // one triangle: the half of the square below its diagonal x + z = 4 is covered, the other half is not
        var p = new[] { new Vector3(0, 0, 0), new Vector3(4, 0, 0), new Vector3(0, 0, 4) };
        var uv = new[] { new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f) };
        var src = new byte[8 * 8 * 4];
        for (int i = 0; i < 64; i++) { src[4 * i] = 90; src[4 * i + 1] = 40; src[4 * i + 2] = 10; src[4 * i + 3] = 255; }
        // a single texture point: the density falls back to the fewest texels a side
        var pic = DecalPicture.Bake(p, uv, 8, 8, src)!;
        Assert.Equal((DecalPicture.MinSize, DecalPicture.MinSize), (pic.Width, pic.Height));
        int n = pic.Width;
        Assert.Equal(255, Texel(pic, 0, 0).A);
        Assert.Equal(0, Texel(pic, n - 1, n - 1).A);
        // the uncovered corner carries the covered colour, so filtering at the edge draws no dark rim
        Assert.Equal((90, 40, 10), (Texel(pic, n - 1, n - 1).R, Texel(pic, n - 1, n - 1).G, Texel(pic, n - 1, n - 1).B));
        // a texel the diagonal crosses is covered in part
        Assert.InRange(Texel(pic, n / 2, n / 2 - 1).A, 1, 254);
    }

    [Fact]
    public void TwoTrianglesSharingAnEdgeCountItsSamplesOnce()
    {
        // the square's diagonal runs through texel samples: each sample belongs to one triangle, so no texel is over-covered
        // and the texels along the diagonal are as opaque as the rest
        var (p, uv) = Square(2);
        var pic = DecalPicture.Bake(p, uv, 16, 16, Gradient(16, 16))!;
        for (int y = 0; y < pic.Height; y++)
            for (int x = 0; x < pic.Width; x++)
                Assert.Equal(255, Texel(pic, x, y).A);
    }

    [Fact]
    public void AMeshWithoutAreaFromAboveGivesNoPicture()
    {
        // a wall: all its corners on one line seen from above
        var p = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 3, 0) };
        var uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1) };
        Assert.Null(DecalPicture.Bake(p, uv, 4, 4, Gradient(4, 4)));
        Assert.Null(DecalPicture.Bake(Array.Empty<Vector3>(), Array.Empty<Vector2>(), 4, 4, Gradient(4, 4)));
    }
}
