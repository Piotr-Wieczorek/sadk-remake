# Development notes

The full reference for building, running and testing the remake (moved out of the README).

## Layout

| Path | What |
|---|---|
| `Sadk.sln` | All projects except the viewer. |
| `src/Sadk.Formats/` | Readers (and the converter's writers) for the original's files, no engine dependency: `.KEX` scenes (`Kex/`), glTF (`Gltf/`), the encrypted data files (`Container/`), maps (`Map/`), particle effects (`Effects/`, `.pfx` and `.pfx.json`), pictures (`Images/`: DDS, block compression, TGA, BMP, PNG), sounds (`Audio/`), bitmap fonts (`Fonts/`), texts (`Text/`: Windows-1252, text tables), Lua 5.0 sources (`Lua/`), the original's bare-name file lookup (`Install/`), the presentation settings XML (`Settings/`) and the property-script stopgap (`Properties/`). |
| `src/Sadk.Engine/` | The engine without Godot: the virtual file system (`Assets/`: logical paths, layers, kinds, loaders, cache), the user-data folder, the mod loader (`Mods/`), the registry (`Registry/`), the simulation's core (`Simulation/`: the world with its systems in tick order, game commands and their binary forms, the simulation random generator, events, checksums), the game's content model (`Content/`: the record types, the registry's kinds and, in `Content/Properties/`, the `properties` data-stage API every mod writes records with), the Lua host (`Lua/`) and the intents (`Intents/`: modes, overlays, handlers, events, listeners, routes). |
| `src/Sadk.Lua/` | MoonSharp in a fork of our own (docs/remake/lua.md §2.1). |
| `src/Sadk.Session/` | The game server in the process, without Godot (sim-boundary.md §3, §4): the tick driver `SimHost` with the original's clock and net ticks, the command transports (`ICommandTransport`; offline now, the lockstep network later), the command log and replays. |
| `src/Sadk.Convert/` | The first-start conversion: the installation and its identity, the start check, the job runner with its record (`conversion.json`), one job per kind (`Jobs/`). |
| `src/Sadk.Presentation/` | The Godot side: loaders that make engine resources (textures, models, sounds, fonts, shaders), the engine's settings sections (`Settings/`, `Rendering/RenderSettings.cs`), the audio (`Audio/`: the mixer's channel table, the interface sounds, the music, the 3D sounds and a match's audio, `MatchAudio` and `GameMusicState`), the layout UI (`Ui/`) and the renderer's shared parts. |
| `src/Sadk.Game/` | Godot project, the executable and nothing more than a host: finds and checks the installation, converts it, mounts the file system, loads the built-in base game and the mods, shows their modes and overlays; its own `engine.shell` and mods screen. |
| `src/Sadk.Simulation/` | The base game's simulation, without Godot: the built-in mod `core.game`'s data stage (the original's content through the engine's `properties` API), its systems, game rules, commands and the match logic. Part of the engine and always loaded; its rules stay overridable by name. Namespace `Core.Game`. |
| `src/Sadk.Client/` | The base game's Godot side: `core.game`'s renderer, HUD, panels and options (namespace `Core.Game.Rendering`). |
| `src/Sadk.MainMenu/` | `core.mainmenu`, the main menu (namespace `Core.MainMenu`); an assembly of its own, since each assembly belongs to one mod id. |
| `src/Base/` | The built-in mods' data, `core.game/` and `core.mainmenu/` (`mod.xml`, `intents.xml`, `assets/`), copied into the game folder's `base/` and next to the headless runner. Their assets are mod layers directly above the installation and below every other mod; their ids, intents, settings and text keys are those of the mods they were. |
| `src/Mods/` | The mods that ship with the game, built into `src/Sadk.Game/mods/`: `Tools.AssetBrowser`, `Refined` (the fixes of the original's simulation bugs); `Mod.props` are their build rules. |
| `src/Sdk/` | The mod SDK shipped in the game's `sdk/` folder: `Mod.props`, `README.md`, an example mod. |
| `src/Sadk.Headless/` | Command line without Godot: `convert`, `check`, `verify`, `compare`, `validate-mods`, `reference`, `replay`, `world`. |
| `src/Sadk.Viewer/` | Godot project: the testbed model and map viewer. |
| `tests/Sadk.Tests/` | xunit tests; the integration tests run over `~/sadk_game` when it exists. |
| `docs/ui-coverage.md` | Every element of the original's UI layout files and what the remake builds of it (built, partial, missing); `tests/Sadk.Tests/Renderer/UiCoverageTests.cs` keeps it complete against the layouts. |
| `tools/KexCheck/`, `tools/MapCheck/` | The viewer's whole-install checks (their checks now also run inside the conversion). |
| `tools/export-game.sh` | Exports the game for Windows and/or Linux with its mods and SDK, then runs `tools/check-sdk.sh`. |
| `tools/check-sdk.sh`, `tools/SdkCheck/` | Opens mod projects against a game's SDK the way an editor does (Roslyn's MSBuildWorkspace) and checks references, diagnostics and descriptions. |

## Code

Doc comments are XML, so editors show them (and through the SDK, mod authors' editors): `<summary>` around the
text, `<para>` for further paragraphs, `<c>` for code in a sentence, `<code><![CDATA[ ... ]]></code>` for an example
written as is, `<list type="bullet">` / `"number"` for lists, `<param>` where a parameter needs words. Every assembly
writes its documentation file (`Directory.Build.props`); a missing comment is no warning, malformed XML is (CS1570),
and the build stays free of it.

## Game

Needs **Godot 4.7.2 (.NET build)** and a **.NET SDK 8 or newer**. On Windows: open Godot, *Import*, choose
`src\Sadk.Game\project.godot` of this folder (over the share as for the viewer), then run it (F5).

At its first start the game looks for the original game: the folder given with `-- --install=<folder>`, the one it
recorded last time, the retail folders on drives C to F, `~/sadk_game`; if none holds `data/game`, it asks for the
folder. It then converts the installation into its user folder (`%APPDATA%\sadk-remake` on Windows,
`~/.local/share/sadk-remake` on Linux): `converted/<install id>/` holds `data/` (the bottom layer of the virtual file
system), `maps/` (map packages, `.sadkmap`), `conversion.json` (sources and outputs) and `report.md` (what was
converted, skipped, rewritten or failed). Later starts compare the installation with the record and convert only what
changed (milliseconds when nothing did). Each kind of job has a version (`JobKinds.Versions` in
`src/Sadk.Convert/ConversionJob.cs`), raised whenever that kind's output changes; the next start then converts that
kind's jobs again and nothing else, so a converted folder never needs a manual reconversion. Fonts are at version 2: a
glyph whose padded rectangle reaches past its page's edge reads the opposite edge in the original (its font passes in
`ui_shader.fx` wrap), so the converted page carries a border holding what that wrap reads (`BmFont.WrapBorder`), and the
glyph positions and `scaleW`/`scaleH` move by the border's width.

The development menu has an **asset browser** (every asset of the file system by kind, loaded and shown) and **Check
all assets**, which loads every asset with the game's own loaders and every map package as a mounted layer, and
writes `asset-check.txt` into the user folder.

Unattended (Linux, compatibility renderer, no window manager needed):

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility \
    -- --install=$HOME/sadk_game --check-assets --quit
```

The exit code is 0 when every asset loaded. The mode `core.game.match` builds a free game's world from a map in the tick
driver (the map's own slots, or `slots=human:bavarians,computer:egyptians::2`; `resources`, `reveal`, `win`) and shows it,
the map objects coming from the world's events. A campaign map (`map=C01` .. `C11`) starts as the original starts it (map type 1, the map's own slots) and runs its map script: the quest messages, letters, book, tutorial and cinematic page titles go to the message list, and each cinematic is skipped (`core.game.cinematicfinished`). The goods are drawn as the original draws them (sadk-resurrected
`docs/remake/renderer.md` §14): piles of six stacks at flags, the carried good on the carrier's hand bone, the material
pile of a construction site. Its HUD is the original's game screen frame from `menuingame.xml` (sadk-resurrected
`docs/sim/ingame-ui.md` §3.4, `hud-panels.md` §3.1, §3.5, §3.7): the selection picture with its buttons (settings L,
statistics with the eight series of the players' curves), the minimap with its buttons (info map, speed V; a click or drag
moves the camera; territory, buildings and the view frame, the unexplored part black), the message list (a left
click on a row goes to its cell, a right click deletes it), the top right bar (the goods bar of `goodinfosets.xml` with
stock and trend, the drop-downs `cbMessages` and `cbMenu` with the load panel, the options and the leave requester), the
sacrifice bar below it (`sacrificePanel`: the local player's running, prepared, ready and researched sacrifices with their
times, bars and fans, a click selects the site; the sacrifices aimed at the local player in a second row; the screen frame
`sacrificestartedeffect` when one starts), the quest lines at the right edge and the quest log behind the `!` right of the
minimap, and the sacrifice target chooser of action 22; `hud=false` hides it for pictures, `debug=true` adds the build's
report and the debug panel. The intents `core.game.statistics {series}`, `core.game.messages.goto {row}`,
`.messages.delete {row}`, `core.game.minimap {u, v}`, `core.game.quests`, `core.game.topbar {menu, entry}`,
`core.game.requester {yes}`, `core.game.loadpanel {row, load}`, `core.game.sacrificetarget {player}` and
`core.game.sacrificebar {button, mouse}` (`mouse=true`: a real click through the viewport's input) drive them
unattended. The tick driver also runs a world without
a map in the overlay `core.game.simdebug`. Both have the debug panel (in the match with `debug=true`; its speed button goes
the way every action will: intent, handler, command; P pauses as the original's pause key, with its panel), which can stop
after some ticks and write the session's command log for a replay, or (the overlay) pause and take pictures of the pause
panel (`pauseat=20&shots=<folder>`):

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility \
    -- --install=$HOME/sadk_game --quit "--emit=core.game.simdebug?ticks=60&quit=true&log=/path/run.sadkreplay" \
    "--press=!core.game.simdebug.speed"
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility \
    -- --install=$HOME/sadk_game --quit "--emit=core.game.match?map=MP_2P_steinfjord" --shot-after=15 --shot=/path/match.png
```

`--shot-count=<n> --shot-every=<seconds>` with `--shot-after` takes a sequence instead (`match_00.png`, `match_01.png`, ...).
`--shot-after` counts from the program's start, not from the match's: a shot 4 to 6 s in lands at the match start, before
the map objects and the info overlays (which fade in over 0.2 s) are there, so a match from a loaded save needs 15 to 20 s.
`--trace-audio` logs every sound and music track started (a track with its length), a channel the mixer refuses, the mute
on focus loss and each door that opens or closes (its building, cell and position); Godot's own `--audio-driver Dummy`
(before the `--`) runs the audio without a sound device, as on the build machine.

`--script=<file>` runs a flow across modes as a player goes through it (`Boot.RunScript`): one step per line at its time in
real seconds from the end of the start (whatever the game speed, also while paused): `<seconds> <intent>` emits an
intent, `press <button text>` presses a visible button as `--press` does, `click <x> <y> [right]` clicks at a point of the
window through the viewport's input, `key <name>` presses and releases a key (Godot's key names: `Escape`, `Space`, `V`),
`hold <name> <seconds>` holds a key that long, `move <x> <y>` moves the mouse there, `drag <x0> <y0> <x1> <y1>
left|right|middle [frames]` presses a button at the first point and moves the mouse by the way to the second in even steps
from wherever the pointer is each frame (10 by default; the original camera's drag and look-around put the pointer back, as
under a hand), then releases it; with a display the mouse moves are the system pointer's (the viewport's mouse position
follows only that), `focus out|in` sends the window's focus loss or gain, `quit [code]` ends the game; empty lines and `#`
lines are skipped:

```
printf '2 core.game.freegame\n4 core.game.freegame.start\n60 core.game.topbar?menu=1&entry=2\n62 core.game.requester?yes=true\n70 key Space\n90 quit\n' > flow.txt
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility --audio-driver Dummy \
    -- --install=$HOME/sadk_game --quit --trace-audio --script=flow.txt
```

In the match a left click selects as the original's `MenuSelection` does (sadk-resurrected `docs/sim/ingame-ui.md` §3.5-§3.7;
`SelectAtCursor` S 00788370, the first hit wins): an own flag on the cell, the building the ray hits, a building on or next
to the cell, the ship the ray hits, the sea route whose buoy the ray hits, an own street; its info box opens at the bottom
and the action panel at the cursor (`btAction1..4`, the destroy actions ask first). An own ship opens the ship box; a sea
route, or a ship on one, opens the route box, whose actions 1 to 3 start and stop an expedition and found the colony
(0x2001A..C). A cell where only a flag fits gets the create-flag box, a buildable one
the build menu. "Build street" on a flag starts street placement: each click extends the street (0x20006 / 0x20008), the
preview follows the cursor (the planned street, the hovered extension pale, a part a click would cut back red), a click on a
flag finishes it, a second click on the last waypoint gives the create-flag button for a free end, a right click cancels
(0x20007). Unattended, the intents `core.game.select {x, y}`, `.action {button, confirm}`, `.street {x, y}`, `.cancel`,
`.hover {x, y}` drive it, `core.game.infoboxtab {page}` clicks the open info box's tab button (the store's soldier tab is
page 1), `core.game.pointer {x, y, up, settler, sx, sy, widget, ship, route, end, click}` moves the mouse onto a cell's point (raised
by `up`), the first drawn own settler of a type, a screen point, the centre of the first shown control of a name (`widget`:
a layout member's name such as `btAction1`, or a build menu button's building key), a ship (`ship=<id>`, or `own` for the
local player's first) or a sea route's buoy (`route=<id>&end=0|1`, the path's first or last cell), so that the tips open in
a shot; `click=true` then clicks there with the left button through the viewport's input, as a player's click arrives; and `core.game.uiscript {file}`
emits intents at ticks (`<tick> <intent>` per line; commands sent before the first ticks are dropped):

```
printf '30 core.game.street?x=46&y=55\n32 core.game.select?x=51&y=59\n' > street.txt
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility -- --install=$HOME/sadk_game \
    --quit "--emit=core.game.match?map=MP_2P_steinfjord&place=woodCutter@51,60&ticks=80&quit=true;core.game.uiscript?file=street.txt"
```

The main menu's **Free game** (core.game's entry, the overlay `core.game.freegame`) is the original's free-game panel from
`menufreegame.xml` (sadk-resurrected `docs/sim/frontend-screens.md` §3.4, §3.5): the map chooser (the packages of type
`free`, titled from their own text tables, sorted as the original sorts them), the map's preview with its start markers, size
and player count, the options (start resources, win condition, fog of war) and the six player rows (type and computer level,
tribe, team, colour, start position) with the original's rules. Start emits `core.game.match` with the setup and
`loading=true`, which shows the original's loading panel (`menuLoading.xml`) while the world is built; the back button and
the end-of-game dialogs (`menuGameEnd.xml`, whose "Quit" leaves once the statistics close) return to the main menu.
Unattended, `core.game.freegame {map?}` opens it and `.map {map}`, `.row {row, type, tribe, team, colour, hq}`,
`.options {resources, win, fog, god}`, `.choosemap {row, ok}` and `.start` work its controls:

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility -- --install=$HOME/sadk_game \
    --quit "--emit=core.game.freegame;core.game.freegame.choosemap?row=8&ok=true;core.game.freegame.row?row=1&type=2&tribe=2;core.game.freegame.start" \
    --shot-after=70 --shot=match.png
```

**God mode** (debug, the remake's own; core.game's `Simulation/Debug/GodModeSystem.cs`): `core.game.match?god=true` makes the
local player a god, `god=0,2` the players of those slots; the free-game panel has the option "GOD MODE (REMAKE)" below
the fog of war, and the headless `world` takes `--god` or `--god=<slots>`. A god's buildings are placed complete in the tick
of the placement, through the original's batch-editing branch (`Building::ctor_Place` S 0055d980, `Construction::StartWithType`
S 0055efa0: the worker inside, a military building's first soldier at its door, the territory at once; an upgrade completes
in the next tick). Removal does not take that branch (`RemoveBuilding` S 00559db0 asks the same query and would drop the
refund, the remains and the collapse effects): a god's building is finished, so destroying it refunds half its cost onto
its flag, which then stays with the goods on it, as the original does for any finished building. Ship sites (size 0x10) are the exception: they are built normally, the constructor making the ship on the
slipway from the god's full stores, because the batch branch would leave them finished without a constructor, so no ship
would ever be made (the original's debug tool does that); its castle and stores are topped up every tick, before the village, to 100 of each good of the tribe's two
lists without the groups (the original's `ItsLikeAJackpot` cheat, `Cheat_FillStoreWithGoods` S 005eba50, made continuous),
soldiers of every level in the castle, so the transport, the production and the garrisons work as for any player (connect
buildings by streets); it sees the whole map (`WhatCanEyeSee`, S 005ec340). The gods are part of the setup
(`MatchSetup.GodPlayers`, in command logs and saves), the debug command `core.game.debug.godmode {Player, On}` (Player −1: the sender; the intent
`core.game.godmode {on, player}` sends it, also from a `core.game.uiscript`) switches the mode during a match (kept in the
save's extension part), and a network match has none (the command is refused there):

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility -- --install=$HOME/sadk_game \
    --quit "--emit=core.game.match?map=MP_2P_steinfjord&god=true&place=woodCutter" --shot-after=40 --shot=god.png
```

**Options, camera and autosave.** The options panel is a tabbed menu in the original's look: the frame and close button
of `menuoptions.xml`, the tab control of `menuIngameSettings.xml` (`UiTabs`, the original's page fade), the original's
bars, combo boxes and sliders (sadk-resurrected `docs/sim/frontend-screens.md` §3.7, its settings fields
`docs/sim/app-shell.md` §2.7; core.game's overlay `core.game.options`, which `engine.options` is routed to). It opens from
the main menu, the game menu `cbMenu` (Options toggles it; Save, Load, Main Menu and Quit fade it out), `btOptions` and its
key O. Every change applies at once and is written to the settings; there is no apply or cancel. A new panel is made at
each opening and freed after its fade-out; while it exists an offline match stands still. Tabs: Graphics (display and the
original's VIDEO group), Shadows, Quality, Sound, Keys, Interface, and Mods (only when a loaded mod declares settings:
core.game's input and game groups, then one group per other mod with its startup settings under a note; these apply when
the mods load again). Every setting appears exactly once: of the original's 27 options, 11 keep their own control, 7 are
shown as the remake's finer control for the same value, and 9 are not shown (`cDetail` and `cTextureQuality` have no
effect yet, the lobby options and the connection type have no lobby or network yet; `OptionsLayout.OriginalPlaces`). The
camera: `core.game.camera.zoom` is `Unlocked` (default: the original camera's zoom goes continuously from its nearest step
to 3000 units, the tilt following the original's curve) or `Steps` (the original's five steps); the engine action
`engine.camera.reset_orientation` (key R) turns the camera back to its default heading and tilt and keeps zoom and focus. Where a
setting lives: what is not specific to this game is the engine's (`WindowSettings`: resolution, display mode, screen,
V-Sync, frame limit; `RenderSettings`: the original's eight graphics values and every renderer setting; `AudioSettings`;
`InputSettings`: key bindings; `InterfaceSettings`: language and font; `NetworkSettings`: connection type, all in
`settings.xml`); what belongs to core.game's screens and rules is core.game's user settings (`CoreGameSettings`, kept in the
mod profile: `core.game.camera.style`, `.camera.scrollSpeed`, `.camera.invertScrolling`, `.camera.borderScrolling`,
`.camera.invertLook`, `core.game.smartCursor`, `core.game.pauseBar`, `core.game.autosave` and the six stored-only
`core.game.lobby.*` options); refined's switches are its startup settings. The old `<Interface smartCursor pauseBar>`
values of a `settings.xml` are not carried over. Unattended: `--emit=engine.options?tab=audio` opens it at a tab (tab
names, their aliases or a group's name), `core.game.options.tab {name}` (alias `.group`) switches tabs,
`core.game.options.change {control, index, value}` chooses entry `index` of a combo box or moves a slider to `value` (0..1)
by the control's name (a shown original control such as `musicVol` or `sScrollSpeed`, or a remake element's), `.close` is the close
button, `.hide` and `.toggle` are the game menu's; the `--script` runner also takes `wheel x y up|down [n]` and
`shot <file>`:

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility -- --install=$HOME/sadk_game \
    --quit "--emit=core.game.match?map=MP_6P_ship_ahoi;engine.options?tab=audio;core.game.options.change?control=musicVol&value=0.5;core.game.options.close" \
    --shot-after=30 --shot=options.png
```

The match camera is the original's by default (`core.game.camera.style` `Original`; `Camera/MatchCamera.cs`, sadk-resurrected
`docs/sim/camera-input-cutscenes.md`): five zoom steps 0..4 with the tilt set by the step, the turn on Insert and Delete (`CameraRules.TurnInsert` /
`TurnDelete`, `nGame::Camera::HandleKeyDown` S 00787790: a yaw offset target of −1.5 / +1.5 radians, about ∓86°, or
back to 0 from the opposite side, eased by 0.245 per frame),
H to go home, scrolling by the arrow keys, the window's edges and the middle button, looking around while the right button
is held; it starts on the local player's first finished storage building. `Free` is the remake's orbit camera (any
distance, turn and tilt). A run that gives `yaw`, `pitch` or `distance` to `core.game.match` sees the match through the free
camera. The minimap and the message list focus whichever camera is active (`MatchMode.FocusPoint` / `FocusCell`; only
one of the two exists at a time): the original's on the nearest vertex (`FocusOnVertex` S 00786060) or the cell
(`FocusOnCell` S 00785fe0), the free one on the point.

The autosave (`Autosave.cs`, `nGame::Autosave::Update` S 0078b040) runs on real time, also while paused, only offline and
with an interval (`core.game.autosave`, 600 s, 0 off): it posts `!Autosave...` and writes the save `Autosave`.

**Game rules and the refined mod** (sadk-resurrected `docs/remake/mods.md` §14). Decisions of the simulation that a mod
may change are game rules: an interface with `[GameRule("name")]` in the engine (`src/Sadk.Engine/Simulation/Rules/`;
`production.productAmount`, `transport.groupMembership` so far), implemented by classes with `[Rule]` in a mod's
simulation assembly. core.game implements each as the original (`src/Sadk.Simulation/Rules/`); a later mod's
implementation replaces it (a constructor without parameters) or wraps it (a constructor taking the rule's interface), in
load order, optionally switched by a bool startup setting (`[Rule(Setting = "…")]`). The set is resolved once per mod set
(`SimulationCatalog.Rules`, `World.Rules`); saves and command logs record every rule's layers, and when a mod layered a rule
the set enters the world's checksum. The `refined` mod (`src/Mods/Refined`) is the remake's fixes of the original's
simulation bugs (the second table of `docs/known-bugs.md`): tick it on the mods screen (off by default; a match with it is
remake-only), its fixes are switched in its group of the options panel (startup settings: they apply when the mods are
loaded again). Unattended, the game's `--enable=refined` and the headless `--enable=refined` switch it on for a
run, and `--setting=refined.fieldBlessing=false` (headless) sets a setting as the profile would; the headless `world` and
`validate-mods` print the resolved rules:

```
dotnet run --no-build --project src/Sadk.Headless -- world --install=$HOME/sadk_game --conversion=$HOME/.local/share/sadk-remake/converted \
    --game-folder=src/Sadk.Game --map=MP_2P_steinfjord --enable=refined --ticks=1000
```

**Fonts.** The interface font setting (`InterfaceSettings.Font`) is Vector by default: one style per font of the original
in `src/Sadk.Presentation/assets/ui/theme.tres` (so a mod can restyle them), drawn as multichannel signed distance fields.
The Garamond roles use Instrument Serif; `Body_Arial` and `small_no_alias_white` use Liberation Sans Regular, `Mini_Silk`
Liberation Mono Bold (Liberation 2.1.5, bundled in `src/Sadk.Presentation/assets/fonts/liberation/` under the SIL Open Font
License 1.1, `OFL.txt` beside them); each with the original glyphs' size, advance, colours, outline and shadow, and the line
box of the bitmap font (`UiFonts.LineBox`). `Original` draws the converted bitmap fonts instead. `ThemeFileTests` checks that
every layout font has its own style and that the bundled fonts carry their licence.

**Sound.** The audio is the engine's (`src/Sadk.Presentation/Audio/`): the mixer with the original's 32 channels
(`MixerChannels`: a channel whose sound has ended is free again, as FMOD frees it), the interface sounds, the music
(`MusicPlayer`, the playlists rotating melody and percussion without end), the 3D sounds and emitters, and a match's audio
(`MatchAudio`: listener, game speed, pause, the hand-over between menu and match; `GameMusicState`: the tribe and battle
music over the engine view `IPlayerContactsView`). core.game gives it data: `assets/audio/music.xml`, `assets/audio/world.xml`
(the sounds the original names in code: doors, collapse, steps, catapult shot, tree fall; by registry key, so a mod can
patch them), the map's ambient emitters (`Renderer/Audio/MapAmbients.cs`) and the world's triggers (`ClipSounds.cs`: the
clips' `<Sound>` events; `WorldSounds.cs`). It runs on Godot's buses Master, Music, Ambience, Effects, Interface and Voice
(`AudioBuses`; mods can route sound types to other buses or add buses). The options panel's AUDIO group has six sliders
(`AudioSettings`, the game folder's `settings.xml`): the original's master, music (0.3 by default, as the original),
effects and interface and notifications (the clicks, dialogs and the message list's sounds), then the remake's ambience and
voice (its own splits of the original's `effectVol` and `interfaceVol`) and the mute when the window loses focus (on by
default; the original's only mute, `WM_ACTIVATE`).

The characters (GPU-skinned settlers, oxen, animals, ships; sadk-resurrected `docs/remake/renderer.md` §9) have a mode of
their own without a simulation, `core.game.charactergallery`: every settler type of a tribe in a grid playing a clip, the
animals, the ox and the tribe's ship, settlers walking to and fro on synthetic samples at 10 ticks per second, a row for
the levels of detail; switches for the clip, Godot's levels, the notifiers and own walk cycles; `field=1000&stats=true`
measures (the parameters are in `CharacterGalleryMode`):

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility \
    -- --install=$HOME/sadk_game --quit "--emit=core.game.charactergallery?map=MP_2P_steinfjord&tribe=Scots&clip=Walk&hud=false" \
    --shot-after=14 --shot=gallery.png
```

Without Godot:

```
dotnet run --project src/Sadk.Headless -- convert --install=$HOME/sadk_game     # start check + conversion
dotnet run --project src/Sadk.Headless -- verify --install=$HOME/sadk_game      # loads every converted asset
dotnet run --project src/Sadk.Headless -- convert --full --out=<a>; ... --out=<b>; ... compare <a> <b>   # determinism
dotnet run --project src/Sadk.Headless -- replay --log=<file.sadkreplay> --game-folder=src/Sadk.Game   # a session again
dotnet run --project src/Sadk.Headless -- world --map=MP_6P_ship_ahoi --game-folder=src/Sadk.Game   # a world from a map
dotnet run --project src/Sadk.Headless -- world --load=<file.aav> --ticks=3000 --navy --game-folder=src/Sadk.Game
    # a world from a save, run on; --navy prints the sea routes (harbours, owners, ends, ships) and the ships at the end
dotnet run --project src/Sadk.Headless -- world --map=C01 --ticks=5000 --game-folder=src/Sadk.Game
    # a campaign map (map type 1, its own slots) with its map script: the quests, messages and script requests per tick,
    # every cinematic finished at once (core.game.cinematicfinished), the sd_ store and the script's reports at the end
dotnet run --project src/Sadk.Headless -- world --map=MP_2P_steinfjord --game-folder=src/Sadk.Game --commands=<file> --ticks=100 --log=<file.sadkreplay>
    # a scripted session, one command per line: "<tick> core.game.startstreet {\"X\": 46, \"Y\": 55, \"Water\": false}", then
    # --ticks more; its milestones (settlers, packages, completions) and the end summary cover both; the match
    # mode shows a logged session with "--emit=core.game.match?map=MP_2P_steinfjord&replay=<file.sadkreplay>"
dotnet test tests/Sadk.Tests
```

## Viewer

The selector at the top of the left panel switches between the model viewer and the map viewer.

Needs **Godot 4.7.2 (.NET build)** and a **.NET SDK 8 or newer**.

On Windows: open Godot, *Import*, choose `src\Sadk.Viewer\project.godot` of this folder (over the share as for the
game), then run it (F5). The first run builds the C# code.

The viewer looks for the game in `E:\Program Files (x86)\Ubisoft\Die Siedler - Aufbruch der Kulturen`, then the same
path on `C:`, then `~/sadk_game`. Another folder: environment variable `SADK_INSTALL`, or the argument
`-- --install=<folder>` (the folder that holds `data`).

- Left: every `.KEX` file of the installation; the filter field matches any part of the path.
- A mesh file without a skeleton (settlers: `game/character/meshes`) gets the first skeleton from its folder or the
  sibling folders that has every bone its meshes name (`game/character/models/settler_model.KEX`).
- Settlers are coloured as the original colours them (`skin_color_mesh.fx`, sadk-resurrected
  `docs/sim/animation-models.md` §3.15): the character's colour-index texture (point sampled) and a palette drawn as
  the original draws it for a new settler (the same generator and draws: the first palette of a run is the first the
  game gives); *New palette* draws the next one, *Team colour* sets the player colour of the cloth (white without a
  player). Only the luminances of the light and ambient enter, as in the original.
- Buildings (the `mesh` of a `buildings.xml` type) are drawn as `house_shader.fx` draws them (`docs/sim/rendering.md`
  §3.9): diffuse, the light map where the light is weak, the colour map of the variation (*Variation*; nearly every
  house is white in all eight), every vertex on its first bone, the `GROUND` mesh as the ground decal.
  *Construction*: 0-1 the frame grows stage by stage, 1-2 the building rises inside the finished frame (cut at
  `(height - 0.1) * progress / 0.9`, both sides drawn), 2 finished.
- *Animation* lists the animations of the file itself, of a folder named after it (a building's door and work
  animations) and of the neighbouring folders, where most of the tracks name bones of that skeleton; they loop.
- Left drag turns, right drag moves, the wheel zooms.

### Map viewer

Lists every `.s2m` of the installation. Objects get the original's yaw and scale: the same generator, seed and
draws in the order the original creates them (`docs/sim/rendering.md` §3.11), as for the first map after a start. A map is drawn as the original builds it (sadk-resurrected
`docs/sim/rendering.md` §3.3-§3.5, §3.11): terrain patterns blended per 4 x 4 block with their transition masks,
animated water from `water_shader.fx` with its fade toward the shore, trees, stones, doodads, harbors, spawn markers
and route buoys from `map_objects.xml`, animals from `animals.xml` playing their idle animation.

Light is the original's model (`OriginalLight.cs`): `ambient + lightColor * saturate(N·L) * shadow` times the
texture, in gamma space as the original computes it; for objects the direct term per vertex and the shadow per pixel,
as the original's object shaders do, with the normal through the scaled instance matrix (so a tree scaled 0.6 gets
60 % of the direct light, as in the original), the vertex colour only for `tree_shader.fx`, and the wheat fields'
`weed_shader.fx` light (`lightColor - ambient`, tinted by their height scale); *Per-pixel lighting* (Display tab and
model viewer, on by default; `--vertexlight` for the original's per-vertex light) takes N·L per pixel instead, with the
same scale and tint rules; with the shadow factor `1 - clamp(elevationFactor *
shadowIntensity)`; colours, shadow and fog come from the map's `.bin` (else `local_enviroment.xml`), blended with the
map's local environment spheres by where the camera looks. The model viewer uses the same model with the default
environment.

- Left drag moves, right drag turns and tilts, the wheel zooms; WASD or the arrow keys move, Q/E turn.
- The left panel has the tabs Map (the map list and what the map holds), Display, Shadows, Quality, Overlays and Place. *Hide UI*
  or Tab hides both panels for an unobstructed view; Tab or *Show UI* brings them back.
- Quality tab (the remake's own, mostly Forward+): MSAA 2x/4x/8x, FXAA or SMAA, TAA; upscaling bilinear, FSR 1.0 or
  FSR 2.2 with render scale 0.5-2 and sharpness (FSR 2.2 at scale 1 is anti-aliasing by itself; above 1 the 3D
  picture is supersampled and downsampled bilinearly, FSR only upscales; Godot has no DLSS); texture filtering
  (anisotropic 16x by default, 2x-8x, or trilinear as the original's effect files ask for) and mipmap bias; SSAO
  (intensity 4 by default) with radius and *On lit surfaces*; frame pacing: *VSync* and *Frame limit* (the original
  waits for the vertical sync and has no limiter); *Show performance*: frames per second, the frame's CPU time and,
  per view, the GPU and CPU time Godot measured, the draw calls of the visible and of the shadow pass, the triangles
  and the video memory (Godot reports no times for a reflection that is drawn only every n-th frame): Godot's SSAO darkens only Godot's ambient light, which is black
  here because the original's ambient is part of the light functions, so this slider is what makes it visible.
- Shadows tab: on/off, shadow map size (2048-16384), filter (hard to soft ultra), cascade splits, range as a
  multiple of the zoom distance, darkness relative to the map's own strength, softness (light angle, Forward+),
  blur, bias and normal bias. Defaults: 4096, hard, no splits (the heavier settings change the picture very little).
- Overlays (left panel): every grid bit (blocked, water, shore, mining, cliff, buildable, logic object, dock, harbor,
  exit, ship route, ship ground, ...), ground resources, deposits by type, blocking doodads, animals, their roam
  ranges, spawn points, ship routes, harbors with exits and docks, start and chest positions, ambient sound emitters,
  continents and terrain patterns. *Overlays on top* draws them through hills.
- Right panel: everything the map stores about the cell under the mouse, and the legend of the shown layers.
- Place tab (an experiment of the testbed; in a match the simulation places them): *Headquarters at the start
  positions* puts a castle on every start position, in the slot's colour and tribe (*Tribe* sets one tribe for all;
  the maps' slots are defaults the pre-game room lets the players change), with *Settlers around each* settlers of
  that tribe standing on land 3 to 6 cells around it. *Left click places* puts the chosen building type or character
  on the cell under the mouse (a click without dragging), the settler in the chosen *Owner colour*. Buildings stand
  at the centre vertex of their cell, turned by -30 degrees, with the light map and the colour-map variation of their
  instance number and their `GROUND` mesh clipped against the terrain triangles under it and laid on them 0.01 above
  (`GroundDecalMesh::Build`). Settlers have the character manager's scale 1.2, a palette of their own, the owner's
  colour, the `Stand` animation at a random phase, and their level-of-detail meshes on one skeleton, switched at 30,
  40 and 60 units.
- *Water reflection*: Off (the original's look on hardware without a reflection target), Screen-space (the reflected
  ray is traced through the picture already drawn, with the sky's cloud layer where it leaves the screen; cheaper;
  only this mode makes Godot copy the screen and the depth buffer each frame) or Planar (default: the original's
  reflection view, a second camera mirrored about the water plane, rendered without fog so the water is fogged once;
  a second render of the scene). Its cost: *Reflection resolution* (part of the window, default one half),
  *Reflection range* (its far plane), *Reflection updates* (every frame up to every 4th; the picture and the camera
  it was taken with stay in between) and *Shadows in reflection* (off by default: the reflection camera sees a copy
  of the sun without a shadow map, so Godot draws no second shadow map for it). As in the original, the reflection is
  drawn only while a terrain block at or below the water level or with ice is in view. *Reflect
  objects* (on by default) adds trees, stones and animals to the planar reflection. *Reflection strength* scales the original's
  `reflectionFactor` (1 = as the original).
- Ice mirrors the planar picture, as in the original, so it reflects only while the water reflection is Planar. Its
  bump offset grows as one over depth like the water's wave offset and is capped the same way, and the reflection
  picture reaches a quarter beyond the screen above and below; without both, ice near the camera reads past the
  picture's edge and smears it into streaks (the original's clamped sampler does the same).
- *SSAO* (Forward+, the remake's own): Godot's ambient occlusion, scaled for 6-unit cells.
- Shadows: elements with `shadowCast` cast them. Foliage the original blends (most trees, ferns, calmus, the wheat)
  is drawn as an opaque cutout by default and casts its own shadow; with *Blended foliage (original)* it blends as in
  the original and casts through a shadow-only alpha-tested copy (the original draws tree shadows in a pass of their
  own; Godot's transparent materials cast none).
- *Depth of field* (Forward+, off by default): after the original's post effect, sharp at the orbit target's
  distance; much gentler than the original, which blurs fully 25 units in front of and behind it. The original's bloom never reaches its screen, so there is none.
- Light, colours, shadow strength, fog range, skydome and the local environment spheres come from the map's `.bin`
  (named after the map's internal name, as the original looks it up), else `local_enviroment.xml`. *Fog* (the
  original's linear fog, full at its end) is off by default (`--fog` turns it on): the shipped maps end their fog
  at about 200 to 300 units, far closer than the viewer's overview distances (the original's camera stays within
  about 85 units). With the fog on, the far plane, the shadow range and the reflection end where the fog does, so
  nothing the fog hides is drawn; the sky is not fogged (below the horizon it already is the fog colour).
- Around the map the original's black skirt reaching 200 units out, with no water beyond the map (sadk-resurrected
  `docs/sim/rendering.md` §3.5); the reflection view leaves the skirt out, as the original's does. Two deviations
  remain in the viewer: its block boxes add the last row's overhang to z (`MapScene.BuildBorder`; the original's
  `TerrainCell::Init` S 006b61f0 adds it to the box's y, so a block's z ends at its last row), and its water takes
  every block whose lowest vertex is at or below the water level, with quads reaching the map's edge (the original:
  strictly below, ending two vertex steps before the box's end; the game's `WaterMesher` follows it).
- Particle effects (`Particles/`, sadk-resurrected `docs/sim/particles.md`): the original's emitters with its random
  draws, life cycles, curves, quad builders and the six passes of `particle_shader.fx`, from the atlas
  `particles_texture.tga`. On a map they run as in a fresh match: the resource hints (now and then a few sparkles
  over a random resource cell in view; the original resolves its five good names to the first good of each name, so
  on the shipped maps only gemstones sparkle) and the fires of gates (only the prototype map `Presentation.s2m` has
  one, and the viewer cannot read that layout yet). *Effect at target* starts any of the 64 effects at the orbit
  target, *Again* restarts it; *Particles* hides them; with *Reflect objects* the planar reflection shows them too.
  Passes 1 and 2 light the sprite through `sphere_normal.tga`, which the original never binds (what it samples there
  is open); blending happens in Godot's linear space, the original's in gamma space.
- The sky is the remake's own: the map's skydome texture as an endless cloud layer above the camera, reaching the
  horizon, where it fades into a haze of the map's background colour; the water's reflection mirrors it. It reads only
  global parameters, so Godot renders its radiance cubemap once (a sky shader that reads `TIME` or `POSITION` makes
  Godot render and filter it again every frame, per viewport, though nothing here uses it). *Original
  sky* shows the original's instead: a 633-unit dome 15 units above the camera, which leaves the horizon bare and
  cuts the reflection off at its edge (`docs/sim/rendering.md` §3.13 in sadk-resurrected).

The two prototype maps in `game/map/` have the old layout and are reported as unreadable
(`tools/s2m_upgrade.py` in sadk-resurrected converts them).

Terrain and opaque objects are batched per region of 4 x 4 terrain blocks (16 x 16 cells), so that the view, the
shadow cascades and the reflection leave out what they do not see; the original's terrain LOD and tessellation are
not reproduced.

Back faces are culled as in the original; only objects drawn with `weed_shader.fx` show both sides.
Foliage the original blends (blend mode 1 and the shaders whose passes blend: `tree_shader2`, `_winter`, `_willow`,
`weed_shader`) is an opaque cutout by default: alpha tested at 0.5 (the original's 127) in the opaque pass, so it
needs no sorting, writes depth and casts its own shadow, and with MSAA alpha to coverage smooths its edges (the
leaf textures have one-bit alpha, so the original's blending only softens the filtered edge pixels). *Blended
foliage (original)* in the Display tab (`--blendedfoliage`) draws it as the original does: alpha test and blending,
batched per region with the instances sorted back to front along the camera's view direction, again whenever the
camera has turned by 10 degrees (the original blends without depth writes), and shadow-only copies per region; the
map is built again when the box changes. Animals out of view keep their pose and cost no animation work.
`--msaa=<0..3>` sets the MSAA of the Quality tab at start (unattended checks).

Known limits: other models use only their `DiffuseColor` texture; military flags, building fires and the upgrade
display (old and new type cut by one plane) are not shown yet. Placed buildings stand finished, without door or work
animations, and do not clear the trees and doodads under them.

Map viewer: no fog of war, no ground cover (this build of the original draws none either).

Animated as the original's vertex shaders: trees in the wind (with their vertex colours), waving flags, water plants,
water lilies, ducks swimming in circles, rocking ice floes and bobbing route buoys.

Shaders are files in `src/Sadk.Viewer/shaders/`; `ShaderFiles.cs` loads them and picks the object shader's variant by
preprocessor defines.

Unattended checks (used during development, with a virtual display on Linux):

```
godot --path src/Sadk.Viewer -- --model=game/character/meshes/bavarian_baker_mesh.KEX --anim=60 --time=0.3 --shot=out.png
godot --path src/Sadk.Viewer -- --map=game/maps/Freegamemaps/MP_6P_ship_ahoi.s2m --layers=routes,harbors \
      --cam=<x>,<z>,<distance>,<yaw°>,<pitch°> --focus=<landscape element> --hover=<px>,<py> \
      --water=<0|1|2> --dof --fog --noui --noreflectobjects --noparticles --aniso=<0..4> \
      --effect=<particle effect> --fxstep=<seconds per frame> --stats --reflscale=<0.25..1> --reflrate=<1..4> \
      --reflshadows --vertexlight --noobjects --tab=<title> --shot=out.png
godot --path src/Sadk.Viewer -- --map=game/maps/Freegamemaps/MP_6P_ship_ahoi.s2m --hq=<settlers per headquarters> \
      --tribe=<Bavarian|Egyptian|Scots> --focus=<hq<k>|settler> --place=<building type or character> --owner=<0..7> \
      --click=<px>,<py> --shot=out.png
godot --path src/Sadk.Viewer -- --model=game/buildings/PB_B_BowMaker01.kex --construction=<0..2> --variation=<n> --shot=out.png
godot --path src/Sadk.Viewer -- --model=game/character/meshes/bavarian_carrier_mesh.KEX --palette=<n> --team=<0..8> --shot=out.png
```

### Building on Linux

The Godot SDK packages (`Godot.NET.Sdk`, `GodotSharp`, `Godot.SourceGenerators` 4.7.2) come from nuget.org; the
editor download carries the same packages for offline builds:

```
dotnet nuget add source ~/tools/godot-4.7.2/editor/Godot_v4.7.2-stable_mono_linux_x86_64/GodotSharp/Tools/nupkgs -n godot-4.7.2
dotnet build src/Sadk.Viewer/Sadk.Viewer.sln
dotnet run --project tools/KexCheck -c Release -- ~/sadk_game/data ~/sadk_game_decrypted
dotnet run --project tools/MapCheck -c Release -- ~/sadk_game/data
```

On Windows the Godot editor registers its own copy of those packages when it starts. If a build reports that
`Godot.NET.Sdk` cannot be found offline, run the same `dotnet nuget add source` with the editor's
`GodotSharp\Tools\nupkgs` folder.
