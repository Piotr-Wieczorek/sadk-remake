# The Map Editor Handbook

This handbook explains the map editor of the remake of *The Settlers: Rise of Cultures*: every menu, mode, tool and option, and how to
use them to make a map that plays well. Read it beside the editor; the pictures show the editor as it looks in the game.

[TOC]

## Getting started

### What the editor does

The map editor makes and changes maps for the free game, for multiplayer and for campaigns. It shows the map the way the game draws it, and
every change you make goes through the same rules as in the game: a building, a tree or a ground resource can only be put where the game
would allow it, so a map the editor accepts is a map the game can play. Time stands still while you edit: nothing grows, nobody walks.
Every change can be undone.

You reach the editor from the main menu: **Extras**, then **MAP EDITOR**. **File, Exit editor** brings you back.

### The screen

![The editor: the menus and the icon bar on top, the object list on the left, the minimap in the corner, the status bar at the bottom](pictures/screen.jpg)

| Part | What it is |
|---|---|
| Menu bar | File, Generate, Edit, View, Tools, Move to and Help (described below) |
| Icon bar | Round buttons for the file actions, the editing modes and three dialogs. The icon of the active mode is ringed in green. Hover an icon for its name and key. |
| Object list and brush list | The two tabs on the left: **Objects** lists everything you can place, **Brushes** lists the brushes. Drag the right edge of the panel to make it wider. |
| Tool panel | Bottom right: the options of the active mode (radius, strength, the player a building belongs to, ...) and the mouse buttons it uses. |
| Minimap | The top right corner: the whole map from above. Click or drag on it to move the view. |
| Status bar | The bottom line: what lies under the cursor, the active tool, the map and messages. Right-click it to choose which fields it shows; drag a field onto another to change the order. |
| Map view | The rest: the map, with the editor's overlays drawn on it. |

### Moving around

The camera moves, turns, tilts and zooms freely:

* Hold the **middle mouse button** and drag to move the view over the map.
* Hold **Shift** and the middle button and drag to turn and tilt the view.
* The **mouse wheel** zooms. **Ctrl** + wheel does not zoom: it changes the radius of the active tool.
* The camera keys of the game (arrow keys, W A S D and the others bound in the game's settings) work too, as far as a mode does not use the key for itself.
* **Move to** (menu) jumps to the map's centre, to a player's start position or to a named point.

The full list of keys is under **Help, Keys and mouse buttons**, and at the end of this handbook.

### Two looks

By default the editor wears the look of the game: brass frames, round buttons, the game's fonts. **View, Look, Plain** switches to
Godot's plain controls, which are smaller and plainer; **The game's look** brings the first back. The choice is kept.

![The plain look](pictures/look-plain.jpg)

### The object list

The **Objects** tab on the left holds everything you can place, in sections:

| Section | Holds |
|---|---|
| Deposits | trees, stones and other things settlers harvest |
| Resources | the ground resources (ore, coal, gold, salt, gems, water, fish), each with a swatch of the colour the Resources overlay uses |
| Textures | the ground textures, after each name the icons of what they allow: a house for buildings, a pickaxe for mines, an anchor for ship ground |
| Doodads | decoration that does not block |
| Blocking doodads | decoration that blocks its cell |
| Caves | animal caves: where animals spawn |
| Animals | single animals |
| Ambient sounds | sounds that play where you put them. A click on one plays it. |
| Buildings, Ships, Chests | buildings of the chosen player's tribe, ships and chests of goods (these are held by the Remake format only) |
| Spawn points, Named points | places that a map script uses by name |

Every entry has a picture of the object on its left: a texture as a piece of ground, the others drawn once by the game's own renderer.
Hover an entry to see the picture large, with its full name. The **Biome** drop-down narrows the list to what belongs to a landscape
(meadow, highland, desert, snow, lava); **All biomes** shows everything. The search field above the list finds an entry by name in
every section. A section opens and closes with a click on its arrow.

Click an entry to choose it; the modes Add, Fill and Brushes then place it. The panel is as wide as you make it: drag its right edge.
The width is kept. Some entries are marked obsolete and are not offered: the geologist's water sign, for example, marks nothing in a match.
A map that already has one keeps it, and the tools still pick and remove it.

## A first map, step by step

This chapter goes through making a map. Each step names the menu, mode or dialog that does it; their details follow in the chapters after.

### 1. Make a new map

**File, New** (the white sheet icon) asks for a name, the width and height in cells, the ground texture and the ground's height. Make the
map a size that suits the players: 115 x 115 cells is a small two-player map, the big maps are 512 or more.

![The New map dialog](pictures/new-map.jpg)

Instead of a flat map you can **generate** one: **Generate, Generate map** makes hills from noise or from two pictures (see Generate below),
and **Generate, Apply heightmap** takes the heights from a grey picture.
To start from a map that exists, use **File, Open**: the maps of the game and your own are listed.

### 2. Shape the land

Choose **Heights** (key H) and raise the ground with the left button, lower it with the right; hold Space to smooth.
Water is wherever the ground lies below the water level: lower the ground to make a sea and raise it to make an island.
Hold Ctrl and turn the wheel to change the radius, and set the strength in the tool panel.

![The Heights mode](pictures/mode-heights.jpg)

**Cliff mode** (key K) draws cliffs: ledges that nothing crosses, with a rock face drawn along them. **Coast as a cliff** turns a shore into a cliff.
Cliffs you draw are carried along by Copy, Rotate and Mirror.

![The Cliff mode](pictures/mode-cliffs.jpg)

### 3. Paint the ground and place objects

Open the **Textures** section of the object list, choose a texture and **Fill** (key F) the land with it; the fill stops at the coast, at cliffs and
at the edge of a selection. The ground a texture lets you build on is what makes building spots, so choose with care and look at the View, Building spots overlay
(see Overlays).

![The Fill mode](pictures/mode-fill.jpg)

Then place trees, stones, ground resources and animals: choose an entry and click with **Add** (key A), hold the button to place along the way.
With **Brushes** (key B) you paint many objects at once: a brush is a recipe, for example "forest" or "gold ore on rock".

![The Add mode](pictures/mode-add.jpg)

**Remove** (key R) takes objects away inside the radius; **Select** (key M) selects a rectangle of cells for later tools, for the editing dialogs
and for Copy.

### 4. Paint with brushes

Choose the **Brushes** tab, choose a brush and the Brushes mode; the left button paints, the right button takes away what the brush paints,
and the tool's radius and probability say how much. A brush has categories (trees, stones, ground resources, ...); each category has a
strength, the share of places inside the circle that get one of its entries, and each entry has a weight against the other entries of its category.

The brush list comes in groups, each sorted by name: first the brushes the game brings (animals, forests and trees, ground, meadows and
plants, rocks and stones, water and coast), then the mods' brushes and your own. The **biome** at the top shows
only the brushes of that landscape, the same biome as in the Objects tab, and the search field finds a brush by its name or group.

![The Brushes mode](pictures/mode-brushes.jpg)

The **brush editor** (**Edit, Brush editor**, Ctrl + B, or the **Brush editor...** button of the tool panel) changes brushes and makes new ones. Left: the brush list; **New** makes a brush,
**Duplicate** copies one, **Delete** deletes your own. Your brush is named after its name: rename "New brush" to "Mushrooms" and its file
in your user folder becomes `user.mushrooms.xml`. Middle: its name, its **group** (choose one from the menu beside it or type a new one;
empty puts it among your brushes), and what the chosen brush paints, with a strength per category
and a weight per entry (a slider and a number, and the entry's share of its category). Right: the objects tree; drag an entry onto the brush,
double-click it, or press **Add to the brush**. The changes hold at once and are saved a moment later in your user folder. A brush of
the game or of a mod is not changed: your first change makes your own copy under its name, and **Reset** brings theirs back.

![The brush editor](pictures/brush-editor.jpg)

### 5. Place the start positions

In the **Start positions** mode (key S) a left click places the start position of the next player (it is where that player's headquarters will stand), and
a click on one chooses it; the right button removes one. In the tool panel set per start position: the player number and colour, **who plays from here**
(closed, computer, human), the **AI difficulty** and the **tribe**. A free game lets the player choose again, a campaign map uses the settings. The
tribe has to be set before you place buildings of that player.

![The Start positions mode](pictures/mode-starts.jpg)

A start position on water or on a blocked cell is refused. Give every start position room to build around: look at **View, Building spots**.

### 6. Harbours and ship routes

Ships sail on routes between harbours. Place the harbours first, with the **Harbours** mode (key P): a click places a harbour by its flag, the right button
removes it with its routes. **Facing** sets which way the harbour looks out to sea (towards the closest deep water, if you leave it on automatic). The cursor says why a harbour
can not stand there.

![The Harbours mode](pictures/mode-harbours.jpg)

Then connect them with the **Routes** mode (key T): click a blue buoy spot of a harbour, then one of another harbour; the route finds its way through the water.
Click a buoy to choose a route and drag its line to shape it; the right button on a buoy removes the route. The shortcut **Connect all harbours**
makes a route between every two harbours at the same water that no route joins yet, nearest first, in one step you can undo.
**Recompute all paths** lays every route again between its buoys, all together as the DnG map converter does: no two routes share a cell,
bends cost, empty buoy spots do not push routes away, and blocking doodads and spawn points in the water count as land. If one route finds no way, nothing changes.
A harbour no route reaches is reported by **Tools, Check map**.

![The Routes mode](pictures/mode-routes.jpg)

### 7. Make the map fair

A multiplayer map is fair when every player starts with the same. Build the land for **one** player and let the editor copy it:
**Edit, Mirror map** (key I) chooses the **Mirror** mode. Pick a symmetry (left and right, top and bottom, a half turn, four quarters, the tilted
lines), click a blue part of the picture to switch its copy on or off, and click the white part (or press Enter) to apply: the land, the objects,
the start positions, the harbours and ship routes and the environment zones are copied. The right button makes another part the original.
**Smooth the seam** evens the heights along the border between the original and its copies. See the chapter on Mirror and Rotate.

![The Mirror mode](pictures/mode-mirror.jpg)

### 8. Environment, weather and water

**Edit, Environment** sets the sky, the light, the fog and the colours of the map, makes zones that change them in one region, and adds water colour, weather and a
time of day. **Edit, Water shader** chooses the look of the water. See the chapter on the Environment.

![The Environment dialog](pictures/environment.jpg)

### 9. Check, try out, save

**Tools, Check map** lists what is wrong (no start positions, a harbour no ship reaches, a start position on water, ...); a click on a line shows the
place. **File, Test play** (F5) starts the map as a free game at once, without saving it, and **File, Test play with setup** (Shift + F5) first
shows the free game's setup, where you choose the players, their tribes, colours and teams, the start resources and the win condition. When the
match is left you are back in the editor where you were. **File, Save** (Ctrl + S) writes the map into your user folder.

![Test play with setup](pictures/test-play-setup.jpg)

## The menus

### File

| Entry | What it does |
|---|---|
| New | A new, empty map: name, size, ground texture and height. |
| Open | A map of the game or of your own. Asks first about unsaved changes. |
| Open user maps folder | Opens the folder your maps are saved in, to copy maps in and out. |
| Import DnG map | Converts a map made in the editor of *The Settlers II: 10th Anniversary* into a new map (see Importing). |
| Set map format | **Remake** or **Original**: which files Save writes (see Saving). |
| Save, Save as | Writes the map (Ctrl + S, Ctrl + Shift + S). |
| Render map | A picture of the whole map from above, at a size you choose; the overlays on screen can be drawn in it. |
| Test play | The map as a free game, at once (F5). |
| Test play with setup | The free game's setup first (Shift + F5). |
| the four maps opened last | A shortcut to each. |
| Exit editor | Back to the main menu; asks first about unsaved changes. |

### Generate

| Entry | What it does |
|---|---|
| Settings | Choose the generator and set its parameters; presets keep your settings. |
| Generate map | Makes a map from the settings: on the open map (inside **Where**, a single undo step) or as a new map of a size you choose. |
| Apply heightmap | The ground's heights from a grey picture: black is the lowest height, white the highest. A picture the size of the map's vertices is used pixel by pixel, another size is resampled. |

![Generate: the settings](pictures/generate-settings.jpg)

The editor has two generators. **Noise terrain** makes heights from Perlin noise (or changes the heights with fault lines, FBM noise or multifractal
noise). **Infomap** takes the heights from the blue channel of a picture and the ground and objects from a second picture of colours: red, yellow and magenta
are rock with coal, gold and iron ore, blue is stones, green is trees and white is start positions. A mod can add more generators.

![Generate map](pictures/generate-map.jpg)

![Apply heightmap](pictures/heightmap.jpg)

### Edit

| Entry | What it does |
|---|---|
| Undo, Redo | Ctrl + Z and Ctrl + Y: every change can be undone, a stroke at a time. |
| Delete selected objects | Takes away the objects on the selected cells (Delete). |
| Environment | Sky, light, colours, fog, zones, water colour, weather, time of day. |
| Brush editor | The brushes (Ctrl + B). |
| Mirror map | The Mirror mode. |
| Resize map | A new size for the map. |
| Water shader | The look of the water. |
| Sacrifices and starting goods | What each tribe's temples offer and what its headquarters starts with. |
| Mods of this map, Scripts | Mods and C# scripts that come with the map (see the chapter on them). |
| Swap objects | One texture or object kind replaced by another over the whole map. |
| Logical editor | Rules that find cells and change them. |
| Use pre-made logical editor preset | Runs a saved rule at once. |

The dialogs of the Edit and Generate menus have some things in common: **Preset** keeps the dialog's settings under a name; **Where** says whether
the dialog works on the whole map or on the selection; **Collect** shows on the map the places **Apply** would change, before you apply; and each **Apply** is one
step you can undo.

### View

| Entry | What it shows |
|---|---|
| Toolbar | Where the icon bar stands: horizontal, off, upright in front of or behind the object list. |
| Look | The game's look or the plain look. |
| Status bar, Object list, Minimap | Show or hide these parts of the screen. |
| Overlays | Start positions, Ambient sounds, Blocked heights, Resources, Building spots, Logical grid, Detailed grid, Animals, Ghost object, Fog, Overlays through the hills. See the chapter on overlays. |
| Deposits, Doodads, Blocking doodads, Caves | These objects themselves: switch one kind off to see the ground under it. The tools still reach a hidden object. |
| Map data | A window with the layers of what the map stores and the data of the cell under the cursor. |

The overlays you switch on, the regions you show and the options of every mode are kept between sessions.

![The icon bar upright in front of the object list](pictures/toolbar-upright.jpg)

### Tools

| Entry | What it does |
|---|---|
| Check map | The problems of the map (see Check map). |
| Game speed | The speed of the game's clock for test play: 0.1 to 10 times. |
| Mesh settings | The grid the tools work on, the logical grid of the cells or the detailed grid of the vertices. Not available yet: the entry is greyed out. |
| Hardware cursor | Switch between the system's mouse cursor and the game's. |
| Statistics | The map in numbers: land and water, ground resources, deposits, doodads, animals, textures, building spots, heights with a chart. |

![Statistics](pictures/statistics.jpg)

### Move to

**Centre of map**, **Player 1**, **Player 2**, ... (one entry per start position) and the **named points** by name: the view goes there.

### Help

**Handbook** (F1) opens this handbook in your browser, in the language of the game. **Keys and mouse buttons** shows the keys that are bound.

![The window of keys and mouse buttons](pictures/keys.jpg)

## The modes

Each mode has a key (shown on its icon's tooltip), and the tool panel shows its options and the buttons of the mouse. The left button always uses the mode's tool;
the right button does the opposite or a second action. **Ctrl + wheel** changes the radius.

### Add (A)

Places the chosen entry of the object list. **Left**: place; **Shift + left**: take over what lies there (the entry is chosen, a ground resource keeps its amount);
**right**: remove the chosen kind; **Shift + wheel**: turn the object under the cursor (deposits, doodads, caves and animals have a direction of their own).
Options: the radius, the amount of a ground resource, the probability, and **Allow replacements** (the new object may take the place of one that is there).
Trees, stones and animals do not go on a blocking texture, a cliff or into the water, and a tree not where it would stand in the sea at the coast;
doodads go anywhere, the water included.
Buildings, ships and chests belong to the player chosen in the list; the cursor shows the cells a building takes, red where it may not stand, and the status bar says why.

### Remove (R)

Removes the objects inside the radius (hold the button to remove along the way).

![The Remove mode](pictures/mode-remove.jpg)

### Heights (H)

**Left** raises, **right** lowers, **Space** smooths while held, **Shift** or **Ctrl** make it faster. Radius and strength in the tool panel.
Beside a drawn cliff, smoothing only evens out each side on its own, so the cliff keeps its step.

### Cliffs (K)

**Add cliff** draws a cliff along the stroke, **Remove cliff** takes it away; the left button uses the chosen tool, the right button the other.
**Coast as a cliff** makes the shore a cliff. **Cliffs stop the tools** makes the other tools stop at a cliff.
**Eraser radius** is how far **Remove cliff** reaches; at 0 (as it starts) it takes only the one edge nearest to the cursor. It is the Cliff mode's own and does not change the radius of the other tools.

### Brushes (B)

Paints the chosen brush. **Left**: paint; **right**: take away what the brush paints. A brush paints either *spread over the circle* (the remake's way) or with *the original's scatter*
(an object's number is the chance it is left out and the distance says how far apart objects stand). See the brush editor above.

### Copy (C)

Copies a piece of the map. The first left click copies what lies under the hexagon (the radius); the next left clicks put the copy down; the right button drops it.

![The Copy mode](pictures/mode-copy.jpg)

The tool panel says **what is copied**: open a layer (textures, deposits, animals, doodads, blocking doodads, resources, ambient sounds, caves, the **drawn cliffs**) to choose its kinds one by one.
The panel also offers **Replace what is there**, flipping in x or y, and **Height** (off, copy, add, subtract the height). **Buildings and ships for** says whose they become:
their own player or that of the nearest start position. A copy can be kept under a name, and the original editor's paste presets are there too.

### Fill (F)

Fills the connected cells with the chosen entry: a ground texture, ground resources, trees. It stops at the coast, at cliffs and at the selection's edge.
**Check texture** lets the fill stay inside the texture it started on.

### Select (M)

Drag a rectangle to select cells; **Shift** adds, **Ctrl** takes away, **Alt + click** selects the cells with the same texture; **Esc** clears. A selection limits Fill and the
dialogs' **Where**, and **Delete** removes the objects on it.

![The Select mode](pictures/mode-select.jpg)

### Start positions (S), Harbours (P), Routes (T)

See the first map above. A harbour's **Facing** turns it towards the sea; routes are drawn from buoy to buoy.

### Rotate (O) and Mirror (I)

Both make copies of a part of the map for more players, and both carry the drawn cliffs.

**Rotate** turns a part: click to set the centre, turn the white triangle with the mouse and click to hold it, click blue triangles to switch their copies
on or off, then click the white triangle or press Enter to copy it onto the blue ones. The **Players** choice (six or three) says how many
triangles the map has, and *Copies turned by* names the turns.

![The Rotate mode](pictures/mode-rotate.jpg)

**Mirror** has two ways of working, chosen under **What to do**:

* **Make the map fair** copies one part onto the others. Choose a **symmetry** from the shortcuts (left | right, top | bottom, half turn, quarters, a tilted line, tilted quarters),
  or by its rows: the number of **players** (2 to 6), whether the copies are **mirrored or turned**, and the angle of the **lines**. Five players are
  turned by 72°, which the grid cannot do exactly: each copied place takes the nearest cell, and the corners a turned copy cannot reach stay as they are. The line
  has to lie on the grid of cells: the dialog offers the ways that fit and recommends the one that is exact on your map. The **Players** table says
  which player number each copied start position gets. Choose what the copy applies to: start positions, harbours and ship routes, and the environment zones.
  **Smooth the seam** evens the heights over so many cells on either side of the border between the original and its copies, so that no step shows.
* **Turn a part over** takes a rectangle of cells, flips it left to right and/or top to bottom, and puts it back where it was or at another place.

### Zones

The mode of the Environment dialog's zones: drag a zone or its circles; a click on a free place makes a new zone; drag the sun's end to set the light. It opens by itself when the Environment dialog opens.

## Dialogs

### Environment

![The Environment dialog](pictures/environment.jpg)

The environment is the map's sky, light, colours and fog. **Map (its own values)** holds the values of the whole map; **zones** change them in a region: a zone has a centre,
an inner radius inside which it is whole and an outer radius in which it blends out, in a linear blend (the original's) or a smooth curve. A zone can be *partial*: it sets
only some values and the rest come from the map. **Probe** lights the map as at the cursor, to check a zone's edge without moving the camera.

The tabs: **Light** (the light's heading and elevation, the ambient light, sunlight, shadow intensity, the background and fog colour, where the fog starts and is full, the sky dome),
**Water and sky** (a water colour laid over the water look, sky overhead, exposure and the sun's disc), **Weather** (rain, snow and so on with a strength and a wind, and **spells**:
weather at set minutes of a match, or random spells from the match's seed) and **Day** (a time of day: add the hours of a day, each with its light, colours and fog; the
map blends between two hours). **Show minute** previews the weather and the hour of a given minute of a match. **Take the game's default** takes over the game's default environment.

In the Original format a zone names every value and blends linearly; what only the Remake format holds is greyed out, and Save drops it with a note.

### Water shader

![The Water shader dialog](pictures/water.jpg)

One of the game's water looks: colours, waves, opacity and reflection and how deep the ground under water looks. It is saved in the map in both formats.

### Sacrifices and starting goods

![Sacrifices and starting goods](pictures/tribes.jpg)

Per tribe: which **sacrifices** its temples offer on this map (the temple shows a limited number, with and without research) and what the headquarters **starts with**. A tribe with no
starting goods begins with an empty store; Check map warns about it.

### Resize map

![Resize map](pictures/resize.jpg)

A new size for the map. Either **stretch** the whole map to fit (the heights scale too, if you like, and you choose whether ground resources keep their amount per cell or their total, and whether
objects keep their number or their density), or **place** the old map freely on the new size: at one of nine places or with its centre on a cell you choose, with the land added around
it given a ground and a height, and the sea ground under water blended in. The dialog lists what the new edge cuts off; start positions, harbours, routes,
named points and chests are moved, and anything that no longer fits is reported. Undo goes back across the size change.

### Swap objects

![Swap objects](pictures/swap.jpg)

A list of swaps, run from top to bottom: **Replace** a ground texture or a ground resource **by** another (or take it away), on the whole map or the selection.
**Collect** shows the places; **Apply** swaps them. Presets such as "Snow to meadow" are included.

### Logical editor

![The Logical editor](pictures/logic.jpg)

For changes by rule. A rule finds the places that meet all its **conditions** and changes them by its **operations**; the rules run in order at every place. Conditions: contains an object
(a tree, a doodad, an animal, any object, or a ground resource), grid state (water, shore, blocked, ...), even or odd, in a range, probability, ground texture, resource, slope, height above the water,
distance to water, shore, the map's edge, a start position, neighbours, noise, area, room for an object. Operations: change, set, clamp, smooth or add noise to the height; remove, set or replace an
object; set a ground texture or a resource; select. Work on the logical grid of the cells or the finer grid of the vertices. **Collect** shows what a rule finds, in the rule's colour.
Many pre-made rules come with the editor (forest, stones, fill with grass, sea ground, fish, and the rules of the DnG editor), under **Use pre-made logical editor preset**.

### Mods of this map and Scripts

A mod can come **with the map**: its copy is saved in the map's file and whoever plays the map has it. Or the map can **require** it: the player has to install it. **Edit, Mods of this map** sets
that for each mod you use on the map and the versions that work; **Check map** warns when a map uses a mod's content that players are not told about.

![Mods of this map](pictures/mods.jpg)

**Edit, Scripts** gives the map a script in C# for quests, messages and events. Its files are part of the map and are edited in a project folder of their own with the editor you prefer;
**Check** compiles them. A map with a script asks the player before running it. Mods and scripts are held by the Remake format only.

![Scripts](pictures/scripts.jpg)

### Own textures and sounds

The Textures section has **New texture** and the Ambient sounds section **New sound**: a picture (repeating without a seam) with its normal and depth map, the relief, and the ground flags (buildings, mines,
ship ground, planting, blocked) and the minimap colour; and an Ogg Vorbis or WAVE sound with a range and a volume. They become part of the map after it is saved and opened again, and work in the Remake format only.

![New texture](pictures/texture.jpg)

## Overlays

The **View** menu draws the layers of the map over the ground. They show what the editor and the game know about each place.

| Overlay | Shows |
|---|---|
| Start positions | The players' start positions |
| Ambient sounds | Where the sounds are and how far they carry |
| Blocked heights | Cells too steep to build or walk on |
| Resources | The ground resources, each in its colour: salt white, coal black, iron ore rust, gold yellow, stone grey, gems teal, water blue, fish silver-blue |
| Building spots | Where a building of each size can stand, with the game's building icons; blue marks are water that a waterway may cross |
| Logical grid, Detailed grid | The grid of the cells (textures, resources, deposits, ...) and the grid of the vertices (heights, doodads) |
| Ghost object | The object that Add is about to place, at the cursor |
| Fog | The map's fog |
| Overlays through the hills | Draws the overlays through the hills instead of on them |

![Building spots](pictures/overlay-buildingspots.jpg)

![Resources](pictures/overlay-resources.jpg)

![Start positions and the logical grid](pictures/overlay-starts.jpg)

The kinds of objects **Deposits**, **Doodads**, **Blocking doodads** and **Caves** (and **Animals**) are shown by default: switch one off to see the ground under it, or to select what is left.

![Without the deposits](pictures/overlay-deposits.jpg)

**Map data** opens a window with the layers of what the map stores: the grid bits, resources, deposits, doodads, animals and their ranges, spawn points, ship routes, harbours with their exits and docks, start positions, chest
positions, ambient sounds, continents and terrain patterns, with a legend and everything the map knows about the cell under the cursor.

![Map data](pictures/map-data.jpg)

## Check map

**Tools, Check map** goes through the map and lists the problems, each line an error (red), a warning (yellow) or a note (blue); a click on a line moves the view there and marks the place on the map.
It first refreshes the ground flags (building, mining, ship) of cells whose texture says otherwise; this is one step that undo takes back. The checks include:

* start positions: none, more than the game gives players, two on one cell, on water, on a blocked cell, with no room for the headquarters, or on different land masses;
* tribes: no starting goods and no sacrifices set for a tribe;
* harbours: a harbour with no exit, no route to it, or a route that names a harbour the map does not have;
* deposits and animals in the water, under water at the coast, on a cliff or on a blocking texture, animals on other blocked cells,
  chest places in the water (doodads may stand anywhere, the water included);
* buildings, ships and chests that no longer fit the ground, are not on their player's land, or belong to a player without a start position;
* mods and scripts, and parts of the map from mods that are not loaded;
* in the Original format, the original game's own rules (names, identity, the preview file, the id counter, ...).

Check map changes nothing on its own. A problem it can fix (a misplaced deposit or animal: remove it) has a box in front of it: tick the ones
to fix, or press **Tick all**, then **Fix**. The ticked problems are fixed in one step, which undo takes back, and the map is checked again.
The editor itself never removes a tree or an animal that no longer fits the ground after you paint a texture or change the heights:
that is what Check map is for.

![Check map](pictures/check.jpg)

## Saving: the Remake and the Original format

A map has a **format**, chosen under **File, Set map format**:

* **Remake**: the map is saved as a remake map package (`.sadkmap`) in the user folder's `maps` and holds everything the editor offers: buildings, ships and chests, named points and directions, textures and sounds of its own, the environment's extras,
  mods and C# scripts. Only the remake plays it. A saved map with the name of a game map takes its place until you delete the file.
* **Original**: Save writes the package and also the original game's files of the same map (`.s2m`, `.bin`, `.bmp`, `.lua`) into the folder `maps/original/<name>/`, to copy into the original game's maps folder. What only the Remake format holds
  is left out, with a note for each; the dialog shows what happens to it: a texture or an object that only a mod brings is replaced by a base game one that you choose.

![Set map format](pictures/format.jpg)

Under Original, Check map adds the original game's rules: the name may not contain a dot and has a limit in length, a map with several start positions should start with `MP_` to appear in the
multiplayer lobby, the map's environment is found by the original only below its data folder, and so on.

### Importing a DnG map

**File, Import DnG map** converts a map made in the editor of *The Settlers II: 10th Anniversary* into a new map in the editor, not saved yet. A report lists what was converted, what was swapped (for example
a nation's objects) and what was left out and why. A DnG map names things that AdK does not have: **Edit, Swap objects** offers presets for them (gold to gemstones, granite to salt).

## Keys and mouse buttons

| Keys | What they do |
|---|---|
| `Ctrl + S`, `Ctrl + Shift + S` | Save, Save as |
| `Ctrl + Z`, `Ctrl + Y` | Undo, Redo |
| `Ctrl + B` | The brush editor |
| `Delete` | Delete the selected objects |
| `F5`, `Shift + F5` | Test play, test play with setup |
| `F1` | This handbook |
| `A` `R` `H` `K` `B` `C` `F` `M` `S` `O` `I` `P` `T` | The modes: Add, Remove, Heights, Cliffs, Brushes, Copy, Fill, Select, Start positions, Rotate, Mirror, Harbours, Routes |
| `Space` | In Heights: smooth while held |
| `Esc` | In Select: clear the selection |
| `Enter` | In Rotate and Mirror: apply |

| Mouse | What it does |
|---|---|
| Left button | The mode's tool |
| Right button | The mode's second action (the tool panel says which) |
| Middle button, drag | Moves the view |
| Shift + middle button, drag | Turns and tilts the view |
| Wheel | Zooms |
| Ctrl + wheel | The radius of the tool |
| Shift + wheel | In Add: turns the object under the cursor |
| Right button on the status bar | Chooses its fields |

Which keys and mouse buttons are bound can be seen at any time under **Help, Keys and mouse buttons**; it lists what is really bound, so it stays right when you or a mod change a key.

## Tips

* Save often and name the map early: **Save** is one key. Undo goes a long way back, but a map you opened again starts with no history.
* Test play often. **F5** takes a second.
* Look at **Building spots** and **Blocked heights** while you shape the land around the start positions: a player needs flat ground for large buildings, and mountains for mines.
* Place the start positions for a fair map before you mirror it, and give every player a mountain with coal and ore, and shore if the map has ships.
* Use **Collect** in the dialogs before **Apply**: it shows what a rule or a swap would change.
* If a map has to look the same for every player, mirror it with **Smooth the seam** set to a few cells, and run **Check map**.
