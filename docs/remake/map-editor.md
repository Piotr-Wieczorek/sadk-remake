# The map editor [draft; version 1 built, version 2 half built]

The remake's map editor: making and changing maps for the remake, and the map package's new capabilities that come
with it (bundled mods, C# map scripts). A draft of the maintainer's plan (2026-12-10), not complete; the UI follows a
contributor's sketch. Decisions still open are listed in §8; what each version holds, and what is built, in §9.

Related: the original's own editor, hidden in the client, is specified in [sadk-resurrected
`docs/sim/map-editor-devtools.md`](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/map-editor-devtools.md)
(tool modes, brushes, generators, batch editing, saving); map packages in [assets.md](assets.md) §7; mod packages and
trust in [mods.md](mods.md); map scripts in [lua.md](lua.md).

## 1. Where it lives

- The editor is a built-in mod of its own, `core.mapeditor` (the maintainer, 2026-12-10), beside `core.game` and
  `core.mainmenu` ([mods.md](mods.md) §11a): always loaded, built on `core.game`. It is also the game's map viewer (the
  maintainer, 2026-12-10): looking at a map and editing it are one screen, the map's data shown by the View menu's
  overlays (§3) [implemented].
- The main menu opens it (`core.mainmenu`'s Extras panel, where the map viewer is today); "Exit editor" returns there. It opens on
  the map opened last that is still there (File's first recent entry); without one on the first map package of the installation,
  which is then not put into the recent list (the maintainer's tester, 2026-12-22) [implemented: `EditorView`].
- It edits through the engine's and `core.game`'s systems, as the original's editor edits through `NLogic::Edit` with the
  logic tick stopped (batch editing, map-editor-devtools.md §3.2): placing a building, a tree or a resource uses the
  same placement and validity rules as the game (§3.10 there), so a map that the editor accepts is a map the game runs.
  **The world stands still** (the maintainer, 2026-12-10): the editor builds the map's world as a match does
  (`Core.Game.Editing.EditorWorlds`) and runs no tick; every change goes through `Core.Game.Editing.MapEditing` on the
  main thread, which ports the original's set-up mode (`SetVertexElevation` S 006736a0, `SetCellPattern` S 00674360, the
  dirty-rectangle flush S 006730e0) and the grid-bit passes (`GridBitPasses`: water S 0067b390, shore S 0067b150,
  pattern bits S 00673050, cliffs S 0067be50, the whole map before saving S 00672f30) [implemented; the passes give all
  20 shipped free-game maps' stored bits back, `MapEditingTests`]. The world's events reach the same renderer feeds as a
  match's (`WorldFeeds` with a `FeedTarget`), so the view shows each change as the game would. Because nothing ticks it,
  the editor holds the concrete world, the one exception to the presentation's views-only rule (sim-boundary.md §4,
  `Repository/ClientBoundaryTests`); test play runs a match like any other.
- **Its sound is a match's without music** (the maintainer, 2026-12-10; no music since 2026-12-11): opening the editor stops
  the main menu's music and leaves the playlist empty (the match's audio, `MatchAudio`, over the standing world with the
  editor's clock, `MatchAudio.StopMusic`; the editor's world sets no player up, so no tribe's tracks join and the battle loop
  never comes); the listener follows the camera and the map's ambient sounds play where they lie, an ambient sound placed,
  removed, undone or redone at once (the original's editor hands its list's changes to the sound: `Sound_AddEmitterAtCell`
  S 0078c320, `Sound_RemoveEmitterAtCell` S 0078c370). While the object list plays an ambient sound on a click, the map's
  ambient sounds are held silent (`AudioService.AmbientsHeld`, apart from the game's pause), so the one chosen is heard alone.
  Leaving the editor gives the main menu its music back [implemented].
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
| icon bar | the file actions, the modes and three dialogs as icons (below); View, Toolbar places it: horizontal under the toolbar, off, or upright in front of or behind the object list, wrapping into a second column where the window is too low (the maintainer's tester, 2026-12-11: wide screens) [implemented: `EditorSettings.Toolbar`, `core.mapeditor.toolbar {place}`] |
| Objects / Brushes | two tabs: the object list and the brush list (§4.2); the panel's edge is dragged to widen or narrow it, the width kept (§4.2) |
| Biome, section | the biome chosen in a drop-down, and the sections of the list (§4.2) |
| Selection | the entries, each with a rendered icon on its left (the original's element list, `RefillElementList` S 00608160) |
| map view | the game's renderer on the map, with the editor's overlay (the original's editor overlay, map-editor-devtools.md §3.12) |
| minimap | the map from above, flush in the window's top right corner beside the toolbar and the icon bar, over the map view's corner (the maintainer's tester, 2026-12-11: less distracting; `dock="windowtopright"`); a click moves the view; in the game's look round in the match minimap's brass frame (the look, below) |
| currently used tool | the active tool's options (radius, strength, probability, the player a building belongs to, a harbour's direction, …) and its key bindings; it scrolls when they do not fit |
| status bar | what lies under the cursor, the active tool and the map, in the fields the user chooses (below) |

**The icon bar** (the maintainer, 2026-12-10), in this order; the emoji name each icon's motif, and the icons are the
editor's own pictures (SVG, the same on every system), in the game's look on the game's round buttons, a mode's ringed while it is
active (the look, below):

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
| | a triangle and its mirror image on either side of a dashed line | Mirror (§3.4) |
| | separator | |
| ⚓ | an anchor | Harbours |
| | a buoy with a dotted line | Routes |
| ☀️ | a sun | Edit, Environment (§3.3) |
| 💡 | a light bulb | Edit, Logical editor (§3.7) |

A mode's icon stays pressed while the mode is active; every icon's tooltip names its entry and key.

**Built from data** (the maintainer, 2026-12-10): the screen's regions are placed by `mapeditor/screen.xml` (an asset of
`core.mapeditor`, so a mod overrides it: `<Region id=... dock="top|bottom|left|right|..." width=... height=... top=...>`; a
bottom corner with `top` fits its content, at least its height and at most up to `top` pixels below the map view's top edge
and never over a region in the window's corner on its side, and its options scroll past that: the tool panel grows up to the
minimap [implemented]; `windowtopleft` and `windowtopright` stand flush in the window's corner, the top rows ending beside
them), and each
region, mode, left-panel tab, status field and overlay is an entry of an open registry (`Core.MapEditor.MapEditorParts`:
`Regions`, `Modes`, `Tabs`, `StatusFields`, `Overlays`; registering returns the handle a mod disposes in `OnUnload`; a mod
declares a mode or a dialog by attribute too, `[EditorMode]`, `[EditorDialog]`, registered for it when the mod set loads, while
core.mapeditor registers its own in `MapEditorMod.RegisterEntries`, the door a tool or a test without a mod set calls). The
menus and the icon bar are declared through intents, as the main menu's entries are (`core.mapeditor.addmenu`,
`.addmenuitem`, `.removemenuitem`, `.addicon`, `.removeicon` in a mod's `intents.xml`; an entry emits an intent, so a
mod's entry is the same as the editor's own). The controls are Godot's, styled by the editor's look (below).
[implemented: the regions, the menu bar, the icon bar, the tool panel, the status bar with the user's choice and order of
its fields, the minimap]

**The keyboard stays the editor's** (the maintainer, 2026-12-10): no button, check box, slider, drop-down, tab bar, list or
tree of the screen takes the keyboard, so after a click on one a key still reaches the editor (its modes, Space, Ctrl + Z,
Delete). Only a text field takes it, while it is typed in: Enter, Escape or a click on the map gives it back. It covers
every control under the screen, a mod's regions, tabs and panels included, also those added later (`EditorKeyboard`);
dialogs and menus keep their keyboard while open [implemented].

**The minimap** (`core.mapeditor.minimap`, placed in the window's top right corner by `mapeditor/screen.xml`) is the map from straight
above, drawn as the match's minimap draws its overview (`RenderOverviewTexture` S 00680d90) and drawn again a moment after
an edit; the view's frame is outlined on it, and a click or a drag with the left button moves the view there. Its camera spans
the ground's whole height range, where the original's takes only the two corner cells' heights and cuts the mountains off
(`MinimapOverviewCamera`; the maintainer's tester, 2026-12-13); Render map's picture too. [implemented]

**The status bar** (the maintainer, 2026-12-10) shows the coordinates and heights under the cursor and whatever else the
user picks: a right click on it, or the small button at its end, lists the fields to switch on, and they can be dragged into
another order; the choice is kept in the editor's settings (`core.mapeditor.statusfields`, the fields' ids in their order).
Fields too long for the bar are cut, and the whole text is in the field's tooltip. Every field is an entry of
`MapEditorParts.StatusFields`, so a mod adds its own. [implemented]

| Field | Shows | At first |
|---|---|---|
| Coordinates | the cell (logical grid) and the vertex (detailed grid) under the cursor, both, since tools and scripts use either | on |
| Height | the height at the vertex, and above or below the water level | on |
| Slope | the steepest height difference to the neighbours, and the slope class the game derives from it (map-format.md §5.3, `Elevation_HeightDiffToSlopeClass` S 00675d30) | |
| Ground | the cell's texture and its flags: blocked, building spot, mining ground, ship ground, water, shore, cliff | on |
| Resource | the ground resource and its amount | |
| Objects | the deposits, doodads, animals, spawn points (caves) and harbours on the cell, by name; a building (on every cell it covers) and a ship with its player, a chest with its content | |
| Building spot | the largest building that fits on the cell, as the View menu's Building spots shows it | |
| Player area | whose start area the cell lies in (the nearest start position), and the distance to that start position | |
| Zone | the environment zone at the cursor (§3.3) | |
| Continent | the land mass or water body the cell belongs to | |
| Tool | the mode and its options (radius, strength, probability, brush), and what the mouse buttons do | on |
| Selection | how many cells are selected | |
| Map | its size and format (Remake or Original, §6.4), and whether it has unsaved changes | on |
| Messages | the last operation's result ("1,204 places changed"), warnings | on |

**The look** (the maintainer, 2026-12-10): the whole editor is styled like the game itself, as the in-match interface draws it
from the converted data: the menu bar, the icon bar and the status bar as the match's top bar (dark leather, a copper rim, its
end cap); a menu's title lit as the match's MESSAGES and MENU buttons and set in the game's serif in parchment gold; popup
menus as the combo box's navy items; the left panel, the tool panel and the tooltips in the game's tip frame (the tool's name in
the game's Garamond subline); the Edit and Generate dialogs and the editor's windows in the selection window's copper frame
with its orange title band and close button; tabs, buttons, drop-downs, text fields, scroll bars, sliders, separators and the
tree's arrows from the in-match and menu layouts' pictures; the icons on the game's round buttons; the minimap in the match
minimap's round brass frame, masked round as the match masks it (`menuingame.xml` `miniMapBorder` and `miniMap`'s shape,
placed by their deployments; a press outside the round does nothing). It is a Godot theme, `ui/mapeditor.tres` of
`core.mapeditor`: its pictures are regions of the converted installation's interface atlases named by their `vfs://` paths
(`game/gfx/ui_ingame.dds`, `ui_ingame4`, `ui_ingame5`, `ui_menus`; the file names each region's layout element), its fonts
the engine's, so the repository holds no picture of the original.

The editor's screen root carries a theme of its own (`Core.MapEditor.EditorLook`): the game's theme (`UiTheme.Current`) with
every layer's `ui/mapeditor.tres` laid over it, bottom to top (`UiTheme.Layered`). The editor's regions, a mod's regions and
tabs, and the dialogs, windows, popup menus and tooltips, which all hang under that root, take it; the main menu and the
in-match interface keep the game's theme. A mod's `ui/mapeditor.tres` holds only what it changes. The regions take type
variations of the editor's own (`Core.MapEditor.EditorVariations`): `MapEditorBar` (the bars), `MapEditorPanel` (the
panels), `MapEditorMinimap` (under the minimap's frame) and `MapEditorIconButton` (an icon, with the icon `marked` drawn over
an active mode's), declared on the game theme's variations in core.mapeditor's part of the game's theme (`ui/theme.tres`)
and styled anew in `ui/mapeditor.tres`; a mod restyles them in either. View, Look chooses the game's look (at first) or
**Plain**: without `ui/mapeditor.tres`, Godot's controls as the game's theme draws them, flat icons and a square minimap;
the choice is kept in the editor's settings (`core.mapeditor.look`) and shown at once (the screen is built again).
[implemented: `EditorLook`, `EditorVariations`, `ui/mapeditor.tres`, `core.mapeditor.look {look}`, `MinimapFrame`; tests
`LookTests`]
View, Interface size sets the game's own setting Interface size (Auto or 75 % to 300 %, the options' Interface tab;
`remake-rendering.md` §2.5): the whole window follows at once and the game keeps it; the radio entries are checked by
`interface:size=<n>` (a check on the game's interface settings). [implemented: `core.mapeditor.interfacesize {size}`; seen
at 200 % and switched to 100 % in a 2560 × 1600 window, Forward+]

**The user's choices** (the maintainer's tester, 2026-12-13): what the user chose stays chosen in the next session and the next
run: the View menu's overlays and regions (Status bar, Object list, Minimap) and every mode's options, the radius, strength
and probability the modes share, Add's allow replacements and amounts, Fill's check texture, the categories Brushes leaves out
and the chosen brush, what the copies put down (Copy's layers, height, Replace, flips, drawn cliffs, owner and the types left
out, which Rotate and Mirror share), Copy's "Copy the selection", Rotate's players, Cliff mode's tool, and Mirror's choices (what
to do, the symmetry, its rows with the seam, a part's flips; not the centre and the rectangle, which belong to one map). They are
one setting of the user's profile (`core.mapeditor.tools`, a `key=value` line each), which the editor asks its options for
every two seconds and when it closes, and writes only when something changed. One mechanism keeps them all: an option is kept by
naming it with a getter and a setter in the open editor's `ToolMemory` (`EditorContext.Memory.Keep`), which gives it its stored
value at once, so a mod keeps its own modes' options the same way (in an `EditorHook` of `MapEditorParts.Hooks`). A test play's way back restores
the overlays as they were left. [implemented: `ToolMemory`, `EditorSettings.KeepTools`]

## 3. Menus [draft]

**File**

| Entry | |
|---|---|
| New | an empty map of a chosen size and ground |
| Open | a map package: an original map (converted, `.s2m` inside) or a remake map; asks first what becomes of unsaved changes |
| Open user maps folder | the folder Save writes to (`<user data>/maps/`) in the system's file browser, to copy maps in and out (the maintainer, 2026-12-11: instead of file pickers for Open and Save) |
| Import DnG map | a map made in the editor of *The Settlers II: 10th Anniversary* (DnG), converted (§6.5) |
| Set map format | Remake or Original: what Save writes, and what the editor offers and checks (§6.4) |
| Save, Save as | the map in its format (§6.4); Ctrl + S, Ctrl + Shift + S |
| Render map | an image of the whole map from above, made the way the map's preview is (§3.1), at a resolution and into a folder the user chooses |
| Test play | the map started as a free game without saving it, and back into the editor where it was left (§8); F5 |
| Test play with setup | the same, after the free game's setup: the players, their tribes, teams and colours, the start resources, the win condition (§8); Shift + F5 |
| the four maps opened last | |
| Exit editor | back to the main menu; asks first what becomes of unsaved changes |

[implemented: New, Open, Open user maps folder, Set map format, Save, Save as (in both formats), Render map, Test play, Test
play with setup, the maps opened last, Exit editor, Import DnG map (version 3, §6.5)] Saved maps go into the user folder's `maps/`
(`maps/<name>.sadkmap` in the virtual file system, the layer `core.mapeditor:maps`), where the free game's map list finds
them the next time it opens (`SaveTests.ASavedMapIsOfferedByTheFreeGame`). Maps copied into the folder or out of it by
hand are listed once the game's window has the focus again (`EditorMaps.Refresh`: the layer is mounted again when the
folder's packages changed). A map keeps the type of the package it came from (a free-game map stays one,
a campaign map stays out of the list) and a new map is a free-game map; a saved map with a shipped map's name stands in
place of the shipped one, which comes back when the file is deleted.

**Generate**

| Entry | |
|---|---|
| Settings | the generator (one of an open registry) and its parameters, a small preview of what they make, presets of kind `generator.<id>` (`core.mapeditor.generate.settings`); its button opens Generate map |
| Generate map | a map from the settings, either on the open map inside Where as one undo step, or as a new map of a chosen size, ground and height made as File, New makes one, with the generation as its first undo step (`core.mapeditor.generate.map`) |
| Apply heightmap | the ground's heights from a grayscale image (§3.2; `core.mapeditor.heightmap`) |

**The generators** are an open registry (`MapGenerators.Registry`, `MapGeneratorType`: id, name, description, a factory of
the `MapGenerator`); a generator names its parameters (`GeneratorParameter`: number, whole number, choice, file, seed, switch,
each with its range, text and tooltip), from which the Settings dialog builds its rows (the kinds are a registry,
`GeneratorParameterKinds.Registry`, `GeneratorParameterKind`: a row built by the entry registered under the kind's id, so a mod
adds a kind or replaces the row of one of core.mapeditor's by its id; 0.4.0), and works on a `GeneratorRun`: the
world in set-up mode with its edit open, Where, the values, the registry, the terrain grid's frame and the pictures its file
parameters name. A mod registers its own the same way. The settings stay while the game runs; presets keep them. Both of the
original's generators are ported whole, their bugs fixed:

- **Noise terrain** (`core.mapeditor.noise`, `NoiseGenerator`): the original's `ai::terrain::TerrainGenerator` (S 006b0e60, run
  S 006b24f0), which its game never starts (map-editor-devtools.md §3.11, §10 q6). Four modes: Perlin noise sets every
  height to `trunc(amplitude · noise + 0.5)`; FBM and multifractal noise add `amplitude · noise` to the heights; fault lines
  raise one side of a line between two border points and lower the other by a random step, as often as the octaves say.
  The eight noise parameters, the extent in x and y, the height factor and the fault lines' seed are the dialog's rows
  (the constructor's values as defaults: 8 octaves, every factor 1, amplitude 1000, seed `0x5432ACE0`). The noise is the
  original's (`OriginalNoise`, ported in float32 in the original's order) with three fixes: the Perlin lattice hash uses the
  classic constant and mask, where the original's (one hex digit short each) keep the noise between 0.875 and 1, so its
  terrain is nearly flat ([original-bug] S 006b0f20); FBM and multifractal noise double the sample point after each term,
  where the original samples every term at the same point ([original-bug] S 006b1760, S 006b1800); and the last row and
  column of vertices are generated, which the original leaves unchanged ([original-bug] S 006b1910, S 006b1a90, S 006b1c30,
  S 006b1dd0).
- **Infomap** (`core.mapeditor.infomap`, `InfomapGenerator`): the original editor's Infomap tool (S 006048f0) from two pictures
  the user picks. The info map's blue channel gives the heights, `(blue − 90) / 255 · 30000` plus a random ±200, and the heights
  the ground (meadow, rock, snow, sea ground around water), fish below 20, ground water and stones; the land map's exact
  colours give rock with coal (red), gold (yellow) and iron ore (magenta), stones (blue), trees and plants (green) and start
  positions (white), each pixel the vertex of its place. The random numbers are the C runtime's `rand()` from the dialog's
  seed in the original's order; offset, scale and noise are parameters with the original's values. Fixed: the original
  reads both pictures from the UI's textures by name, which on a shipped install resolves `infoMap` to the in-game info
  map overlay (512 × 64 DXT3, read as 32-bit pixels past its end: the crash) and `landMap` to nothing ([original-bug]
  S 006033d0, S 00603d60); a white area adds a start position per pixel, the remake one per cell ([original-bug] S 00603d60).

[implemented: the registry, both generators, the three dialogs, the presets of the noise generator (the original's
defaults, hills, fault lines, rough ground); tests `GenerateTests`]

**Edit**

| Entry | |
|---|---|
| Undo, Redo | every edit undoable (§5) |
| Environment | the environment editor (§3.3): the map's sky, light, colours and fog, its zones, water colour, weather, time of day, custom textures [implemented: `core.mapeditor.environment`, the original's fields and the zones with the remake's partial zones, blend curve and probe; the extras [TODO] version 3] |
| Mirror map | chooses the Mirror mode (§3.4): a fair multiplayer map from one part of it, or a part turned over [implemented: `core.mapeditor.mirror`] |
| Resize map | a new size, the map stretched to it or placed freely on it (§3.5) [implemented: `core.mapeditor.resize`] |
| Water shader | the map's water look: one of `graphics.xml`'s water presets, the index the map info keeps (below) [implemented: `core.mapeditor.water`] |
| Mods of this map, Scripts | the mods the map carries or requires (§6.1) and its C# script (§6.2), Remake format only [implemented: `core.mapeditor.mods`, `core.mapeditor.scripts`] |
| Ground looks | a look of the map's own, started from a look of the game, its type part written and tried on the ground at once (§4.5), Remake format only [implemented: `core.mapeditor.groundlooks`] |
| Sacrifices and starting goods | per tribe, the sacrifices its temples offer on this map and the goods its headquarters starts with (§3.8); also an icon of the icon bar [implemented: `core.mapeditor.tribes`] |
| Swap objects | one ground texture or object kind replaced by another, as a list of swaps (§3.6) [implemented: `core.mapeditor.swap`] |
| Logical editor | finds the cells that meet conditions and changes them by operations (§3.7) [implemented: `core.mapeditor.logic`] |
| Use pre-made logical editor preset | runs a saved rule of the logical editor at once, on the map or the selection (§3.7) [implemented: `core.mapeditor.logicpreset`] |

**What the Edit and Generate dialogs share** [implemented: the base, `Core.MapEditor.Dialogs.EditDialog`]: each dialog is a
window over the map that stays open while the map is looked at and edited, one per dialog; its entries in the menus and the
icon bar open it (`core.mapeditor.dialog {id}`) and are disabled while no dialog of their id is registered
(`MapEditorParts.Dialogs`, which a mod adds to). The editor's keys with Ctrl (Undo, Redo, Save, the menus' shortcuts) work while
a dialog has the keyboard, unless one of its fields takes the key (a text field's own Ctrl + Z). Below the dialog's own controls:

- **Preset**: the dialog's settings saved under a name, loaded and deleted (`EditorPresets`): a mod ships presets as
  `mapeditor/presets/<kind>/*.xml`, the user's are files in `<user data>/mapeditor/presets/<kind>/`, one per preset, so they
  can be shared; the user's copy of a mod's preset covers it until it is deleted.
- **Where**: the whole map or the selection (the selection at first when there is one); a vertex of the detailed grid is in
  the selection when its nearest cell is (`EditScope`).
- **Collect** draws the places Apply would change on the map, each in its colour (a rule's, a swap's), and counts them, until
  Apply, Close or an edit of the map; drawn a few milliseconds a frame, nearest the view first, so a large map never stalls the
  editor (`EditPreview`, `PreviewMarks`).
- **Apply** is one undoable step (§5); an Apply that fails takes back what it changed and keeps nothing.

**View** (each entry a check box)

| Entry | Shows |
|---|---|
| Toolbar | a submenu: where the icon bar stands, horizontal, off, upright in front of the object list or upright behind it (§2), kept for the next session |
| Status bar, Object list | the screen's bars and the left panel (§2) |
| Start positions | the players' start positions |
| Ambient sounds | the ambient sound sources and their ranges |
| Blocked heights | the cells too steep to build or walk on |
| Resources | the ground resources (ore, coal, stone, gold, water, fish), each in the colour the eye expects of it (the maintainer, 2026-12-10): salt white, coal black, iron ore rust, gold yellow, stone grey, gems teal, water blue, fish a light silver-blue; the colours are data (`colour` on the goods of `mapeditor/objects.xml`, which a mod extends), a mod's good without one gets a colour of its own |
| Building spots | where a building of each size may stand, and in blue the water cells a waterway may cross (a contributor, 2026-12-10) |
| Minimap | the minimap (§2) |
| Logical grid | the grid of everything the cells carry: ground patterns (textures), resources, deposits, buildings, … |
| Detailed grid | the grid of the heights and the doodads |
| Deposits, Doodads, Blocking doodads, Caves, Animals | these objects on the map (to see the ground under them); doodads by whether they block, as the object list's sections |
| Ghost object (add mode) | the object about to be placed, at the cursor, a little lighter (tinted light grey) [TODO: the switch is in the View menu, but Add draws no ghost yet] |
| Fog | the map's fog (`world/environment.xml`) |

Several overlays have an original counterpart in the original's editor overlay and info map (map-editor-devtools.md
§3.12; the build-place icons, `buildicons.gdshader`).

Each overlay is an entry of `MapEditorParts.Overlays` (an `IEditorOverlay` told of every edit, so it redraws what changed),
switched by the View menu's check box of the same id (`core.mapeditor.overlay.<name>`); **On top** draws them through the
hills instead of on them. Building spots asks the game what it asks for a player's own cell (the construction flags,
`ConstructionMap_ComputeCellFlags` S 00675610, with every cell counted as player 1's) and draws them with the game's build
icons; its blue marks are the game's waterway rule for the same player (`net.waterStreet`, `Map_IsShallowWaterCell`
S 0052e550: water no deeper than the data's maximum), so a mod that changes the rule changes the marks. **Map data** opens a
window of the map's data layers, the former map viewer's (`core.mapeditor.overlay.data.*`: the grid bits, resources,
deposits, doodads, animals and their ranges, spawn points, ship routes, harbours with their exits and docks, start and
chest positions, ambient sounds, continents, patterns), with their legend and everything the map holds about the cell
under the cursor. [implemented; Toolbar as a submenu of radio entries (a menu entry's `submenu` and a `setting:name=value`
check), Status bar, Object list, Minimap as the regions' check boxes]

Deposits, Doodads, Blocking doodads and Caves hide their kind of map object while they are off: each is a test of core.game's
map object records (their list: deposit, doodad, spawn point; a doodad's type blocking or not, `DoodadDef.Blocking`), which the
game's object layer asks for every record it places (`ObjectLayer.Hide`): a hidden record leaves its batch (the tools still
reach the object: a hidden kind is only out of sight), nothing is drawn differently, and a record placed later (an Add, an undo) is asked too. A mod registers its own kinds the same
way (`EditorOverlays.RegisterKind(ctx.Registrar, …)` with a test of the records). Animals hide the characters' render layer. [implemented:
`EditorOverlays.RegisterKind`, `ObjectLayer.Hide`]

The overlays' labels (start positions, harbours, spawn points, ambient sounds) keep one size on the screen; one that would
overlap another there is hidden until the view moves them apart, the start positions' larger labels first, and the emitters of
one sound within 8 cells share one label with their number, "Strong desert wind ×5" (the maintainer's tester, 2026-12-11: a
name per emitter piled up into a block) [implemented: `OverlayLabels`, `MapDataLayers.LabelGroups`]. The marks on the ground
(the overlays' cells, dashes, rings and grid lines, the modes' cursors) drape over a few points of each cell while the terrain
is drawn from the finer vertex grid, so the ground between the points could rise above a mark and cut holes into it; their
shader (`shaders/mapeditor/marks.gdshader` of `core.mapeditor`) pulls every vertex one world unit towards the eye along its
line of sight, the same pixel nearer in depth, so the ground no longer cuts them (the maintainer's tester, 2026-12-11)
[implemented: `GroundMarks.Material`, `OverlayLook`].

**The camera** turns, tilts, pans and zooms freely (the engine's `OrbitCamera`); its tilt flattens as it comes near the ground,
as a match's camera does with its zoom: no steeper than the original's tilt by zoom at the eye's distance (about 39° at the
nearest, 46° at a zoom of 1 and 62° from 2 on, `CameraRules.PitchAt`; the editor starts at 50°, so the view flattens only within
about two zoom steps), while the tilt the user chose comes back further out (the maintainer's tester, 2026-12-11: zoomed in,
the camera ran into the ground instead of turning away from it) [implemented: `OrbitCamera.PitchLimit`].

**Tools**

| Entry | |
|---|---|
| Check map | the map's checks: the original's "Validate Map" (map-editor-devtools.md §2.3, tool 7) and the remake's own (every start position usable, …), with the problems listed and each one shown on the map |
| Game speed | 0.1, 0.25, 0.5, 1 (standard), 2, 5, 10: how fast the editor's presentation runs (water, idle animations, ambient sounds); the world itself stands still (§1) |
| Mesh settings | Logical or Detailed: the grid the tools work on and snap to (see the View menu's grids) |
| Hardware cursor | the system's mouse pointer instead of the game's drawn one |
| Statistics | the map's figures: objects by kind, resources and deposits, per player's start area, and with a selection a last column of what lies in it (the maintainer, 2026-12-10) |

**Check map** runs first the original's Validate Map, which refreshes every cell's pattern bits and checks and reports
nothing (`GameSystem_CallSub673050` S 006010d0 → `MapModifier_RefreshPatternBitsAll` S 00673050), as an undoable edit whose
changed cells are listed; then the registered checks (`MapChecks.Registry`, a mod adds its own): the start positions (some
there, each inside the map, on land, not blocked, with room for a building, none twice, the land masses they start on), the
starting goods and sacrifices of every tribe, the harbours and ship routes (an exit, a route reaching each harbour, each
route's harbours there), the objects of the edited world where the editor does not put them (`MapChecks.Objects`: a deposit
in the water, drawn under water at the coast, on a cliff or on a blocking texture; an animal in the water, on a cliff, on a
blocking texture or on another cell the original's save takes animals off, `NResources::System::RemoveAnimalsOnBlockedCells`
S 0053f4a0: bits 0x1, 0x40, 0x100, 0x400, which the remake's save keeps; doodads are never listed, they go in the water too) and
chest places in the water. Each problem is an error, a warning or a note, marked on the map while the window is open; a
click on it moves the view there. **Fix** (the maintainer's tester, 2026-12-16: "first show issues, then allow the user to click
the fix button, issues selectable by checkboxes"): a problem Check map can fix (`MapProblem.Fix`, a `MapFix`: its action's
text and the action; a misplaced deposit's or animal's is to remove it) has a box to tick; "Tick all" ticks every one (again:
none), and Fix (with the number ticked) fixes the ticked ones in one edit, one step of Undo, and checks the map again; a
problem gone since the check (the object removed by hand) is skipped. Nothing is fixed on its own [implemented:
`MapChecks.Fix`, `EditorView.FixProblems`, `CheckWindow`]. **Statistics** (laid out after DnG's statistics window, the maintainer's tester,
2026-12-11) shows one scope at a time, chosen at its top: the whole map, a start area (the cells nearest to a start
position) or the selection. For it: the heights' distribution as a histogram (below the water level blue, above it orange,
logarithmic at first, linear on demand; a bar's tooltip names its heights and vertices) with the lowest, highest and mean
height and the water level; the usable area (land, water, building spots by size, mine and harbour spots, each with its
share of the scope's cells); and a card per kind (doodads, blocking doodads, deposits, animals, caves, ground resources,
ambient sounds, textures, buildings, other objects; the registered groups that have a card, `MapStatistics.Groups`, counted by
the registered sources, `MapStatistics.Sources`, so a mod's objects get a card of their own) listing its types by count with their share; a ground resource's share is among
the goods on its ground (water or land) and its amount is the count's tooltip. Refresh counts anew; Save to file writes
every scope as CSV to `<user data>/mapeditor/statistics/<map>.csv` and shows the file (`MapStatistics.Compute`,
`MapStatistics.Heights`, `StatisticsWindow`). **Game speed** sets the clock the presentation's feeds read; the
world stands still at every speed. **Hardware cursor** switches the interface setting of the game's drawn cursor.
[implemented; Mesh settings [TODO]: the tools snap to the grid their mode works on]

**Move to**

| Entry | |
|---|---|
| Centre of map | the view to the map's centre |
| Player 1, Player 2, … | the view to that player's start position, one entry per player of the map |
| the named points (§4.2) | the view to that point, one entry per point by its name (the maintainer, 2026-12-10) |

[implemented: the players' and the points' entries follow the start positions and points as they are edited]

**Help**: Help (F1, the Help menu's Handbook) opens the editor's **handbook** (the maintainer, 2026-12-10): every menu, mode,
tool and option of this document explained for map makers, with pictures of the editor, opened with the system's default
program for its file type (Godot's `OS.ShellOpen`), so it is read beside the editor in a full window. Help, Keys and mouse
buttons opens the list of what is bound.

- **The text**: Markdown in the repository (readable and reviewable as text), one file per language:
  `mapeditor/handbook/handbook.en.md` and `handbook.de.md` (assets of `core.mapeditor`, in the game's English and German,
  with the editor's own menu and button names). It is for map makers: what each entry, mode, tool and option does, and
  workflows from a new map to a saved one. A mod lays its own `handbook.<language>.md` over the base game's, and adds a page
  with `mapeditor/handbook/<name>.<language>.md`, which follows the handbook as a chapter. Where a language has no page,
  English is shown. [implemented: `Handbook`, `HandbookTests`]
- **The form**: one self-contained HTML file, which every system opens in its browser without a network. The editor makes it
  at run time, no tool the player needs: Help converts the pages found in the virtual file system with Markdig (a table of
  contents from the headings, a stylesheet in the game's colours, each picture embedded as a data URI), writes the file
  into the user's cache folder (`cache/mapeditor/handbook.<language>.html`) and opens it. [implemented: `Handbook.Write`,
  `Handbook.Open`]
- **The pictures**: the handbook shows the editor in screenshots (the maintainer, 2026-12-10), taken unattended with the
  game's `--shot` by `tools/handbook-shots.sh`, one run per picture, in English and German
  (`pictures/<name>.jpg`, `pictures/de/<name>.jpg`), so they are taken again when the editor changes. They show the original
  game's art, so they are never committed (the folder `assets/mapeditor/handbook/pictures/` is in `.gitignore`), and
  no export has them (`tools/export-game.sh` takes only what git tracks): the released game's handbook shows each picture's
  caption in a frame. They are there in a checkout in which the script ran, where the German page falls back to the English
  picture. [implemented]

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

[implemented: the render (`MapPicture`, the overview camera of the match's minimap over the map's width and height in the
map's light), the dialog with resolution, file and overlays, the settings kept between runs; [TODO] the tiles above what
one image holds]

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

[implemented: `Heightmap`, `HeightmapDialog`: the picture through Godot's file dialog (PNG read by the editor's own reader with
its 16 bits, every other picture Godot reads as 8 bits), a colour picture's luminance by the Rec. 709 weights, the heights of
black and white (at first −5000 and 10000, about the shipped maps' 5th and 95th percentile), the bar with the water level,
the preview, Where, Collect (vertices going up orange, down blue), presets of kind `heightmap`; tests `GenerateTests`]

The original's "Infomap" tool is the same idea, a height per pixel, with a fixed scale (`(blue − 90) / 255 · 30000` plus
noise, `MapEditor_ApplyInfoMapImage` S 006033d0), and derives the ground, fish, water, stones and from a second picture the
ore, trees and start positions; on a shipped install it crashes (map-editor-devtools.md §3.11). In the remake it is a
generator of the Generate menu (Generate, above), ported whole; Apply heightmap sets only the heights.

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

**As built** [implemented, version 2 round 2; `src/Sadk.MapEditor/Environment/`]:

- **The state** (`EnvironmentState`, on the session: `EditorSession.Environment`): the environment as it stands, changed only
  through it; every change is a step of the history (`IHistoryStep`) that keeps the whole environment before and after, so undo
  gives the file back to the byte. **The step's grain**: one change of one value; changes of the same value of the same target
  that follow each other within 1.5 s with nothing else kept between them (a spin box held, a colour dragged in the picker, a zone
  or the sun dragged) stay one step. A map without a file of its own shows `local_enviroment.xml`'s default and gets its file with
  its first change; undoing that takes the file away again. Save and test play write it over the files carried over
  (`EditorSession.ReplacedFiles`). The map view follows every change at once (`EnvironmentView`: the shown map's environment
  replaced, the environment layer told, `IMapEnvironment.Refresh`).
- **The dialog** (`EnvironmentDialog`, Edit, Environment and the sun's icon; no Apply, every change is made at once): the map and
  its zones as a list, Add zone (at the view's centre) and Remove zone; for the map the sky dome (`graphics.xml`'s), the light's
  heading and elevation, for a zone its centre (the original's world x, z: Godot's x, −z), inner and outer radius and blend; then
  the values (background and fog colour, ambient light, sunlight, shadow intensity, fog start and end), for a zone each with
  **sets** ticked when the zone names it (a value it does not name shows the map's). Take the game's default puts
  `local_enviroment.xml`'s values in place of the map's own (the zones stay). Presets of kind `environment` keep the map's own
  values. The probe check box lights the view as at the cursor (`IMapEnvironment.Probe`, on whatever serves the map's environment).
- **On the map** (the mode `core.mapeditor.environment.zones`, which the dialog chooses while it is open, "Zones on the map"):
  each zone two circles (the chosen one yellow) and a cross at its centre, the sun's arrow on the ground at the view's centre
  pointing the way the light falls. Left click on a free place adds a zone (the map's values; the radii of the zone chosen last,
  else a twentieth of the map's width and twice that); a press on a zone chooses it, dragged from inside it moves it, from one of
  its circles sizes that radius (the outer never under the inner); the sun's end dragged sets the heading and the elevation (the
  nearer the end to the view's centre, the higher the sun); right click removes a zone. Each press to release is one step.
- **The file**: a partial zone's `<Values>` carries only the attributes it names; a smooth zone says `blend="smooth"` on its
  `<Sphere>`; an environment without either is written as the converter writes it. The runtime blend is core.game's
  ([renderer.md](renderer.md) §11.2), so a match draws the map as the editor shows it.
- **The Original format** (§6.4): the partial zones' "sets" boxes and the blend are greyed "Remake format only" (a box may be
  ticked back, a smooth zone set back to linear); Save writes the `.bin` and the package's environment with every zone whole (a
  value it does not name taken from the map's) and linear (`EnvData.AsOriginal`). Set map format lists the environment's remake
  parts one by one (partial and smooth zones, water colours, weathers, spells, the day, the sky's values;
  `EnvironmentFormat.Notes`) and takes them off the open environment in the step of the change (`EnvironmentFormat.ToOriginal`),
  so the view shows what Save writes and one Undo brings them back.
- **The zones' API** for Mirror and Resize: `EnvironmentState.TransformZones(name, zone → zones)` (none: the zone goes; one:
  moved and sized; more: copies) and `MoveAndScaleZones(name, centre → centre, radius factor)`, each one step, which joins
  the world's edit when it is made while one is open (Mirror's Apply: one Undo takes both back, `EditHistory.Add`);
  `ZoneSpace` converts between the original's x, z and a map's vertices (the origin depends on the map's size: a resize
  converts through the old map's geometry and back through the new one's).
- **The status bar's Zone field**: the zones whose blend reaches the cursor, each with its weight before the share.

**The additions as built** [implemented, version 3 round 3; the file `EnvExtras`, the drawing core.game's
([renderer.md](renderer.md) §11.3), the editor `EnvironmentDialog.Extras`]:

- **The file**: elements of the remake's own in `world/environment.xml`, after `<Values>`, for the map and in each `<Sphere>`:
  `<Water color strength/>`, `<Sky zenith exposure sun/>`, `<Weather kind strength wind windSpeed/>`; for the map alone
  `<Day length start fixed?>` with its `<Hour hour skydome lightheading lightelevation background lightambient lightcolor
  shadowIntensity fog/>` keys (the form of `daytimes.xml`'s, without its misspelt `lighteeading`, [original-bug] S 00684130)
  and `<Spells>` with `<Spell from length kind strength wind windSpeed/>` and one `<Random every length kinds strength="min
  max" wind/>`. A file without them is written as before; they are read and written to the same bytes and undone to the
  byte, as every other value. The Original format drops them (above).
- **Water colour**: the map's and the zones' colours with a strength (how far the water look's colour gives way), blended by
  the zones' rule **at each place of the map**, not at the camera's focus: a green marsh stays green wherever the camera is.
  It colours the water's surface and the ground under the water (the under-water tint is most of what water looks like from
  above).
- **Weather**: a kind of core.game's weather table (rain, snow, dust, fog banks; a mod adds kinds), its strength, the wind's
  heading and speed, for the map and each zone, blended at the camera's focus by the zones' rule. **Spells** stand in for the
  map's own weather while they last (zones keep theirs): the map's list (from which minute of the match, for how long) and
  random spells (every so many minutes on average, for so long, the kinds, a strength range, the wind's top speed), drawn from
  the match's seeds (the setup's seed, the network seed, the match's own seed and the map's id), never from the simulation's
  random numbers; a spell fades in and out over half a minute, one from the match's start is there at once. Every match draws
  other random weather: an offline match its own seed (`MatchSetup.MatchSeed`, drawn when it starts), a network match the
  lobby's seed, the same on every machine; a save, a replay and a command log keep both, so they show the same weather
  [implemented].
- **Time of day**: hours with the light, the colours, the fog, the sky dome and the sun's direction; between two hours each
  value runs straight to the next (the heading the short way round, the sky dome the earlier hour's); the day's length in
  minutes of the match's clock, the hour it starts at (by default `graphics.xml`'s `<Enviroment localtime>`, the exe's
  default 10, S 00684c38), or a fixed hour. The zones blend over the hour's environment. The original reads the day's keys
  and never runs them (`CEnviromentMgr::Update` S 00683d50 keeps the hour at `localtime`): the running day is the remake's own.
- **The sky's values**: the sky's colour overhead (blended over the remake's sky gradient), the exposure, the sun's disc (its
  size in degrees, 0 none), which shows the original's `sun.tga`, and the moon (`moon.dds`) opposite it at night (`<Sun>`,
  `<Moon>` of `graphics.xml`, S 00684c38; renderer.md §11.3) [implemented]. [TODO] own sky textures, cloud layers, a grading table and the water's textures; height and volumetric fog
  and glow (the world's passes write their own fog, so a height fog needs the world position in `sadk_fog`).
- **The dialog**: the tabs Light (the original's values, of the map, a zone or a chosen hour), Water and sky, Weather (with the
  spells, map only) and Day, entries of `EnvironmentTabs.Registry` (`EnvironmentTab`: a title, what builds its page and what
  fills its rows after the dialog's own each time the state, the choice or the format changes; a mod adds a tab; 0.4.0); every value of a zone or the map has a **sets** box (unticked: the map's, or none). The list
  holds the hours of the day under the zones; a chosen hour is edited on the Light tab, Add hour takes the light shown at the
  preview's hour. **Show minute** sets the minute of a match the view shows (its hour, its spells' weather), and the line
  beside it names both. The editor shows the day and the weather whatever the player's options say (a quarter of the
  particles with weather off).
- **Presets**: the dialog's presets row keeps the map's values, a chosen hour's or a chosen zone's (the map's where the zone
  names none) and loads a preset into what is chosen (`EnvironmentPresets.Take`): into a zone its colours, shadow intensity and
  fog, which the zone then names all, as DnG-AdK-Mapedit's "Overwrite current zone" (a zone has no sky dome or sun of its own;
  in the Remake format the preset's water, sky values and weather come along, the day and the spells only into the map's).
  DnG's "Overwrite current zone" (`Environment_preset_local_Click`) gives the zone the preset's ambient and sunlight colours
  swapped, a bug of that tool: its labels of the map's two colours are swapped against the original's reading, its zone
  writer's are not. The remake gives a zone the colours the preset gives the map [known: DnG-AdK-Mapedit's source]. DnG-AdK-Mapedit's 25 environment presets
  are shipped as the `.bin` files they are (`mapeditor/presets/environment/`, public domain) and read as the original reads a
  map's sidecar (`EnvironmentPresets`, a reader of `.bin` files registered in `EditorPresets.Readers`; any map's
  `.bin` dropped into the user's folder of the kind is a preset too); three hours' presets (dawn, evening, night) as XML.
- **The player's say**: core.game's options on the game tab (the graphics tab is full): the maps' weather `Full`, `Low` (a
  quarter of the particles) or `Off` (no particles, no sound), and whether the maps' time of day runs (off: the map's own
  light).
- **Intents** for script flows: `core.mapeditor.environment.water`, `.weather`, `.spell`, `.day`, `.hour`, `.preset`, `.preview`
  (docs/development.md).

**Water shader** (`WaterDialog`, `core.mapeditor.water`) [implemented]: what the original keeps per map for its water is one
number, the map info's water preset (`+0x1cc`, map-format.md §4.2), whose only reader is `CMapRenderer::InitForMap`
S 006883e0 → `WorldRenderer::SetWaterPreset` S 006a66e0: the index of one of `graphics.xml`'s `<WaterProperty>` presets (its
normal maps, its water and wave colours, opacity and reflection, the shallow and deep colours of the ground under the water;
an index out of range is preset 0) [known]. The `.bin` holds nothing of the water. The dialog lists the presets with their
values and sets the index through set-up mode (`MapEditing.SetWaterPreset`): one undo step, saved in the `.s2m` in both
formats, the water and the ground's under-water tint drawn with it at once (`WaterLayer.SetPreset`, `TerrainLayer.SetWater`).
The water's own colour is the environment's extra above (version 3).

### 3.4 Mirror map

The map editor of DnG (§6.5), in which the community makes AdK maps, has a mirroring tool: three presets as pictures (the top left quarter copied to
the other three; the top half copied down; the left half copied right) and a "Flipping" box (a range of cells from X
and Y to X and Y, "flip x", "flip y", an offset in X and Y, Apply). It works, but it does not say what it does: the
pictures have no words, the difference between a preset and a flip, and what the offset is for, are left to trying;
there is no preview, and nothing tells what happens to the players' start positions, buildings and ship routes. The
remake's tool does the same jobs and says what it does at every step, and the user chooses what it applies to.

Mirror (I) is a mode on the icon bar (the maintainer's tester, 2026-12-11: beside Copy and Rotate, whose transforms it shares),
its icon a triangle and its mirror image on either side of a dashed line; the Edit menu's "Mirror map" chooses it. Its tool
panel asks two questions in words; the map view and the minimap show the result before Apply: the original part lit white, its
copies blue, a copy switched off faint, and the start positions the copies make in blue with their players' numbers. Apply (its
button, Enter or a click on the original part) is one undoable step (§5). [implemented: `Core.MapEditor.Mirror` (`MirrorMode`,
`MirrorSymmetry`, `MirrorPlan`, `MirrorFits`, `LatticeMap`, `SymmetryPicture`, `PartTurn`, `MirrorApply`); the parts on the
minimap through `EditorContext.MinimapMarks`;
tests `MirrorTests`]

**1. What to do**

- **Make the map fair**: one part of the map is the original, and copies of it, mirrored or turned, replace the rest. The
  symmetry is chosen in three rows (the maintainer's tester, 2026-12-11, after maps such as "Vier feine Feen", whose two
  halves are turned onto each other across a line 60° from upright, and the draft the maintainer approved the same day):
  **Players** 2, 3, 4, 5 or 6 (the parts), **Copies** mirrored or turned, and **Lines**, a picture button for each angle the two
  offer, the first line's angle from upright counter-clockwise (its top to the left) [implemented: `MirrorSymmetry`]. About a
  cell the hex grid has twelve exact moves, six turns by multiples of 60° and six mirrors across lines 30° apart, so its exact
  symmetries are few, and the tool offers them all, and two that are not exact (four parts turned by 90°, five by 72°):

  | Players | Mirrored | Turned |
  |---|---|---|
  | 2 | across one line: upright, 30°, 60°, level, 120° or 150° from upright | by 180°, the halves cut along one of the same six lines |
  | 3 | none (three mirrors make six parts) | by 120°, the first cut upright, 30°, 60° or level |
  | 4 | across two lines at a right angle: upright and level, 30° and 120°, or 60° and 150° from upright; the opposite part is the
  half turn | by 90°, the first cut upright, 30° or 60° from upright (the maintainer's tester, 2026-12-12): not exact, the grid
  has no quarter turn (below) |
  | 5 | none (five mirrors make ten parts) | by 72°, the first cut upright, 30°, 60° or level (the maintainer's tester, 2026-12-15: "doesn't have to be a line"; the maintainer: "approximate is enough"): not exact, the grid has no turn by 72° (below) |
  | 6 | across three lines 60° apart, the first upright or 30° from upright | by 60°, the first cut upright or 30° from upright |

  A large picture of the open map in its proportions shows the chosen symmetry: its parts as the map view colours them, an F in
  every part (upright in the original, moved as the part's copy is, so a mirror reads mirrored and a turn turned), arcs round the
  centre for a turn, arrows across the lines for a mirror, and the centre as a dot (`SymmetryPicture`, `MirrorPlan.Outline`); a
  click on a part makes it the original. Under it the symmetry's name, what it does on this map (exact or how many cells have
  no partner, below), what it does to the building spots (only the mirror across the line 30° from upright keeps them, below)
  and, for two and four players, the recommended preset. [implemented]

  The presets are shortcuts below the centre, small picture buttons four to a row with their names, the chosen one framed (DnG's
  mirroring tool shows its presets as pictures). The shortcuts are a registry (`MirrorShortcuts.Registry`, `MirrorShortcut`: an
  id, a tooltip and a caption, a symmetry, and a second form cut along the other axis, chosen where the map splits better so; a
  mod adds one) [implemented, 0.4.0]:

  | Shortcut | The symmetry |
  |---|---|
  | Left and right | 2, mirrored across the upright line between the left and the right half |
  | Top and bottom | 2, mirrored across the level line between the top and the bottom half |
  | Turned half round | 2, turned by 180° about the map's centre: each player's side is the other's, seen from the opposite edge;
  cut upright or level (at first the cut that splits the map's longer side) |
  | Four quarters, mirrored | 4, mirrored across the upright and the level line (DnG's first preset) |
  | Four quarters, turned | 4, turned by 90°, 180° and 270°; not exact on this grid (below) |
  | Line tilted 30° from upright | 2, mirrored across the line 30° from upright (the maintainer's tester, 2026-12-11: "both
  players or teams on such map will have completely identical sides"): the line runs along direction 1 ↔ 4 of the hex grid, the
  way from a building's anchor to its flag, so the mirror keeps that direction and takes every building's footprint onto the
  footprint at its image |
  | Line tilted 60° from upright | 2, mirrored across the line 60° from upright (30° from level), its left end up: it does not
  keep a building's way to its flag, so a large building's or a mine's spot may differ on the two sides where the ground is uneven
  (below) |
  | Four parts between two tilted lines | 4, mirrored across the lines 60° and 150° from upright (the parts left, bottom, right and top) |

  The first five lie between the cells as well as through them (the grid's table below), and so do the tilted cuts of the turn by
  90°; every other symmetry lies about a cell.
  A right click on a part in the map view makes it the original (at first the part of player 1's start position); a left click
  on a copy switches it off or on, on the original applies. [TODO: the minimap's picture under them; choosing the original with
  a click on the minimap, whose click moves the view].

  **Centre** (below the picture; the maintainer's tester, 2026-12-11) [implemented: `MirrorFits.At`]: the cell the lines (or
  the turn's centre) go through, at first the map's middle with the ways each preset fits there (the table below), or the cell
  nearest it for a symmetry about a cell. A chosen cell puts the lines through its middle, which lands every cell on a cell for
  every symmetry (a turn by 90° excepted); the cells whose partner falls outside the map stay as they are. "Back to the middle
  of the map" returns to the first.
- **Turn a part over**: a part of the map, dragged as a rectangle on the map or typed as from–to cells (DnG's range), turned
  over from left to right, from top to bottom or both, and put back where it was or with its centre on another cell, chosen by
  a click outside the rectangle or typed, shown as a blue frame on the map (what DnG's offset sets). A click inside the
  rectangle (or Enter) applies, a right click lets it go. The turn is about the rectangle's middle cell: a rectangle of cells
  is no rectangle in the plane (its odd rows lie half a cell to the right), so turned over from left to right and put back, the
  rows of the middle cell's kind land on the rectangle (exactly when its width is odd) and the others one cell aside; from top
  to bottom it lands on the rectangle when its number of rows is odd, else one row lower [PROVEN: `MirrorTests`]. Put back, its
  start positions move with it; put elsewhere, they are copied as new players after the last. [implemented]

**2. What it applies to**: Copy's "What is copied" (§4.3: the layers, each with the types the original part or the rectangle
holds), the height (Copy's off, copy, add, subtract), and the rows below, all on at first. The start positions and the
harbours are the apply's own rows (their work lies inside its steps: the start list decides the owners of the copied buildings,
the harbours are read before the copies' places are cleared and put down after the heights); the environment zones and a mod's
rows are entries (`MirrorRowKinds.Registry`, `MirrorRow`: a check box, on at first or not, and what it does inside the Apply's
undo step once the copies are down, given the copies and where a point of a copy's source lands) [implemented, 0.4.0]. In a layer that is on, a copy's
part loses the objects of the types it takes and gets the original's (always: Copy's "Replace what is there" is no choice here);
the original part, its border with the copies included, stays as it is; a type switched off stays as it is in the copies. An
Apply that fails is taken back whole and says so (`EditorMode.Stroke`).

| Layer | What happens |
|---|---|
| Heights | mirrored with the vertices [implemented]; **Smooth the seam (cells)**, 0 to 8 (0 = none, at first): a turned copy meets its original with a step, since its edge comes from another edge of the original, so the heights within that many cells of every border between a copy and the ground beside it are blended towards their mean around them, fully at the border and fading out (a smoothstep), in the same undo step; the ground beyond the band stays the plain mirror's (the remake's own) [implemented: `MirrorSeam`] |
| Ground patterns, resources and deposits | as the heights, each object where its rule lets it stand (Copy's paste, `MapCopy.PasteMapped`) [implemented] |
| Trees, stones, doodads, animals, ambient sounds, caves | at the mirrored place [implemented] |
| Harbours | at the mirrored place, turned to the facing that points most nearly the mirrored way (the sum of its exits' directions on the plane, as the Harbours mode turns one: the facings have two or three exits at fixed cell offsets and odd rows are shifted, so a mirrored exit seldom falls on another facing's exit cell); one that may not stand there is left out and listed [implemented; PROVEN: `MirrorTests.AMirroredHarbourFacesTheMirroredWay`] |
| Start positions | one per copy, numbered by the table below; those on a copy's part give way [implemented] |
| Ship routes | a route between two harbours of the original part joins their copies along its mirrored cells, else through them as waypoints, else as the cheapest route between the two; one without a way is listed [implemented]; [TODO] a route that crosses from the original into a copy (listed, not copied) |
| Environment zones | a zone on a copy's part goes, a zone of the original part gets a copy at its mirrored place (radii and values kept), in the same undo step as the mirror [implemented: `MirrorZones`] |
| Drawn cliffs | Copy's "Drawn cliffs" (§4.3, Cliff mode): a copy's part loses its own and gets the original part's at the mirrored edges [implemented: `MapCopy.CapturePairs` with the marks] |

Models are never drawn mirrored (writing and light would be wrong): a harbour at a mirrored place is turned to face the mirrored
way, and an object with a direction of its own (§3.7, "Directions") is turned to the mirrored direction. An object of the source
part without one (a tree, a stone, a fingerpost: the renderer turns it by a number drawn in the order of creation) is first given
the direction it is drawn with, in the mirror's undo step, so its copies are mirrored from the way it stands and the part and its
copies still match when the map is opened again (the maintainer's tester, 2026-12-22: copies turned at random, fingerposts not
turned) [implemented: `MirrorApply.KeepStanding`]. In the Original format, which keeps no directions, the copies keep the turn
the renderer draws for them. An animal stands at heading 0 until its first step and is not given one.

**Players**: a table names, for every start position in the original part, the player who owns it and its copy in each copied
part. It is filled in by the start positions' numbers (player 1's quarter gives players 2, 3 and 4 in the copies) and can be
changed; two start positions with the same number are refused. Start positions outside the parts the copies replace keep their
order after the numbered ones. Harbours belong to no player (their flag is placed in a match). [implemented]

**Buildings, ships and chests** (§6) are layers of Copy's "What is copied", so they are mirrored with the ground [implemented:
`MirrorOwners`, the sections' parts of `MapCopy.Parts`]. A copied building or ship belongs to the player whom the copy's start position makes of its
own; what a player has in the original part without starting there goes to the counterpart (with two players, what player 2 has
in player 1's half is mirrored for player 1), and when the table changes an original player's number, the originals change hands
with it. A building of another tribe becomes that tribe's of the same name. A building stands with its cells and flag on fixed
sides, so it goes on the mirrored cell or the one beside it whose cells match the mirrored ones best; one that does not fit, or
whose player has no tribe or no such building, is left out and listed.

**The grid** [PROVEN: `MirrorTests` over every cell of the shipped maps' sizes, 100 × 100, 110 × 110, 115 × 115, 118 × 118,
120 × 120, 125 × 125, 130 × 130]: the map's rows of cells are offset by half a cell in turn (a cell's sample vertex is
`(4·x + 2·(y & 1), 4·y)`, map-format.md §5.2). Counted in half columns (`X = 2·vx + (vy & 1)`), a cell lies at
`X ≡ Y (mod 8)`, `Y ≡ 0 (mod 4)`, and a mirror or half turn `(X, Y) → (±X + Tx, ±Y + Ty)` lands every cell on a cell exactly when
`Ty ≡ 0 (mod 4)` and `Tx ≡ Ty (mod 8)` (`LatticeMap`). The cells span `X ∈ [0, 8w − 4]`, `Y ∈ [0, 4h − 4]`, so:

| Preset | On this grid |
|---|---|
| Left and right | never exact: the line goes half a cell to the left (the last cell of every odd row has no partner) or to the right (the first cell of every even row), every other cell lands on a cell |
| Top and bottom | exact when the map's height is odd; when it is even, exact with the top or the bottom row left out, or the copy half a cell to the left or the right |
| Turned half round | exact when the map's height is even; when it is odd, the line half a cell aside as left and right, or a top or bottom row left out |
| Four quarters, mirrored | left and right's line with top and bottom's |
| Four quarters, turned | the half turn's centre; the opposite quarter is the exact half turn, the two beside it are turned by 90° and take the nearest vertex and cell, in the plane scaled so the map's half extents are equal (a map whose cells span a square in the plane turns exactly, any other is stretched to fit its quarters) |
| Four parts turned, cut 30° or 60° from upright | the same turn about the same centre, the parts cut along the tilted lines in the scaled plane, in which a quarter turn takes one cut onto the next: every part lands on its neighbour, and on a map that is not square in the plane the lines stand a few degrees off their names |
| Five parts turned | the quarter turn's centre; the parts the wedges between the rays every 72° from the first cut, in the plane itself (columns, rows times √3/2), so a copy keeps the original's shapes and distances; each copied vertex and cell takes the nearest one to its place turned back. A rectangle is no image of itself under the turn: a copy's cells whose source falls outside the map (beyond the circle the map holds round the centre) stay as they are [implemented: `MirrorPlan`; tests `MirrorTests.AFiveFoldTurnLandsPartOnPart`, `FivePartsTurnedAreCopiedAndUndone`] |
| Every other symmetry | about a cell's middle (at first the cell nearest the map's middle), by the grid's own moves, with `a`, `b` the half columns from it: the turn by 60° counter-clockwise `(a, b) → ((a − 3b) / 2, (a + b) / 2)`, the mirror across the upright line `(a, b) → (−a, b)`, the mirror across the line `φ` from upright the upright one followed by the turn by `2φ`. So 30° from upright `(a, b) → (−(a + 3b) / 2, (b − a) / 2)`, the plane's mirror across the line along direction 1 = `(4, −4)`, which takes the west step `(−8, 0)` to the south-east one `(4, 4)`; 60° from upright `(a, b) → ((a − 3b) / 2, −(a + b) / 2)`. Every move lands every vertex and cell on a vertex and a cell, neighbours on neighbours [PROVEN: `MirrorTests`, every symmetry and every original part on maps of 40 × 31 and 118 × 118]. A rectangle is no image of itself across a tilted line or under a turn by 120° or 60°, so its corners beyond the reach (on a square map about a sixth of the cells for a tilted line) have no partner |

The tool panel shows this line for the chosen preset and this map, with the number of cells without a partner, offers the
choices where there are several (the side of the half-cell shift or the row left out) and recommends the exact preset (for two
players, the half turn on a map of even height and top and bottom on one of odd height; for four, the quarters mirrored). A cell
without a partner stays as it is. A place on a mirror's line is its own image and stays; the half turn's line is turned with
the half its other coordinate points to; the lines between quarters go with the original's side, so the copies across them carry
them. About a cell the parts are the wedges between the rays from the centre at the angle and every `360° / parts` after it,
numbered counter-clockwise from the first: a place on a ray of a turn lies in the part before it, so the turn carries it; on a
mirror's ray it is its own image, in no part with two parts, else in the original when the ray bounds it, or in the part on the
original's side of the ray's line; the centre is in the original (in no part with two). The heights and everything else on the
vertex grid follow the same map and are exact wherever the cells are.

**The building spots** of the two sides after a tilted mirror [PROVEN: `MirrorTests.TheTiltedMirrorMakesTheSidesTheSame`
on MP_2P_steinfjord. The line 30° from upright: of 4299 cells compared away from the line and the edges, 961 building spots,
none differ by the cliff marks, 21 by objects the placement rules refuse, none otherwise. The line 60° from upright: of 4176
cells, 971 spots, none by the cliff marks (one where the map's edge cuts the ground of a mark on one side only), 94 by
refused objects and 428 otherwise, mostly mines and large buildings, whose flag (direction 1) the mirror does not keep]: the
heights, textures, objects and cliff marks (§6, the editor's cliff rule) are copied exactly; a shipped map holds objects its
own placement rules refuse (deposits on shore or mining cells), which the copy does not put down.

**Afterwards**: Tools, Check map compares the players' parts (resources and building spots in each start area, the
distances between the start positions; Tools, Statistics), so a map made fair is seen to be fair. [TODO: the comparison in Check
map]

### 3.5 Resize map

DnG's editor's resizer takes the new width and height as numbers and places the old map on the new one by one of
nine buttons (a corner, an edge's middle or the centre); the added land is plain, the cut land is gone. The remake's is
one canvas that shows the new map with the old one on it, and its numbers follow what is dragged (the maintainer,
2026-12-10). The original has no resize; this is the remake's own tool, built on the original's placement rules that set-up
mode ports. [implemented: `core.mapeditor.resize`, `Core.MapEditor.Resize`; tests `ResizeTests`]

- **The canvas** (`ResizeCanvas`) shows the map as the minimap does (its top the map's far side): the new map's frame, the
  old map's picture (Render map's, `MapPicture`) stretched over it or placed, the added land in the fill's colour (green, blue
  under water), what the new edge cuts reddened, the start positions with their numbers where they land, the old map's centre
  as a cross. The new map's edges and corners are dragged to set the size; the old map is dragged to place it.
- **The new size**: typed, or set by dragging the new map's edges and corners on the canvas (a drag of the left or bottom edge
  keeps the old map where it lies). The tool has no size limit of its own (the map format stores the width and height as
  32-bit numbers, map-format.md); [TODO] the largest map the renderer and the simulation carry well, as a warning, not a
  limit.
- **Stretch to fit** (a check box): the whole map is scaled to the new size, its width and height each by their own
  factor, with everything on it:

  | Layer | Stretched |
  |---|---|
  | Heights | resampled on the vertex lattice by a cubic (Catmull–Rom) kernel along the rows (each with its half-step offset) and
  across them, clamped to the four nearest heights, so no peak or pit the map did not have; a check box scales the heights about
  the water level by the geometric mean of the two factors, so slopes keep their steepness |
  | Ground patterns | each cell takes the pattern of the old cell nearest to its scaled centre |
  | Resources | each cell the old cell's; the user chooses to keep the amount per cell or the total of each field (the connected
  cells of one good: its total spread evenly over the cells it covers now, at most what a cell holds; a field with an unlimited
  cell keeps its amounts per cell); a cell keeps it where it is water or mining ground as the old one was, or where the editor's
  tool would put it (`CanHoldResourceAtCell` S 00674210), the rest are counted |
  | Deposits, trees, stones, doodads, animals, caves, ambient sounds | at their scaled places, the nearest place where the game's
  rules let them stand (the deposit rule of §4.2, `Map_IsCellFreeForSpawn` S 0052e4e0, `Map_IsCellWalkable` S 0052df20,
  `Ambients::FindAt` S 00536590, the doodad tool's rule S 00604dd0 mode 8); the user chooses to keep their number (spread out or
  closer together) or their density (each object copied the area ratio's number of times, rounded at random, the copies scattered
  within the area its old cell covers now: more on a bigger map, thinned on a smaller one), from a seed with the editor's random
  numbers |
  | Start positions | at their scaled places, on the nearest cell (within 6) where a start fits (Check map's test: land, not
  blocked, room for a building); one that fits nowhere near stays where it landed and is listed; their order, so every player
  keeps the number |
  | Harbours | at their scaled places, on the nearest cell (within 4) where `CanPlaceHarborAt` S 0052eda0 lets one stand, with its
  own facing or else the one that fits the shore there; one that fits nowhere near is listed |
  | Ship routes | found anew between the new harbours, from the free exit nearest each old end through the old path's turns scaled
  (at least four cells apart), else directly; one that finds no way is listed |
  | Named points, chest positions | the nearest cell |
  | Drawn cliffs (Cliff mode) | an edge of the new map is drawn when its two cells' centres, taken back onto the old map, lie in
  two cells a drawn edge parts: placed freely the lines move whole, stretched a wall stays closed; added land gets none
  [implemented: `MapResize.MoveCliffs`] |
  | Environment zones | centres moved with the map (stretched or placed), radii scaled by the stretch's geometric mean; the
  environment edited before the resize goes along, and undoing the resize shows the old map's as it was [implemented:
  `ResizeStep.ZoneMap`, `EditorSession.CarryEnvironment`] |
  | Buildings, ships, chests | the buildings, those that hold land first, on the nearest place (within two cells more than the
  scaled gap) where their rule lets them stand, the ground levelled anew; ships and chests on the nearest free water and walkable
  cell; what finds none is listed [implemented: `MapResize`, `Carry.Placed`] |

- **Placed freely** (Stretch to fit off): the old map is a rectangle with its own picture that is dragged anywhere on
  the new one, also partly over its edge; the nine places of DnG's buttons remain as buttons and as snap points that pull
  the dragged map in within two cells. The added land gets a ground pattern and a height the user chooses (the first ground,
  or with "Sea ground under water" the pattern the map has most on its water cells at the map's mean water depth), with a
  smoothstep slope blended over a number of cells from the old map's nearest edge height. Every height, cell, resource and
  object is carried exactly, as the map's author put it (without the editor tools' tests: the shipped maps keep deposits on the
  shore and fish away from it, which the tools would refuse); routes go back as they lay (`MapEditing.PutRouteBack`: a shipped
  map's route may cross another). Whatever lies outside the new map is cut, and what is cut (start positions first, then
  buildings, ships, chests, harbours, routes, named points, chest positions, the other objects counted) is listed before Apply
  (`MapResize.Cut`). A building stands on its moved ground as it was levelled. What belongs to a player whose start position is
  cut off goes too; the players after it take theirs along to their new numbers.
- **The centre point** (the maintainer, 2026-12-10): where the old map's centre lies on the new map, typed as a cell
  (on the logical grid) as well as dragged, so a resize can be repeated exactly and a map keeps coordinates a script or
  an older version of the map relies on (moved by a known amount, shown in the dialog). The dialog's presets (kind `resize`)
  keep the size, the centre point and the rules.
- **Rows** [known: the lattice arithmetic, `ResizeTests.PlacingKeepsTheLattice`]: a cell's sample vertex is
  `(4x + 2(y & 1), 4y)` and the odd rows of vertices lie half a step to the right, so the vertices form a triangular lattice and a
  placement moves every vertex by `(4·dx + 2·(dy & 1), 4·dy)`: a whole lattice translation for any number of rows, which
  carries every height and cell exactly, also by an odd number. An odd move flips the rows' offset, so the map moves half a
  cell further to the right than `dx` says (an old cell (x, y) lands on (x + dx, y + dy) for even y, (x + dx + 1, y + dy) for
  odd y); the dialog says so. The drag and the typed centre move by two rows at a time; odd moves are an option. A harbour's
  exits and docks lie at fixed cell offsets from it whatever its row (`Harbor::CreateExits` S 005b5850 adds `harbors.lua`'s
  offsets to the cell), so after an odd move they may point elsewhere: such a harbour takes the facing that fits, and its routes
  are found anew.
- **Map scripts**: a map whose script names cells by their coordinates gets a warning, since the resize cannot rewrite
  them: a line counts when, outside a comment, it holds two whole numbers side by side or a name ending in x or y given a whole
  number [inferred: how the shipped scripts write places, `ShipDockPos = {{55,17}}`, `PlayerPosX = 49`,
  `cutscene.addPosition(…)`]; in a C# script, a line that makes a `MapPos` of two whole numbers. Named points (§4.2), which a script uses instead of coordinates,
  move with the map.

**Apply** builds a world of the new size from the map so made (as File, New builds one: `EditorSession.Open`), with its derived
data computed as a new map's (the pattern bits S 00673050, the water, shore and cliff bits and the construction flags
S 00672f30, the continents), and puts everything on it through set-up mode (`MapResize.Run`); the map info, the slots, the
starting goods and sacrifices and the id counter are taken over, and so are the map's package, name, format and companions
(its environment file and script; the map's sections, §6, a mod's grid layers among them, and the editor's sidecar with the drawn
cliffs moved). The editor then
opens on the new world as
File, New opens a map, the camera over the same place of the map, and the dialog opens again listing what was left out or
moved. Apply is one undoable step (§5).

**Large maps** [measured 2026-12-12: MP_4P_icicles, 110 × 110, stretched to 1024 × 1024 at the same density, 319,117 objects
put down; Release]: the world is built in 8 s, with the old number of objects in 2 s. Set-up mode looks around every object it
puts down for the undo, so the doodads, deposits and animals are found by their cell (`EntityTable`) and a deposit's place in
the creation order from where it stood last (`ResourceSystem.PlaceOf`), never by a walk over all of them.

### 3.6 Swap objects

One ground texture or kind of object is replaced by another wherever it is, as DnG-AdK-Mapedit's swapping does
(the maintainer, 2026-12-10): the user picks an entry from a list and its replacement from a second list.

- **The lists**, by kind (the registered swap kinds of the cells' content, `Swaps.Kinds`, then the logical editor's object
  kinds, `LogicParts.ObjectKinds`): ground textures, resources, trees, stones (the deposits of `wood` and of `stone`, as the
  original's Trees and Stones tools list them, S 00608160 modes 2, 3), the other deposits, blocking doodads, non-blocking
  doodads (listed apart: they lie on the finer grid, not on the cells), animals, animal caves, the other spawn points. Each
  entry shows its picture (the object list's, where it has one) and how often Where has it; the entries Where has come first.
  A replacement may come from another kind where that makes sense: an object on the cells by any other object on the cells
  (a tree or a stone replaced by an animal cave), a resource by another resource (salt or gems, which DnG maps lack); an
  object or a resource may also be taken away. A texture is only replaced.
- **A list of swaps**: several swaps are collected and run from top to bottom, each over Where on the map as the lines
  before it left it, so one swap can build on the one before; Collect shows each line's places in its colour and how many
  places it changes.
- **Where**: the whole map or the selection.
- **Presets** (kind `swap`): a list of swaps is saved under a name and loaded for the next map (DnG-AdK-Mapedit's map
  presets); the import of DnG maps (§6.5) starts from one. A line is `<Swap kind="…" from="…" tokind="…" to="…"/>`.
- After a texture swap the cells' flags (blocked, building spot, mining ground, ship ground) are derived anew from the
  new texture, and a cell whose flags change loses its ground resource, as the original does (`MapModifier::SetCellPattern`
  S 00674360; DnG-AdK-Mapedit, `S2mRules.RecomputePatternBits`); the dialog says how many cells that are.
- An object swapped is taken away and the new one put on its place by the game's placement rule; where the new one may not
  stand, the old one is put back. A resource swapped keeps its amount where the cell may hold the new good.

Apply is one undoable step (§5).

[implemented] `Core.MapEditor.Logic.SwapDialog` over `Swaps`: each line runs as one rule of the logical editor (§3.7) on the
grid of what it swaps (a texture: Ground texture → Set ground texture; a resource: Resource → Set resource, mode "change the
kind"; an object: Contains object → Replace object or Remove object), so a mod's kind of object (`LogicParts.ObjectKinds`)
appears in the lists and swaps like the base game's. The shipped swap presets are two examples
(`mapeditor/presets/swap/base.xml`), and the DnG import's two (`dng.xml`: gold to gemstones, granite to salt, §6.5).

### 3.7 Logical editor

A rule changes every place of the map that meets its conditions (the maintainer, 2026-12-10, after DnG's editor): the
**conditions** pick the places, the **operations** change each of them, **Collect** counts and shows them, **Apply**
changes them. The rules are saved as presets: DnG's own list does jobs like "CreateFish", "CreateSeaground",
"DeepenWaterDepth", "FillWithGras", "InvertHeights", "RemoveAnimals", "-7500 truncate" (no height below −7500). The remake's dialog is DnG's, with the
conditions and operations below and the rules made clear:

- **The grid** a rule runs on: the logical grid (cells: textures, objects, resources) or the detailed grid (vertices:
  heights, non-blocking doodads), as Tools, Mesh settings. The dialog offers the conditions and operations of that grid;
  a cell's height is the height at its sample vertex, and a height operation on a cell changes every vertex whose nearest
  cell it is (the vertices Where counts to it). On the logical grid a cell holds its cell objects and the non-blocking
  doodads whose nearest cell it is; on the detailed grid a vertex holds its doodads and the cell objects of the cell whose
  sample vertex it is.
- **Where**: the whole map or the selection.
- **A list of rules** (the maintainer, 2026-12-10): the dialog holds several rules, in an order the user sets (moved up
  and down). At every place the rules are gone through in that order: each rule whose conditions hold runs its
  operations, and the next rule is tried, until a rule that has **End processing** set has run; then that place is
  done. So a list can say "rock where it is steep, and nothing more there; else sand by the water; then trees on
  whatever is grass".
- **What a rule sees**: the place as the rules before it in the list left it (a rule builds on the one before), and the
  other places (Neighbours, Distance, Slope; the mean Smooth height takes) as the map was before Apply, so a change at one
  place never decides another (raising the heights next to water does not spread over the new land).
- **Collect** goes through the list without changing anything: it marks the places each rule changes, counts them
  per rule ("rule 1: 1,204 places; rule 2: 310"), and shows them on the map in the rule's colour. It runs the list on a
  copy of the world (the map as Save writes it, built once per edit of the map, each Collect undone on it), so it shows
  exactly what Apply changes, the game's placement rules included. While a dialog that collects is open (the logical
  editor, its presets, Swap objects) the copy is built on a worker when the dialog opens and after every edit
  (`LogicEditor.Follow`); the main thread only exports the map, and Collect waits only for a copy still being built. On
  MP_2P_steinfjord in a Debug build a copy takes 50 to 90 ms on the worker, and Collect after an edit waited 0 to 1 ms for
  it.
- **Apply** changes them, as Collect showed. One undoable step (§5).
- **Repeatable**: Probability, Noise and the drawn operations (Set object, Set ground texture, Replace object with several
  entries) draw from a seed shown in the dialog, for each place from the seed, the step and the place, whatever the order
  the places are gone through; the same seed collects the same places.

**Conditions** (all must hold; each can be negated, and "Flip conditions" negates them together, as in DnG; groups
where any one may hold come in a later version [TODO]):

| Condition | Holds where | |
|---|---|---|
| None | everywhere | DnG |
| Contains object | the place holds an object of the chosen kinds or types (a tree, a doodad, an animal, …; any object when none is chosen), or a ground resource the list names (every resource, or one good; the maintainer's tester, 2026-12-13, as DnG-AdK-Mapedit's presets name them) | DnG |
| Grid state | a cell flag is set: water, shore, blocked, building spot, mining ground, ship ground, cliff, deposit, … (`LogicBase.GridFlags`, which a mod extends) | DnG |
| Is even or odd | X, Y or the height is even or odd | DnG |
| Is in range | X, Y or the height lies between two values | DnG |
| Probability | a share of the places, in % | DnG |
| Ground texture | the cell has one of the chosen textures | new |
| Resource | the cell holds the chosen resource (or any), its amount between two values | new |
| Slope | the steepest height difference to the neighbours lies between two values (rock on cliffs, no trees on steep ground) | new |
| Height above water | the height relative to the map's water level lies between two values | new |
| Distance | the steps to the nearest water, shore, map edge, start position, object of a kind or texture lie between two values | new |
| Neighbours | at least or at most n places around meet a condition of their own (a coast: land with water next to it); around is a radius, or the eight steps of the original's Create Seaground (S 006021d0: the six neighbours and the cells two rows above and below) | new |
| Noise | a smooth noise over the map (its scale and seed) lies between two values: patches that look grown, where Probability scatters evenly | new |
| Area | inside the selection, or a player's start area (a radius around the start position); [TODO] an environment zone (§3.3) | new |
| Room for object | one of the chosen types may stand on the place by the game's rule, as the original's Forest and Stones tools ask before they place (S 00601750, S 006025d0) | new |

**Operations** (in their order, at every collected place):

| Operation | Does | |
|---|---|---|
| Modify height | add, subtract, multiply, divide by a value; flip. Around the water surface (the default; below) multiply and divide scale the distance from the surface and keep a place on its side, and flip swaps land and water; off, they work on the height itself and flip mirrors around the value | DnG |
| Remove object | removes the objects of the chosen kinds (all when none is chosen) | DnG |
| Set object | places an object of a kind where the game's rule lets it stand; with several kinds, one drawn by the seed; a non-blocking doodad set on a cell may be moved a few steps (spread), as the original's Forest tool puts its small doodads | DnG |
| Set height | to a value, absolute or relative to the water level | new |
| Clamp height | to a lowest and a highest value (DnG's "-7500 truncate") | new |
| Smooth height | towards the mean of the neighbours, by a strength (the original's smoothing brush's step, S 00601c00) | new |
| Add noise to height | by an amount, a scale and the seed | new |
| Set ground texture | to a texture, or one of several drawn by the seed (the cell's flags follow it, §3.6) | new |
| Set resource | a resource and its amount (drawn between two values), or add to, take from, clear it, or change its kind | new |
| Replace object | one kind by another, where the place holds it (Swap objects for the collected places only) | new |
| Turn object | gives the deposits, doodads, animals and caves of a place a direction (below, "Directions"): an angle, one drawn between two angles, downhill with the angle added (the mean slope around the object; one on even ground stays as it is), or none of its own again | new |
| Select | adds the places to the editor's selection, for the other tools (copy, mirror, resize) | new |

**Directions** [implemented: `MapDirections`, the section `core.game.directions`, `MapEditing.Turn`]: the original's map keeps no
direction for a tree, a stone, a doodad, an animal or a cave. Its renderer turns a map object by a number drawn when it is
created, within the range its landscape element names (`MapObjLayer::AddInstance` S 0068dd40 [known]: one draw for the turn and
three for the scales from one generator, S 0088d4ec, so it depends on the order of creation, not on the place or the id); an
animal is created with heading 0 (`S2CG::Animal` ctor S 006ce090 [known]) and turns with its first step (`UpdateLogic`
S 006ce2c0). A map in the Remake format may give such an object a direction of its own, which the renderer shows instead
([renderer.md](renderer.md) §12):

- **Whole degrees**, 0 to 359, clockwise as seen from above, 0 towards the map's far side (the higher rows), 90 to the right
  (along the columns): the original's yaw, in which a step's six directions are 30, 90, 150, 210, 270, 330 (S 00687000).
- **Presentation only**: no rule reads it and no lockstep checksum holds it. It belongs to its object: a save keeps it, and it
  goes when the object goes (a felled tree, a mined stone's next stage). An animal has it where it stands at the start, until its
  first step. An object without one takes no room in the map and is drawn as ever, and so is every object beside a turned one.
- **Setting one**: "Turn object" here, or Shift + wheel over an object in Add (§4.3). Copy, Rotate, Mirror and Swap take it
  along (turned with the part, mirrored with it), Resize keeps it; each is undone with its edit. The status bar's Objects field
  shows it.
- **In the Original format** there is none: Set format says how many objects lose theirs, and nothing turns an object.

**The water surface** lies half a unit below the map's water level `W`: a place is water where its height is below `W`
(grid bit 0x4, `RefreshBit2FromElevation` S 0067b390, map-resources.md §3.3 [known]), so the lowest land is `W` and the
highest water `W − 1`. Modify height around it (`LogicBase.ModifyHeight`):

- **flip**: `2W − 1 − h`; `W` and `W − 1` swap, `W + 1` and `W − 2`, and so on, so land becomes water and water land, and
  flipping twice gives the map back.
- **multiply, divide**: the distance from the surface (`h − W + ½` on land, `W − ½ − h` under water) times or by the value,
  rounded to the nearest height on the same side (half away from the surface): land stays land, water stays water, the factor
  1 changes nothing, and a value of 0 or below changes nothing.

**Presets**: a list of rules (one or more, with their order and End processing), saved under a name; Save and
Delete as in DnG; the dialog opens on the preset last loaded or saved in it, and Use pre-made logical editor preset on the
one last chosen there or in the dialog (the user's choices, `dialog.preset.logic`; the maintainer's tester, issue #8). The editor ships DnG's list as the maintainer's tester described it (below), and the original's whole-map
tools as rules too (forest, stones, fill with grass, sea ground, fish: map-editor-devtools.md §2.3, tool 11). A preset is a small file in the user folder
that can be shared; a mod can ship presets. Edit, Use pre-made logical editor preset runs one without opening the
dialog. A rule is data, not code: it runs without the question of §6.3.

[implemented] `Core.MapEditor.Logic`: the rule engine (`LogicRun`, `LogicEngine`) needs no window and runs on any world in
set-up mode; the conditions, operations and kinds of objects are open registries (`LogicParts.Conditions`, `.Operations`,
`.ObjectKinds`): each type has its id, its parameters (`LogicParam`: a number, a choice, a list of entries, a flag; the kinds
a registry, `LogicParamKinds.Registry`, as the generators' parameter kinds are), from which the dialog builds its row, and its XML form, so a mod's condition needs no dialog code. A rule list in XML:

```xml
<Logic grid="cells" seed="1">
  <Rule name="Fish" colour="#a8c8e0" end="false" flip="false">
    <If type="core.mapeditor.logic.gridstate" flag="water"/>
    <Do type="core.mapeditor.logic.setresource" good="fish" mode="set" min="1" max="7"/>
  </Rule>
</Logic>
```

The shipped presets (`mapeditor/presets/logic/`):

- `original.xml`, the original's Tools list as rules: Forest (`MapEditor_PlaceRandomDepositSetA` S 00601750 over
  `Tool_ScatterDepositSetA` S 00602890), Stones (S 006025d0 over S 006029a0), Fill with gras (S 00601120), Create
  Seaground (S 006021d0), Create Fish (S 006020e0). The original's Forest and Stones place five times within one cell of the
  cursor; a rule has no cursor, so the presets place on 10 % and 5 % of the cells of Where (a selection limits them). Create
  Mountain has no case in the original's code (S 00604dd0) and so no preset. [original-bug] S 006020e0: the original's
  Create Fish never ends on a water cell with an unlimited resource; the remake's Set resource empties it at once.
- `dng.xml`, DnG's list as the maintainer's tester described each preset (issue #8, 2026-12-19); the values are the
  tester's: sea ground on every water cell; meadow on every cell that is not water; plain sea ground (`pattern_seaground`)
  left on land to sand stones (`pattern_sand1`; the other sea ground textures stay); no height below −5000, −7500 or −10000;
  invert heights (flip around the water surface); deepen and shallower water (the depth times or by 1.13, under water only);
  raise and lower land (the height above the surface times or by 1.13, on land only); set the height to 0 (absolute, whatever
  the water level); remove animals, doodads (all), blocking doodads, animal caves, fish; remove the deposits settlers harvest
  (trees, stones and the wheat fields `field_01` and `field_egypt`, not the tent, `good_helper`), and each group alone (trees
  and stones, trees, stones, wheat); remove every ground resource but fish; and remove the resources a geologist cannot reach: those of mining cells
  with grid bit 0x1 (blocked), 0x80 (deposit) or 0x400 (logic object: blocking doodads, spawn points, chests), which
  `IsCellDiggableByScholar` S 0052dfa0 refuses [known], or 0x40 (cliff), which the geologist's search S 007794b0 does not
  walk through [inferred: that it never offers a cliff cell to the test]. DnG's Create fish is the original's (above) and
  is not listed twice; DnG's FixBorder presets are not shipped (obsolete, the tester).

### 3.8 Sacrifices and starting goods

The map info keeps two lists per tribe (map-format.md §4.2): the goods its headquarters holds at the start (`+0x1f8`) and the
sacrifices its temples offer (`+0x204`). The original fills both from the tribes' own lists when a map is made
(`ResetInitialGoodsFromTribes` S 0052b550, `ResetSacrificesFromTribes` S 0052bb40) and has no tool that changes them
[known: properties-data.md §7]; the scripted campaign maps keep lists of their own. The window is the remake's (the
maintainer's tester, 2026-12-12) [implemented: `TribesDialog`, `TribeSetup`; `MapEditing.SetInitialGoods`,
`MapEditing.SetSacrifices`; tests `TribeSetupTests`], opened from Edit and from the icon bar:

- **Tribe** on top, at first the tribe of the map's first player; every tribe of the registry is offered, a mod's too.
- **Sacrifices**: a check box per sacrifice the tribe has (`TribeDef.Sacrifices`, and what the map's list holds besides), with
  its picture, its costs and its description as the tooltip, in the temple's two groups, without and with research. The
  temple's box shows 8 of each group and drops the rest (S 00637340, `InfoBoxSacrifice.PerRow`); the window says so when more
  are chosen. A sacrifice switched on comes last in the list. Defaults sets the tribe's own list, All and None the rest.
- **Presets** (`SacrificePresets`, kind `sacrifices`): the sacrifices of every tribe at once. A preset names tribes and for each
  its list in the map's order (`<Tribe key><Sacrifice key/></Tribe>`, the registry's keys); a tribe it names gets exactly that
  list, one it does not name keeps its own; loading one is one undo step. core.mapeditor ships DnG-AdK-Mapedit's five sacrifice
  presets (Standard, Standard with enemies close, Corridors, Naval battle, none; `mapeditor/presets/sacrifices/dng.xml`, public
  domain), converted from its `.dams` files by its lists of sacrifice ids, each tribe's list in the order DnG's export writes it
  (without research, then with research, each by falling index), so a map gets the list DnG gives it. DnG allows 4 sacrifices
  without research and 8 with research; the temple's box shows 8 of each.
- **Starting goods**: an amount per ware and settler of the tribe (0 to 9999); a good set to 0 leaves the list, one the list
  held with 0 stays in it. Defaults sets what a new map gives. The tribe's bonus goods come on top in a match where the
  player gets them (players-victory.md, `Player::IsStateDefault` S 005be350).

Every change is one undo step at once; changes of one amount within 1.5 seconds of each other are one step. Both lists are saved
in the `.s2m` in both formats. As intents: `core.mapeditor.tribes.sacrifice`, `core.mapeditor.tribes.good` and
`core.mapeditor.tribes.preset`.

**A new map's starting goods** are the tribes' own lists with the amounts of `mapeditor/newmap.xml`, data of core.mapeditor that
every mod's file of that path adds to. It gives the Egyptians 12 wood (the maintainer's tester, 2026-12-12), where their own list
and every shipped free map give 11. Maps that exist and the game's rules stay as they are.

## 4. Editing modes and tools [draft]

The editor is always in one editing mode, chosen in the icon bar or by its key (the maintainer, 2026-12-10):

| Mode | Key | Cursor | What it does (§4.3) |
|---|---|---|---|
| Add | A | hexagon, blue | places the selected object or texture |
| Remove | R | hexagon, red | removes the objects under the cursor |
| Heights | H | hexagon, green | raises, lowers and smooths the ground |
| Brushes | B | circle, orange | paints the selected brush |
| Copy | C | hexagon, black | copies a part of the map and puts it down elsewhere |
| Fill | F | the clicked cell, yellow | fills an area like a paint program's bucket |
| Select | M | dashed rectangle | selects a part of the map for the tools that work on the selection |
| Start positions | S | | sets the players' start positions |
| Rotate | O | triangle, white; its targets blue | copies a triangle of the map, turned, onto the triangles around a centre |
| Harbours | P | | places harbours by their flag |
| Routes | T | | connects two harbours by a ship route between two new buoys, and reshapes routes |
| Cliff mode | K | the edge, orange | draws cliffs, lines the other tools do not reach across; changes no height |

Start positions' cursor is the cell's hexagon in the colour of the player whose start position comes next; Harbours' is
red where a harbour may not stand; Routes' takes the colour of the buoy or harbour under it, white elsewhere [implemented].

### 4.1 Common to the modes

- **The cursor** is the mode's shape in its colour, partly transparent with an opaque border, as large as the radius.
- **The radius** counts on the detailed grid (vertices); **Ctrl + scroll** changes it in every mode that has one.
- The current tool's panel (§2) shows the mode's options; the status bar names what the mouse buttons and keys do.
- A stroke (from pressing a button to releasing it) is one undoable step (§5).

### 4.2 The left panel: objects and brushes

**Objects** (the left tab): everything that can be placed, each entry with a picture of it on its left, rendered by the
game's renderer (a texture as a tile of the ground; made once and kept). A drop-down at the top chooses the **biome**
(grassland, highland, desert, snow, …), which narrows the list to what belongs there. The biomes are data: every texture and
object lists the biomes it belongs
to; the base game's lists are made for the remake from the original's names (meadow, highland, desert, snow, …), and a
mod adds biomes and entries. The list's sections:

| Section | Holds |
|---|---|
| Deposits | trees, stones and the other deposits settlers harvest |
| Resources | ground resources (ore, coal, gold, salt, gems, water, fish, …), each with a swatch of its colour (the Resources overlay's) |
| Textures | ground textures, the base game's, the mods' and the map's own (§4.4); after each name the game's construction icons for what it lets be built (the maintainer, 2026-12-11): a house for buildings (`pa_setForBuilding`), a pickaxe for mines (`pa_setForMining`), an anchor for ship ground (`pa_setForShip` on a texture neither for building nor blocked: the bit a shipyard needs, S 0067b650, S 0052f460), a flag for flags and streets (not `pa_setBlocked`, S 0052f8a0); slope and objects still decide [implemented: `ObjectSection.Badges`, `ObjectPictures.ConstructionIcon`] |
| Doodads | non-blocking doodads (on the finer grid) |
| Blocking Doodads | doodads that block their cells |
| Caves | animal caves (what spawns there) |
| Animals | animals |
| Ambient Sounds | ambient sound sources; a click on one in the list plays it at the listener, so it is heard at its full volume (the maintainer, 2026-12-10). "New sound…" at the top makes one of the map's own (Remake format; greyed out in the Original format): an Ogg Vorbis or WAVE file (stored as it is, a WAVE as 16-bit PCM), its name in the game's languages, its range (`sn_set2DDistance`) and volume; the rest (priority, looping, 2D) as the base game's first ambient sound. Play plays the file in the dialog, Keep makes it an ambient `SoundDef` of the map's content mod (§4.4), listed, placed and played on click as the base game's; Change and Remove in the Add panel for an own sound, Remove giving its places a base ambient sound or none [implemented: `Content/SoundDialog`, `Content/RemoveContentDialog`] |
| Buildings | what the chosen player's tribe builds and its headquarters, with a drop-down for the player they belong to; Remake format only (§6) |
| Ships | a ship of the chosen player, with the same drop-down; Remake format only (§6) |
| Chests | a chest per ware, with the amount in the panel; Remake format only (§6). The chest places of a network match are the map info's |
| Spawn points | where a map script makes settlers or animals appear, by name |
| Named points | places with a name that a map script uses instead of coordinates, so they move with the map (§3.5) |

A search field above the list finds an entry by name in every section. The original's editor places buildings, chests,
spawn points and ships too (map-editor-devtools.md §2.3); here they are sections like the rest.

**Obsolete entries** (`<Obsolete kind="…" key="…"/>` in `mapeditor/objects.xml`, `ObjectData.Obsolete`): the list does not offer
them and an import (File, Import DnG map) leaves them off the map with a line in its report; a map that has one keeps it, and the
tools still pick and remove it. The base game's one is the geologist's water sign (`doodad_waterSign`, "Water"): the geologist
puts it where he finds no resource on buildable ground (`GoDigging::PlaceResourceSignAndNotify` S 0077b2f0), so placed in a map it
marks nothing (the maintainer's tester, 2026-12-13). A mod's `<Obsolete … remove="true"/>` offers one again. [implemented]

[implemented] The tab `core.mapeditor.objects` (`Core.MapEditor.Objects.ObjectsTab`): the biome drop-down, the search
field over every section, the player drop-down for the sections whose objects belong to a player, and the list. The
sections are an open registry (`ObjectParts.Sections`: a mod registers an `ObjectSection` with its entries and how it
places, finds and takes away its objects); core.mapeditor's are the table's, their entries the registry's (the converted
installation's and the mods'), named by the original's display names. Each placement goes through the open edit
(`MapEditing`, so undo is exact) and the game's own rule for the object (map-editor-devtools.md §3.10): deposits on any land
(`MapEditing.CanPlaceDepositOnLand`: not into water, onto a street, a flag, a building, a harbour or another object, nor a blocking
texture (a blocked pattern), a cliff cell (bit 0x40, the marks of steps too steep: "blocked heights") or where the deposit would be
drawn under water, any vertex it may stand on, its cell's sample vertex and for a type with a random offset the six beside it, below
the water level (`MapEditing.DepositUnderWater`); the maintainer's tester, 2026-12-12 and 2026-12-16, so trees and stones go on the
mountains and the coast too, never into the sea), or, with the
Deposits section's option off, through the original editor's `CanPlaceDepositAt` S 0052eb10 (no shore, no mountain pattern for
mining, a pattern with a tree type for a tree; the generators always take it, as they choose trees by the ground; a match keeps a
deposit wherever it stands, `NResources::System::Load` S 00540fd0 checks no place); ground resources with the chosen amount, only where the cell may hold the good
(`CanHoldResourceAtCell` S 00674210; §4.3, Add); doodads where none stands on the vertex (a blocking one
also none of its type on the cell, S 00543dc0), on any ground, the water included (water plants, ice floes, stones on the sea
floor; the maintainer's tester, 2026-12-16); animals, caves and spawn points on a walkable cell without one
(S 0052df20, S 0052e4e0: walkable is none of the bits blocked, which a blocking texture sets, water, cliff, building footprint,
logic object), and caves and spawn points not on a deposit's cell either (a tree does not block its cell, so the original puts a
cave into a tree): "allow replacements" takes the deposit away first (the maintainer's tester, issue #8); ambient sounds where the
cell has none. A deposit or doodad whose type has a lifetime (`dp_setLifeTime`: the wheat fields; `dd_setLifeTime`: the
geologist's signs) is put down with the largest one, 2,147,483,647 ticks (`MapEditing.EndlessLifetimes`; the maintainer's tester,
issue #8): what the map maker places stays. The count is the one the map file carries for each (the deposit's `ttlWithoutOwner`,
the temporary doodad's `lifetime`), so the original reads such a map too. Painting a texture keeps the ground resource of the
cell wherever the cell can still hold it (`MapEditing.PaintKeepsResources`, `CanHoldResourceAtCell` S 00674210): fish stays
whatever texture goes over it, since water and shore come from the heights; a mining resource goes where the new texture is not
for mining. [original-bug] S 00674360: the original's `SetCellPattern` empties a cell's resource whenever a pattern bit changes,
so its editor takes fish away where another texture is painted over sea ground (the maintainer's tester, issue #8). **Nothing that stands is taken away when it no longer fits** (a texture
painted, the ground lowered under a tree): Check map lists it, and its Fix removes what the map maker ticks (§3, Tools; the
maintainer's tester, 2026-12-16). The editor removes only the doodads the game itself removes, under a street, a flag, a
building or a deposit drawn on their vertex (`Object::ShouldBeRemoved` S 005454f0). Caves are the spawn-point types that make animals; Spawn
points are the other spawn-point types (the base game has none: every shipped spawn-point type makes animals), so the
section stays empty until a mod brings one (the maintainer, 2026-12-11). The choice
goes into `EditorPick.Entry` and `EditorContext.Objects` (`core.mapeditor.objects.choose {section, entry}` chooses as a
click does).

- **Biomes** are data: `mapeditor/objects.xml` (every mod's file of that path is read too) names the biomes and how their
  entries are found. The base game's are made from the original's display names, which carry the landscape their entries
  were made for (`patterns.lua`, `deposits.lua`, `doodads.lua`, `spawnpoints.lua`): Highland (`__Highland …`),
  Desert (`!!!MED …`, `!!MED …`: the original's Mediterranean set, its dry landscape; its names know no desert set; the
  name Desert is the maintainer's, 2026-12-11), Snow (`--Snow …`),
  Lava (`((00 LAVA …`, `((LAVA …`, and the lava trees by key), and "do not use" (`DO NOT USE`, `DoNotUse…`). A name without
  a prefix is the original's common set (water, rock, seaground, meadow, the plain trees and doodads), which maps of every
  landscape use: it belongs to every landscape biome. Textures, Deposits, Doodads, Blocking Doodads and Caves are narrowed
  by the biome; the other sections always show.
- **Pictures**: a texture's is its ground texture, the one the terrain draws it with, shown small (its minimap colour where
  the terrain has none), loaded when its section is first opened. The objects (deposits, doodads, blocking doodads, caves,
  animals, a mod's registry entries of those kinds) are drawn by the game's renderer, once each (`ObjectPictures.Model`): an
  offscreen viewport with a world of its own (`PictureStudio`) in which the object layer's visuals and batches draw an
  element (its mesh, its shaders and the globals they read) and the character layer's an animal standing in its first clip,
  through an orthographic camera at the game's slant, so the shaders take the map's own light without its local zones and the
  overview's switches (no fog, nothing hidden by the fog of war); each is fitted into a cell of 64 pixels
  (`PictureFraming`). Up to 16 are drawn in one render, one render every second frame at most, read back the frame after,
  and only for the rows in view and a little beyond (`ObjectPictures.Want`), so a long list costs a little per frame and
  never stalls; a row shows its empty picture until then. A row shows an object's picture at 40 pixels, its tooltip at its
  full size with the whole name and the id. A drawn picture is kept in the user folder (`cache/mapeditor/pictures/`: a PNG
  named by a hash of the subject's definition, the map's own light and the size, beside the list of files it was drawn from:
  the model, its textures, the shaders) and read from there in the next session, unless one of those files now resolves to
  another one (a mod's, a changed one). An ambient sound shows the editor's sound icon. [implemented: `ObjectPictures`,
  `PictureStudio`; tests `LookTests`] [TODO] the ship's picture (the tribe's ship character, `CharacterFamily.Ship`, in the
  studio).
- **Width** (the maintainer's tester, 2026-12-13: names were cut): the left panel's edge is dragged to widen or narrow it,
  down to 160 pixels; the width is kept in the editor's settings (`core.mapeditor.leftpanel.width`; at first the region's
  width in `mapeditor/screen.xml`), and a row's tooltip has its whole name. [implemented: `EditorScreen` (a split between the
  left regions and the map view), `EditorSettings.LeftPanelWidth`]
- **Named points** are a section of the map (`core.game.points`, §6) owned by a system of core.game
  (`Core.Game.Map.MapPoints`), edited through `MapEditing` (`AddPoint`, `MovePoint`, `RenamePoint`, `RemovePoint`). "New named
  point" places one with a free name at the clicked cell; a point's entry moves that point; the chosen point is renamed below
  the list; Remove takes points away; every change is undone with its edit; a resize moves them. They are drawn on the map with
  their names, and Move to lists them.
- **What named points are for** (the maintainer, 2026-12-10): a map script refers to a place by its name instead of its
  coordinates, so a scenario stays right when the point is moved or the map resized or mirrored (attacking a building posts
  "It's an ambush!" and enemies appear at the point `ambush`). A match has them: a mod, and the C# map scripts of §6.2, find
  them by name or by cell (`World.System<MapPoints>().Find("ambush")`, `.At(cell)`). They are the same through the whole match; a
  loaded match has those of the map it was started on.
- **In the Original format**, whose files have no place for them, the editor keeps the points in its own file beside the map
  (the sidecar part `core.mapeditor.namedpoints`), and the game does not know them. A Remake map saved before points were a
  section opens with the ones of that file and saves them as the section.
- **Buildings, Ships, Chests** [implemented: `BuildingSection`, `ShipSection`, `ChestSection`]: a click puts one down (Fill does
  not), and Add's cursor shows the cells it takes, red where it may not stand, the status bar why. A player without a tribe
  has no buildings to choose: the list says to choose the tribe in Start positions. Choosing another player keeps the chosen
  building as the one of the same name of that player's tribe. Shift and a click take the player and a chest's amount over too.
  Their pictures are the game's own icons (`iconconfig.xml`). What they are in the map and the rules of placement: §6.

**Brushes** (the right tab, in the same place): the brush list. A brush is made, duplicated and deleted there, and changed in
the **brush editor**; it says, for each category it paints (the object list's sections: textures, deposits, doodads, blocking
doodads, animals, caves, ambient sounds, …), which entries and how much of each, and how strongly the category paints.
core.mapeditor ships 68 brushes (the maintainer's tester's, after DnG-AdK-Mapedit's brushes and the shipped maps: forests and
trees, meadows and plants, rocks and stones, ground, water and coast, animals; `mapeditor/brushes/*.xml` of core.mapeditor). The
original editor's five scatter presets (`scripts\editor\scatter.lua`: Stones, Trees, Grass, Cactus, Animals, which its Scatter
mode lists, `RefillElementList` S 00608160) are not brushes: the tester asked for them to go (2026-12-16), the shipped brushes
cover them. Brushes are saved in the user folder and can be shared; a mod can ship brushes.

**The list** (the maintainer's tester, 2026-12-16: "unsorted, finding anything is a nightmare") shows the brushes in groups, each
group collapsible, the named groups in the order of their names and then the sources' (below), each group's brushes by name with
the characters before the first letter left out (the original's landscape prefixes `!!!MED`, `__Highland`, `--Snow` do not decide
the order), narrowed by a **biome** drop-down (the object list's biome, shared by the Objects tab, the Brushes tab and the brush
editor) and a **search** by name, id or group [implemented: `BrushListing`]. A brush's group is its own (`group`, a text key or
plain text; the brush editor sets it), else its source's: the original's presets, the mods' brushes, the user's own. A brush's
biomes are its own (`biomes`), else those every entry of a section with biomes belongs to (a meadow brush of the common set is in
every landscape, one with highland ground in the highland), else, when its entries share none, those any of them belongs to; a
brush without such entries (animals) is in every biome. The group of the chosen brush is open; while searching every group is.

**A brush of the user's own is named by its name** (the maintainer's tester, 2026-12-16: every brush stayed `user.new_brush_3.xml`):
its id is `user.` and its name in lower case with every run of other characters than letters and digits one `_`
(`BrushStore.Slug`: "Meadow flowers (red)" is `user.meadow_flowers_red`), with `_2`, `_3`, … when another brush has it, and its
file in the user folder is that id with `.xml`. A rename moves it to the id and file of its new name when it is saved, and a brush
of an older list whose id does not fit its name is moved when the list is read (`BrushStore.Load`); the chosen brush and the kept
choice follow (`BrushStore.Moved`, `BrushStore.Follow`). The user's changed copy of the game's or a mod's brush keeps their id,
which it covers [implemented].

**The brush editor** (Edit, Brush editor, Ctrl + B; "Brush editor…" in the Brushes tab and the Brushes mode's panel, or a double
click on a brush; the maintainer's tester, 2026-12-13: DnG's brush editor is much quicker): one window, laid out after
DnG-AdK-Mapedit's ("Edytor pędzli": the brush list on the left with New, Duplicate, Delete; the chosen brush on the right with its
elements and its patterns, each list with New, Delete and a strength slider; the elements added from an object tree beside it),
with the remake's categories in place of DnG's two:

- **left**, the brush list: the biome, the search and the groups of the list above; New, Duplicate, and Delete, which for the
  user's changed copy of the game's or a mod's brush is **Reset** (theirs comes back); each brush says whose it is (original, mod,
  yours, changed);
- **middle**, the chosen brush: its name, its **group** (one of the groups the brushes have, from the menu beside it, or a new one
  typed in; empty for its source's group), how it paints (spread over the circle, or the original's scatter with its distance),
  and per category its **strength** (0..100 %: Spread places one of the category's entries on that share of the places in the
  circle, times the tools' probability; DnG's 6 % of elements and 70 % of patterns are such strengths) and its entries, each with
  its **weight** as a slider and a number (how often it is drawn against the category's other entries) and its share of the
  category in percent, and × to take an entry or a whole category out. In the original's scatter an object's number is the chance
  it is left out (S 00602f20) and the categories have no strength; the editor says so and shows the chance it is placed. An
  entry of a mod that is not loaded is kept in the brush and counted, not painted;
- **right**, the object list as a tree of its sections (in the object list's biome; the search field searches all biomes), with
  the entries' pictures: an entry is added by **dragging** it onto the brush, by a double click, or with "Add to the brush"; "Add
  the object list's chosen entry" adds the left panel's choice. An entry goes into the category of the section that lists it.

Every change holds at once (the next stroke paints the brush as it stands) and is written to the user folder half a second after
the last change and when the window closes; nothing asks to be saved. **The rule for the game's and the mods' brushes**: they are
never changed in place; the first change of one keeps the user's own copy under its id, which covers it in the list (marked
"changed") and wins in every later session, and Reset deletes the copy, so theirs comes back as it is. Duplicate makes a brush of
the user's own under a new id.

[implemented] The tab `core.mapeditor.brushes` (`Core.MapEditor.Objects.BrushesTab`, the list `BrushStore`). A mod ships
brushes as `mapeditor/brushes/*.xml`; the user's are files in `<user data>/mapeditor/brushes/`, one per brush, of the same form a
mod ships. A brush of the form `scatter` paints as the original's scatter, whose presets' entries weigh 0.2 each (the original's
`editor` table records them, `scatter_addElement` S 00609e80, `scatter_addPattern` S 00609f20, `scatter_removeElement`
S 00609fd0, `scatter_setSize`; the shipped script's `stone05` .. `stone08` name no entry, the original's id −1, never placed):

```xml
<Brush id="user.birches" name="Birches" group="Forests" biomes="meadow highland" form="spread" size="7">
  <Entry kind="deposit" key="tree_birch_a" weight="2"/>
  <Entry kind="pattern" key="pattern_meadow" weight="1"/>
  <Category section="core.mapeditor.objects.deposits" strength="6"/>
  <Category section="core.mapeditor.objects.textures" strength="70"/>
</Brush>
```

A category without a `Category` element paints at 100 % (as every brush did before the strengths); `group` and `biomes` may be left
out (the list then takes the source's group and the entries' biomes). The tab lists the brushes as the list above, with New,
Duplicate, Delete and "Brush editor…", and what the chosen brush paints: its group, how it paints, per category its strength. The brush
editor is the dialog `core.mapeditor.brusheditor` (`Core.MapEditor.Brushes.BrushEditor`, `core.mapeditor.dialog
{id=core.mapeditor.brusheditor}`). The choice goes into `EditorPick.Brush` (`core.mapeditor.brushes.choose {id}`).

### 4.3 The modes

**Add** (A): places the entry selected in the object list.

- Options: **allow replacements** (an object already there is replaced; without it the place is skipped; not for
  textures, which always replace), **radius**, **probability** (%: each place in the radius gets the entry with this
  chance); with a ground resource chosen, its **amount**, 1 to 7, at first 7 (the maintainer's tester, 2026-12-12).
- A **ground resource** goes only on an empty cell: one that holds a resource already, the same one with another amount too,
  stays as it is, unless "allow replacements" is on, which sets the chosen resource and amount. The right click empties a cell
  of the chosen resource at once (the maintainer's tester, 2026-12-12).
- Left click: add. **Shift + press**: take the object or texture under the cursor as the selected entry (never a ground
  resource, which lies unseen under what is pointed at; whatever is selected before: the maintainer's tester, 2026-12-11). Right click:
  remove every object in the radius that is the selected entry.
- **Shift + wheel** turns the object under the cursor (a deposit, doodad, animal or cave; §3.7, "Directions") by 15° a notch, up
  clockwise; the turns of one object until Shift is let go, or the wheel rests for a moment, are one undo step (`ObjectTurner`). An object without a
  direction starts from the way it stands. The wheel alone zooms and Ctrl + wheel sets the radius, as everywhere.
- [implemented] `core.mapeditor.add` (`Core.MapEditor.Modes.AddMode`): the original's Add tools, one per mode
  (`HandleToolClick` S 00604dd0, buttons 0 and 1, map-editor-devtools.md §3.4), are the sections' placements over the
  disc of the radius: the cells whose sample vertices it holds, or its vertices for non-blocking doodads, as the tools
  reach them (cliffs stop them), each with the probability. The original places on the cursor cell alone (patterns on
  a disc of 0, 2 or 4 by the modifiers, `PaintPatternBrush` S 00601920); the radius and the probability are the remake's
  options. A held button works again on each cell the cursor reaches (a vertex for an entry on the detailed grid). The
  original's Resources tool adds 2 of a resource on every frame, up to 7 (S 006010f0), and its right button takes one unit
  (`ConsumeResourceAtCell` S 00674650); the remake's puts and empties (`MapEditing.PutResource`, `ClearResource`). A section
  brings options of its own into the panels of Add and Fill (`ObjectSection.Options`: the amount). A named point is one
  per click, at the cursor's cell. Shift + press is the original's pick branch (button 2, unreachable there), over the
  sections in the list's order, the textures last, the ground resources never (`ObjectSection.Pickable`); what is chosen
  before does not count, so a pick always takes what lies there. The right click on a texture removes nothing (the original's right
  button painted `pattern_meadow`). The cursor is the disc's cells in blue.

**Remove** (R): option **radius**. Left click removes the objects in the radius (a texture cannot be removed, only
replaced).

[implemented] `core.mapeditor.remove`: every section's objects in the disc (deposits, doodads, caves and spawn points,
animals, ambient sounds, named points; ground resources are taken with Add's right click), held along the way. The disc
lies on the detailed grid (the maintainer, 2026-12-11): a doodad that does not block goes when its vertex is in the disc, an
object on cells when its cell is the nearest cell of one of the disc's vertices, so radius 0 takes the doodad under the
cursor alone. Add's right click on a section on vertices and the Brushes mode's right click take their objects the same
way. The original's removing tools are the right buttons of its Add modes, each on the cursor cell (§3.4 there). The cursor
is the disc's vertex hexagon in red.

**Heights** (H): options **radius** and **strength**.

- Left click raises, right click lowers, held for as long as the button is pressed.
- **Space** held smooths the ground in the radius under the cursor, for as long as it is held, without a button and without
  a switch (the maintainer's tester, 2026-12-11); each hold is one undo step. The original's smoothing brush
  (`SmoothElevationBrush` S 00601c00) is unreachable in its editor, so the key is the remake's. Beside a drawn cliff a vertex
  is smoothed towards its neighbours on its own side only (`IEditorReach.Joins`), so the cliff keeps its step (the maintainer's
  tester, 2026-12-13). [implemented]
- **Shift** and **Ctrl** speed up raising, lowering and smoothing: each by two, both together by four.
- The ground recomputes what a height change recomputes (map-editor-devtools.md §3.3: water, shore, slopes, building
  spots).

**Brushes** (B): paints the brush selected in the brush list.

- Options: **radius**; **probability** (%); **allow replacements** (Add's: an object already there is replaced; without it
  the place is skipped; the maintainer's tester, 2026-12-11); the **categories** the brush paints (textures, deposits,
  blocking doodads, doodads, animals, …), each one switchable for this stroke; "Brush editor…" opens the brush editor (§4.2).
- The cursor is a circle on a hexagonal grid: a cell or vertex only partly inside the circle gets the probability
  times the share of it the circle covers, so a brush's edge thins out instead of ending in a jagged hexagon.
- Left click and drag paint; right click and drag remove, inside the circle, what the brush paints (as Add's right
  click).
- [implemented] `core.mapeditor.brushes`: a brush paints in its form, an entry of `BrushForms.Registry` named by the brush
  file's `form` (`BrushForm`: whether it has the tools' radius, uses the scatter distance and the categories' strengths, takes
  an object's weight as the chance to leave it out, its note in the brush editor, the weight a new entry gets, its cursor and its
  painting; core.mapeditor's `spread` and `scatter`, a mod's; a brush whose form nobody registered paints as `spread` and keeps
  its form's id) [0.4.0]. A brush painting **over the circle** gives every place the tools reach (cells, or
  vertices for non-blocking doodads), per category, one entry drawn by the weights, with the probability times the
  category's strength (§4.2) times the share of the place the circle covers (a linear ramp across the place's width
  [inferred: an approximation of the covered area]); textures first, so the objects test the new ground; every placement through its section's rule, an object
  already there staying. A brush painting as **the original's scatter** is `ScatterAtCursor` S 00602f20, ported whole:
  from the cursor cell's sample vertex, every object entry in order unless its weight draws it out, at one of six points the
  brush's distance away (`MapEditor_PlaceObjectByPropertyId` S 00602ac0 through the sections' rules), and under each object
  placed a ground entry drawn by weight. [original-bug] S 00602ac0: the original's scatter puts a blocking doodad down
  without its doodad tool's cell test; the remake's sections test it everywhere. [TODO] S 00602ac0's buildings (the
  Buildings section, §4.2). The categories switched off and the chosen brush are kept for the next session (§2, "The user's
  choices").

**Copy** (C): copies what lies under the hexagon and puts it down elsewhere. [implemented] (`CopyMode`, `MapCopy`), the
original's CopyPaste tool (map-editor-devtools.md §3.7: `PasteCopyBuffer` S 00602780, `MapEditor_PasteCell` S 00601300,
`MapCellInfo_Query` S 006011b0).

- **Copy the selection** (a check box; the maintainer, 2026-12-10): with a selection, the first click copies the selected
  cells instead of the hexagon, kept as they lie around the clicked cell [implemented].

- **What is copied** [implemented]: a tree of the object list's sections that copy (`ObjectSection.CopyText`), in the list's
  order: **textures, deposits, resources, doodads, blocking doodads, caves, animals, ambient sounds, buildings, ships,
  chests** and a mod's, each with the types the copy in hand holds and how often (cells; vertices for the doodads), named as
  the object list names them; each layer and each type has its check box (the maintainer's tester,
  2026-12-11: a very fine choice of what is copied over). A layer is on when it takes all its types, half on when it takes
  some; switching a type on in a layer that is off takes that type alone. A type switched off stays off for the next copy,
  in the next session too (`PasteOptions.Skipped`; §2, "The user's choices"); the presets set the layers only. An ambient sound is put down where the
  cell has none (the original's `useAmbient`), a cave (an animal spawn point, the remake's) where the spawn-point tool may
  place one. **Buildings, ships and chests** go down where their rules let them (§6), between the textures and the deposits; what
  finds no place is counted in the status bar. "Buildings and ships for" gives them to their own player, the player of the
  nearest start position (for Rotate's turned copies) or a player chosen. [original-bug] S 00601300: the original's
  `useBuilding` gives every building to player entry 0, without any placement rule.
- **Replace what is there** (off at first; the maintainer's tester, 2026-12-11) [implemented: `PasteOptions.Replace`]: the
  target first loses its objects of every layer that is on and of every type not switched off (types the source does not
  hold included: deposits, animals, doodads, blocking doodads, resources, ambient sounds, caves), so it holds what the
  source holds and what the source lacks is gone; a type switched off stays where it was. Only the cells the copy brings are
  emptied: a cell beside them of which the copy moves no more than rim vertices keeps its objects, and cells past the map's
  edge are left out. Off, the paste only adds where the target is free, as the original's does. Rotate shares it; Mirror
  always replaces and has no box for it (§3.4).
- **Flip x**, **flip y**: the copy turned over on the lattice (on the grid's rows as Mirror map, §3.4) [implemented]; the
  original negates the column alone and shears a hill on odd rows, a bug the remake fixes.
- **Drawn cliffs** (on at first) [implemented: `MapCopy.Edges`, `PasteOptions.Cliffs`]: the cliffs drawn in Cliff mode between
  the copied cells go with the copy, each between the two cells its cells land on (turned over, turned or mirrored with them);
  with Replace the cliffs among the cells the copy brings go first. A kept copy holds them (`<E ax ay bx by/>`). Rotate and
  Mirror share the box. One undo step with the paste.
- **Height**: **off** (the heights are not copied), **copy** (copied as they are; the maintainer's tester, 2026-12-11: "no change"
  read as "off"), **add** (the copied relief over
  its lowest vertex added to the ground where it is put down: a hill on a slope stays a hill), **subtract** (taken away
  from it: a hollow) [implemented]. The heights go down first and the ground's cliff markers follow them before any object
  is placed, so each object is tested against the ground it lands on. [original-bug] S 00602780: the original pastes cell
  by cell and runs the elevation flush (`MapModifier_FlushDirtyRects`) after the last, so its placement tests read the
  cliff markers of the ground before the paste (a tree refused on flat ground that was a cliff, one let onto a new cliff).
- **The clicks**: the first left click copies what lies under the hexagon of the radius, as far as the tools reach (the
  original copies on the release, its radius the distance dragged); every further left click puts the copy down, shown
  at the cursor before, one undo step each; a right click drops it [implemented]. A doodad a pasted deposit pushes off is
  taken off inside the edit, so an undo puts it back.
- **Kept copies** [implemented]: a copy is kept under a name (an XML file in the user folder's `mapeditor/copies`) and
  taken up again later; the original's copy buffer `copypaste.dat` is the first kept copy when there is one (the
  installation ships none). `copypaste.lua`'s paste presets set the check boxes and the height. The file (version 2): the
  vertices with their heights (`<V x y h/>`), the cells (`<C x y/>`), a `<Part section>` per section with its objects
  (`<O x y key direction? slot? amount?/>` and the section's own values), the drawn cliffs; a file of version 1 (the layers'
  values on the cells and vertices) is read into core.mapeditor's sections.
- **The sections carry their objects** [implemented]: a copy is the vertices, the cells and one part per section
  (`MapCopy.Parts`); each section reads what it holds on the copied places (`ObjectSection.Capture`) and puts it down by its
  own rule (`Put`), in passes (`PasteOrder`): the textures, then the buildings, ships and chests, then cell by cell the
  deposit, first animal, ground resource, ambient sound and cave (the original's order of a cell's objects, S 00601300), then
  vertex by vertex the doodads; with Replace each section clears first (`Clear`, by `ClearOrder`). Rotate and Mirror go through
  the same parts, so a mod's section is copied, turned and mirrored with the ground.

**Fill** (F): fills like a paint program's bucket, with the selected entry of the object list, from the clicked cell
over the cells connected to it.

- Option **check texture**: the fill spreads only over cells with the clicked cell's texture.
- The fill stops at the coast and at cliffs (Cliff mode), and at the selection's edge when there is a selection.
- [implemented] `core.mapeditor.fill` (a remake tool; the original has none): breadth first over the neighbours the tools
  reach from each cell (`EditorContext.Reach`), on the clicked cell's side of the coast (land from land, water from water),
  inside the selection (a click outside it fills nothing); each cell gets the entry through its section's rule, with the
  probability and Add's "allow replacements" and amount of a ground resource; an entry on the detailed grid (doodads) goes on
  every vertex of the filled
  cells as Add puts it, each vertex its nearest cell's (`FillMode.Places`), not one per cell; one click is one undo step. A named
  point is not filled. Its cursor is the
  cell in yellow [inferred: the draft names no cursor].

**Start positions** (S): the players' start positions (MapInfo's start positions, map-format.md §4.2). [implemented]
(`StartsMode`, `MapEditing.AddStartPosition` and the rest, the original's Add StartPos tool, S 00604dd0 mode 1).

- Left click places a start position for the next player without one (the HQ stands there at the match's start). A
  cell where a headquarters cannot stand is still taken, as in the original; the status bar says so and Check map lists
  it.
- Left click on an existing start position chooses it; the tool panel then sets that player's number (two start
  positions trade numbers) and MapInfo's player slot (map-format.md §4.2): its **colour** (one of the players' palette, the
  original's eight and core.game's four after them, renderer.md §7.3; the Original format takes only the first eight, Check
  map), its **player** (closed, computer, human, remote human), its **AI difficulty** (the computer levels, the original's
  easy, medium and hard and a mod's; a computer's) and its **tribe** (none, or
  a tribe of the registry; a player's) (the maintainer's tester, 2026-12-11) [implemented: `MapEditing.SetPlayerColour`,
  `SetPlayerKind`, `SetPlayerAiLevel`, `SetPlayerTribe`]. All are the original's fields and saved in both formats. A
  campaign map creates its players from them (`Game_CreatePlayersFromDescriptor` S 005abb60); a free game makes
  player 1 the local human, starts the other rows closed or as computers of that difficulty
  (`FreeGamePanel::SetMap` S 005e8410), and in the remake takes the map's tribe for each computer row when the tribe
  list has it, where the original's free game takes every row's tribe from its list; the player's row keeps the tribe
  chosen in its list (the remake's own, the maintainer, 2026-12-11; the computers of the shipped maps then play their
  map's tribes, Egyptians on the desert maps).
- A start position placed (by the tool, Mirror or Generate) seats its player when the slot is closed: the local human
  for player 1, a computer for every other, as every shipped map has them. A new map's slots are all closed
  (`MapInfo::Reset` S 0052b8d0), and the original's editor leaves them so, so a free game on such a map would start
  with every row but the player's closed (the remake's own).
- Right click removes the start position under the cursor; the later ones move up a number. (The original's removal
  runs past the list's end on a cell without a start position, a bug the remake fixes.)
- The start positions are numbered on the map in their player's colour; the cursor has the colour of the player the
  next one belongs to.

**Rotate** (O): copies a triangle of the map, turned, onto the triangles around a centre, for maps of three or six
players (the maintainer, 2026-12-10). The remake's own tool: the original's editor has no turn. [implemented]
(`RotateMode`, `MapTurn`), except where marked. The cursor is a white triangle, partly transparent with an opaque border:
the part that is copied. The targets are the same triangle turned about the centre, partly transparent and blue, without
a border: where the copies land; a target switched off is drawn faint.

- **What is copied**, **Height** (**off**, **copy**, **add**, **subtract**) and **Drawn cliffs**: Copy's, the same options and
  the same rows in the tool panel (Copy's flips are not offered); the tree lists the held triangle's types (none while it
  turns). The drawn cliffs inside the triangle are turned with it into every copy.
- **Exact on this grid**: the vertices form an equilateral triangular lattice (`graphics.xml` `<Map scaling="1.5 0.001
  1.2990375"/>`: the rows' step is the columns' times √3/2, rendering.md §2.1), and so do the cells' centres; a turn
  by a multiple of 60° about a cell's centre therefore lands every cell and vertex on a cell and a vertex (computed in
  whole numbers). The triangles are half open, so the source and its turns cover every vertex around the centre exactly
  once, and each cell is copied by its centre. Only the map's rectangle does not turn onto itself: a copy that reaches
  over the map's edge is cut there. The cliffs do not cut the triangles.
- **Drawn** following the ground and the water, through the hills when they would be hidden: as triangle surfaces
  [implemented] (the maintainer, 2026-12-11: good enough for now; the cells a triangle covers drawn as hexagons would be
  some ten thousand cells, redrawn at every mouse move).
- **The centre** is set by a click (the maintainer, 2026-12-10), on the clicked cell's centre; the white triangle has its
  tip there and turns with the mouse around it, the middle of its far side under the mouse (a side within 3° of one of
  the grid's directions snaps onto it); a click holds it, a click away from the triangles lets it turn again.
- **The copies are selectable**: the targets are the triangle turned by 60°, 120°, 180°, 240° and 300°, and each one is
  switched on or off with a click on it or its check box in the tool panel; only those switched on get a copy. All five
  make a map for six players; for three (the panel's **Players**), the source is two triangles (a third of the hexagon)
  and its copies lie at 120° and 240°, so nothing is left out.
- **Apply**: Enter, or a click on the white triangle, one undo step; right click lets go of the centre.

**Mirror** (I): a fair multiplayer map from one part of it, or a part turned over (§3.4) [implemented].

**Cliff mode** (K): draws cliffs, lines the height tools do not reach across, so the ground on one side of a cliff can be
raised, lowered or smoothed without touching the other side (the maintainer's tester, 2026-12-11). The remake's own mode: the
original's editor has none. [implemented] (`CliffMode`, `CliffMarks`, `CliffReach`, `CliffOverlay`).

- **A drawn cliff changes nothing in the world**: no height, no cell bit; the game never reads it. It is a line on the edges
  between cells (`CliffMarks`), kept in the editor's file beside the map (the sidecar part `core.mapeditor.cliffs`, §6), the
  session's (`EditorSession.Cliffs`), so its undo finds it after the view was built again (test play, a resize).
- **Red lines are only the drawn ones**: the overlay `core.mapeditor.overlay.cliffs` (on at first) draws the drawn cliffs in
  red and nothing else. The game's own cliff cells (bit 0x40, derived from the slopes by `CliffMarker::UpdateRect`
  S 0067be50, map-format.md §5.7) are not drawn as lines; the status bar names a cell's flags, and the logical editor tests
  them.
- **Add cliff**: the drag marks the edge nearest to the cursor along the way the mouse goes, so a drag draws a wall.
  **Remove cliff** takes away the drawn edges within the eraser's radius along the drag (the nearest edge at 0). The eraser
  has a radius of its own, 0 at first and kept between runs, not the radius the height tools share: with that, removing one
  cliff removed its neighbours too (the maintainer's tester, 2026-12-13; `IEditorMode.Radius`, which Ctrl + scroll and the
  status bar follow). Left drag uses the chosen tool, right drag the other; one undo step.
- **What a cliff does to the tools**: with **Cliffs stop the tools** (on at first), every other tool affects only the part
  of its cursor on the cliff's side where the cursor's centre is: the places it reaches from the centre without crossing
  a drawn cliff (`EditorContext.Reach`, through which every mode with a radius walks its disc). Raising the land above a
  cliff leaves the ground below it alone. **Coast as a cliff** (off at first) lets the coast stop them too: a beach painted
  then stops at the water. The cursors are drawn cut as the reach cuts them.
- Copy, Rotate and Mirror carry the drawn cliffs (Copy's "Drawn cliffs", on at first), as Resize map does (§3.5)
  [implemented].

**Harbours** (P): places the map's harbours (the maintainer, 2026-12-10). [implemented] (`HarboursMode`,
`MapEditing.CheckHarbour` / `AddHarbour` / `RemoveHarbour`, the original's Harbors tool, S 00604dd0 mode 14).

- Left click places a harbour by its **flag**; the harbour's building, its exits and its docks lie on the water side
  (`HarborList::Create` S 005b67a0, `Harbor::CreateExits` S 005b5850). The place must pass the original's harbour rules
  (map-format.md §6.4, H1–H6: inside the map, free of blocking flags, no other harbour next to it, on an island's land,
  at least one way out to the water; `CanPlaceHarborAt` S 0052eda0, `IsHarborOrientationValid` S 0052e8f0); the cursor
  shows the harbour with its exits and docks, red where it may not stand, and the status bar says why. The original
  editor's check of "no other harbour next to it" looks at the wrong cell (H4) and its docks' test reads the exit's bits
  instead of the dock's (E4); the remake checks the ring and the dock. The continents are computed again before the rules
  read them.
- Right click removes the harbour under the cursor (its cell, an exit or a dock), with its buoys and routes.
- **Its direction** faces the closest deep water (a water cell whose six neighbours are all water; the closest water
  when there is none within 16 cells; the maintainer, 2026-12-10), among the facings that pass the rules; it can be
  turned by hand in the current tool's panel (bottom right).
- The navy's grid bits (harbour, exit, route) follow the objects; a bit stays while another object still holds its cell
  (the original's destructors clear it whatever else holds the cell, a bug the remake fixes). An undo puts back the same
  harbour and routes with their ids.
- The harbours' and routes' overlay draws harbours, exits, buoys, docks and routes, as the original editor's harbour
  overlay marks them (`MapEditor_DrawHarborOverlay` S 00604340).

**Routes** (T): the ship routes between harbours (the maintainer, 2026-12-10). [implemented] (`RoutesMode`,
`MapEditing.FindRoute` / `AddRoute` / `SetRoutePath` / `RemoveRoute`, the original's ShipRoutes tool, S 00604dd0
mode 15).

- **A new route**: a click on a **buoy spot** (a harbour's free exit to the water, drawn blue: a harbour may have
  several, one per route) and then on a buoy spot of another harbour creates a **buoy** on each and finds the route
  between them (the maintainer, 2026-12-11: the route uses the spots clicked). The two must belong to two harbours and lie
  more than two cells apart (`CheckHarborExitPair` S 0052d920); a click on a harbour itself asks for one of its spots.
  The original's tool starts on an exit too and extends the path click by click; the remake finds the whole way at once.
  The route is drawn on the water. (Mirror's last resort for a copied route is the cheapest pair of the copied harbours'
  free exits, `MapEditing.FindRouteBetween`.)
- **The route search uses the DnG map converter's costs** (DnG-AdK-Mapedit `HexPathfinding.cs`, the maintainer,
  2026-12-11; `Core.Game.Editing.RouteSearch`, the values in `RouteCosts`, which a mod changes) [implemented]. A route
  enters only free water (DnG's land, a cell at or above the water level or holding a spawn point or blocking doodad, is
  the game's "not free water"), never another route's cell (so never an exit that has a route) or its own start again.
  An exit without a route it may cross at the cost of another harbour's exit, so a narrow channel past an empty exit stays
  open (the maintainer, 2026-12-11); that exit then lies on the route and gets none of its own. Each cell it enters
  costs 1; +2 where a waterway may be built (the game's shallow-water rule with the data's depth, 4000: DnG's
  −4000 measured from the map's water level) or next to land, +1 more next to land; +2 within two cells of the map's edge;
  +12 on or next to another harbour's exit; +1 for each change of direction. So routes keep to deep open water, away from
  coasts and other harbours, with few bends. **Straight lines** (the maintainer's tester, 2026-12-14) [implemented:
  `RouteSearch.Straighten`, `HexGrid.Line`]: a line at an angle between two of the grid's six directions is a zig-zag, which
  the turn cost makes dearer than two straight legs of as many cells, so the search alone lays an L along the grid's axes
  (DnG's does too). After the search each stretch of the way is replaced by the straight line of cells between its ends, the
  longest first, where the line enters only cells a route may enter, crosses neither itself nor the route before it, and costs
  no more without turns than the stretch: across open water a route runs straight at any angle, a way round shallow water or
  a coast stays round it. It replaces, for the editor, the original route tool's search
  (`DebugShipRouteTool::AddPoint` S 0078d960 over the navy's route search, `GetStepCost` S 005bb9d0 / S 005bba90:
  1 per cell, 2 next to land or the edge, 12 on a dock, its path read back at random), which hugs coasts; ships in a match
  still search with the original's costs.
- **Connect all harbours** (the panel's button, `core.mapeditor.routes.connectall`) [implemented: `HarbourRoutes.ConnectAll`]:
  a route between every two harbours on the same water that no route joins yet, as one undo step. The pairs go nearest first
  (by the distance between the harbours, then in the harbours' order), so a harbour's free buoy spots go to its nearest
  neighbours; each pair gets the cheapest route between its free spots (the search above), which then lies on the map, so a
  later route keeps clear of it. The status bar counts the routes made, the pairs without a free buoy spot and those without a
  way. DnG routes all of a map's connections together at the least total cost; Connect all harbours chooses the pairs and lays
  them one after the other (its order is the remake's own), and **Recompute all paths** then lays them together as DnG does.
- **Recompute all paths** (the panel's button, `core.mapeditor.routes.recompute`; issue #4) [implemented:
  `MapEditing.RecomputeRoutes`, `JointRouteSearch`]: every route of the map laid again between its two buoys, all together,
  by a port of the DnG map converter's route generator (DnG-AdK-Mapedit, `HexPathfinding.cs`,
  `HexPathfinder.SolveMultiPathfinding`), as one undo step. Its rules differ from the search above where DnG's do: no route
  shares a cell with another; the start and target of every other route are shut, and only they and their neighbours cost the
  +12 (an exit without a route is a cell like any other, as DnG knows no empty buoy spot); land is a cell that is not free water,
  so a spawn point or blocking doodad in the water is land, as DnG makes it; the other costs are the ones above, the turns
  included, and the paths are not straightened. The search is DnG's: greedy routing in several orders (the map's route order,
  shortest first, longest first, eight shuffles from DnG's seed 12345, drawn from a port of .NET's seeded generator so that they
  are DnG's), then with the failed connections first; negotiated congestion (overlaps allowed at a rising price, up to 40
  rounds, then made legal); single-path and pairwise rip-up-and-reroute; results compared by failed connections, then total
  cost. When some route has no way, nothing changes (DnG refuses to write such a map) and the status bar counts them, the
  panel choosing the first; otherwise it says how many routes changed. The waypoints of a changed route are let go.
- **Shaping it by hand**: the route is dragged where it should go: a dragged point becomes a waypoint the route passes
  (a waypoint dragged again moves), and the path is found again through the waypoints, leg by leg. Where it cannot pass
  (land, another route), the dragged part is drawn red and the last good path stays. The waypoints are the editor's; the
  map keeps the route's cells.
- **A click on a buoy** shows that buoy's route, to shape it again; right click on a buoy removes its route and the
  buoys; right click elsewhere lets go of the chosen harbour and route.
- The route is saved as the cells of its path, as the original stores it.

**Select** (M): makes the selection that Swap objects, Mirror map, Resize map, the logical editor and Fill work on.

- Drag a rectangle to select it; with **Shift** the rectangle is added to the selection, with **Ctrl** taken from it.
- **Alt + click** selects every cell connected to the clicked one that has its texture (a magic wand).
- The selection is drawn as an outline on the ground; Esc clears it. The logical editor's Select operation adds to it.
- [implemented] `core.mapeditor.select` (a remake tool): the rectangle of cells between the press and the release, drawn
  while it is dragged; the wand over the neighbours of the same texture (Shift and Ctrl add and take as with the
  rectangle); the selection (`EditorSession.Selection`) outlined in every mode, its count in the tool's panel; a button
  clears it as Esc does. The selection is not part of the map or of the history.
- What uses the selection in version 1 (the maintainer, 2026-12-10): **Delete** (Edit, Delete selected objects) takes
  every object in it away as Remove does, one undo step (the Delete key does so only while something is selected; without a
  selection Delete turns the camera, as the original's Delete does: the maintainer's tester, 2026-12-11); Copy copies it
  ("Copy the selection"); Statistics counts it in a column of its own; Fill stops at its edge [implemented].

**The original's tool modes** (map-editor-devtools.md §2.3, §3.4–§3.8) are all ported, and each has its place: its Add categories
are the object list's sections and the modes Start positions, Harbours and Routes; its elevation brushes are the Heights mode; its
ground patterns are textures, its scatter is a brush form (its presets are not offered, §4.2); its copy and paste presets are kept
copies of the Copy mode; its whole-map tools (forest, stones, fill with grass, sea ground, fish) are presets of the logical editor
(§3.7) [implemented] (Create Mountain has no code in the original, S 00604dd0); Infomap is a generator of the Generate menu;
Validate map is Tools, Check map.

The terrain types and materials mods add (renderer.md principle 13) appear in the lists like the base game's.

### 4.4 Textures and sounds of the map's own (Remake format)

A map in the Remake format brings ground textures and ambient sounds of its own ("custom brushes", the maintainer,
2026-12-10). One is made once in the editor and travels in the map package; from then on it is an entry of its section like
any other: textures in the object list's Textures section (Add, Fill, brushes, Swap objects), sounds among the Ambient
Sounds (§4.2). [implemented: `src/Sadk.MapEditor/Content/`]

**The content mod.** The map's own content is a data-only mod the package carries as round 2's carried mods are (§6.1):
`mods/map.<id>.zip`, where `<id>` is the map's identity (map info UUID, 32 hexadecimal digits) when its first texture or sound
was made; it stays with the content when the map is saved under another name. Its entries' keys begin with the mod's id
(`map.<id>.<key>`), so two maps' textures and sounds never share an id (the hash of the key, mods.md §6.4). Nobody is asked
about it (§6.3: definitions and assets, no code), it is no row of Mods of this map, and it is written from the content alone,
always to the same bytes (`OwnContent.Files`, `ModPack`):

| File | |
|---|---|
| `mod.xml` | id, version 1.0.0, and `<Content sha256>`: the digest of the other files, since a mod's content hash counts its manifest and definitions but not its assets (mods.md §9.1), and a changed picture or sound must give the map another mod set |
| `defs/content.xml` | a `<Pattern>` per texture (its flags, `<MiniMapColor>`, `GfxName` = its key) and a `<Sound Type="Ambient">` per sound (range, volume, priority, looping, its file) |
| `assets/game/settings/terrain_static_data.xml` | a `<Pattern name>` per texture: its pictures, `texScale`/`nrmScale`, `parallaxHeight`, `transition`, `type` (a number, or a named look's name), merged with the base game's (the open path any mod draws a texture through, [renderer.md](renderer.md) §10.4) |
| `assets/game/map/textures/map.<id>/<key>.dds` | the picture (BC7), `<key>_n.dds` the normal map (BC5), `<key>_d.dds` the depth map (BC4), each with its whole mip chain ([assets.md](assets.md) §6.2) |
| `assets/game/sound/ambients/map.<id>/<key>.<ogg\|wav>` | a sound's file |
| `assets/game/language/<lang>/map.<id>.txt` | the names, `!map.<id>.<key>` TAB name; the entries' `Name` is that key |

The registry has a mod's entries only once the mod is loaded: keeping a texture or sound (and changing or removing one) puts
the content mod into the map's mods, saves the map and opens it again where the user is, as Mods of this map does. The first
time in a run the editor says so in plain words and waits for the yes; afterwards it only says it in the status bar.

**New texture** ("New texture…" at the top of the Textures section; Change… for a texture of the map's own in the Add panel):

| Part | |
|---|---|
| Picture | the colour picture (required; PNG or any picture Godot reads), made a power of two wide and high (the nearest, at most 1024), tiled over the ground |
| Normal map | given (a file), generated, or none |
| Depth map | given, generated, or none |
| Relief strength | how steep a generated normal map makes the relief (the remake's design value 8 [inferred]) |
| Picture size on the ground | how many world units one picture covers (`texScale` = its inverse, the normal and depth maps tiled alike); at first the middle one of the base game's patterns of the look |
| Depth | how deep the depth map reaches below the ground, in world units (`parallaxHeight`; 0 at first, the original's default, `TerrainPatternDef::ctor` S 006ba3f0) |
| Look, Edge | the pattern type (`shaders/terrain/types.xml`: the base game's seven by number, a mod's or the map's own looks, §4.5, by name) and the transition mask (`graphics.xml`) |
| Ground | blocked, buildings, mines, ship ground, planting (`PatternDef`); a new texture is ground to build and plant on |
| Minimap colour | the cell's colour on the minimap; at first the picture's mean colour |
| Name | its name in the list, in each of the game's languages |

- **Generated maps** are made as [renderer.md](renderer.md) §25 item 3 makes them from the base game's (`ReliefMaps`): a
  depth map integrated from a given normal map (Frankot–Chellappa, both senses of green tried, the better kept); a normal
  map derived from a given depth map, or, with neither given, both from the picture's luminance (weaker: a picture holds
  colour, not shape). A generated normal map's green points the way the base game's do (+1, [known] measured on its
  terrain normal maps, `ContentTextureTests`).
- **Show on the ground** draws the texture around the view's centre through its look's own terrain shader before it is kept
  (the test patch; the map is not changed), and shows the picture and the maps beside it. The maps are made on a worker.
- **None** draws the texture flat (no normal map) or without parallax (no depth map). A depth map is drawn with parallax
  occlusion with every terrain detail but Faithful (renderer.md §10.4).
- **Change** keeps what is not given again: the picture without a new file, a given map without a new file. A change of the
  ground flags gives the cells that have the texture the new flags' bits at once (one undo step, `GridBitPasses`'s rule
  S 00673050), since the registry has the old flags until the map is opened again.
- **Remove** says how many cells the texture covers (or at how many places a sound plays) and lets the user pick the base
  texture that takes its place, the first of the same ground flags at first (as Set map format, §6.4); a sound's places get
  a base ambient sound or go. The replacement is one undo step, then the content without it.
- **The Original format** has no own textures or sounds: "New texture…" and "New sound…" are greyed out, Set map format lists
  each own texture and sound the map uses with a base replacement (a sound by an ambient sound or removed) and notes that
  the content is not saved, and the content mod goes with the other mods. Check map names cells whose texture and places
  whose sound no loaded mod has (the map's own content missing), and own entries not loaded yet (`ContentChecks`).
- **Intents** for script flows and mods: `core.mapeditor.content.texture`, `.preview`, `.sound`, `.remove`
  ([development.md](../development.md)); `look` names a ground look of the map's own (by its key) or a mod's (by its type's name).

### 4.5 Ground looks of the map's own (Remake format)

A ground look is how a texture is drawn: a type of `shaders/terrain/types.xml` ([renderer.md](renderer.md) §10.6), whose shaders
are a type part (`terrain_uv`, `terrain_surface`), a light part and a pass around `terrain/common.gdshaderinc`. A map in the Remake
format brings looks of its own (the maintainer, 2026-12-15): **Edit, Ground looks…** (beside Mods of this map and Scripts; greyed
out in the Original format) makes one, and the content mod (§4.4) carries it. [implemented: `src/Sadk.MapEditor/Looks/`]

| Part | |
|---|---|
| Look | the map's own look to change, or New look |
| Start from | a look of the table (the base game's seven, a mod's, the map's own): its type part, light part and flags replace the rows' |
| Name | the look's name in the lists (New texture's Look) |
| Light | a light part of `shaders/terrain/light/` (`diffuse`, `specular`, or a mod's) |
| It reads | the sky's cube map (`environmentCube`, as the swamp) and the mirror (`mirror`, as the ice: the planar reflection and the screen-space pair) |
| Try it on | the texture the look is tried on, at first the one under the view's centre |
| The type part | the text field (Godot's `CodeEdit`: line numbers, the shading language's words in colour, error lines marked) |

- **Tried on the ground at once**: a pause of 0.6 s in the typing (or Try on the ground) compiles the look, every pass for the
  patch meshes and for the terrain on the graphics processor (`TERRAIN_GPU`), and draws the texture tried on through it around
  the view's centre (the test patch of §4.4; the map is not changed). The dialog opens at the editor's right edge so that place
  stays in sight. Godot reports a shader's errors only to its log: a logger of the engine's (`OS.AddLogger`) catches them while a
  material made for the purpose takes the shader, which is when Godot 4.7.2 compiles it (setting the text compiles nothing,
  measured). The errors are listed in the dialog by the type part's own lines (an error in an included file by its file and line),
  each once with the passes it is found in when not all, and their lines are marked in the text; while the text does not compile
  the ground keeps the last look that did. The four passes compile in 20 to 90 ms (Debug, the processor capped at 15 W).
- **Started from a look**: the type part its solid wrapper includes (not its light part, its pass or a reflection), with its
  relative includes made `vfs://` paths, so it compiles wherever it is written; the light part the wrapper names; the table's
  flags. The base looks' type parts already follow the terrain on the graphics processor: their functions take the layer drawn
  (`TerrainLayer`) and read its pictures through `terrain_layer_normal_tex`, never the material's uniforms.
- **Keep** checks that every pass compiles and writes the look into the content mod (§4.4) as its texture is written: the map saved
  and opened again with it. The look's key comes from its name (unique among the map's textures, looks and sounds):

| File of the content mod | |
|---|---|
| `patches/looks.xml` | adds a `<Type name="map.<id>.<key>" title solid blend [environmentCube] [mirror]>` per look to `shaders/terrain/types.xml` (a mirroring look with its `<Reflection mode="ScreenSpace">`) |
| `assets/shaders/terrain/map.<id>/<key>.gdshaderinc` | the type part as written |
| `assets/shaders/terrain/map.<id>/<key>.gdshader`, `<key>_blend.gdshader` | the wrappers (`GroundLooks.Wrapper`): `shader_type` first, the blend pass's render mode and define, the reflection, the part, the light, the pass, every include a `vfs://` path; a mirroring look's `<key>_ssr.gdshader`, `<key>_ssr_blend.gdshader` |

- **Named, not numbered**: the look's type has a name (`map.<id>.<key>`) and no `id`; the table gives it its number when it is read
  (renderer.md §10.6), so the looks of two maps or mods never meet. New texture lists it by its name and writes the name into the
  texture's `<Pattern type>`; a test play and every match on the map draw it from the package.
- **Remove this look** takes it out of the content, unless a texture of the map's own has it (the dialog names them).
- **Intents** for script flows and mods: `core.mapeditor.looks.preview {look?, from?, title?, part?, light?, cube?, mirror?, on?}`
  (the dialog with these values, tried) and `core.mapeditor.looks.keep` (kept without the question; `part` is a file).
- The remake's own: the original's editor has no looks of a map's own.

## 5. Undo [draft]

The original's editor has no undo. The remake's: every edit is an editor operation that knows its inverse (the cells and
objects it changed, as they were), kept on a history; Undo applies the inverse, Redo the operation again. A brush stroke
is one operation from press to release. Whole-map operations (generate, resize, mirror, replace) keep the map's
sections they change. The history has no fixed number of steps: it is bounded by the memory it takes (a setting), the
oldest steps going first, and it lasts until the editor closes; saving does not clear it.

[implemented] An edit (`MapEditing.Begin` .. `End`) makes one `EditRecord`: the heights and the cells (pattern, grid
state, ground resource) it touched, each as it was before its first change and as it is after the edit, and its object
steps in order (an object taken away or put down, through the registered `IEditObjectKind`s: deposits, doodads,
animals, harbours, spawn points, buildings with their flag and land, chests and ships, the same object and id coming back on undo)
and the mods' own changes (`IEditChange`). Undo writes the
values back exactly, derived bits included, and runs the steps backwards; redo forwards. A brush held down shows each
application at once (`MapEditing.Show`, as the original flushes after each, S 00601a40) and stays one record. The
history (`EditHistory`) holds 512 MiB of records at most. A resize (§3.5) builds the world anew, so its step (`ResizeStep`, an
`IHistoryStep`) holds the
world before and the world after, which share one history: Undo hands the history back to the old world (`EditHistory.Rebind`,
so the edits before the resize undo on the world they were made on) and shows it, Redo shows the new world again as it was
left, to the byte; it counts as the larger of the two worlds against the limit. The drawn cliffs are the session's
and the named points the world's, so their edits undo on the same list after the view is built again.

## 6. The map format and the package [draft]

Version 1 (the maintainer, 2026-12-10) saves a remake map package with the map as `world/<name>.s2m` (the world written
back through the save path's map part, `EditorWorlds.ExportMap`, after the whole-map passes the original's editor runs
before saving) and a sidecar of what only the editor keeps (drawn cliffs); the sectioned format below comes
in version 3 (§9) beside it. [implemented] The package (`MapPackages`): `map.xml` (id, name, size, players, content hash, the map's
format and `mapFormat`, `originalClients` true only in the Original format, §6.4), `world/<name>.s2m`, `preview.png` (§3.1, 128 ×
128), `editor.xml` (the sidecar: each
entry of `MapEditorParts.Sidecar` writes and reads its own element, so a mode's data survives a save and an open), and the
opened map's other files carried over (its environment, texts and script). Saving the same map twice gives the same bytes;
a map saved under another name gets a new identity. A saved map opens in the free game's map list like any other.

**The cliff marks** (the grid bit 0x40: a cell no one walks over and nothing is built or grows on, so a steep step's mark makes
the cliff a wall one cell thick) are the editor's own (the maintainer, 2026-12-11) [implemented: `CliffRule.Symmetric`, set by
`MapEditing`]. The original's editor marks one cell of every steep step cell by cell in the order of its pass, the one that
leaves fewer unmarked steps around (`CliffMarker::ResolveCell` S 0067bca0, kept as `CliffRule.Original`, which gives the
shipped maps' stored bits back), so its marks depend on that order and a mirrored map's are not mirrored. The editor's rule
marks every cell from the ground within three cells of it alone: of a steep step the cell with more steep steps around it (the
higher on a tie), and a cell every steep neighbour of which is marked too gives its mark up unless a lower steep neighbour is
such a cell as well (of two such cells the higher keeps its mark). Every steep step keeps a mark, a mirror or a turn of the ground
gives the marks the same mirror or turn, and an edit
marks as a whole rebuild does. On the twenty shipped free-game maps it makes 10980 marks to the original editor's 10890, 4240
cells marked otherwise and 4021 cells' building spots changed [PROVEN: `MapEditingTests.TheSymmetricCliffRuleOnTheShippedMaps`].
The editor rebuilds the marks of a map it opens (`MapEditing.RebuildCliffs`) and before every save, so the marks shown are the
marks saved; a shipped map opened and saved has its marks moved accordingly. A match never computes cliff marks from the
remake's editor's rule: the map's stored marks are read as they are [known: the original's one path in a match,
`MapModifier_FlushDirtyRects` S 006730e0 after `logic.map_exchangePatternType` with streets levelled deferred
(`Street::AppendCell` S 0066970d), runs the original's rule; [TODO] S 006730e0 in the remake].

A map made or saved by the editor is a map package (`<name>.sadkmap`, [assets.md](assets.md) §7) in the remake's own
format ([assets.md](assets.md) §7.2) [implemented]: the ground as `world/<name>.s2m` and beside it named, versioned sections
(`world/sections/<id>.xml`), each owned by a system, so mods' layers fit in and a section of a missing mod is kept and written
back unchanged. The editor's world holds what the sections say in their systems, so it is edited through set-up mode, undone,
test-played and resized as the rest. The editor also writes maps in the original's format,
for the original game (§6.4), and imports DnG maps (§6.5).

**Fixed tribes** [implemented: `FixedTribes`, the section `core.game.slots`, `MapEditing.SetTribeFixed`]: a map can fix a player
slot's tribe, the one its map info stores for the slot. The match gives it to the player whatever the setup says
(`PlayerTable.WithFixedTribes`; a slot list or an intent that asks for another gets a line among the world's build warnings).
The match setup shows it and lets nobody change it, with a tooltip that says why: the free game's rows (`FreeGameSetup.FixedTribe`)
and the rooms of the lobby and the LAN (`RoomTribes`), each for the start position the row is on. A row keeps its own choice under
it, so another map or another start position frees it again. A slot with buildings on the map (§4.2) has its tribe fixed, since
the buildings are that tribe's.

**Directions** [implemented: `MapDirections`, the section `core.game.directions`]: what §3.7 says of them.

**A mod's grid layers** [implemented, 0.4.0: `GridLayerStore`, the sections `world.grids.<layer>`; test
`SectionTests.DeclaredLayersAreKeptInTheMapAndMoveWithAResize`]: each grid layer a mod declares (docs/remake/mod-api.md M7,
`map.gridLayer`) is a section of its own, `world.grids.` and the layer's name, owned by the declaring mod, its held planes as
`Plane` elements (the player, −1 for a layer of the map, the size of a value, the width and height, the bytes row by row in base
64). The editor's save writes what the editor's world holds; a world built from the map (the editor's, a match's, a replay's)
starts with it, before a save's own planes; a plane of another value size or map size is skipped with a build warning, and
the section of a mod that is not loaded is kept as every such section is. Resize moves each plane with the map: each value of the
new map is that of the old cell or vertex it comes from (placed freely the one it lay on, stretched the one nearest to its scaled
place, as the patterns are: `IMapMove.SourceCell`, `SourceVertex`), zero on the added land; its undo goes back to the old map's
world with the layers as they were. The editor's tools do not draw a mod's layer, and Copy and Mirror leave the layers as they
are ([TODO], docs/known-bugs.md). An Original-format map has no sections: Check map lists each layer's section by its id with
its planes among what the Original format drops, and an Original save of the map keeps none of them.

**Buildings, ships and chests** [implemented; PROVEN: `PlacedBuildingTests`, `PlacedObjectTests`, `PlacedToolTests`]: three
sections of core.game hold what stands on the map from the start, in the order it was placed: `core.game.buildings`
(`MapBuildings`: type, player slot, cell), `core.game.ships` (`MapShips`: player slot, cell) and `core.game.chests` (`MapChests`:
good, amount, cell), types and goods by their registry keys. A type or good no loaded mod has is kept in its section, named in a
build warning and by Check map, and not on the map.

- **In the editor** they are the game's own objects (`VillageSystem.PlaceBuilding` S 0055a090 in batch editing, `CreateShip`
  S 005b42f0, `AddChest` S 0052d560): a building is complete, with its levelled ground, its flag and its player's land and border;
  nobody works in it, and the players are seated but not active (`PlayerTable.SeatForEditing`). One edit puts one down or takes it
  away, undone to the byte.
- **The ground stays clean**: the `.s2m` holds nothing these objects mark (building and ship cells, the blocked anchor, the chest's
  bit, land, border, sight, the id counter: their ids are of a range of their own, `UniqueIds.ForSetUp`), as the original's save
  leaves none (`GameFile_ResetWorldForMapExport` S 005aa150); only the levelled ground stays. Opening a map and starting a match
  place the buildings on that ground without levelling it again (`MapSystem.KeepsGround`). The editor's world asks every
  system with the capability `IEditorSetUp` (`PlaceForEditing`, `TakeOffMarks`), in tick order: core.game's village, navy and
  chests, and a mod's system with a section of its own.
- **In a match** (a new game; a save has them already) they come after the players and their start buildings, in the
  sections' order, buildings first, staffed as batch editing staffs them; those of a slot nobody plays are left out. A player
  with a headquarters on the map starts with it and gets no other. Where two players' lands meet, nobody is told of land lost.
- **Where they may stand**: a building that holds land (the headquarters and the military ones) anywhere its size fits, not on
  another player's land and with four cells to the next one; any other on its own player's land where a match lets him build it
  (`MapEditing.CheckBuilding`; the original's tool, S 00604dd0 mode 6, also takes ground too small for a building and an
  enemy's land: [original-bug]). A ship on water without one (mode 18 takes land too: [original-bug]); a chest on a walkable cell
  without one (mode 19), with 1 to 100 of a ware, at first 10.
- **A ship needs a coast of its player's** [known: `NavyCondition::Update` S 005bdc30]: without a route and an anchorage, water
  beside its player's land within 30 cells, it loses a point of its 100 each tick and sinks. The editor says so when a ship
  is placed, and Check map lists it (`MapEditing.ShipFindsAnchorage`).
- **The tribe**: a player's first building fixes the slot's tribe in the same undo step, and taking the last away frees it; Start
  positions refuses another tribe while buildings stand. A ship has its player's tribe's look and fixes nothing.
- **Check map** lists a player with objects and no start position, a building off its player's land, on ground a later edit
  dug away or made uneven, or where a headquarters comes, a ship without water or coast, a chest nobody can reach, and types of
  mods that are not loaded (`PlacedChecks`).
- Removing a start position moves the later players up a number; their buildings stay with the slot they were placed for, and Check
  map names those left without a player.

New in the package, set in the editor's map settings:

### 6.1 Mods: embedded or required

For each mod the map uses, the map's author chooses:

- **embed**: a copy goes into the package (`mods/<id>/` or `mods/<id>.zip`), and the map brings it wherever it goes
  ([assets.md](assets.md) §7.1: when it loads, its order after the player's mods, its identity in the map's content
  hash, the trust rule);
- **require**: the package names it (`RequiredMods` in `map.xml`: id, version range, optionally the content hash), and a
  player without it is told which mod to install (assetshare, milestone 4, may fetch it).

[implemented: `MapBrings` (what a package brings), `MapModSet` (the set for it); PROVEN: `MapModTests`, and the whole way from the author's editor to
a player without the mods, a save and a match without them: `WholeMapModTests`] `RequiredMods` has one `<Mod id="…" version="^1.2" contentHash="…"/>` per mod, the last two optional. A row
for a mod the package carries names the installed versions that do instead of the copy; without one only the copy's own version
does. A required mod that is installed but off is switched on for the map, with the mods it requires.

**An installed mod with the id of an embedded one**: the installed mod is used when its version is in the range the map
names; otherwise the embedded copy is loaded for this map alone, and the installed mod stays as it is.

**How a map's mods come and go** [implemented: `MapGate`, the host's `MapEntry`]: a mode that shows or plays a map says which one
before it is entered (`IMapMode`: the match, also for a save and a network match, the map view, the map editor; a mod's mode may).
When the loaded set is not the one the map needs, the mode waits while the set is unloaded and loaded in the process
([mods.md](mods.md) §9.3); `engine.start` then runs for the new set, with the map's mode in place of the first one. A mode without
a map gives the player's own set back. A switch takes about half a second in a release build (mods.md §9.3), and a source mod's first
compilation about two seconds more. The profile is not touched. A map whose set does not load gives the player's set back and
says why.

**Choosing in the editor** [implemented: Edit, Mods of this map (`core.mapeditor.mods`), `src/Sadk.MapEditor/MapMods/`; PROVEN:
`MapModsTests`]: the window lists the mods the map carries or requires and the player's loaded ones, each as not used, carried or
required, with the versions that do in plain words (`^` the version at hand at first).

- A mod whose content is on the map (the owner of a registry entry its cells, objects and tribes use, or of a section:
  `ModUses`) is marked with the count; one that is neither carried nor required comes first, since the map lacks it elsewhere.
- A mod whose `Transfer` is `forbidden` can only be required. A carried mod brings the mods it requires (carried too, or
  required where they may not be passed on), and the window names them.
- **Add from file…** (`ModsPlan.ReadFile`, `ModsPlan.AddFile`): a mod the author has only as a ZIP (`mod.xml` at its top, as
  an installed ZIP mod has it) comes with the map, packed as below; on Apply the map is opened again and loads it for itself
  alone, as every copy a map carries, without installing it or changing the player's mods. An installed mod of its id is used
  instead only in the ZIP's own version (`=` it, as a copy without a row). The mods it requires that the author has come along
  as with a carried mod; its code is the author's own (below). A file that is no mod's ZIP is refused with the reason.
- **Packing** (`ModPack`): `mods/<id>.zip` holds what a release of the mod has: nothing of `obj/`, no built parts of a source mod;
  entries stored in name order with a fixed time, so the same mod is the same bytes. A copy the map has stays as it is, also when
  the player has no such mod installed, until "Take the installed version" replaces it.
- **Applying** is an undo step. When the map then needs another set than the loaded one, the editor says that the map is saved
  and opened again and that the undo history goes with it, and does both on the player's yes.
- **Check map** (`ModChecks`) names content of a mod the map neither carries nor requires, a required mod that is not installed, and
  a carried mod that does not load on this version of the engine.
- **The author is not asked about their own code**: the mods added in the window (from the installed ones or from a file) and the
  script files written here (§6.2) are noted
  (`MapCodeTrust`), and Save and test play allow the package's code hash (`MapConsents`) when every mod with code and every script in
  it is one of those or was allowed when the map was opened. Code somebody else put into the map is asked about as usual.

**The free game** [implemented; PROVEN: `FixedTribeSetupTests`]: the map list and the set-up panel say in one line what a map carries and needs
(`MapOutlook`, the whole as the tooltip). A map whose required mod is missing is red, named with the mod, and Start stays off. The
setup is made before the map's mods are loaded, so a row may choose the loaded set's tribes and those of the map's own mods that the
map itself gives to a player, shown by the name the map notes (`ModContent`, §6.3); other tribes of such a mod are not offered.

**The command line** [implemented]: `world`, `replay`, `host`, `join` and `verify --map=` of `Sadk.Headless` load the map's set, a save's
and a log's too. A map whose code would run is refused without `--map-code=allow|without`.

### 6.2 Map scripts in C#

[implemented: `MapScriptBuild`, `MapScriptRules`, `Core.Game.MapScript.MapScript`, `src/Sadk.MapEditor/Scripts/`; `MapCodeTests`, `ScriptTests`]
A Remake map's script may be C# (the maintainer: C# map scripts are smarter and better suited to being dynamic): the
`.cs` files under `script/`, with `scriptApi="csharp-1"` in `map.xml`. How to write one is the SDK guide's chapter "A map's
script" (`src/Sdk/README.md`); what each Lua function is in C# is [lua.md](lua.md) §5.4.

- **Compiling**: as a source mod's simulation part ([mods.md](mods.md) §7.5: the same compiler and cache) against the simulation code of the
  loaded set, the map's own mods included, when a match on the map is made. The assembly has a collectible
  context of its own, unloaded with the match and checked for leaks. A script that does not compile starts no match; the
  error names file, line and the compiler's code. Exactly one class derives from `MapScript`.
- **What a script is compiled with** is what the set's mods register (`ModContext.MapScripts`, a `MapScriptSurface`
  [implemented, 0.4.0]): the namespaces every file sees, the base classes with their triggers, the types a script may not
  declare. The engine names no base game there: core.game registers its namespaces and `MapScript` with its triggers
  (`CoreGameMod.RegisterMapScripts`), a mod may add its own base class or extension points; the surface is part of the
  build's cache key.
- **Not part of the mod set**: what is fixed before a match begins is refused with a line that sends it into a mod the map carries: systems, game commands,
  rules, component types, mod entry points (the engine's list, and what a mod adds), Harmony patches.
- **In the tick**: the map-script system's place. `OnStarted`, `OnLoaded`, `OnTick` and the interface's callbacks come where the original's
  do; triggers (`After`, `Every`, `When`, `On<TEvent>`) are methods of the class, given by name, because a save writes the name.
- **Determinism**: design principles §5.4 applies. The compiler's check warns of clocks, `Random`, threads, files, static fields, `double` trigonometry, and walks
  through a `Dictionary` or `HashSet`; it finds cheap mistakes and proves nothing.
- **State**: `[Saved]` members, the running triggers, quests and locks are in the save and in the state hash. Whether a match runs its map's script is part
  of the match setup; the script's content hash is part of the match identity, so saves, replays and joins know it. A save whose script is declined, missing or changed beyond
  its saved members says so and goes on without it; its state stays in the saves made from then on.
- **Errors**: an exception ends that callback. The log and the player's messages name file and line, once per place, and the match goes on.
- **Beside Lua**: `original` and `remake-1` (lua.md §2.3) stay for converted maps and Lua scripts. In a package with both, the C# script runs, also when
  it is declined: the Lua script never takes its place. Check map says so.
- **In a network match** the script runs on every machine, so every player must have allowed it (§6.3).
- **Trust**: a C# script is code from whoever made the map, so it runs only after the player agrees (§6.3), always:
  also a script that keeps to a restricted surface (no files, network, reflection, threads, Harmony or unsafe code)
  asks, since a check of the surface is not a promise that the code is harmless.

**In the editor**, Edit, Scripts… (greyed in the Original format): New script writes a first one that works, with the map's named points; Add file, Remove,
Edit, Open the project, Show the folder, Check. The files are edited in `<user data>/map-scripts/<map's name>/`, with a project
beside them for a C# editor's completion, in whatever program the system opens them with. Save and test play take them from
there; what another program wrote makes the map unsaved. Adding and removing files are undo steps, what is written in them is not. The folder counts
while it descends from the map's own files (a note `.saved` with the hash of the last ones saved); otherwise the dialog asks which to keep. Check, Check map and a test play compile; a test play
does not start on errors, and lists them.

### 6.3 Asking the player before a map's code runs

When a map brings code, C# map scripts or embedded mods with assemblies or source parts, a message box asks the player
before it loads (the maintainer, 2026-12-10): it names what the map brings (each mod with its title and version, the
map's scripts), says that loading runs code from the map's author, and that without it the map may not work as its
author intended. The player loads them or not.

[implemented: the overlay `engine.mapcode`, `MapConsents` in `<user data>/map-code.xml`; `MapModTests`] The question comes over
the mode that runs, before anything of the map is loaded: Load the code, Go on without it, or Cancel (the map is not entered). It
comes when code would run: the mods' in every mode of the map, the scripts' only in a match; one answer covers both. An installed
mod used in place of a copy (§6.1) is the player's own and not asked about. `--map-code=allow|without` answers it in a run nobody
watches.

- **Not loaded**: the map loads without its code (its own assets, texts and data-only mods still load), and the match runs without
  the script. What is of a declined mod is left out, as the world leaves out every type it does not know [implemented, PROVEN:
  `MapContentTests`]:
  - **objects, buildings, ships, chests and sections** are not there, and cells with a texture of the mod are not drawn. The match names them
    in its message list, the map view in its report, the editor in a message when the map opens. The editor keeps what the cells and
    the sections hold of it; doodads, resources, animals and spawn points of a missing mod are gone once the map is saved, and the message says so;
  - **a player's tribe** keeps the match from starting (`MissingTribeException`): the player is back where they came from, with a message that names
    the player, the tribe and its mod. The editor and the map view open such a map, since they have no players. [The original creates the
    player without a tribe.]
- **What the map notes** for this: `ModContent` in `map.xml` (`MapContent`), one `<Type kind="…" id="…" key="…" name="…" mod="…" count="…"/>` per
  type of a mod the map uses, written by the editor's Save. The world part stores bare ids; the note gives them their names without the mod, and says
  which doodad types store a lifetime (`lifetime="true"`), without which the file does not read past them.
- **Remembered** per content hash (every file of the mods with code, every script), as the trust of a mod received from a peer ([mods.md](mods.md) §7.4): the same map with
  the same code asks once; a changed script or mod asks again. A "without" holds while the game stays in the map (the editor
  and its test play), and the next time it asks again.
- **Embedded data-only mods** (assets, patches, presentation XML) load without asking ([assets.md](assets.md) §7.1).
- **Multiplayer**: every player's answer must be yes, since the map's code is part of the match set; a player who
  declines cannot join a match on that map, and the lobby says why. [implemented: `RoomEntry`, `RoomNeeds`; PROVEN: `MapRoomTests`]
  - **Before the room**: the join hash covers the match set, so the host loads the map's set before it opens the room, and a player before
    they join. The overlays of the rooms (`core.game.lan`, `core.game.lobby`) are let in by the gate as a mode of the map is
    (`IMapMode` with `MapUse.CodeRequired`: the question offers only Load the code and Cancel). After the switch the main menu starts again
    with the map's set under the overlay. Back in the list the player's own set is loaded.
  - **What a room needs** (`RoomNeeds`: the map's id and content hash, whether it runs code, the host's mods by id, version and hash) stands in the
    LAN's record, in the lobby's game description, in the room's description, and goes with a refused join. The list, the join
    and the room say from it what is missing: the map, another version of it, a required mod, the word for its code, a mod the host does not
    have or has in another version, another version or build of the game.
  - **The host changes the map in the room**: with the same set the room goes on, and a player who lacks something for the new map
    leaves it and is told what. With another set the room closes and opens again with its settings and password; the players are told
    to join again. The room's map list also offers the player's own maps with two start positions or more.
  - **The lobby's login survives the switch**: the connection (`TinCatLobbyClient`, the engine's own type) is handed from the closing overlay to the
    next one without its handlers (`MapGate.Handover`); what nobody takes is closed.

### 6.4 Map formats: Remake and Original

File, Set map format chooses what Save writes (the maintainer, 2026-12-10):

| Format | Files | Played by |
|---|---|---|
| Remake | `<name>.sadkmap` (above) | the remake |
| Original | `<name>.s2m`, with `<name>.bin` (the environment), `<name>.bmp` (the preview) and `<name>.lua` (the script) | the original game and the remake |

**Everything only the Remake format supports is disabled in the Original format** (the maintainer, 2026-12-10): its
menu entries, tools, fields and list entries are greyed out and say "Remake format only". That is embedded and
required mods (§6.1; a package with either opens as a Remake map whatever its `mapFormat` says, and the format window lists each mod
that goes), C# scripts (§6.2), custom textures (§4.4), the environment's additions (partial zones, water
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
  (DnG-AdK-Mapedit's output, which the original loads, is the comparison). The editor writes it encrypted as the shipped
  maps are, so saving does not wait for the answer.

The Remake format holds everything above; an original map opened in the editor keeps its format until it is changed.

**As built** [implemented, version 2 round 1; `src/Sadk.MapEditor/Format/`]:

- **The formats are a registry** (`MapFormats.Registry`, `MapFormat`) [implemented, 0.4.0]: core.mapeditor's Remake and
  Original and a mod's, each with what it holds of the remake's additions, one flag each (`Mods`, `Scripts`, `OwnContent`,
  `EnvironmentAdditions`, `Sections`, `ModEntries`; `Full` when it holds them all), whether the original loads its maps
  (`OriginalClients`) and what Save writes beside the package (`Write`: the Original format's original files,
  `OriginalFiles.Saving`). What is greyed out, what Set map format surveys and takes off, what the package keeps
  (`MapFormats.Kept`), whether the objects keep directions, and which checks run (`MapCheck.RunsIn`) are read from the flags;
  the parts flagged Remake-only are offered in a full format. File, Set map format lists the registered formats.
- **The format of a map** (`MapFormats`): `map.xml` records its id as `mapFormat="remake|original|<a mod's>"`; a format the
  original loads also says `originalClients="true"`. A package without the attribute is a converted map of the installation
  (`originalClients="true"`), which opens in the Original format; a new map, and a package of a format nobody registered, is
  in the default format (`MapFormats.Default`, the Remake format). The status bar shows it.
- **Set map format** (`FormatDialog`, `core.mapeditor.format`; without the dialog `core.mapeditor.format.set {format}`):
  setting a map to Original surveys it (`RemakeOnly`): every registry entry its cells and objects use that only a mod
  brings (textures, ground resources, deposits, doodads, animals, spawn points, ambient sounds, harbours), with its count
  and a replacement chosen from the base game's entries of its kind (a texture must get one, at first the first base
  texture of the same ground flags; an object may be removed, which it is at first); and the package's parts the
  original files lack, each saying what becomes of it (bundled mods and the map's own assets are not saved any more, the
  required mods are dropped, the environment keeps what the `.bin` holds, a script without the original's own text and a
  script profile other than `original` are noted). The replacements and the change of format are **one undo step**:
  Undo sets the format back too. An entry is the base game's when it has the original's id and an owner that is the
  engine or a built-in mod of the match set (`MapFormats.InOriginal`) [inferred: the converted installation's entries are
  core.game's; a mod's entries carry the mod's id]. [TODO] the map info's references to a mod's tribes, goods or
  sacrifices are listed and are Check map errors, but replaced by hand (its goods and sacrifices in §3.8's window).
- **The map's sections** (`MapSectionParts`): the same list says per section how much it holds and what becomes of it, and
  Set format takes it off the map in the same undo step. The objects of an object section with `RemakeOnly` (§4.2) are
  counted and taken by its own `Take`, so a section needs nothing else; what is no object of the list has an entry in
  `MapSectionParts.Registry` (its line, its count, how it is dropped): the fixed tribes are freed, the directions are taken
  off their objects, the named points stay, kept in the editor's file. A loaded mod's section with neither is listed by its id;
  its content stays in the open map
  and Save leaves it out. A section nobody reads goes too (`MapEditing.DropKeptSection`, undone with the rest).
- **A map with sections nobody reads** (their mod is not loaded, or reads only an older form) opens with a message that
  names them and their mods and says that they stay in the map unchanged; once, when the map is read from its package.
  Check map warns of each, and in the Original format of each section Save leaves out (`SectionChecks`).
- **Greyed out in the Original format**: the menu entries and icons flagged `RemakeOnly` (`MenuItem`, `EditorModeType`,
  `EditorDialogType`; an entry that opens a Remake-only dialog or mode too), and in the object list every entry a mod
  brings and the whole of a section that only the Remake format holds (`ObjectSection.RemakeOnly`); each says "Remake
  format only", and Add, Fill and Brushes place none of them (`ObjectTools.WhyNot`; taking one away still works). In version 2
  none of core.mapeditor's own menus, modes and dialogs is
  Remake-only: every one of them makes what the `.s2m` holds (drawn cliffs are the editor's sidecar and
  stay in both formats; named points are a section of a Remake map and the sidecar's in the Original format, §4.2).
- **Save in the Original format** (`OriginalFiles`) writes the package as in the Remake format (so the remake lists and
  reopens the map; without the Remake-only parts above) and, made from it, the original files into
  `<user data>/maps/original/<name>/` (File, Open user maps folder shows it), from where the map maker copies them, the
  files themselves and not their folder, into the original's own folder of user maps, `Documents\SAdK\maps\` (or its
  `data\maps\freeGameMaps`, `campaignMaps`). [PROVEN: the maintainer, 2026-12-11: a map saved so loads and plays in the
  original, its preview shown from `Documents\SAdK\maps\`. [known] The original looks for a preview at
  `[data]\maps\freeGameMaps\<name>.bmp`, then `Documents\SAdK\maps\<name>.bmp`, then
  `Documents\SAdK\mp_saves\<name>.mps.bmp` (`ResourcePath::ctor` S 004bdc60, kind 3, the map list scanning each folder
  flat, `MapSelect_FillMapList` S 00614ec0). From the game's `freeGameMaps` the maintainer saw no preview; the file is the
  shipped previews' form to the byte, so the cause lies outside it, [TODO] not found.] The files: `<name>.s2m` (the package's
  world part, encrypted as the
  shipped maps are), `<name>.bin` (the package's `world/environment.xml` written back, `EnvDataBin`, the inverse of
  `MapEnvData::LoadBin` S 006aea80; every shipped `.bin` written again gives its bytes back), `<name>.bmp` (Save's
  preview in the shipped previews' form: 128 × 128, 32 bits, bottom-up, 72 dpi, 65,592 bytes, `BmpWriter`), `<name>.lua`
  and `<name>_*.lua` (the script and its cutscene paths: the original's own text, `.lua.orig`, where the package keeps
  it). A file of these kinds that a later save does not write is deleted. A saved map's original files convert back
  through the converter's map job to the same world part and environment (`FormatTests`).
- **Check map's original rules** (`OriginalChecks`, run in the Original format only, `MapCheck.Format`): a name with a
  dot (the environment is asked for by the name cut at its last dot, S 00685580); no valid UUID, or another map's;
  missing starting goods or sacrifices of a tribe (errors here; the Remake format's check warns); the id counter not
  above every object's id; cells whose building, mining or ship ground differs from their texture; property ids the base
  game does not have or only a mod brings (map-format.md §7 X16); earlier original files without their preview; several
  start positions without the `MP_` name (the original's multiplayer lobby offers only `MP_` maps, S 00459f40); an
  environment of its own (found only below `data`); DnG-AdK-Mapedit's limits as data (`mapeditor/original.xml`: the
  name's length, 20; more salt than gold). Every shipped free-game map passes without an error.
- **The kinds of a map's content** [implemented: `MapContentKinds`, `MapContentKind`]: the survey, its replacement, a map's mod
  uses, Check map's property ids, the status bar's Objects field, Resize (what it carries and what its edge cuts off) and the
  DnG import (§6.5) go over one registry of kinds instead of each its own list: core.mapeditor's textures, ground resources,
  deposits, doodads, animals, spawn points, ambient sounds and harbours, and a mod's (its registry kind and the entity kind its
  objects are found under; what a replacement puts down, what the map file holds, how Resize and the import place one through
  a `MapPlacer`). Resize and the import share the placement: Resize placed freely puts an object where it lay, stretched where
  the tools' rules allow it; the import where no object of the kind stands yet.

### 6.5 Importing DnG maps

*The Settlers II: 10th Anniversary* (DnG, *Die Siedler II: Die nächste Generation*) runs on the same engine and ships a
full map editor; the community makes AdK maps in it and converts them with DnG-AdK-Mapedit. File, Import DnG map does
that conversion in the editor: the map becomes a new map (unsaved, named after the file, its undo history starting
there), and a report says what was converted, swapped and left out. Built from three descriptions and confirmed by DnG's map
pack (the maintainer's sample folder, 2026-12-13): all of its 200 maps are in DnG's container, of map info 7 (192) or 8 (8) and
logic 7, read to their end, use no id AdK lacks, convert, save in both formats and start a match; the reports leave out doodads on
a taken place (30 maps), ground resources on ground that holds none (22) and triggers (12), and one map (`sig5`) has stones on a
start position, which Check map names.

- **The sources** (none of their code taken): the S2-modders' decrypter `S2-10th-Anniversary-decrypter` (MIT) for the
  container; the S2-modders' `s2-map-format` (no licence: read as a description only) for the sections and their
  versions; DnG-AdK-Mapedit (public domain) for what a conversion does; its review's list of defects ported none.
- **The container** is AdK's (LZSS, the same scrambling, the key's CRC, the size and the plaintext's CRC: asset-formats.md
  §1) under the tag `rc00` and a base key of its own, the bytes of the UUID `c95946ca-d9f0-4f0a-a100-aab8cbe8db6b` in the
  decrypter's order; `.s2m` and `.sav` keep the base key, as AdK's `.s2m` and `.aav` do (`FileCrypt_DeriveFileKey`
  S 006eeac0). AdK's base key is the bytes of a UUID in the same order (`bd8cc2bd-3067-4bf8-b49b-1bf9f6822ef4`), the
  evidence that the derivation is the same [inferred]. A map decrypted beforehand (the decrypter's output) is read too.
- **The layout** is that of AdK's prototype maps (map-format.md §9): no `Game File Map` tag, then the logic system's
  sections, ending after `Logic Ambients` with no `Navy System` and no `Logic SpawnSystem`, then zeros. Every section is one
  AdK's loader reads at DnG's version, so the reader is AdK's (`S2mReader`) with its version branches:

  | Section | DnG's version | AdK's loader | |
  |---|---|---|---|
  | `MapInfo` | 9 (7 and 8 too) | `NLogic::MapInfo::Load` S 0052bd40 | every gate from version 0; no chests, starting goods or sacrifices before 10; then the loader's upgrades (below) |
  | `LogicSystem` | 7 | `NLogic::System::Load` S 00527d60 | with a `TriggerSystem` and its `TriggerObject` records (map-format.md §9.2) |
  | `MapSystem` … `Map Continents` | 0, `ElevationMap` 1, `Map Exploration` 1, `Map Continent` 3 | `NMap::System::Load` S 00672030, `Continent::Load` S 00677450 | as AdK's |
  | `resources` | 4: `deposit` 1, `Resources Animal` 2, the respawn's 32 bytes | `NResources::System::Load` S 00540fd0 | as AdK's |
  | `DoodadsSystem` | 0, `DoodadsObject` 1 | `NDoodads::System::Load` S 00544ef0 | a lifetime for the geologist's signs, which AdK's `doodads.lua` gives one too |
  | `Logic Ambients` | 0 | `NLogic::Ambients::Load` S 00536fd0 | as AdK's |

  [original-bug] S 00527d60: AdK's loader reads a version-7 `TriggerSystem` as its tag, a bool and a count, without the
  records, so a map with a trigger would fall out of step; the reader reads the records (`S2mMap.Triggers`). Map type 1 is
  AdK's saved game, but eight of DnG's pack's maps (the scripted portal maps) are of type 1 in the map's layout: a file is a map
  when it reads to its end in this layout, whatever its type; a file of type 1 that does not is refused as a saved game.
- **The ids are AdK's** [known for the descriptions' ids, measured 2026-12-13 against `data/game/scripts/properties/*.lua`;
  confirmed by DnG's map pack, none of whose 200 maps names another]: every pattern (73),
  deposit (30), animal (3), doodad (112) and ambient sound (13) `s2-map-format` names, and every entry of DnG-AdK-Mapedit's
  lists, is created by AdK's property scripts under the same id; of 36 goods, 32 (tools, beer, shields and the donkey,
  which lie on no map, are missing); every AdK pattern has its entry in `settings/terrain_static_data.xml` (35 of them
  over another pattern's texture or as an alias) and every doodad its entry in `settings/map_objects.xml`, so a DnG map
  draws in AdK without a swap. The ids are designer ids (map-format.md §2.4), so the import maps by id; an id the
  registry lacks (a later DnG map's, or a mod's) is left out and counted, a texture becomes the first ground a new map
  offers (`NewMaps.Grounds`) and is counted.
- **The one texture that differs**: DnG's pavement (`decade01`) is a building spot, and DnG maps use it as one; in AdK the
  pattern of that id is the ship ground of a harbour's anchorage (`pattern_pavement`, `z_pavement_00`, "SHIP", `setShip`;
  DnG-AdK-Mapedit's ship pattern). The import makes it sand stones (`pattern_sand1`, `badeb00e`, "sand stones",
  `z_sand_01`, `setEarth`: a building spot, "intended: shall be buildings on it" in the original's `patterns.lua`), so
  the map's building spots stay (the maintainer's tester, 2026-12-13), and says how many cells it swapped. The swap is
  data (`mapeditor/import/dng.xml`, `DngImportRules`, which a mod's file of that path changes).
- **The cells' flags** are derived from AdK's textures (§3.6), never taken from the file: the map is built as File, New
  builds one, its textures set, then the pattern bits (S 00673050), water, shore, cliffs and construction flags
  (S 00672f30), the objects' bits by their constructors, the continents last. The save's passes change none of them.
- **The objects** go down through set-up mode where DnG has them, without the editor tools' tests (as Resize map carries
  a map, §3.5): deposits, animals, ambient sounds, then the doodads, then the start positions; one whose place is outside
  the map or taken is counted. A ground resource stays where AdK's ground holds its good (`CanHoldResourceAtCell`
  S 00674210, without its shore test for fish, as Resize map), the rest is counted.
- **The map info**: the start positions, the slots' kinds, colours, teams and computer levels, the win condition (DnG's
  mission targets 1 to 3 are AdK's; 4, the portal, becomes none), the water preset and the names, as AdK's loader reads
  DnG's version; every slot's tribe is left free (DnG's nations are not AdK's tribes; the report lists them); a new UUID;
  then the loader's upgrades (`MapInfoUpgrades`): the tribes' starting goods and sacrifices
  (`ResetInitialGoodsFromTribes` S 0052b550, `ResetSacrificesFromTribes` S 0052bb40) and
  `NormalizeInitialGoodsForTribes` S 0052a670 (with `GoodIdList_FindGoodByMiningGood` S 00552d20,
  `GoodAmountList_AddAmount` S 00552aa0, `GoodAmountList_RemoveAmount` S 005525b0), then the editor's starting goods
  (`mapeditor/newmap.xml`), as File, New.
- **Left out**: DnG's triggers (AdK has no trigger system; map scripts do their work), counted with their names.
- **The swap presets** (§3.6): DnG has nothing AdK lacks, so the import's presets (`mapeditor/presets/swap/dng.xml`) are
  for what AdK has and DnG lacks, the ground resources salt and gemstones, as DnG-AdK-Mapedit's resource swaps offer them
  (gold to gemstones, granite to salt); the report offers them as links that open Swap objects with the preset
  (`DngImportRules.Offers`).
- **The rest** is set in the editor as for any map, as DnG-AdK-Mapedit's tabs do: harbours and ship routes, the
  environment, chests, the players' tribes, the starting goods and sacrifices.

**As built** [implemented, version 3 round 3; `src/Sadk.Formats/Container/ContainerGame.cs`,
`src/Sadk.Formats/Map/DngMap.cs`, `src/Sadk.MapEditor/Import/`]: `ContainerGame` (`Adk`, `Dng`) and
`SadkContainer.GameOf`/`Encrypt`/`Decrypt` with a game (AdK's path unchanged to the byte); `DngMapReader`;
`Core.MapEditor.Import.DngImport` (`Read`, `Convert`, `HoldsResource`), `DngImportReport`, `DngImportRules`,
`MapInfoUpgrades`; File, Import DnG map (a file dialog) and `core.mapeditor.import {id=core.mapeditor.dng, file?, format?}`; the
importers are a registry (`MapImporters.Registry`, `MapImporter`: an id, a name, the file dialog's filters and texts, and what
makes a new map of a file with its report and the swap presets it offers; the DnG import, `DngImport.Run`, is core.mapeditor's
entry, a mod's comes with a menu entry of its own); the report in a
window and the log. Tests: `Formats/DngContainerTests` (round trip, the tag, AdK's path), `MapEditor/DngImportTests` over
shipped maps written in DnG's layout (`DngTestMaps`: read to the end in map info versions 7 to 9, plain and in the
container; converted with the pavement swapped, unknown ids and the trigger counted, the flags consistent; Check map, both
formats, a match), and `MapEditor/DngImportSampleTests` over `~/sadk_dng_maps/*.s2m` (or `SADK_DNG_MAPS`; Heavy), which
passes without maps while none are there and lists Check map's errors as the maps' own.

The map pack confirms the container's tag and key, the layout and its versions, the trigger record and the zeros after the
last section. [TODO] the map info's fields at versions 7 and 8 beyond reading to the end (whether `+0x1cc` is the water preset
there, what DnG-AdK-Mapedit's "water type" is) and the slots' colour palette: they read, but no picture has been compared.

## 7. What the editor needs from the engine

- the remake's own map format (§6) and its writer: today only the `.s2m` reader and the package job exist;
- editing outside a match: the world built from a map without a running tick (the original's batch editing), the
  rules of placement and validity callable for a cell;
- the map view as a mode of its own, with the editor's overlay and picking [implemented: `core.mapeditor.open`];
- the source compiler for map scripts (exists for source mods), and the map package's mods joining and leaving the mod
  set (assets.md §7.1: to do).

## 8. Open

- **Test play** (in version 1, which the maintainer tests, 2026-12-10): the map started as a free game from the editor
  without saving it, and back into the editor where it was left. [implemented] The form: File, Test play, or F5; the map
  is written as Save would write it into a package in memory (no preview, nothing on disk) and started at once without the
  free game's setup: player 1 is the local human, the other start positions computer players, each with the map's tribe
  for the slot or else the tribes dealt in the order of their ids; the match's way back returns to the editor with the
  session, its undo history, the mode, the overlays and the camera as they were. **Test play with setup** (File, or Shift + F5;
  the maintainer's tester, 2026-12-13) [implemented: `EditorView.TestPlayWithSetup`]: the map written the same way, then the
  free game's own setup over the editor on that map (`core.game.freegame {map, back, start}`: the players, human or computer and
  their difficulty, tribes, teams, colours and start positions, the start resources, the win condition, the fog, fixed tribes
  locked as the map says); its Start puts the session aside and starts the match with the setup's choices
  (`core.mapeditor.testplay.start`, which the free game emits in place of `core.game.match` with the same parameters), and its
  Leave goes back into the editor as it was. F5 stays the quick start.

- The original's copy and paste presets as data: `copypaste.lua` / `copypaste.dat` as kept copies of the Copy mode (§4.3)
  [implemented: read by running them against a recording `editor` table; the installation ships no `copypaste.dat`]. Its
  scatter presets (`scatter.lua`) are not offered (§4.2).

## 9. Versions

The maintainer's split (2026-12-10):

| Version | Holds |
|---|---|
| 1 | open a map, edit it, save it, test play: the object list and brushes, the modes of §4.3 (Add, Remove, Heights, Cliff mode, Brushes, Copy, Fill, Select, Start positions, Rotate, Harbours, Routes), undo (§5), the File menu with Render map, Check map, Statistics, the status bar, the minimap, the View menu's overlays (the map viewer's layers; `tools.mapviewer` is retired), Move to, Game speed (presentation only), test play; saved as §6 says for version 1 |
| 2 | the Edit menu's dialogs (Environment, Mirror, Resize, Swap objects, the Logical editor), saving in the Original format (§6.4), the Generate menu |
| 3 | the sectioned map format (§6) with buildings, ships and chests in a map (§4.2), embedded and required mods with the player's consent (§6.1, §6.3), C# map scripts (§6.2), DnG import (§6.5), custom textures (§4.4), importing one's own ambient sounds (§4.2), the environment's remake extras, a handbook (§3, Help), the game's look |

Version 1 is built [implemented, 2026-12-11; play-tested by the maintainer, 2026-12-11]: the editor as the built-in mod
`core.mapeditor` (`src/Sadk.MapEditor`, data in `src/Base/core.mapeditor`), opened from the main menu's Extras panel
(`core.mapeditor.open {map?, mode?, back?, overlay?, x?, z?, yaw?, pitch?, distance?}`); set-up mode, the grid-bit passes
and undo (§1, §5); the screen from data with the keyboard kept for the editor (§2); the game's ambient sounds (no music)
(§1); all twelve modes of §4.3 and the object and brush lists of §4.2; File, View, Tools, Move to and Help of §3; test
play (§8). What each part leaves open is tagged [TODO] where it is described.

Version 2 is built [implemented, 2026-12-11]: the base the Edit and Generate dialogs share (§3, `Core.MapEditor.Dialogs`:
Where, Collect, Apply as one undo step, presets); File, Set map format and saving in the Original format with Check map's
original rules (§6.4); Swap objects (§3.6), the logical editor and its pre-made presets (§3.7); the Generate menu: Apply
heightmap (§3.2), Settings and Generate map with the original's noise terrain generator and Infomap as generators of an open
registry; Environment with the zones' partial values, blend curve and probe, and Water shader (§3.3); the Mirror mode (§3.4);
Resize map with undo across the size change (§3.5, §5); Sacrifices and starting goods (§3.8). The history keeps the world's edits
and the other steps (the
environment, a resize) in one order; a step made inside a world edit joins it (`EditHistory`, `IHistoryStep`). What each part
leaves open is tagged [TODO] where it is described.

Version 3 comes in rounds. The first is built [implemented, 2026-12-12]: the map format's sections (§6, `World.ExportSections`,
`IMapSectionSource`), kept unchanged when nobody present reads them; Buildings, Ships and Chests in the object list, through every
tool and into the match (§4.2, §6); fixed tribes, shown and locked in the match setup (§6); named points a match, a mod and a script
find (§4.2); a direction for deposits, doodads, animals and caves (§3.7); Set map format and Check map over all of it (§6.4); a
mod's own layer, whole, as an example (`tests/TestMods/BeaconMod`). The second is built [implemented, 2026-12-13]: mods a map
carries or requires, chosen in the editor and loaded for the map alone (§6.1); the question before a map's code runs, and the map
without it (§6.3); the free game, saves, replays, the command line and rooms on such maps (§6.1, §6.3); C# map scripts, written from the
editor (§6.2). The third brings content of one's own: ground textures made from a picture with generated or given normal and depth
maps and ambient sounds from a file, kept as a data-only mod the package carries (§4.4, §4.2), and the environment's extras: water
colour, weather with its spells, the time of day and the sky's values, per map and per zone, with DnG-AdK-Mapedit's presets (§3.3)
and File, Import DnG map (§6.5: DnG's container and layout read, the map converted with its flags from AdK's textures, the
harbour pavement swapped, a report) [implemented, 2026-12-13; confirmed by DnG's map pack of 200 maps]. The game's look (§2) and the objects' pictures drawn by
the game's renderer (§4.2) [implemented, 2026-12-13]. The handbook (§3, Help), in English and German with its pictures taken by
`tools/handbook-shots.sh` [implemented, 2026-12-13].

Ground looks of the map's own (§4.5) are built [implemented, 2026-12-19]: Edit, Ground looks, a look started from a look of the
game, written in the dialog and tried on the ground while it is typed, kept in the content mod; the looks of mods and maps named,
their numbers given at the load (renderer.md §10.6).

The tester's list of 2026-12-16 (sadk-remake issue 2) is built [implemented, 2026-12-16]: a user's brush named by its name, the
brush list in groups with a biome and a search, the tester's 68 brushes shipped with core.mapeditor (§4.2); deposits and animals
kept off blocking textures, cliffs and the water, doodads anywhere (§4.2); Check map's object checks with a Fix for the ticked
problems (§3); the original's five scatter presets no longer offered as brushes (§4.2).
