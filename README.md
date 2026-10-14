# sadk-remake

Remake of *Die Siedler: Aufbruch der Kulturen* (2008). Local only for now.

Design: `../sadk-resurrected/docs/remake-architecture.md`. Behaviour: `../sadk-resurrected/docs/sim/`.

## Layout

| Path | What |
|---|---|
| `src/Sadk.Formats/` | Readers for the original's files, no engine dependency: `.KEX` scenes (`Kex/`, with the client's load-time bake) and the encrypted data files (`Container/`). |
| `src/Sadk.Viewer/` | Redot project: model viewer for `.KEX` files (first milestone). |
| `tools/KexCheck/` | Reads every `.KEX` and decrypts every encrypted file of an installation; with a second folder, compares the decryption byte by byte. |

## Model viewer

Needs **Redot 26.2 (.NET build)** and a **.NET SDK 8 or newer**.

On Windows: open Redot, *Import*, choose `\\janick-minisrv\janick\projects\sadk-remake\src\Sadk.Viewer\project.godot`,
then run it (F5). The first run builds the C# code.

The viewer looks for the game in `E:\Program Files (x86)\Ubisoft\Die Siedler - Aufbruch der Kulturen`, then the same
path on `C:`, then `~/sadk_game`. Another folder: environment variable `SADK_INSTALL`, or the argument
`-- --install=<folder>` (the folder that holds `data`).

- Left: every `.KEX` file of the installation; the filter field matches any part of the path.
- A mesh file without a skeleton (settlers: `game/character/meshes`) gets the first skeleton from its folder or the
  sibling folders that has every bone its meshes name (`game/character/models/settler_model.KEX`).
- *Animation* lists the animations of the file itself, of a folder named after it (a building's door and work
  animations) and of the neighbouring folders, where most of the tracks name bones of that skeleton; they loop.
- Left drag turns, right drag moves, the wheel zooms.

Known limits: both sides of every triangle are drawn (the winding is not settled yet); only the `DiffuseColor`
texture is used. Settler textures are colour-index maps (`*_colorindices_luminance.dds`), which the game colours
through a palette, so settlers look green and blue here.

Unattended check (used during development, with a virtual display on Linux):

```
redot --path src/Sadk.Viewer -- --model=game/character/meshes/bavarian_baker_mesh.KEX --anim=60 --time=0.3 --shot=out.png
```

### Building on Linux

The Redot SDK packages come with the editor download; register them once:

```
dotnet nuget add source ~/tools/redot-26.2/GodotSharp/Tools/nupkgs -n redot-26.2
dotnet build src/Sadk.Viewer/Sadk.Viewer.sln
dotnet run --project tools/KexCheck -c Release -- ~/sadk_game/data ~/sadk_game_decrypted
```

On Windows the Redot editor registers its own copy of those packages when it starts. If a build reports that
`Redot.NET.Sdk` cannot be found, run the same `dotnet nuget add source` with the editor's
`GodotSharp\Tools\nupkgs` folder.
