# PbrPrototype

A prototype for generating PBR maps from a single picture on the player's machine, after the first-start conversion. It
lives outside `Sadk.sln` and ships with nothing.

**State:** the PBR generation is the live part. The AI upscaling (`Pbr.Upscale`, the UI and bake-off modes) is
**abandoned**: see "Abandoned: AI upscaling" below. Keep its code for reference; do not build on it.

| Project | What |
|---|---|
| `Pbr.Core` | Portable SIMD on `System.Numerics.Vector<T>` (`Simd.cs`; no platform intrinsics), images as 32-bit float planes, DDS (BCnEncoder.Net) and PNG/JPEG/BMP (StbImageSharp) reading, PNG writing; filters (Gaussian: exact up to sigma 4, three box passes above; Lanczos-3; Scharr); the generators: de-lighting, height from difference-of-Gaussian bands, normals, fast AO, roughness |
| `Pbr.Upscale` | **Abandoned.** `PthReader` (a `.pth` read by a restricted unpickler), `EsrganOnnx` (the old ESRGAN RRDBNet as an ONNX graph written in code), `Upscaler` (tiled ONNX Runtime runner) |
| `Pbr.Proto` | The command line runner and its modes (below) |
| `viewer/` | `ui.html`, `bake.html`: the abandoned upscaler's viewers |

## The generators (`Pbr.Core/Generators.cs`, version 1)

All parameters are relative to the image's width, so the same defaults give the same look at any resolution; with
"tileable" every filter wraps at the edges.

| Map | Method |
|---|---|
| Base colour | De-lighting: the colour divided by a wide blur of its luminance (sigma 7 % of the width), times the mean, blended by strength 0.8 |
| Height | Luminance (perceptual) in difference-of-Gaussian bands at sigma 1, 2 .. 32 texels of a 512-wide texture, weights 0.25, 0.5, 0.8, 1.0, 0.8, 0.4; detail finer than the first band weighted 0.04 per octave; stretched over the 1st .. 99th percentile |
| Normal | Scharr gradient of the height, `normalize(-s dh/dx, +s dh/dy, 1)` (OpenGL, as Godot), strength 6 per 256 texels of width |
| AO | `clamp(1 - 6 * mean over radii 2, 4, 8, 16 of max(0, blur(h) - h))` |
| Roughness | `0.72 + 0.8 (0.5 - high-pass luminance) + 2.0 * local standard deviation` |

Every per-pixel loop, both blurs and the normals run on `Vector<float>` (4 lanes on NEON, 8 on AVX2, 16 on AVX-512),
in parallel over rows or chunks. The box blur's running sums go down the columns, a vector of neighbouring columns at
once, and the horizontal direction is the same on the transposed plane. The percentile stretch finds its exact order
statistics with a 65,536-bin histogram instead of a sort. The sRGB curves use `Vector.Exp`/`Vector.Log`.

Results need not be identical across CPUs: the maps are textures, nothing in the game logic depends on them (the
maintainer, 2026-12-17). `PBR_BENCH=<folder>` times each stage (best of 3) and compares the maps with a saved reference
(`PBR_BENCH_SAVE=1` saves one); the vectorised code stays within 0.2 of an 8-bit step of the scalar version it replaced.

| Texture (game PC, 24 logical cores, 8 lanes) | Scalar | Vectorised |
|---|---|---|
| Building atlas 512² | 75 ms | 13 ms |
| Ground 1024² | 198 ms | 43 ms |
| Ground tiled to 4096² | 2,424 ms | 744 ms |

A 4096² blur at sigma 287 takes 67 ms; the box passes stay within 2 8-bit steps of the exact Gaussian.

Open points: AO comes out too dark on some textures, roughness nearly white on most; no masks yet (baked shadows still
become false depth); the comparison against the remake's own normal maps in the running game (the brief's decision
point) is not done.

## Running

```bash
cd tools/PbrPrototype
dotnet build Pbr.Proto -c Release -m:2
# arguments: [converted data/game folder, "" = the first conversion in the remake's user folder] [output folder]
dotnet run --project Pbr.Proto -c Release --no-build -- "" ~/scratch/pbr-out
```

Without a mode variable it writes `comparison.html`: five textures (bakery, stone wall, door, rock and pavement
ground) with their generated maps, a relightable before/after (the texture with the remake's current normals, from
`Sadk.Formats` `ReliefMaps`, against the prototype's maps) and the maps side by side. Serve the output folder with any
local web server. `PBR_TUNE=1` measures the box blur against the exact one and the normals' tilt at 1× and 4×.

## Abandoned: AI upscaling

The upscale was meant for the UI only (textures were judged good enough at SAdK's top-down zoom). The bake-off chose
4x-UltraSharpV2 (DAT2, CC-BY-NC-SA-4.0) for the look, but it is far too slow to ship:

| Machine | Source pixels/s | Whole UI set (89 images, 42.6 M pixels) |
|---|---|---|
| RTX 4080 Super, DirectML | 22,500 | 32 min |
| 24-thread desktop CPU | 1,700 | about 7 h |

4x-UltraSharp (ESRGAN) is about seven times faster but still minutes on a strong GPU and hours on a CPU; on Linux the
build has no GPU runtime at all (DirectML is Windows-only). The models are not here (licences forbid redistribution).
The modes still exist: `PBR_UI_MODEL`, `PBR_BAKE`, `PBR_MODEL` (AI columns and the chain "upscale, then PBR" on the
comparison page), `PBR_MONTAGE`; `PBR_EP=dml|cpu` picks the runtime.
