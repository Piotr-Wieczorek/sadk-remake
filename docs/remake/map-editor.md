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
| Objects|Brushes|                                                                   |
+----------------+                                                                   |
| Biome, section |                                                                   |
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
| icon bar | the file actions, the modes and three dialogs as icons (below), horizontal under the toolbar or vertical at a side |
| Objects / Brushes | two tabs: the object list and the brush list (§4.2) |
| Biome, section | the biome chosen in a drop-down, and the sections of the list (§4.2) |
| Selection | the entries, each with a rendered icon on its left (the original's element list, `RefillElementList` S 00608160) |
| map view | the game's renderer on the map, with the editor's overlay (the original's editor overlay, map-editor-devtools.md §3.12) |
| minimap | the map from above, resizable; a click moves the view |
| currently used tool | the active tool's options (radius, strength, probability, the player a building belongs to, a harbour's direction, …) and its key bindings; it scrolls when they do not fit |
| status bar | what lies under the cursor, the active tool and the map, in the fields the user chooses (below) |

**The icon bar** (the maintainer, 2026-12-10), in this order; the emoji name each icon's motif, and the icons are the
editor's own pictures (SVG, the same on every system, later in the game's look):

| Icon | Motif | Entry |
|---|---|---|
| 📄 | a sheet | File, New |
| 📁 | a folder | File, Open |
| 💾 | a disk | File, Save |
| 🗺️ | a map | File, Render map (§3.1) |
| | separator | |
| ➕ | plus | Add |
| ➖ | minus | Remove |
| 🗻 | a mountain | Heights |
| | a steep rock face in profile with its edge drawn red | Cliff mode |
| 🖌️ | a paintbrush | Brushes |
| | two overlapping circles | Copy |
| 🪣 | a bucket spilling | Fill |
| | a dashed rectangle | Select |
| ▶️ | a start (play) triangle | Start positions |
| 🔻↩️ | a triangle with a turning arrow | Rotate |
| | separator | |
| ⚓ | an anchor | Harbours |
| | a buoy with a dotted line | Routes |
| ☀️ | a sun | Edit, Environment (§3.3) |
| 💡 | a light bulb | Edit, Logical editor (§3.7) |

A mode's icon stays pressed while the mode is active; every icon's tooltip names its entry and key.

**The status bar** (the maintainer, 2026-12-10) shows the coordinates and heights under the cursor and whatever else the
user picks: a right click on it, or the small button at its end, lists the fields to switch on, and they can be dragged into
another order; the choice is kept in the editor's settings. Fields too long for the bar are cut, and the whole text is
in the field's tooltip.

| Field | Shows | At first |
|---|---|---|
| Coordinates | the cell (logical grid) and the vertex (detailed grid) under the cursor, both, since tools and scripts use either | on |
| Height | the height at the vertex, and above or below the water level | on |
| Slope | the steepest height difference to the neighbours, and the slope class the game derives from it (map-format.md §5.3) | |
| Ground | the cell's texture and its flags: blocked, building spot, mining ground, ship ground, water, shore, cliff | on |
| Resource | the ground resource and its amount | |
| Objects | the deposits, doodads, animals and cave on the cell, by name | |
| Building spot | the largest building that fits on the cell | |
| Player area | whose start area the cell lies in, and the distance to that start position | |
| Zone | the environment zone at the cursor (§3.3) | |
| Continent | the land mass or water body the cell belongs to | |
| Tool | the mode and its options (radius, strength, probability, brush), and what the mouse buttons do | on |
| Selection | how many cells are selected | |
| Map | its size and format (Remake or Original, §6.4), and whether it has unsaved changes | on |
| Messages | the last operation's result ("1,204 places changed"), warnings | on |

**The look** (the maintainer, 2026-12-10): in the end the whole editor is styled like the game itself (its frames,
buttons, fonts and colours, as the in-game UI draws them from the converted data). The first versions do without it and
use Godot's own UI controls; the game's look comes later, without changing what the editor does.

## 3. Menus [draft]

**File**

| Entry | |
|---|---|
| New | an empty map of a chosen size and ground |
| Open | a map package: an original map (converted, `.s2m` inside) or a remake map |
| Import DnG map | a map made in the editor of *The Settlers II: 10th Anniversary* (DnG), converted (§6.5) |
| Set map format | Remake or Original: what Save writes, and what the editor offers and checks (§6.4) |
| Save, Save as | the map in its format (§6.4) |
| Render map | an image of the whole map from above, made the way the map's preview is (§3.1), at a resolution and into a folder the user chooses |
| the four maps opened last | |
| Exit editor | back to the main menu |

**Generate**

| Entry | |
|---|---|
| Settings | the generator's parameters |
| Generate map | a new map from the settings. The original has two generators: the image-driven "Infomap" tool and an unreachable noise terrain generator (map-editor-devtools.md §3.11, `TerrainGenerator` S 006b0e60); the remake ports both and lets mods add generators |
| Apply heightmap | the ground's heights from a grayscale image (§3.2) |

**Edit**

| Entry | |
|---|---|
| Undo, Redo | every edit undoable (§5) |
| Environment | the environment editor (§3.3): the map's sky, light, colours and fog, its zones, water colour, weather, time of day, custom textures |
| Mirror map | a fair multiplayer map from one part of it, or a part turned over (§3.4) |
| Resize map | a new size, the map stretched to it or placed freely on it (§3.5) |
| Water shader | the map's water look |
| Swap objects | one ground texture or object kind replaced by another, as a list of swaps (§3.6) |
| Logical editor | finds the cells that meet conditions and changes them by operations (§3.7) |
| Use pre-made logical editor preset | runs a saved rule of the logical editor at once, on the map or the selection (§3.7) |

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

**Help**: Help opens the editor's **handbook** (the maintainer, 2026-12-10): every menu, mode, tool and option of this
document explained for map makers, with pictures of the editor, opened with the system's default program for its file
type (Godot's `OS.ShellOpen`), so it is read beside the editor in a full window.

- **The form**: one self-contained HTML file with its pictures embedded, which every system opens in its browser
  without a network; written as Markdown in the repository (readable and reviewable as text) and turned into that HTML
  when the game is exported. [TODO] the converter (a Markdown library in the build, no tool the player needs).
- **The pictures**: the handbook shows the editor in screenshots embedded in the file (the maintainer, 2026-12-10), taken
  unattended (the game's `--shot`), so they are taken again when the editor changes.
- **Written last**, when the editor is built, in English and German like the game's texts; it ships with
  `core.mapeditor`.

### 3.1 Render map

The map's preview picture (`preview.png` in the map package, shown by the map lists of the free game and the lobby) is
rendered by the editor when it saves the map: the whole map from straight above, an orthographic camera over its
width and height, in the map's own light and environment, without the editor's overlays, the fog of war or the UI.
Render map runs the same render with the user's settings:

- **resolution**: width and height in pixels (the map's aspect ratio kept unless unlinked), up to what the graphics card
  renders in one image; above that, rendered in tiles and joined;
- **output folder** and file name (PNG), remembered between runs;
- the View menu's overlays: off at first (a plain picture); switched on, the overlays shown in the View menu are drawn
  into the image too.

### 3.2 Apply heightmap

Takes a grayscale image and sets every height of the detailed grid from it, in one undoable step:

- **The image** is laid over the map: a pixel per vertex when it is the vertex grid's size, `(4·width + 1) × (4·height
  + 1)` (map-editor-devtools.md §3.11), and resampled (bilinear) when it is not. PNG, 8 or 16 bits per pixel (16 bits
  gives smooth slopes without steps); a colour image is read by its luminance.
- **The heights** of black (`#000000`) and white (`#FFFFFF`) are set by the user, and the gradient between them is made
  automatically: a pixel's gray value `g` (0 to 1) gives `black + g · (white − black)`. The dialog shows the gradient as
  a bar with its heights and the map's water level on it, and a small preview of the result.
- **Afterwards** the map recomputes what a height change recomputes (§3.3 of map-editor-devtools.md): the water bit of
  every vertex that crossed the water level, the slopes and blocked heights, the build places.

The original's "Infomap" tool is the same idea, a height per pixel, with a fixed scale (`(blue − 90) / 255 · 30000` plus
noise, `MapEditor_ApplyInfoMapImage` S 006033d0) and patterns and resources derived from the heights; on a shipped
install it crashes (map-editor-devtools.md §3.11). Apply heightmap sets only the heights; the textures, fish and doodads
the original derives from them are a preset of the logical editor ("Infomap", §3.7), run after it when wanted.

### 3.3 Environment

The original keeps a map's environment in a binary sidecar, `<map>.bin` (map-format.md §4.17), written by a tool that
did not ship; its editor has no page for it. The conversion turns it into the map package's `world/environment.xml`
([assets.md](assets.md) §7: the `.bin`'s fields under the names of `local_enviroment.xml`), and the environment editor
edits that file, with the map view showing every change at once. The environment is presentation only: it changes
nothing in the simulation and is not part of a match's checksum.

**The map's environment**: the original's fields, all of them.

| Field | |
|---|---|
| Sky dome | one of the game's sky domes, or a custom sky (below) |
| Light | the sun's heading and elevation, as numbers or by dragging the sun's arrow over the map |
| Colours | background (also the fog's colour), ambient light, sunlight |
| Shadow intensity | how dark the shadows are |
| Fog | where it starts and where it is full, in distance from the camera |

**Zones**: the original's environment spheres. A zone is a place on the map with an environment of its own, blended
into the map's as the camera's focus comes near (rendering.md, `MapEnvData::Update` S 006ae700; the remake blends them
into its global shader parameters, [renderer.md](renderer.md) §7.3). In the editor a zone is placed with a click,
listed in the panel, drawn on the map as two circles (inside the inner one its environment is whole; the blend runs
out to the outer one), moved and sized by dragging, and its values are edited as the map's are. The remake adds:

- **partial zones**: a zone sets only the values it names (only the fog, for a misty valley), and the rest come from
  the map; the original's sphere always carries every value;
- **the blend**: the original's linear one or a smooth curve; a zone whose two radii are equal has a hard edge (the
  original divides 0 by 0 there);
- **other shapes** than the circle, a polygon with a blend width along its edge, come in a later version;
- **a probe**: the environment at the cursor instead of at the camera's focus, to check a zone's edge without moving
  the camera.

**Beyond the base game** (the maintainer, 2026-12-10): in the same `world/environment.xml`, as elements of the
remake's own, with their files in the package's `world/environment/` folder or in a mod the map embeds or requires
(§6.1). Each value can be set for the map and for a zone.

- **Water colour**: the base colour of the water, laid over the water look the map chose (Edit, Water shader; the
  presets of `graphics.xml`, and the refined look's colour by depth). A zone can colour its water differently: a green
  marsh, a dark fjord.
- **Weather**: rain, snow, dust or fog banks, with their strength and the wind's direction, as particles around the
  camera and the sound that goes with them (the original has a slot for an environment particle layer and never fills
  it, rendering.md §3.13). A zone has its own weather: snow on the mountains, sand in the desert. The weather can
  change during the match: the map lists its spells (which weather, from when, how long) or lets them come at random,
  drawn from the match's seed and not from the simulation's random numbers.
- **Time of day**: the day runs during the match. The editor sets the light, the colours and the fog for the hours of
  the day (as the original's `daytimes.xml` does and never runs: rendering.md "Day time") and the day's length in
  minutes, or keeps a fixed hour; the zones blend over the hour's environment.
- **Custom textures**: an own sky (a panorama or a sky dome's texture), cloud layers, a colour grading table, the
  water's textures.
- **More values** from Godot's environment: height and volumetric fog, glow, exposure and tone mapping, the sun's disc
  and the sky's colours.

Weather and the time of day follow the match's clock, not the computer's: every player of a match sees the same rain
and the same hour, a replay and a loaded save show them again, and nothing about them needs to be saved. They change
only what is drawn and heard, never the simulation.

- **The player's say**: the options can keep the time at day and switch weather and custom textures off; the map then
  looks as it does with the original's fields (integrated graphics are a target, design principles).

Shaders are not part of the environment: a map that wants its own (a sky, a screen effect) embeds a mod that brings
them (§6.1, SDK guide "Shaders for the world").

### 3.4 Mirror map

The map editor of DnG (§6.5), in which the community makes AdK maps, has a mirroring tool: three presets as pictures (the top left quarter copied to
the other three; the top half copied down; the left half copied right) and a "Flipping" box (a range of cells from X
and Y to X and Y, "flip x", "flip y", an offset in X and Y, Apply). It works, but it does not say what it does: the
pictures have no words, the difference between a preset and a flip, and what the offset is for, are left to trying;
there is no preview, and nothing tells what happens to the players' start positions, buildings and ship routes. The
remake's tool does the same jobs and says what it does at every step, and the user chooses what it applies to.

The dialog asks two questions in words, each with a preview on the minimap and in the map view that shows the result
before Apply; Apply is one undoable step (§5).

**1. What to do**

- **Make the map fair**: one part of the map is the original, and copies of it, mirrored or turned, replace the rest.
  The presets, each a picture drawn from the map's own minimap with the original part lit and arrows to its copies:

  | Preset | Players | The copies |
  |---|---|---|
  | Left and right | 2 | the left half mirrored onto the right (or the right onto the left) |
  | Top and bottom | 2 | the top half mirrored down (or the bottom up) |
  | Turned half round | 2 | one half turned by 180° onto the other: each player's side is the other's, seen from the opposite edge |
  | Four quarters, mirrored | 4 | one quarter mirrored to the side, down, and both ways into the opposite corner (DnG's first preset) |
  | Four quarters, turned | 4 | one quarter turned by 90°, 180° and 270°; not exact on this grid (below) |

  Which part is the original is chosen with a click on the preview (any half or quarter, not only the top left one).
- **Turn a part over**: a part of the map, dragged as a rectangle on the map or typed as from–to cells (DnG's range),
  turned over from left to right, from top to bottom or both, and put back where it was or at another place, shown as
  a frame on the map (what DnG's offset sets).

**2. What it applies to**: check boxes, all on at first.

| Layer | What happens |
|---|---|
| Heights | mirrored with the cells; [TODO] a seam smoothed over a number of cells (0 = none), since a turned copy meets its original with a step |
| Ground patterns | as the heights |
| Resources and deposits | as the heights |
| Trees, stones, doodads, animals | at the mirrored place, facing the mirrored way |
| Buildings and the players' objects | at the mirrored place and facing, owned by the copy's player (below); a building whose footprint does not fit there is left out and listed |
| Start positions | one per copy, numbered by the table below |
| Harbours and ship routes | the harbours as buildings; a route with its waypoints, linked to the copied harbours; [TODO] a route that crosses from the original into a copy |
| Ambient sounds, environment zones | at the mirrored place |

Models are never drawn mirrored (writing and light would be wrong): an object at a mirrored place is turned to face the
mirrored way.

**Players**: a table names, for every player who owns something in the original part, the player who owns its copy in
each copied part. It is filled in by the start positions' numbers (player 1's quarter gives players 2, 3 and 4 in the
copies) and can be changed; objects of no player stay of no player.

**The grid** [inferred: worked out from the cell layout, to be checked with the shipped map sizes]: the map's rows of
cells are offset by half a cell in turn (a cell's sample vertex is `(4·x + 2·(y & 1), 4·y)`, map-format.md §5.2), so a
mirror lands exactly on cells only where it keeps the rows' offset:

| Preset | On this grid |
|---|---|
| Left and right | exact, but every other row has one border cell without a partner |
| Top and bottom | exact when the map's height is odd; when it is even, half a cell off, or exact with one border row left out |
| Turned half round | exact when the map's height is even (every cell has a partner); when it is odd, as left and right |
| Four quarters, mirrored | as left and right and top and bottom together |
| Four quarters, turned | never exact (a quarter turn does not fit a triangular lattice): the cells are resampled to the nearest |

The dialog shows this line for the chosen preset and this map, and recommends the exact choice (for two players on a
map of even height, the half turn). Where a preset is half a cell off, the user chooses the side the copy shifts to,
and the preview shows it. The heights and everything else on the vertex grid follow the same centre and are exact
wherever the cells are.

Maps for three or six players are made with the Rotate mode (§4.3): the cells form an equilateral triangular
lattice, so its turns by 120° and 60° are exact.

**Afterwards**: Tools, Check map compares the players' parts (resources and building spots in each start area, the
distances between the start positions; Tools, Statistics), so a map made fair is seen to be fair.

### 3.5 Resize map

DnG's editor's resizer takes the new width and height as numbers and places the old map on the new one by one of
nine buttons (a corner, an edge's middle or the centre); the added land is plain, the cut land is gone. The remake's is
one canvas that shows the new map with the old one on it, and its numbers follow what is dragged (the maintainer,
2026-12-10):

- **The new size**: typed, or set by dragging the new map's edges and corners on the canvas. The tool has no size limit
  of its own (the map format stores the width and height as 32-bit numbers, map-format.md); [TODO] the largest map the
  renderer and the simulation carry well, as a warning, not a limit.
- **Stretch to fit** (a check box): the whole map is scaled to the new size, its width and height each by their own
  factor, with everything on it:

  | Layer | Stretched |
  |---|---|
  | Heights | resampled on the vertex grid (smoothly, not by repeating vertices); a check box scales the heights by the same factor, so slopes keep their steepness |
  | Ground patterns | each cell takes the pattern of the old cell under it |
  | Resources | spread over the scaled area; the user chooses to keep the amount per cell or the total of each field |
  | Deposits, trees, stones, doodads, animals | at their scaled places; the user chooses to keep their number (spread out or closer together) or their density (scattered anew to fill a bigger area, thinned for a smaller one) |
  | Buildings, start positions, harbours | at their scaled places, on the nearest cell where they fit; one that fits nowhere near is listed |
  | Ship routes | their waypoints scaled, still linked to their harbours |
  | Environment zones, ambient sounds | centres and radii scaled |

- **Placed freely** (Stretch to fit off): the old map is a rectangle with its own picture that is dragged anywhere on
  the new one, also partly over its edge; the nine places of DnG's buttons remain as snap points and buttons. The
  added land gets a ground pattern and a height the user chooses (grass, or sea ground under water), with a slope
  blended over a number of cells where it meets the old map's edge. Whatever lies outside the new map is cut, and the
  objects cut with it (start positions first) are listed before Apply.
- **The centre point** (the maintainer, 2026-12-10): where the old map's centre lies on the new map, typed as a cell
  (on the logical grid) as well as dragged, so a resize can be repeated exactly and a map keeps coordinates a script or
  an older version of the map relies on (moved by a known amount, shown in the dialog).
- **Rows** [inferred from the cell layout, §3.4]: the rows of cells are offset by half a cell in turn, so a move by an
  odd number of rows would shift every cell by half a cell. The drag moves by two rows at a time; an odd move is offered
  as an option, and then the cells are resampled.
- **Map scripts**: a map whose Lua or C# script names cells by their coordinates gets a warning, since the resize
  cannot rewrite them. Named points (§4.2), which a script uses instead of coordinates, move with the map.

The preview shows the result on the canvas before Apply; Apply is one undoable step (§5).

### 3.6 Swap objects

One ground texture or kind of object is replaced by another wherever it is, as DnG-AdK-Mapedit's swapping does
(the maintainer, 2026-12-10): the user picks an entry from a list and its replacement from a second list.

- **The lists**, by kind: ground textures, trees, stones, blocking doodads, non-blocking doodads (listed apart: they lie
  on the finer grid, not on the cells), animals, resources, deposits. Each entry shows its picture and how often the
  map has it. A replacement may come from another kind where that makes sense: a tree or a stone replaced by an animal
  cave, a resource by another resource (salt or gems, which DnG maps lack).
- **A list of swaps**: several swaps are collected and run from top to bottom, so one swap can build on the one before;
  each line shows how many cells or objects it changes, and the preview shows the result before Apply.
- **Where**: the whole map or the selection.
- **Presets**: a list of swaps is saved under a name and loaded for the next map (DnG-AdK-Mapedit's map presets);
  the import of DnG maps (§6.5) starts from one.
- After a texture swap the cells' flags (blocked, building spot, mining ground, ship ground) are derived anew from the
  new texture, and a cell whose flags change loses its ground resource, as the original does (DnG-AdK-Mapedit,
  `S2mRules.RecomputePatternBits`); the dialog says how many cells that are.

Apply is one undoable step (§5).

### 3.7 Logical editor

A rule changes every place of the map that meets its conditions (the maintainer, 2026-12-10, after DnG's editor): the
**conditions** pick the places, the **operations** change each of them, **Collect** counts and shows them, **Apply**
changes them. The rules are saved as presets: DnG's own list does jobs like "CreateFish", "CreateSeaground",
"DeepenWaterDepth", "FillWithGras", "FixBorder1StandardRock" (the map's edge in a rock texture), "InvertHeights",
"RaiseHeights", "RemoveAnimals", "-7500 truncate" (no height below −7500). The remake's dialog is DnG's, with the
conditions and operations below and the rules made clear:

- **The grid** a rule runs on: the logical grid (cells: textures, objects, resources) or the detailed grid (vertices:
  heights, non-blocking doodads), as Tools, Mesh settings. The dialog offers the conditions and operations of that grid;
  a cell's height is the height at its sample vertex.
- **Where**: the whole map or the selection.
- **A list of rules** (the maintainer, 2026-12-10): the dialog holds several rules, in an order the user sets (moved up
  and down). At every place the rules are gone through in that order: each rule whose conditions hold runs its
  operations, and the next rule is tried, until a rule that has **End processing** set has run; then that place is
  done. So a list can say "rock where it is steep, and nothing more there; else sand by the water; then trees on
  whatever is grass".
- **What a rule sees**: the place as the rules before it in the list left it (a rule builds on the one before), and the
  other places (Neighbours, Distance, Slope) as the map was before Apply, so a change at one place never decides
  another (raising the heights next to water does not spread over the new land).
- **Collect** goes through the list without changing anything: it marks the places each rule would change, counts them
  per rule ("rule 1: 1,204 places; rule 2: 310"), and shows them on the map in the rule's colour.
- **Apply** changes them, as Collect showed. One undoable step (§5).
- **Repeatable**: Probability and Noise draw from a seed shown in the dialog; the same seed collects the same places.

**Conditions** (all must hold; each can be negated, and "Flip conditions" negates them together, as in DnG; groups
where any one may hold come in a later version):

| Condition | Holds where | |
|---|---|---|
| None | everywhere | DnG |
| Contains object | the place holds an object of the chosen kinds (a tree, a doodad, an animal, a building, …) | DnG |
| Grid state | a cell flag is set: water, shore, blocked, building spot, mining ground, ship ground, … | DnG |
| Is even or odd | X, Y or the height is even or odd | DnG |
| Is in range | X, Y or the height lies between two values | DnG |
| Probability | a share of the places, in % | DnG |
| Ground texture | the cell has one of the chosen textures | new |
| Resource | the cell holds the chosen resource, its amount between two values | new |
| Slope | the steepest height difference to the neighbours lies between two values (rock on cliffs, no trees on steep ground) | new |
| Height above water | the height relative to the map's water level lies between two values | new |
| Distance | the distance to the nearest water, shore, map edge, start position or object of a kind lies between two values | new |
| Neighbours | at least or at most n places within a radius meet a condition of their own (a coast: land with water next to it) | new |
| Noise | a smooth noise over the map (its scale and seed) lies between two values: patches that look grown, where Probability scatters evenly | new |
| Area | inside the selection, a player's start area (a radius around the start position) or an environment zone | new |

**Operations** (in their order, at every collected place):

| Operation | Does | |
|---|---|---|
| Modify height | add, subtract, multiply, divide by a value; flip (mirrored around a height, the water level by default) | DnG |
| Remove object | removes the objects of the chosen kinds (all when none is chosen) | DnG |
| Set object | places an object of a kind; with several kinds, one drawn by the seed | DnG |
| Set height | to a value | new |
| Clamp height | to a lowest and a highest value (DnG's "-7500 truncate") | new |
| Smooth height | towards the mean of the neighbours, by a strength | new |
| Add noise to height | by an amount, a scale and the seed | new |
| Set ground texture | to a texture (the cell's flags follow it, §3.6) | new |
| Set resource | a resource and its amount, or add to or take from it | new |
| Replace object | one kind by another, where the place holds it (Swap objects for the collected places only) | new |
| Turn object | to a direction, or to one drawn by the seed | new |
| Select | adds the places to the editor's selection, for the other tools (copy, mirror, resize) | new |

**Presets**: a list of rules (one or more, with their order and End processing), saved under a name; Save and
Delete as in DnG. The editor ships the useful ones of DnG's list rebuilt as rules (fish in deep water,
sea ground under water, grass on bare land, the map's edge in rock in DnG's six variants, raise, lower, invert,
truncate, remove animals, doodads, fish, …), and the original's whole-map tools as rules too (forest, stones, fill with
grass, sea ground, mountain, fish: map-editor-devtools.md §2.3, tool 11). A preset is a small file in the user folder
that can be shared; a mod can ship presets. Edit, Use pre-made logical editor preset runs one without opening the
dialog. A rule is data, not code: it runs without the question of §6.3.

## 4. Editing modes and tools [draft]

The editor is always in one editing mode, chosen in the icon bar or by its key (the maintainer, 2026-12-10):

| Mode | Key | Cursor | What it does (§4.3) |
|---|---|---|---|
| Add | A | hexagon, blue | places the selected object or texture |
| Remove | R | hexagon, red | removes the objects under the cursor |
| Heights | H | hexagon, green | raises, lowers and smooths the ground |
| Brushes | B | circle, orange | paints the selected brush |
| Copy | C | hexagon, black | copies a part of the map and puts it down elsewhere |
| Fill | F | | fills an area like a paint program's bucket |
| Select | M | dashed rectangle | selects a part of the map for the tools that work on the selection |
| Start positions | S | | sets the players' start positions |
| Rotate | O | triangle, white; its targets blue | copies a triangle of the map, turned, onto the triangles around a centre |
| Harbours | P | | places harbours by their flag |
| Routes | T | | connects two harbours by a ship route between two new buoys, and reshapes routes |
| Cliff mode | K | red | marks cliffs, which the other tools do not reach across |

[TODO] the cursors of Fill, Start positions, Harbours and Routes.

### 4.1 Common to the modes

- **The cursor** is the mode's shape in its colour, partly transparent with an opaque border, as large as the radius.
- **The radius** counts on the detailed grid (vertices); **Ctrl + scroll** changes it in every mode that has one.
- The current tool's panel (§2) shows the mode's options; the status bar names what the mouse buttons and keys do.
- A stroke (from pressing a button to releasing it) is one undoable step (§5).

### 4.2 The left panel: objects and brushes

**Objects** (the left tab): everything that can be placed, each entry with a picture of it on its left, rendered by the
game's renderer (a texture as a tile of the ground; made once and kept). A drop-down at the top chooses the **biome**
(grassland, highland, desert, snow, …), which narrows the list to what belongs there. The biomes are data: every texture and object lists the biomes it belongs
to; the base game's lists are made for the remake from the original's names (meadow, highland, desert, snow, …), and a
mod adds biomes and entries. The list's sections:

| Section | Holds |
|---|---|
| Deposits | trees, stones and the other deposits settlers harvest |
| Resources | ground resources (ore, coal, gold, salt, gems, water, fish, …) |
| Textures | ground textures, the base game's, the mods' and the map's own (§4.4) |
| Doodads | non-blocking doodads (on the finer grid) |
| Blocking Doodads | doodads that block their cells |
| Caves | animal caves (what spawns there) |
| Animals | animals |
| Ambient Sounds | ambient sound sources |
| Buildings | buildings, with a drop-down for the player they belong to |
| Ships | ships, with the same drop-down |
| Chests | chest places (the chests a network match distributes) |
| Spawn points | where a map script makes settlers or animals appear, by name |
| Named points | places with a name that a map script uses instead of coordinates, so they move with the map (§3.5) |

A search field above the list finds an entry by name in every section. The original's editor places buildings, chests,
spawn points and ships too (map-editor-devtools.md §2.3); here they are sections like the rest.

**Brushes** (the right tab, in the same place): the brush list. A brush is made, changed, duplicated and deleted there;
it says, for each category it paints (textures, deposits, blocking doodads, doodads, animals), which entries and how
many of each. The original's scatter presets (`scripts\editor\scatter.lua`) are the first brushes. Brushes are saved
in the user folder and can be shared; a mod can ship brushes.

### 4.3 The modes

**Add** (A): places the entry selected in the object list.

- Options: **allow replacements** (an object already there is replaced; without it the place is skipped; not for
  textures, which always replace), **radius**, **probability** (%: each place in the radius gets the entry with this
  chance).
- Left click: add. **Shift + press**: take the object or texture under the cursor as the selected entry. Right click:
  remove every object in the radius that is the selected entry.

**Remove** (R): option **radius**. Left click removes the objects in the radius (a texture cannot be removed, only
replaced).

**Heights** (H): options **radius** and **strength**.

- Left click raises, right click lowers, held for as long as the button is pressed.
- **Space** switches to smoothing (a click then smooths the ground in the radius) and back.
- **Shift** and **Ctrl** speed up raising, lowering and smoothing: each by two, both together by four.
- The ground recomputes what a height change recomputes (map-editor-devtools.md §3.3: water, shore, slopes, building
  spots).

**Brushes** (B): paints the brush selected in the brush list.

- Options: **radius**; **probability** (%); the **categories** the brush paints (textures, deposits, blocking doodads,
  doodads, animals), each one switchable for this stroke.
- The cursor is a circle on a hexagonal grid: a cell or vertex only partly inside the circle gets the probability
  times the share of it the circle covers, so a brush's edge thins out instead of ending in a jagged hexagon.
- Left click and drag paint; right click and drag remove, inside the circle, what the brush paints (as Add's right
  click).

**Copy** (C): copies what lies under the hexagon and puts it down elsewhere.

- What is copied (check boxes): **textures, deposits, animals, doodads, blocking doodads, ambient sounds, resources,
  caves**.
- **Flip x**, **flip y**: the copy turned over (on the grid's rows as Mirror map, §3.4).
- **Height**: **off** (the heights are not copied), **no change** (copied as they are), **add** (the copied heights added
  to the ground where it is put down: a hill on a slope stays a hill), **subtract** (taken away from it: a hollow).
- **The clicks**: the first left click copies what lies under the hexagon; every further left click puts the copy down,
  shown at the cursor before; a right click drops it. A copy can be kept under a name and taken up again later; the
  original's copy and paste presets (`copypaste.lua`, `copypaste.dat`) are the first kept copies.

**Fill** (F): fills like a paint program's bucket, with the selected entry of the object list, from the clicked cell
over the cells connected to it.

- Option **check texture**: the fill spreads only over cells with the clicked cell's texture.
- The fill stops at the coast and at cliff marks (Cliff mode), and at the selection's edge when there is a selection.

**Start positions** (S): the players' start positions (MapInfo's start positions, map-format.md §4.2).

- Left click places a start position for the next player without one (the HQ stands there at the match's start).
- Left click on an existing start position chooses that player's colour (MapInfo's colour per player slot).
- Right click removes the start position under the cursor.
- The start positions are numbered on the map in their player's colour; the left click on one also sets its number
  (two start positions trade numbers).

**Rotate** (O): copies a triangle of the map, turned, onto the triangles around a centre, for maps of three or six
players (the maintainer, 2026-12-10). The cursor is a white triangle, partly transparent with an opaque border: the part
that is copied. The targets are the same triangle turned about the centre, partly transparent and blue, without a border:
where the copies land.

- What is copied (check boxes), as Copy: **textures, deposits, animals, doodads, blocking doodads, ambient sounds,
  resources, caves**.
- **Height**: **off**, **no change**, **add**, **subtract**, as Copy.
- **Exact on this grid**: the vertices form an equilateral triangular lattice (`graphics.xml` `<Map scaling="1.5 0.001
  1.2990375"/>`: the rows' step is the columns' times √3/2, rendering.md §2.1), and so do the cells' centres; a turn
  by 60° or 120° about a cell's centre therefore lands every cell and vertex on a cell and a vertex. Only the map's
  rectangle does not turn onto itself: a copy that reaches over the map's edge is cut there.
- **Drawn** as the map viewer draws its layers: the cells a triangle covers as hexagons that follow the ground and the
  water, and through the hills when they would be hidden.
- **The centre** is set by a click (the maintainer, 2026-12-10); the white triangle has its tip there and turns with
  the mouse around it.
- **The copies are selectable**: the targets are the triangle turned by 60°, 120°, 180°, 240° and 300°, and each one is
  switched on or off with a click; only those switched on get a copy. All five make a map for six players; for three,
  the source is two triangles (a third of the hexagon) and its copies lie at 120° and 240°, so nothing is left out.
- **Apply**: Enter, or a click on the white triangle; right click lets go of the centre.

**Cliff mode**: marks cliffs, shown in red, which split the other tools' cursors (the maintainer, 2026-12-10).

- **Add cliff** paints cliff marks (red), **remove cliff** takes them away.
- **Coast as a cliff** (check box): the coast counts as a cliff too, without being painted.
- **What a cliff does**: every other tool then affects only the part of its cursor on the cliff's side where the cursor's
  centre is: the places it reaches from the centre without crossing a cliff. Raising the land above a cliff leaves the
  ground below it alone; a beach painted with the coast as a cliff stops at the water.
- The marks lie on the **edges between cells**, which divide the map cleanly, and are the editor's alone: they are kept
  with the map (Remake format) and change nothing in the game. The game's own cliff cells (bit 0x40) stay derived from
  the slopes, as the original derives them (map-format.md §5.3, `RefreshWaterAndCliffsAll` S 00672f30). [TODO] whether
  an Original format map keeps its marks in a file beside it or drops them.

**Harbours** (P): places the map's harbours (the maintainer, 2026-12-10).

- Left click places a harbour by its **flag**; the harbour's building and its dock lie on the water side. The place must
  pass the original's harbour rules (map-format.md §6.4, H1–H6: inside the map, free of blocking flags, no other harbour
  next to it, on an island's land, at least one way out to the water); the cursor shows red where it does not. The
  original editor's check of "no other harbour next to it" looks at the wrong cell (H4); the remake's checks the ring.
- Right click removes the harbour under the cursor, with its buoys and routes.
- **Its direction** faces the closest body of deep water (the maintainer, 2026-12-10), where its exit passes the
  original's exit test (H6, E1); it can be turned by hand in the current tool's panel (bottom right).

**Routes** (T): the ship routes between harbours (the maintainer, 2026-12-10).

- **A new route**: a click on one harbour and then on another creates a **buoy** at each (the harbour's exit to the
  water: a harbour may have several, one per route) and finds the route between them with the navy's path-finder, as the
  original's route tool does (map-editor-devtools.md §3.6: over free water of one body of water, never across another
  route, and the two buoys more than two cells apart). The route is drawn on the water.
- **Shaping it by hand**: the route is dragged where it should go: a dragged point becomes a waypoint the route passes,
  and the path is found again through the waypoints. Where it cannot pass (land, another route), the dragged part is
  drawn red and the last good path stays.
- **A click on a buoy** shows that buoy's route, to shape it again; right click on a buoy removes its route and the
  buoy.
- In the Original format the route is saved as the cells of its path, as the original stores it.

**Select** (M): makes the selection that Swap objects, Mirror map, Resize map, the logical editor and Fill work on.

- Drag a rectangle to select it; with **Shift** the rectangle is added to the selection, with **Ctrl** taken from it.
- **Alt + click** selects every cell connected to the clicked one that has its texture (a magic wand).
- The selection is drawn as an outline on the ground; Esc clears it. The logical editor's Select operation adds to it.

**The original's tool modes** (map-editor-devtools.md §2.3, §3.4–§3.8) are all ported, and each has its place: its Add
categories are the object list's sections and the modes Start positions, Harbours and Routes; its elevation brushes are the
Heights mode; its ground patterns and scatter presets are textures and brushes; its copy and paste presets are kept
copies of the Copy mode; its whole-map tools (forest, stones, fill with grass, sea ground, mountain, fish) are presets
of the logical editor (§3.7); Validate map is Tools, Check map.

The terrain types and materials mods add (renderer.md principle 13) appear in the lists like the base game's.

### 4.4 Custom textures (Remake format)

A map in the Remake format brings ground textures of its own ("custom brushes", the maintainer, 2026-12-10). A custom
texture is made once in the editor from images and stored in the map package; from then on it is selectable for
painting like any texture: in the object list's Textures section (Add, Fill) beside the base game's and the mods'
textures, and in brushes. A custom texture has these parts:

| Part | |
|---|---|
| Picture | the texture's colour image (required); PNG, tiled over the ground |
| Normal map | optional: given, generated, or none |
| Depth map | optional: given, generated, or none |
| Tiling | how large one tile of the picture and of the normal map lies on the ground (the original patterns' texture and normal scales) |
| Depth | how deep the depth map reaches (parallax; about 0 for grass, more for rock) |
| Ground | the flags a pattern has: blocked, building spot, mining ground, ship ground (`PatternDef`); they decide what may stand and grow on it |
| Minimap colour | the cell's colour on the minimap |
| Name | its name in the list, in the map's languages |

- **Generated maps** are made the way the conversion makes them for the base game's textures ([renderer.md](renderer.md)
  §25 item 3): a depth map integrated from a given normal map; a normal map derived from the depth map, or, with
  neither given, from the picture (weaker: a picture holds colour, not shape). The editor shows the generated map
  beside the picture, on a test patch of ground, before the texture is kept.
- **None** draws the texture flat (no normal map) or without parallax (no depth map), as the base game's textures do
  when the parallax setting is off.
- **In the package** the images are stored compressed as the converter stores the base game's (BC7 colour, BC5
  normals, BC4 depth; [assets.md](assets.md) §6.2), and the definitions as a data-only mod's would be: the map's
  textures are a layer of its own while the map is loaded and are gone after it. [TODO] their pattern ids, scoped to
  the map so two maps' textures never collide.
- **The original format** has no custom textures: their entries are disabled, and setting a map that uses some to
  Original asks which base texture replaces each (Swap objects, §3.6).

## 5. Undo [draft]

The original's editor has no undo. The remake's: every edit is an editor operation that knows its inverse (the cells and
objects it changed, as they were), kept on a history; Undo applies the inverse, Redo the operation again. A brush stroke
is one operation from press to release. Whole-map operations (generate, resize, mirror, replace) keep the map's
sections they change. The history has no fixed number of steps: it is bounded by the memory it takes (a setting), the
oldest steps going first, and it lasts until the editor closes; saving does not clear it.

## 6. The map format and the package [draft]

A map made or saved by the editor is a map package (`<name>.sadkmap`, [assets.md](assets.md) §7) in the remake's own
format ([assets.md](assets.md) §7.2): a list of named, versioned sections, each owned by a system, so mods' layers fit in
and a section of a missing mod is kept and written back unchanged. The editor also writes maps in the original's format,
for the original game (§6.4), and imports DnG maps (§6.5).

New in the package, set in the editor's map settings:

### 6.1 Mods: embedded or required

For each mod the map uses, the map's author chooses:

- **embed**: a copy goes into the package (`mods/<id>/` or `mods/<id>.zip`), and the map brings it wherever it goes
  ([assets.md](assets.md) §7.1: when it loads, its order after the player's mods, its identity in the map's content
  hash, the trust rule);
- **require**: the package names it (`RequiredMods` in `map.xml`: id, version range, optionally the content hash), and a
  player without it is told which mod to install (assetshare, milestone 4, may fetch it).

**An installed mod with the id of an embedded one**: the installed mod is used when its version is in the range the map
names; otherwise the embedded copy is loaded for this map alone, and the installed mod stays as it is.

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
- **Trust**: a C# script is code from whoever made the map, so it runs only after the player agrees (§6.3), always:
  also a script that keeps to a restricted surface (no files, network, reflection, threads, Harmony or unsafe code)
  asks, since a check of the surface is not a promise that the code is harmless.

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

### 6.4 Map formats: Remake and Original

File, Set map format chooses what Save writes (the maintainer, 2026-12-10):

| Format | Files | Played by |
|---|---|---|
| Remake | `<name>.sadkmap` (above) | the remake |
| Original | `<name>.s2m`, with `<name>.bin` (the environment), `<name>.bmp` (the preview) and `<name>.lua` (the script) | the original game and the remake |

**Everything only the Remake format supports is disabled in the Original format** (the maintainer, 2026-12-10): its
menu entries, tools, fields and list entries are greyed out and say "Remake format only". That is embedded and
required mods (§6.1), C# scripts (§6.2), custom textures (§4.4), the environment's additions (partial zones, water
colour, weather, time of day, custom textures, §3.3; the original's fields and round zones stay enabled), and objects
and textures only a mod brings. Setting an existing map to Original lists what it uses of these, asks for a base
replacement where one is needed (custom textures, a mod's objects: Swap objects, §3.6), and removes the rest. Check map
tests what the original's loader needs:

- **The original's rules for a map file** (map-format.md): MapInfo's name equals the file's base name (it names the
  `.bin` and the `.lua`); each distinct map has its own GUID; MapInfo version 15 with every tribe's starting goods and
  sacrifices written out (the original fills them in only for older versions); the id counter above every object's id;
  the cells' flags derived from their textures (§3.6).
- **What DnG-AdK-Mapedit found**: without the preview `.bmp` next to the map under the same name the original crashes,
  so Save always writes it (Render map's render, §3.1); a multiplayer map lies in `data/maps/freegamemaps` with a name
  that starts with `MP_`, and a map with an environment of its own must lie there too; the map has more salt than gold [the converter's
  rule, its reason not given]. Check map warns about each.
- **The script** is Lua 5.0, as the original runs it ([lua.md](lua.md)).
- [TODO] whether the original loads an unencrypted `.s2m` or the editor must encrypt it as the shipped maps are
  (DnG-AdK-Mapedit's output, which the original loads, is the comparison).

The Remake format holds everything above; an original map opened in the editor keeps its format until it is changed.

### 6.5 Importing DnG maps

*The Settlers II: 10th Anniversary* (DnG, *Die Siedler II: Die nächste Generation*) runs on the same engine and ships a
full map editor; the community makes AdK maps in it and converts them with DnG-AdK-Mapedit. File, Import DnG map does
that conversion in the editor:

- **The file**: decrypted and read as the converter does; [TODO] the format's differences, measured against
  map-format.md (subsystems.md, "The S2DnG editor lead", has them as not yet measured).
- **The cells' flags** are derived from AdK's textures (§3.6), not taken from the DnG file.
- **The one texture that differs** (the maintainer, 2026-12-10): DnG's harbour pavement is a building spot, and the AdK
  texture with the same id is sand, without one. AdK has DnG's harbour texture too (`z_pavement_00`, the pattern named
  "SHIP", ship ground), but the import's replacement is plain sand (`pattern_sand`, `z_sand_00`, "sand" in `patterns.lua`; no building
  spot, which a harbour does not need: map-format.md §6.4, H3); the import says how many cells it swapped.
- **The swap list** (§3.6) starts from the DnG preset: what DnG has and AdK lacks to its AdK counterpart, and the
  resources AdK has and DnG lacks (salt, gems) offered as swaps.
- **The rest** is set in the editor as for any map, as DnG-AdK-Mapedit's tabs do: harbours and ship routes, the
  environment, the players, the starting goods and sacrifices.

## 7. What the editor needs from the engine

- the remake's own map format (§6) and its writer: today only the `.s2m` reader and the package job exist;
- editing outside a match: the world built from a map without a running tick (the original's batch editing), the
  rules of placement and validity callable for a cell;
- the map view as a mode of its own (from `tools.mapviewer`), with the editor's overlay and picking;
- the source compiler for map scripts (exists for source mods), and the map package's mods joining and leaving the mod
  set (assets.md §7.1: to do).

## 8. Open

- **Test play** (in version 1, which the maintainer tests, 2026-12-10): the map started as a free game from the editor
  without saving it, and back into the editor where it was left; [TODO] its form (a key, the players' setup).

- The C# script profile's name and version (§6.2).
- The original's two editor presets as data: `scatter.lua` as the first brushes (§4.2) and `copypaste.lua` /
  `copypaste.dat` as kept copies of the Copy mode (§4.3); [TODO] reading them (lua.md "recording" scripts).
