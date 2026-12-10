# The map editor [draft]

The remake's map editor: making and changing maps for the remake, and the map package's new capabilities that come
with it (bundled mods, C# map scripts). A draft of the maintainer's plan (2026-12-10), not complete; the UI follows a
contributor's sketch. Decisions still open are listed in §8.

Related: the original's own editor, hidden in the client, is specified in [sadk-resurrected `docs/sim/map-editor-devtools.md`](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/map-editor-devtools.md)
(tool modes, brushes, generators, batch editing, saving); map packages in [assets.md](assets.md) §7; mod packages and
trust in [mods.md](mods.md); map scripts in [lua.md](lua.md).

## 1. Where it lives

- The editor is a built-in mod of its own, `core.mapeditor` (the maintainer, 2026-12-10), beside `core.game` and
  `core.mainmenu` ([mods.md](mods.md) §11a): always loaded, built on `core.game`. It takes in the map viewer:
  `tools.mapviewer` (a shipped mod today) becomes the editor's view, so looking at a map and editing it are one screen.
- The main menu opens it (`core.mainmenu`'s Extras panel, where the map viewer is today); "Exit editor" returns there.
- It edits through the engine's and `core.game`'s systems, as the original's editor edits through `NLogic::Edit` with the
  logic tick stopped (batch editing, map-editor-devtools.md §3.2): placing a building, a tree or a resource uses the
  same placement and validity rules as the game (§3.10 there), so a map that the editor accepts is a map the game runs.
- Its UI is layout XML like every moddable UI (no `.tscn`, the design rule "UI from layouts"), and its parts are open
  registries: a mod adds categories, brushes, generator settings, menu entries and panels.

## 2. The screen [draft, a contributor's sketch]

```
+-----------------------------------------------------------------+------------------+
| Toolbar: File  Generate  Edit  View  Tools  Move to  Help       |                  |
+-----------------------------------------------------------------+     Minimap      |
| Icons (a bar of tool icons; can also stand vertically)          |   (resizable)    |
+----------------+------------------------------------------------+------------------+
| Add | Brushes  |                                                                   |
+----------------+                                                                   |
| Category       |                                                                   |
+----------------+                       the map view                                |
| Selection      |                                                                   |
|                |                                                   +--------------+ |
|                |                                                   | Currently    | |
|                |                                                   | used tool    | |
|                |                                                   +--------------+ |
+----------------+-------------------------------------------------------------------+
| Status bar                                                                         |
+------------------------------------------------------------------------------------+
```

| Region | What it holds |
|---|---|
| toolbar | the menus of §3 |
| icon bar | the tools as icons, horizontal under the toolbar or vertical at a side |
| Add / Brushes | two tabs: things placed one at a time, and tools painted over an area (§4) |
| Category | the kinds of the open tab (buildings, trees, doodads, …; elevation, ground pattern, scatter, …) |
| Selection | the entries of the chosen category: the types, presets or sub-tools to use (the original's element list, `RefillElementList` S 00608160) |
| map view | the game's renderer on the map, with the editor's overlay (the original's editor overlay, map-editor-devtools.md §3.12) |
| minimap | the map from above, resizable; a click moves the view |
| currently used tool | the active tool's options (brush size, strength, height, the player a building belongs to, …) |
| status bar | the cell under the cursor, its height and ground, the active tool's hint, messages |

## 3. Menus [draft]

**File**

| Entry | |
|---|---|
| New | an empty map of a chosen size and ground |
| Open | a map package: an original map (converted, `.s2m` inside) or a remake map |
| Save as | the map in the remake's own format (§6) |
| Render map | an image of the whole map from above (the package's `preview.png`, or a larger image to a file) |
| the four maps opened last | |
| Exit editor | back to the main menu |

**Generate**

| Entry | |
|---|---|
| Settings | the generator's parameters |
| Generate map | a new map from the settings. The original has two generators: the image-driven "Infomap" tool and an unreachable noise terrain generator (map-editor-devtools.md §3.11, `TerrainGenerator` S 006b0e60); the remake ports both and lets mods add generators |

**Edit**

| Entry | |
|---|---|
| Undo, Redo | every edit undoable (§5) |
| Environment | the map's environment: sky dome, light, fog, environment spheres (`world/environment.xml`) |
| Mirror map | the map mirrored or turned, for fair multiplayer maps; [TODO] which axes and what happens to start positions, players' objects and ship routes |
| Resize map | a new width and height, with the cut or added border |
| Water shader | the map's water look |
| Replace objects | every object of one type replaced by another (trees, doodads, animals), on the whole map or a selection |
| Logical editor | [TODO] see §8 |
| Use pre-made logical editor preset | [TODO] see §8 |

**View** (each entry a check box)

| Entry | Shows |
|---|---|
| Toolbar, Status bar, Object list | the screen's bars and the left panel (§2) |
| Start positions | the players' start positions |
| Ambient sounds | the ambient sound sources and their ranges |
| Blocked heights | the cells too steep to build or walk on |
| Resources | the ground resources (ore, coal, stone, gold, water, fish) |
| Building spots | where a building of each size may stand |
| Minimap | the minimap (§2) |
| Logical grid | the grid of everything the cells carry: ground patterns (textures), resources, deposits, buildings, … |
| Detailed grid | the grid of the heights and the doodads |
| Deposits, Doodads, Animals | these objects on the map (to see the ground under them) |
| Ghost object (add mode) | the object about to be placed, at the cursor |
| Fog | the map's fog (`world/environment.xml`) |

Several overlays have an original counterpart in the original's editor overlay and info map (map-editor-devtools.md
§3.12; the build-place icons, `buildicons.gdshader`).

**Tools**

| Entry | |
|---|---|
| Check map | the map's checks: the original's "Validate Map" (map-editor-devtools.md §2.3, tool 7) and the remake's own (every start position usable, …), with the problems listed and each one shown on the map |
| Game speed | 0.1, 0.25, 0.5, 1 (standard), 2, 5, 10: how fast the world runs in the editor (animals, water, ambient life) |
| Mesh settings | Logical or Detailed: the grid the tools work on and snap to (see the View menu's grids) |
| Hardware cursor | the system's mouse pointer instead of the game's drawn one |
| Statistics | the map's figures: objects by kind, resources and deposits, per player's start area |

**Move to**

| Entry | |
|---|---|
| Centre of map | the view to the map's centre |
| Player 1, Player 2, … | the view to that player's start position, one entry per player of the map |

**Help**: Help.

## 4. Editing modes and tools [draft]

The editor is always in one editing mode, chosen in the icon bar or by its key; the left panel and the current tool's
panel show what the mode works with.

| Mode | Key | What a click or a stroke does |
|---|---|---|
| Add | A | places the selected object (building, tree, doodad, animal, resource, …; the ghost object shows it at the cursor) |
| Remove | R | removes the objects under the cursor or the brush |
| Heights | H | raises, lowers, flattens or smooths the ground (the original's Elevations, map-editor-devtools.md §3.4) |
| Brushes | B | paints the selected brush: ground patterns, scatter presets, the whole-map tools |
| Copy | C | copies a part of the map and pastes it (the original's CopyPaste, §3.7, with its presets) |
| Fill | F | fills an area with a ground pattern or an object kind |
| Start positions | S | sets the players' start positions |
| Rotate | O | turns the object under the cursor |
| Harbours | | places harbours and their ship routes (the original's Harbors and ShipRoutes, §3.6) |
| Cliff mode | | [TODO] cliffs: steep edges drawn as a line, or the cliff patterns and doodads placed along it |

[TODO] keys for Harbours and Cliff mode; whether Heights, Fill and Cliff mode keep the original's terrain recomputation
(§3.3: what a height change recomputes).

The original's tool modes (map-editor-devtools.md §2.3, §3.4–§3.8) are ported complete and sorted into the two tabs:

| Tab | Categories |
|---|---|
| Add | start positions, buildings, trees, stones, resources, doodads, animals, harbours, ship routes, spawn points, ships, chests, ambient sounds, players |
| Brushes | elevations, ground patterns, the whole-map tools (forest, stones, fill with grass, sea ground, mountain, fish), scatter presets (`scripts\editor\scatter.lua`), copy and paste presets (`copypaste.lua`, `copypaste.dat`), validate map |

[TODO] the remake's own additions: a selection tool (for copy, paste, replace and mirror on a part of the map), smoothing,
and the terrain types and materials mods add (renderer.md principle 13).

## 5. Undo [draft]

The original's editor has no undo. The remake's: every edit is an editor operation that knows its inverse (the cells and
objects it changed, as they were), kept on a history; Undo applies the inverse, Redo the operation again. A brush stroke
is one operation from press to release. Whole-map operations (generate, resize, mirror, replace) keep the map's
sections they change. [TODO] the history's size and whether it survives a save.

## 6. The map format and the package [draft]

A map made or saved by the editor is a map package (`<name>.sadkmap`, [assets.md](assets.md) §7) in the remake's own
format ([assets.md](assets.md) §7.2): a list of named, versioned sections, each owned by a system, so mods' layers fit in
and a section of a missing mod is kept and written back unchanged. Original maps open from their `.s2m` and are saved
in the remake's format; the editor writes no `.s2m` (no compatibility with the original's game, the maintainer
2026-12-10).

New in the package, set in the editor's map settings:

### 6.1 Mods: embedded or required

For each mod the map uses, the map's author chooses:

- **embed**: a copy goes into the package (`mods/<id>/` or `mods/<id>.zip`), and the map brings it wherever it goes
  ([assets.md](assets.md) §7.1: when it loads, its order after the player's mods, its identity in the map's content
  hash, the trust rule);
- **require**: the package names it (`RequiredMods` in `map.xml`: id, version range, optionally the content hash), and a
  player without it is told which mod to install (assetshare, milestone 4, may fetch it).

[TODO] an installed mod with the same id as an embedded one (assets.md §7.1 "Open").

### 6.2 Map scripts in C#

A remake map's script may be C# (the maintainer: C# map scripts are smarter and better suited to being dynamic): `.cs`
files under `script/`, compiled when the map loads as a source mod's simulation part is ([mods.md](mods.md) §7.5: the same
compiler, cache and references), into an assembly of the map's own.

- It is simulation code: the determinism rules apply (design principles §5.4), it runs in the tick at a fixed place,
  its content hash is in the map's hash and so in the match identity, and its state is saved with the match (`[Saved]`
  members, as a mod's system).
- Its surface: the marked mod surface, plus a map-script base with what the original's map scripts do (lua.md: the
  entry points such as `onStarted` and `onLoaded`, triggers, quests, messages, cinematics, victory) and the map's own
  text keys.
- `scriptApi` in `map.xml` names the profile: `original` and `remake-1` (Lua, lua.md §2.3) stay for converted maps and
  Lua scripts; [TODO] the C# profile's name and version (`csharp-1`).
- **Trust**: a C# script is code from whoever made the map, so it runs only after the player agrees (§6.3).
  [TODO] whether a restricted surface (no files, network, reflection, threads, Harmony or unsafe code, checked by an
  analyzer at compile time) lets a script run without asking.

### 6.3 Asking the player before a map's code runs

When a map brings code, C# map scripts or embedded mods with assemblies or source parts, a message box asks the player
before it loads (the maintainer, 2026-12-10): it names what the map brings (each mod with its title and version, the
map's scripts), says that loading runs code from the map's author, and that without it the map may not work as its
author intended. The player loads them or not.

- **Not loaded**: the map loads without its code where it can (its own assets, texts and data-only mods still load), and
  the match runs without the script. A map whose objects need a declined mod's content cannot load and says which mod.
- **Remembered** per content hash, as the trust of a mod received from a peer ([mods.md](mods.md) §7.4): the same map with
  the same code asks once; a changed script or mod asks again.
- **Embedded data-only mods** (assets, patches, presentation XML) load without asking ([assets.md](assets.md) §7.1).
- **Multiplayer**: every player's answer must be yes, since the map's code is part of the match set; a player who
  declines cannot join a match on that map, and the lobby says why.

## 7. What the editor needs from the engine

- the remake's own map format (§6) and its writer: today only the `.s2m` reader and the package job exist;
- editing outside a match: the world built from a map without a running tick (the original's batch editing), the
  rules of placement and validity callable for a cell;
- the map view as a mode of its own (from `tools.mapviewer`), with the editor's overlay and picking;
- the source compiler for map scripts (exists for source mods), and the map package's mods joining and leaving the mod
  set (assets.md §7.1: to do).

## 8. Open

- **Logical editor** and its **pre-made presets**: [TODO] what they are. One reading: the editor of the map's logic,
  the players and their start goods, quests, triggers and victory conditions, with presets for common set-ups
  (a free game, a campaign-style map); another: a visual editor for map scripts that writes C#.
- Playing the map from the editor (test the map without saving and leaving).
- The C# script profile and the restricted surface (§6.2).
- Mirror map's rules (§3).
- The undo history's bounds (§5).
- The editor brushes' recording (`scripts\editor\*.lua`, lua.md "recording" scripts) or a port of the two presets into
  data.
