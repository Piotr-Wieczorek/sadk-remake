# Terrain normal maps: prototypes

Prototypes for richer terrain relief from the original's own pattern normal maps (sadk-resurrected
`docs/remake/renderer.md` §25 item 3 has the results and the plan). Nothing here is part of the game or the build. They need
Python 3 with numpy (and Pillow for `normal_proto.py`) and read the decrypted game data.

| File | What |
|---|---|
| `normal_proto.py` | One map: integrates a weak normal map (A4R4G4B4) to a height field (Frankot-Chellappa, periodic), upsamples it to the diffuse's resolution with a light low-pass, derives normals again and writes previews (height, lit grey, lit albedo). `normal_proto.py <normal.dds> <diffuse.dds> <out dir> <nrmScale> <texScale>` |
| `rebuild_normals.py` | All drawn terrain patterns (types 0, 1, 3): the same rebuild with a strength, written as a data-only mod that overrides the maps (BC5, or A8R8G8B8 where the alpha is used). `rebuild_normals.py <decrypted game folder> <mod folder> <strength> [height]`; with `height` every map is A8R8G8B8 with a parallax height in its blue. Load the mod with `--mod-dir=<mod folder> --enable=<its id>`. |
| `parallax-trial.patch` | The trial shader: parallax occlusion mapping (16 steps, depth `TERRAIN_PARALLAX_DEPTH`) from the blue of the `height` maps, behind `TERRAIN_PARALLAX` in the plain, specular and under-water wrappers. Made against b57b0e3; applies to master 7562479. Godot's `NORMAL_MAP` rebuilds z, so the blue is free. |
