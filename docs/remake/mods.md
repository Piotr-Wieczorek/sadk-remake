# Remake: mods — packages, load stages, code, multiplayer

Draft of 2026-10-15. Part of the remake design set ([README.md](README.md)). It turns the mod model fixed in
[`../remake-architecture.md`](../remake-architecture.md) §3, §8, §9 into a concrete design: what a mod package
holds, how the engine finds, orders and loads mods, how code mods are loaded and patched, how mod sets work in
multiplayer and in saves.

Tags: **[binding]** = decided by the maintainer (the architecture and rendering documents); **[draft]** = proposed
here, to be confirmed; facts about the original keep the tags of the document they come from.

## 1. What is already fixed [binding]

- The base game is built into the engine as built-in mods: `core.game`, `core.mainmenu`, `core.mapeditor`, later `core.lobby` (§11a);
  they are always loaded, first, and cannot be switched off (maintainer, 2026-10-22). They keep a mod's identity and
  extension points: other mods name them as dependencies, override their game rules by name, listen to and replace
  their intents, patch their documents and assets, and change their registry entries.
- Load stages over all mods in dependency order: settings, data (definitions, updates, final fixes), frozen
  registry, runtime. One registry; any mod may change any entry during the data stages.
- A manifest per mod: name, version, dependencies (required, optional, incompatible), whether it changes the
  simulation. Multiplayer requires the same simulation mods in the same versions; missing mods are transferred.
- Three levels of change: values of registry entries, components added to types, Harmony patches.
- Mods bring precompiled assemblies loaded through `AssemblyLoadContext`, or C# sources that the game compiles with
  Roslyn when the mod loads (source mods, §7.5); JIT runtime, no NativeAOT. Mods may define their own Godot node types
  (maintainer, 2026-10-15, §7.1); moddable UI comes as `IInspectable` descriptions and XML layouts.
- The renderer is moddable through the asset lookup (assets, shaders) and Harmony, not through registry entries of
  its own.
- `core.game` builds its registry entries by running the original's property scripts against its own
  `properties.*` bindings.

## 2. The mod package [draft]

A mod is a folder, or a `.zip` file with the same layout, named after the mod's id. Every part is optional except
the manifest.

```
<id>/
  mod.xml                     manifest (§3)
  bin/                        assemblies: simulation assemblies (no Godot reference) and client assemblies
  src/                        C# sources the game compiles (source mods, §7.5); any folder the manifest names
  data/                       data-stage Lua: settings.lua, data.lua, data-updates.lua, data-final-fixes.lua (§6)
  assets/                     a layer of the virtual file system (assets.md §4): models, textures, sounds,
                              shaders, presentation XML (visuals, layouts, UI parts), localisation, fonts
  patches/                    XML patch files applied to the merged presentation documents (§6.6)
  scripts/                    Lua libraries that map scripts may `require` (lua.md §4.6)
  assets/maps/<name>.sadkmap  map packages the mod ships (campaigns, scenarios); a folder of that name changes another
                              map's package (assets.md §5.6)
```

What a part changes, and therefore whether the mod is a simulation mod:

| Part | Changes the simulation | Notes |
|---|---|---|
| simulation assemblies | yes | components, systems, commands, Lua libraries for map scripts, Harmony patches of simulation code |
| client assemblies | no | render kinds, UI parts, input, audio; may reference Godot. Must not change simulation state (§7.6) |
| simulation / client sources | as the assemblies | compiled into one assembly per declared folder (§7.5) |
| `data/*.lua` | yes | registry changes. `settings.lua` only declares settings |
| `assets/` | no | presentation only; the simulation never reads an asset (§8.3) |
| `patches/` | no | patch presentation documents only |
| `scripts/` | yes | run inside the simulation when a map script requires them |
| `assets/maps/` | per map | a map is compared and transferred as a map, not as part of the mod set; an overlay folder that changes a map's `world/` or `script/` changes that map (assets.md §5.6) |

Whether a mod changes the simulation is read from its contents [implemented 2026-10-15]: a simulation assembly or
simulation sources, a data-stage script (`data/data.lua`, `data/data-updates.lua`, `data/data-final-fixes.lua`) or a `scripts/` library
makes it a simulation mod; `mod.xml` has no flag for it. The registry checksum (§6.5) catches anything the contents
miss.

The built-in mods (§11a) have this layout too, without `bin/`: their data is in `<game folder>/base/<id>/` (in the
source tree `src/Base/<id>/`), their code is the game's own assemblies, which their `mod.xml` names by file name
under `<Assemblies>` (`<Simulation>Sadk.Simulation.dll</Simulation>`) and the loader finds in the engine's load
context [implemented]. `core.game`'s `assets/` holds the remake's own files (shaders, the remake's
layouts and UI parts); the content converted from the player's installation is mounted below all mods as a layer of
its own (assets.md §5.1). The base game's rules are the fixed ones (§9.4, §14 item 7).

## 3. Manifest (`mod.xml`) [draft]

```xml
<Mod id="brewery-yeast" version="1.2.0">
  <Title>Yeast for the brewery</Title>
  <Description>The brewery also produces yeast.</Description>
  <Authors><Author>someone</Author></Authors>
  <Engine min="1.0" max="1.*"/>
  <Dependencies>
    <Requires id="core.game" version="^0.2"/>
    <Optional id="more-goods" version="^2.1"/>
    <Incompatible id="old-brewery"/>
    <LoadBefore id="brewery-extras"/>
  </Dependencies>
  <Assemblies>
    <Simulation>bin/BreweryYeast.dll</Simulation>
    <Client>bin/BreweryYeast.Client.dll</Client>
  </Assemblies>
  <Transfer>allowed</Transfer>
  <SaveCompatible from="1.0.0"/>
</Mod>
```

- **id**: lower-case letters, digits, `-`, `_`, `.`; unique; never changes between versions. It is the mod's
  Harmony id, its log prefix, the default prefix of its registry keys (§6.4) and its virtual folder for its own
  assets (assets.md §4.2).
- **version**: semantic version. Multiplayer and saves compare the exact version plus a content hash (§9.1).
- **Engine**: the range of engine API versions the mod was built against. The engine refuses mods outside the
  range with a message instead of failing inside the mod.
- **Dependencies**: `Requires` must be present in a matching version; `Optional` is ordered before this mod when
  present; `Incompatible` must be absent. Version ranges use the npm/Cargo syntax (`^1.0`, `>=1.2 <2`). `LoadBefore`
  orders the named mod after this one when it is present, and does nothing else: no dependency, no use of its types
  (§5) [implemented, 0.4.0].
- **Assemblies**: the entry assemblies per side; their private dependencies sit next to them in `bin/`. A source mod
  names folders of C# sources instead (`<SimulationSources name="BreweryYeast">src/</SimulationSources>`,
  `<ClientSources>`, §7.5); a mod may have both kinds.
- **Transfer**: `allowed` (default), `forbidden` (the author does not want peers to redistribute it; a peer
  without it cannot join), or `manual` (peers are told where to get it).
- **SaveCompatible**: the oldest version whose saves this version loads (§10).

XML because every user-edited data file of the remake that other mods may patch is XML (§6.6); the manifest itself
is not patched, but one parser and one schema tool for all user-edited files is simpler for modders and for the
editor tooling. Machine-written files (conversion records, caches) are JSON.

## 4. Where mods come from [draft]

| Source | Location | Notes |
|---|---|---|
| the player's mods | `<game folder>/mods/<id>/` or `<game folder>/mods/<id>.zip`; the mods that ship with the game (sadk-remake `src/Mods`: the gameplay mods, `tools.assetbrowser`) are among them; the built-in `core.*` are in `<game folder>/base/` | enabled per profile; a mod with `<EnabledByDefault>true</EnabledByDefault>` is on unless the profile switches it off; the built-in mods are always on and never stored |
| received from peers | `<game folder>/mods/received/<id>-<version>-<hash>/` | kept apart from the player's own; used only for matches that need them; pruned by age |
| development | folders given with `--mod-dir=<folder>[;<folder>]` | for working on a mod without copying it; wins over a player mod of the same id |

[implemented, maintainer 2026-10-15] Mods live in the **game folder**, next to its `settings.xml` (assets.md §3), not
in the user folder. A **profile** is a named set of enabled mods with their startup settings
(`<game folder>/profiles/<name>.xml`); the game starts with `default`. A match runs with the host's simulation set
(§9.2). A folder or zip whose manifest is unreadable, or a second mod with an id already found, is listed as a
problem on the mods screen; the other mods stay usable.

## 5. Load order [draft]

1. Collect the enabled mods and every built-in mod (always in; an enabled list that names one, from an old
   profile, replay or save, is fine); check `Requires` (present, version in range) and
   `Incompatible`. In a set that is asked for as it is (a map's, a room's, a replay's, a headless run's) any failure stops
   with a message that names both mods (`LoadOrder.Resolve`). **The player's own set leaves out what cannot be used**
   (`LoadOrder.ResolveUsable`, `PlayerSetLoad`) [implemented, 0.4.0]: the mod that fails and, in turn, every mod that
   requires it; the others load. Of two mods that exclude each other the one that says so goes, of a cycle its mods. A mod
   whose load fails (its code, its data) is left out the same way, by a second load without it. The profile keeps the
   player's choice, the log names each mod with its reason, a message box over the main menu says which mods are out, what
   each asks for and what is there, and what to do (`LeftOutMod.Message`; not in a run with `--quit`, `--script` or
   `--emit`), and the mods screen shows the reason under the mod's still ticked row. A mod left out is not loaded, so it is no part
   of the match set (§9.1), and maps' and rooms' sets are made from the set without it; one that a map or a room itself needs
   refuses it with its message as before (§9.2). An unattended run ends with exit code 3 when a mod its own `--enable` names
   is left out. Only a problem of the built-in mods, or one of no mod, leaves the game without mods.
2. Sort topologically: every `Requires` and every present `Optional` dependency comes before the dependent mod.
   Ties are broken by the ordinal order of the ids, so every machine computes the same order from the same set. A
   cycle stops with a message listing it. The built-in mods come before every other mod (core.mainmenu, then
   core.game, by core.game's Optional dependency), so their asset layers lie directly above the installation.
   [implemented 2026-10-22]
3. No mod is ordered by its id; a mod that builds on another's rules (§14 item 7) names it as a dependency. A mod that
   must come before another without depending on it (its rules to be wrapped by the other, its files shadowed by the
   other's) names it in `<LoadBefore id="…"/>`: an edge of the sort when both are in the set, closing a cycle like any
   edge; a mod cannot name a built-in mod there. [implemented; `LoadBefore` 0.4.0]

This one order is used everywhere a mod's position matters: the data stages, the order in which Harmony patches are
applied, the virtual file system's layers (a later mod's file shadows an earlier one's), the merge and patch order
of presentation documents, and the registration order of systems, commands, Lua libraries and render kinds. It is
the counterpart of today's "hook order = load order" rule for sadkmod mods.

## 6. Start-up sequence

### 6.1 Overview [draft]

| Step | What happens | Who runs |
|---|---|---|
| 0 | settings, installation check, first-start conversion ([assets.md](assets.md) §4) | engine |
| 1 | discover and resolve mods (§4, §5) | engine |
| 2 | mount the virtual file system: the engine's assets, the converted installation, then the mods in order, the built-in ones first ([assets.md](assets.md) §5) | engine |
| 3 | load assemblies, call each mod's entry point: Harmony patches, registrations (§7) | each mod in order |
| 4 | settings stage (§6.2) | each mod in order |
| 5 | data stage: definitions, then updates, then final fixes (§6.3) | each mod in order, per sub-stage |
| 6 | freeze: resolve references, assign indices, validate, checksum (§6.5) | engine |
| 7 | presentation documents: merge, patch, parse; asset references checked (§6.6) | engine |
| 8 | runtime registration resolved: system order, command ids, Lua libraries, render kinds (§6.7) | engine |
| 9 | ready: every entry point's `OnReady` (§7.2), the simulation ones first | each mod in order |
| 10 | main menu | — |

Per match, the map's package is mounted on top of the file system and its script is loaded ([lua.md](lua.md) §4).
Nothing above step 10 runs again for a match unless the mod set changes (§9.3).

### 6.2 Settings stage [draft]

A setting is declared once, on the code that reads it [implemented, 0.4.0]: `[StartupSetting]`, `[MatchSetting]` and
`[UserSetting]` (`ModSettingAttribute`) with a `Default` carry the default (whose type is the setting's, on a property the
property's), the bounds, the choices, the description, the section and an order; on a property of a rule, a piece or a
system the setting's value is then the property's, on a class it declares a switch or a value the mod reads itself.
`[OptionsTab(id, Title)]` adds a tab, `[OptionsSection(id, Title, Tab)]` places a section, and `Unlisted = true` keeps a
setting out of the options (stored and read as any). The base game declares its own user settings the same way
(`CoreGameSettings`, `MainMenuSettings`, `EditorSettings`: attributes on the class, no stage). The mod set writes the stage from them: step 4 runs the stages the mod
added (`ISettingsStage`, `ctx.AddSettingsStage`: settings declared in code, tabs and sections), then declares what the
mod's code declares by attribute, the classes in the order of their full names, a class's own before its properties' in
source order, stably by `Order` (`ModSettings.DeclareMod`); a default of another type than its property's is a load error
naming the property. An attribute without a default only names a setting declared elsewhere. A simulation catalog declares
the attribute settings of the code it is built from by the same path (`SimulationCatalog.Build`, each class once per mod): one
built from a mod set finds them declared already, one built without its settings (the tests, the headless tools) takes them at
their defaults, and a setting declared twice is an error of its source. Simulation code reads a
setting through such a property, never by its name: the analyzer `SADK1003` (`src/Sadk.Analyzers/SettingReadAnalyzer.cs`)
makes a call of `ModSettings.Get`/`Value`/`GetMatchDefault`/`MatchDefault`/`NextValue` or `MatchSettings.Get`/`Value` an error
in a compilation that references the engine and not Godot: core.game's simulation, every mod built with the SDK's
`Mod.props` (the repository's mods and the example through the repository's analyzer project, a mod outside it through
`sdk/analyzers/Sadk.Analyzers.dll`) and a source
mod's simulation part (the game runs the SDK's analyzers over every part; the open-by-default rule in the same assembly checks
only a project that sets `SadkOpenByDefault`) [implemented, 0.4.0]. The check is per compilation and that is exact: the
simulation runs only a mod's simulation code (`SimulationCatalog` reads `LoadedMod.SimulationCode`), which is an assembly
or a source part without Godot (`ModSet.AddSimulationCode` refuses a simulation assembly that references Godot, a
simulation part is compiled without it); an assembly with client code, a mod's only one included, holds no code the
simulation runs, so a check per file or namespace there would find nothing to protect and would flag client code. Four scopes, the first three after Factorio:

| Scope | Meaning | In multiplayer |
|---|---|---|
| `startup` | read during the data stage; changes the registry | part of the mod set's identity; the host's values win; changing one needs the data stage again |
| `match` | read by simulation code at run time (rules, named pieces, systems) | stored in the match, its saves and its command log; set by the host before the match, fixed for the match; every peer takes the host's values, and the join compares the mod set with each match setting at its declared default |
| `slot` | a value per player slot, read by simulation code at run time like a match setting ([mod-surface.md](mod-surface.md) P18) | the match set-up's (`MatchSlot.Values`): saved and logged with it, carried with it from the host to every peer; fixed for the match |
| `user` | presentation and input only | local; never read by simulation code |

**The slot scope** [implemented, 0.4.0]. `[SlotSetting]` declares a setting whose values are the match set-up's, slot by slot:
`MatchSlot.Values` holds a slot's own values by the setting's full name as text, and a slot without one has the declared
default. A property of a rule, a named piece or a system takes every slot's value as an `IReadOnlyList<T>` of the setting's
type, by slot index, when the world is made (`MatchSettings.SlotValues`); such a class is made for each world, as one that
reads a match setting. The profile keeps no value of a slot setting and the options show none: the set-up chooses it. A
set-up writes the values only when a slot holds one (`MatchSetup.Form` 8), a match records the values that differ from the
default in its identity (`MatchIdentity.SlotSettings`, form 6) and adds them to its checksum (`MatchSettings.SlotRecord`), and
a rule's record names none of them; so a set-up, a save, a log and a session description without slot values keep their
bytes, and an older set-up (forms 1 to 7) reads with none. A value for a setting no mod of the set declares, or one that does
not fit, is a warning of the world's build, and the slot keeps the default. A slot setting may name the entries of a
registry kind (`Entries = BaseKinds.AiProfile`): its default is a string, empty for none, its values the keys of the kind's
entries, and a key the registry has no entry of is such a warning (`SettingDescriptor.Entries`); one marked `ComputerOnly`
applies to a computer's slot alone (`SettingDescriptor.AppliesTo`): it is shown in a computer's row alone and never taken
from a player, and a slot holds no value of it once it is no computer's. The free game drops it where a row's kind changes,
a room's host before its description goes out (a join, the host's type combo, a leave, a save's seats), and a room's set-up
and a world's set-up hold none (`MatchSlot.Applicable`): a stale one of an older room or save is left out of the match
without a warning, so two set-ups that play alike have the same bytes and identity. A room whose description carries the host's
set-up (`NetSession.Host`) gives its guests the values with it; the slot list of `core.game.match` carries them as
`;name=value` after a slot's fields (`MatchSetups.ParseSlots`). A room that builds its set-up from the session's slots
(`NetSession.BuildRoomSetup`: the online lobby's and the LAN's rooms) hands each slot's values (`SessionSlot.Values`) to its
seat's `MatchSlot.Values`; the host takes a player's value of its own slot only as its declaration accepts it
(`NetSessionOptions.AcceptSlotValue`, `SlotColumn.Accepts`: a declared slot setting not for computers only, a value of its
type within its choices or range, a key of its registry kind) [implemented, 0.4.0].

**core.game's AI profile per slot** [implemented, 0.4.0; mod-surface.md A3]. `core.game.aiProfile`, a slot setting of
`ComputerPlayerSystem` (`ChosenProfiles`) for computers only, chooses the AI profile a computer slot plays: empty, the
default, its level's (the original's rule, S 005abb60), else the key of an `aiProfile` entry. The base rule `ai.profile`
(`CoreGameAiProfile`) answers the chosen profile, else the level's; a mod's layer hears the choice as
`AiProfileQuery.Chosen`. The setting is unlisted: a computer row's difficulty list sets it (below). The setting sits on the
system and not on the base rule: a rule with a slot parameter is match-bound and records its fingerprint in every match's
checksum, which a system's parameter does not, so a match at the default keeps its identity, its set-up bytes and its
checksum.

**A computer seat's difficulty** [implemented, 0.4.0; the maintainer's decision of 2026-12-21]. A row of the free game and of a
room says who sits there in its type combo (row 0: `!Player` or `!core.game.ai`, "AI"; the others `!Closed` or "AI", a room's also
open and a human by name; the original lists `!CPU Easy` .. `!CPU Hard` there, S 005e8820 and the room's S 004550f0), its tribe,
and for a computer one difficulty list `PlayerDifficulty` (`Core.Game.Rendering.FreeGame.AiDifficulties`, core.game's
`patches/ai-difficulty.xml`, under the tribe where the original's avatar stands): the levels the data offers
(`AiLevels`, their `LevelText`: core.game's `!core.game.ai.easy`, `.medium`, `.hard`, "Easy", "Medium", "Hard"), then every AI profile that is no level and that the data offers (`AiProfileDef.Offered`), by its
title (`AiProfileDef.Title`, else its `ai_setName` name), in definition order. A human's or a closed row shows none and keeps
the place empty. The seat's difficulty is two values of the set-up: its level (`MatchSlot.AiLevel`, a room's
`SessionSlot.AiLevel`) and its chosen profile (`core.game.aiProfile`). A level sets the level and takes the profile away, so the
profile follows the level as in the original; a profile sets it and the level its `AiProfileDef.Level` where the set-ups offer
that level (0, the default, is the lowest), else the seat keeps its level (the level names the computer player and is played
should the profile be missing later). core.game withdraws the campaign's three profiles (`ai_c2_catapult`, `ai_c5_pirates`,
`ai_c6_severin`: `Offered="false"` in its `defs/ai-levels.xml`); a map script still starts them (`logic.ai_enable`), and a world
plays whatever profile its set-up holds. A mod's profile is listed without anything else; a mod withdraws its own with
`Offered="false"`, and a level it withdraws (`LevelText=""`) becomes a listed profile unless it withdraws that too. A set-up
of the former slot column shows its entry: a chosen level's profile as that level, a profile not offered (or one no mod
defines) as the seat's level, said once in the log; a room's host gives such a seat its level. The free game takes no profile
it does not offer (`FreeGameSetup.SetValue`); a room's host refuses a level or a profile the list does not offer
(`NetSessionOptions.AcceptAiLevel`, `AcceptComputerValue`: no message changed).

**The slot column** [implemented, 0.4.0]. The free game's and a room's player rows show every listed slot setting of the set
(`ModSettings.IsListed`: one declared `Unlisted` is left to the mod's own screens) as a control under the row's kind and tribe,
in the mods' order (`Core.Game.Rendering.FreeGame.SlotColumn`): a switch and a list as a combo box, a number with a range as a
combo box of its steps (its offered numbers, else a step of 1, 2, 2.5 or 5 times a power of ten that makes at most 16, the
ends and the default always among them; `SlotControlKinds.Steps`), any other as an edit field; the setting's label is the
control's tip. A mod registers a control kind of its own (`SlotControlKinds.Registry`, `core.game.slotControls`:
`SlotControlKind` with `Shows`, `Element`, `Bind`), tried before the base kinds. A row sets the slot's value; one equal to the
default takes the slot's own value away, so a set-up of the defaults keeps its bytes. In a room the host sets any slot's
values (`NetSession.SetSlotValues`, a computer's too), a player its own (`SendSlotValues`); a save's room changes none. The
column's place is data: core.game's layout patch (`patches/slot-settings.xml`) adds the templates `SlotSettingsTemplate` (the
column at y 60 of a row, below the difficulty list at y 41, where the original's avatar stands, which the remake does not
draw; `spacing` 19, the step of the row's kind and tribe combos; two places), `SlotSettingCombo` (the row's own combo, `MatchmakingCombobox`), `SlotSettingEdit`,
`SlotSettingMore` and `SlotSettingsPanel` to both layouts, and a set with slot settings puts a `SlotSettings` container into
the row template of its copy of the layout. The set-ups have no edit field of their own: a free text takes the look the room
gives its own text fields, the password's and the bet's (`NormalDialog_Button` of `lobbySetupGameDialog.xml`, a framed field;
the edit field's own sprite would stand unseen on the dark row). A row shows a setting for computers only in a computer's row
alone and places its shown controls again when the slot's kind changes (`SlotColumnRow.Show`). The column holds as many
controls as its template's height has steps of its spacing, two; a row with more to show holds one and in the second place
the opener of the rest (`SlotSettingMore`, captioned `!core.game.slotcolumn.more` with their count), which opens them in a
panel of the row's frame (`containerBlack`) under the opener, over the rows below, closed by a click beside it, as a combo box
opens its list: the original's rows hold no more controls than they show, and a list that does not fit opens over what lies
below. Nothing of a row stands over the next. A set without slot settings builds the rows as before.

A setting's name is `<mod id>.<name>`: a mod declares only in its own namespace (a dotted name that starts with another
id is refused at its settings stage). `ModSettings.Get`/`Value` read startup and user settings; a match setting read
through them throws, since the profile's value differs between peers: a running match reads `World.MatchSettings`, and
the value the next match starts with is `ModSettings.GetMatchDefault` [implemented, R1 of the code review].

`user` settings may change while the game runs and announce the change; their values are kept in the profile as
`<Setting name value>` and handed to the mod at load [implemented 2026-10-15]. The options show them in the mod's
sections (below), labelled by the text key `!<mod id>.<name>`. Startup settings are shown in the same section after
the user settings, under the note `!engine.options.mods.startup`; a change is kept in the profile and applies when the
mods load again (Apply on the mods screen, or a restart). Match settings are listed in the same section, under the note
that they apply to new matches: a change is kept in the profile and is the value the next match starts with; a match
keeps its values to its end and saves, logs and checksums them (`World.MatchSettings`). Nothing changes them in a running
match [decided by the maintainer 2026-11-20: the rules need no switch in a running match]. The pre-game room has no
control for them yet. Game rules may be switched by a bool startup setting or a bool match setting (§14 item 7): a match
with the switch off does not have the layer in its rule chain; a rule's property marked `[MatchSetting]` takes the
match's value when its world is made. [implemented, sadk-remake cc7eb02; match settings e04a758] Named pieces and systems
take match settings the same way: a match with a piece's switch off does not have it in its stack, a piece's
`[MatchSetting]` property takes the match's value (each world builds the stacks that hold such a piece anew, so a piece
keeps no match state), and a system switched off is not made for the match; a system's `[StartupSetting]` and
`[MatchSetting]` properties take their values when its world makes it [0.4.0]; the match identity records the stacks with
their values and the systems it made ([mod-surface.md](mod-surface.md) P17), the match settings their values. A LAN room carries the host's match settings
to its joiners as the online room does. [implemented, sadk-remake 223d594]

**Where a mod's settings show** [implemented, sadk-remake 2026-10-25; the maintainer, 2026-10-19]: a mod chooses where
its settings go, a tab of its own or a section of its own inside an existing tab, named by the tab's id. Only the
placement changes: who owns a setting, where it is stored and its scope stay as above.
- The tabs are an entirely open registry (`OptionsRegistry`, `EngineOptions.Build`): the engine's tabs (`display`,
  `graphics`, `audio`, `keys`, `game`; [renderer.md](renderer.md) §19) and every tab a mod adds are equal, and any mod
  may put a section into any of them. Tabs stand in the order they are added: the engine's, then the mods' in load order
  (all mods' tabs before any mod's sections, so a mod may name the tab of a mod loaded after it).
- Sections stand in insertion order (the engine's, then the mods' in load order, then the engine's key bindings, so a
  mod's settings on `keys` stand above the lists of keys); no other ordering. Every section is always shown: there is
  no simple and advanced view (the maintainer, 2026-11-26). A section lists its settings in declaration order, the
  mod's user settings first, its startup settings under the startup note.
- There is no Mods tab. A mod that names no place, or names a tab no loaded mod adds, gets a tab of its own under its
  title [the remake's own default].
- By attribute, every class's `[OptionsTab]` first, then every class's `[OptionsSection]`, then the settings; a setting
  names its section (`Section`), else stands in the mod's own, or in none (`Unlisted`).
- The API, in a settings stage of code: `ModSettings.Tab(id, title)` adds a tab; `Section(id, title?, tab?)` opens a
  section that the settings declared after it (to the end of the stage) stand in; `Unlisted()` keeps the settings
  after it out of the options (stored and read as any). A section id taken already becomes `<mod id>.<id>`; a tab
  added twice is reported and its sections go to the first.
- The base game: core.game's camera and cursor settings form the section `input` (the original's INPUT group) in the
  engine's `keys` tab (titled Controls), above the key bindings; its pause band and autosave the section `game` (GAME)
  on the engine's `game` tab, after the interface; its network games' settings its own tab `multiplayer`; the lobby
  options are unlisted. core.mainmenu puts its menu background on the `game` tab.
- Both options screens are made from the registry: core.game's panel in the original's look (a section named like one
  of the original's groups takes that group's bar and title; tab buttons beyond the template's eight go on along its
  row, 90 apart [the remake's own]) and the engine's own screen without core.game (which has no key bindings).
- **The settings sections** [implemented, 0.4.0]: an item `<key>.<property>` names a setting of a section registered in
  `EngineOptions.Sections` (`SettingsSections`: the object, its owner and the prefix of its controls' names; the engine
  registers its six, `RenderSettings` .. `UpdateSettings`), and the builder, both screens and the panel find it there, not
  in a list of types. A section's key is its owner's: an engine section's its type's name (`RenderSettings.Shadows`, the
  items of 0.3), another owner's `<owner>/<element>` (`mymod/Mist.Density`), so two mods' sections of one element or one type
  name stay apart. A mod registers a section of its player's preferences through its context
  (`ModContext.AddSettingsSection`, owned by the mod and taken away when it unloads); it declares its place by its attribute
  (`[SettingsSection("Mist", "!mymod.mist", Tab = "graphics")]`: a group of all its settings, titled by its text prefix, on
  the tab named, else on the mod's own tab; `OptionsRegistry.AddSections`, after the mods' settings and before the key
  bindings). The game keeps it in `settings.xml` under `<Mod id="<mod id>">` (`GameFolderSettings.Follow`): read when the
  mod registers it, written when it changes and when the mod unloads, the element kept while the mod is not loaded. A
  section is a preference of the player's alone, never a match's value (a match's or slot's value is a match or slot
  setting of `ModSettings`).
- **What is stored** [implemented, 0.4.0; the maintainer, 2026-12-21]: the settings the player chose, an explicit choice
  equal to today's default included; an untouched setting is not stored, so a default a later version changes reaches it.
  A section's setting is chosen when the file had a valid value for it, when a control or a preset set it
  (`SettingInfo.Set`), when code that sets its property marked it (`SettingsSection.Choose`), or when it differs from its
  default as the file is written; `SettingInfo.Reset` and the engine screen's Defaults make it untouched again, and its
  attribute leaves the file. A value the file has wrong is reported, runs at its default and leaves the file at the next
  save. A file written before 0.4 holds every value: all are kept as chosen, since which the player chose cannot be told.
  The key bindings likewise: an action the player rebound is kept, one at its declaration's defaults is not
  (`InputSettings.IsBound`, `InputActions.ResetToDefault` takes it out again). A mod's settings in the profile were stored
  that way already (`ModSettings.Set`, the screen's Defaults removes them). Elements and attributes the game does not know
  survive every save.
- **Typed items** [implemented, 0.4.0]: core.game's panel makes each setting an `OptionsItem` (its descriptor, control
  name, label and a list's values with their texts; `OptionsItem.OfEngine`, `OfMod`) and shows it by the first control
  kind that takes it (`OptionsControlKinds.Of`): the kinds a mod registers on `OptionsControlKinds.Registry`
  (`OptionsControlKind`: `Shows`, its layout element made from the options layout's templates, `Bind`), then the base
  kinds: a switch, a list, a range with its typed value, a free text (a mod's other settings; an engine setting no kind
  takes is not shown). The panel binds each control by the kind that made it. The original's own controls, the window's
  size, the screen, the preset, the language, the volumes and the key bindings keep their own elements. [TODO] the
  engine's own screen (`Sadk.Game` `OptionsScreen`, without core.game) builds its mod rows by the setting's type still.

Declarations are validated: `Choice(...)` and ranged `Int`/`Float`, the attributes' defaults alike; `SetPending`/`NextValue` hold a startup
setting's next value; `TitleOf` gives the owning mod's title for its own tab and its untitled sections. [implemented
with the options panel]

**Engine settings and mod settings** [rule, implemented with the options panel]. A setting lives with the code that
reads it. What is not specific to the game is an engine setting, stored in its own element of `settings.xml`; what
only the base game's code reads is a setting of its built-in mod (`core.game.*`), stored in the profile like any mod's:

| Setting | Lives in | Why |
|---|---|---|
| resolution, display mode, screen, V-Sync, frame limit | engine `WindowSettings` | not game-specific |
| the original's eight graphics values and every renderer setting | engine `RenderSettings` | the renderer is engine code ([renderer.md](renderer.md) §19) |
| the four volumes, ambience, voice, mute in background | engine `AudioSettings` | audio buses (the match's audio is engine code) |
| language, interface font | engine (`settings.xml` language, `InterfaceSettings`) | generic UI |
| key bindings | engine `InputSettings` | generic input |
| connection type | engine `NetworkSettings` | the session code is the engine's |
| scroll speed, invert scrolling, edge scrolling, invert mouse, camera style | `core.game` | the match camera is core.game's |
| smart cursor, pause band | `core.game` | only core.game's action panel, message boxes and pause panel read them |
| autosave interval | `core.game` | core.game's match saving |
| the six lobby options | `core.game` | the original's 3D lobby belongs to this game; stored only |

**The options panel** is `core.game.options` (`engine.options` is routed to it): the original's `menuoptions.xml`
frame with `menuIngameSettings.xml`'s tab control, its tabs and groups from the registry above
([renderer.md](renderer.md) §19 lists them). A setting an original control already shows is not repeated; a page whose
groups do not fit scrolls. Every change applies at once, with no apply or cancel button; showing a value never writes
it back (the original's `LoadOptionValue` S 005e55b0 snaps slider values when the panel opens, a menu bug not
reproduced). The simulation's rules are no option: the base game's are the fixed ones (§9.4).

### 6.3 Data stage [draft]

Three sub-stages; each runs over all mods in load order before the next starts [binding]. In each sub-stage a
mod's C# part runs first (`IDataStage.Definitions` / `Updates` / `FinalFixes`), then its XML definitions
(`defs/*.xml`, §14.1: entries in the definitions sub-stage, `<Update>` elements in the updates sub-stage, the `<Update>`
elements of a `<FinalFixes>` element in the final fixes), then its Lua file (`data.lua` / `data-updates.lua` /
`data-final-fixes.lua`).

**The content model is the engine's** [implemented, the maintainer's decision 2026-10-15]: the record types
(`TribeDef`, `GoodDef`, `BuildingDef`, `PatternDef`, …, namespace `Sadk.Engine.Content`), the registry kinds and the
`properties.*` API (`Sadk.Engine.Content.Properties`) belong to the engine, not to a mod. Before any mod's data stage
the engine defines the kinds and the four configuration blocks (owner `engine`) and installs `properties` in every
data-stage Lua state, with the global naming of §6.4; a C# data stage gets the same database (`ctx.Properties`).
While a mod's step runs, the records it creates are owned by that mod. A mod that adds records therefore needs no
dependency on `core.game`; one that reads or changes base entries (a tribe that uses the base goods) requires it.

`core.game`'s definitions sub-stage runs the original's property scripts from the converted installation
([lua.md](lua.md) §3): `data.lua` with the 21 files it loads, through the engine's `properties.*` bindings, which
create and fill registry entries. Afterwards `core.game` applies what the original keeps outside the property scripts
(settings XML values that the simulation reads, §8.3) and its own C# definitions (the behaviour components the
property values configure).

Data-stage Lua sees two APIs:

- `properties.*`: the original's 243 functions with the original's semantics, plus the remake's 13
  `X_createNamed` ([lua.md](lua.md) §3.3), so a property script written for
  the original (a sadkmod `scripts\properties\*.lua` mod) runs unchanged as a mod's `data-updates.lua`. The id
  globals of the original scripts (`woodCutter`, `brauhaus`, ...) are defined in this state.
- `registry`: a reflection view over the registry's definition objects for changes the property API cannot
  express (components, new entry kinds, mod-defined fields):

```lua
local b = registry.get("building", "brauhaus")
b.Production.WorkTicks = 300
b.Production.Output["yeast"] = 1
registry.define("building", "brewery-yeast.yeastvat", { copyOf = "brauhaus", Size = "Small" })
```

Field names are the C# property names of the definition classes; values convert as int, float (single
precision), bool, string, list and map; a registry key is a string. A field that does not exist is an error
naming the mod, file and line.

### 6.4 Registry keys [draft]

- Keys are strings, unique per entry kind (`building`, `good`, `job`, `tribe`, `doodad`, `deposit`, `pattern`,
  `animal`, `sacrifice`, `sound`, `aiProfile`, ...).
- `core.game`'s keys are the global variable names the original's property scripts assign the ids to (`brauhaus`,
  `woodCutter`); how they are found is in [lua.md](lua.md) §3.3. Each entry also keeps its original id (signed
  32 bit) as data [binding].
- An entry a mod defines without an original id gets one at the freeze, so maps, saves, commands and every rule that
  keys on the id treat it like the original's entries [decided 2026-10-26]: the same scheme as a mod command's wire id
  (`CommandType.HashWireId`: FNV-1a over the key's UTF-8 bytes, top bit set), read as signed 32 bit. It is the same
  on every peer with the same mod set and does not depend on load order. A collision with another entry's id of the
  kind, or the value −1 (the original's "none"), is a load error naming both entries. Kinds the original keeps in id
  order take a mod's entries at their assigned id's place. Consumers read `RegistryEntry.Id` (always present after the
  freeze); `OriginalId` stays the original's id alone [implemented, sadk-remake round 1].
- A mod's new entries take the prefix `<mod id>.` by convention (`X_createNamed` adds it). Defining a key that
  exists is an error; changing an existing entry goes through `get`. Collisions are loud instead of silently
  overriding; a hex `X_create` over an id another mod derived from a name is a load error naming both records, not a
  takeover.
- Owners: the kinds and configuration blocks are `engine`'s, every record belongs to the mod that created it.

### 6.5 Freeze and the registry checksum [draft]

After the final fixes:

1. every reference by key (a building's job, a cost's good) is resolved to the entry; an unknown key stops loading
   with the mod and entry that named it;
2. entries get dense runtime indices per kind. The order is definition order, which for `core.game` is the original's
   record creation order; tables the original iterates in **signed id order** keep a second order list, since that
   order changes simulation results ([binding] §8, `../sim/properties-data.md` §2.1);
3. validation by each definition class (`Validate()`), e.g. a production needs a workplace;
4. the **registry checksum**: a hash over the canonical serialisation of every simulation-relevant definition field
   (presentation fields such as the gfx name excluded). Peers compare it at join; a mismatch with an identical mod
   set means a mod's data stage is not deterministic, and the message names the first differing entry. A record's
   canonical form names its type without namespace [implemented], so moving a definition type between namespaces or
   assemblies does not change the checksum; code is covered by the match set's content hashes (§9.1). The reference
   installation gives `874b7d6c…` (896 entries).

After the freeze the registry is read-only for the rest of the process.

### 6.6 Presentation documents [draft]

Presentation data is XML that other mods extend and patch: the visual descriptors ([renderer.md](renderer.md)
§5), UI layouts and UI parts ([binding] §6), the converted settings XML the original's presentation reads
(`buildings.xml`, `map_objects.xml`, `animals.xml`, `graphics.xml`, ...), localisation tables.

1. **Merge.** All files with the same logical path in all layers are merged in layer order: the root elements'
   children are concatenated; a child with the same key attribute (`id`, `name`, `key`, per document type) as an
   earlier one replaces it.
2. **Patch.** The `patches/*.xml` of every mod, in load order, file name order within a mod: XPath selects nodes,
   then `add`, `insert`, `replace`, `remove`, `setAttribute`, `removeAttribute` (the RimWorld model; [binding]
   §6 for layouts, extended here to every presentation document). A patch that matches nothing is a warning unless
   marked `optional="true"`.

**The UI theme** [implemented 2026-10-15] is a Godot `Theme`, not XML: every layer's `ui/theme.tres` is merged in
layer order (the engine's first, then the mods' in load order) into one theme (`Sadk.Presentation.Ui.UiTheme`), so a
mod ships only what it changes or adds, made in Godot's theme editor; a relative path in it names a file next to it.
It is merged again when the conversion is mounted and when a mod set loads or unloads. The engine's type variations
are constants in `ThemeVariations` (Heading, Note, ErrorText, Dialog, Hud, ModalShade, ...), so mods see them in
IntelliSense. A theme does not pass a `CanvasLayer`, so the game's layers (modes, overlays) and a view's own layers
(the map view's HUD) start with `UiTheme.Root(...)`.

**The interface font** [implemented 2026-10-15]: `<Interface font="Vector|Original">` in settings.xml (Options,
language tab). `Vector`, the default, is Instrument Serif (SIL Open Font License, shipped with its license in the
engine's `fonts/instrument-serif/`), the maintainer's choice of a free look-alike of the original's Garamond; `Original`
is the original's bitmap fonts from the language folder. The original's roles are type variations, `GaramondHead`,
`GaramondChapter`, `GaramondSubline` at 27, 17 and 15 px, with the stroke weights 0.95, 0.80 and 0.85 px and the
glyph spacing 2, 2 and 1 px (matched against the original's bitmap fonts in the same screens). They share one
`FontVariation` (widened 1.1×) and the shader `ui/text/garamond.gdshader`, which draws the original's look from the distance field:
a heavier stroke; from the outside in a brown outline, a rim (orange facing the light from the upper left, deep brown
facing away), a band (yellowish facing the light, warm gold facing away) and the body; the soft shadow. Its colours,
weight, widths and shadow are the theme's `garamond_*` items (`garamond_body`, `_highlight`, `_shade`, `_rim`, `_edge`,
`_outline`, `_weight`, `_bevel`, `_rim_width`, `_outline_width`, `_shadow_soft`), so a mod restyles them in its
`ui/theme.tres`. The values were matched to the original glyphs' colour statistics at the menu's sizes (edge
saturation and the share of dark to coloured edge pixels within a few percent). The plain roles have their own
vector styles too [implemented, sadk-remake 1fd6903]: `Body_Arial` (the default of every widget: labels, buttons,
counts) and `small_no_alias_white` (the top bar's goods counts, the diplomacy rows, statistics; the same glyph shapes in
grey) in Liberation Sans Regular at 11 px, 1 px between glyphs, with the original glyphs' face, outline and shadow
colours; `Mini_Silk` (the 5 × 7 pixel font of slider limits, timers, "!Empty") in Liberation Mono Bold at 10 px with
its 7 px advance. Liberation 2.1.5 ships under the SIL Open Font License 1.1 in `fonts/liberation/` with its licence.
Each vector font's ascent and descent are its bitmap font's `base` and `lineHeight` (`UiFonts.LineBox`), so vector and
bitmap texts sit on the same baselines. `light_system_outlined` is used only by a layout the original never loads, and
the fonts the original names only in code (`system`, `title`, `mini`, `editor`, `dark_system`, `light_system`,
`font_big_white`, `Gamertags_Garamond`) have no style until a built screen needs them. Godot spaces glyphs in whole
pixels, so `Body_Arial` runs 3 to 7 % wider than the original.
3. **Parse** into the runtime objects (visual descriptors, layouts, UI parts).

Registry entries are not XML and are never patched this way: they change in the data stage.

### 6.7 Runtime registration [draft]

Mod entry points (§7.2) register code-level extension points during step 3; step 8 resolves what needs every
registration first:

| Extension point | Resolution |
|---|---|
| systems | ordered by "before / after named system" constraints; ambiguous or cyclic orders are refused [binding §7] |
| game commands | the original's commands keep their wire ids [binding §6]; a mod's commands get ids from a hash of `<mod id>.<command name>`, checked for collisions |
| Lua libraries | registered per context (data stage, simulation, UI) — [lua.md](lua.md) §10 |
| render kinds, asset format loaders and importers (assets.md §5.2), UI parts with code | by name; a later mod replacing a name logs it |

## 7. Code mods

### 7.1 Assembly loading [draft]

- **One `AssemblyLoadContext` per mod**, collectible (the mod set can be unloaded, §9.3). It resolves the engine,
  Harmony, GodotSharp and the .NET libraries to the instances already loaded, in the context that loaded the
  engine (in an exported Godot game that is not .NET's default context), and everything else from the mod's own
  `bin/` folder, so two mods may carry different versions of the same private library. Assemblies are read into
  memory, so zip mods work the same and no file stays locked. [implemented]
- A mod references the engine through reference assemblies of the engine SDK (a NuGet package for mod authors),
  never its own copy of `GodotSharp` or `Sadk.Engine`.
- Simulation assemblies must not reference Godot: the headless runner (tests, replays, checksum comparison against
  the original, [binding] §2) loads only them. The engine checks the references at load time.
- **No ReadyToRun and no trimming** for the engine and the mods. Trimming removes code mods may need;
  ReadyToRun precompiles call sites with inlined callees, which Harmony cannot reach. Everything is JIT-compiled.
- A simulation assembly that references GodotSharp is refused with a message naming the mod [implemented].
- **Mods may define their own Godot node types** (maintainer, 2026-10-15) [implemented]. A mod project runs Godot's
  source generators as a "tools project" (`IsGodotToolsProject=true`): the method, property and signal bridges are
  generated, so `_Ready` and `_Process` overrides are called, but no `res://` script paths (a mod's files are not in
  the game's project, and the paths of two mods would collide) and no game entry point. A mod's node type becomes a
  script without a path when its first object is made; such a script is reference-counted and leaves Godot's type map
  with its last object, so the mod's code unloads once its views are freed, in editor runs and exports alike
  [tested 2026-10-15]. The mods that ship with the game build with the SDK's `Mod.props` (`src/Sdk/Mod.props`) as every
  other mod does; the base game's projects (`Sadk.Simulation`, `Sadk.Client`, `Sadk.MainMenu`) are engine projects.
- **A mod may use the types of the mods it depends on** [implemented]. Its reference to an assembly of a dependency
  (a mod's to a type another mod defines) resolves to the copy that mod loaded, so both share one type; only
  declared dependencies are searched (`Requires`, `Optional`, and theirs in turn), before the mod's own `bin/`. A mod
  never ships a dependency's assembly: its project references it with `Private="false"`, which also gives the editor
  the dependency's symbols. The resolver holds only the dependencies' ids: it lives in the mod's load context, and
  anything of the mod it held would keep that context from being collected.

### 7.2 Entry point [draft]

```csharp
public sealed class BreweryYeast : IMod
{
    public void OnLoad(ModContext ctx)
    {
        ctx.Harmony.PatchAll(typeof(BreweryYeast).Assembly);      // Harmony id = mod id
        ctx.Systems.Add<YeastSpoilageSystem>(after: "core.game.production");
        ctx.Commands.Add<DumpYeastCommand>();
        ctx.Lua.Simulation.AddLibrary("yeast", new YeastLuaLibrary());
    }
}
```

`OnLoad` runs in load order before the settings stage, so patches are in place before any engine code that they
change runs, and before the JIT has compiled callers that might inline the patched methods. Its settings have no
values yet and the registry is empty. `OnReady` [implemented, 0.4.0] runs once the whole set is loaded (step 9 of
§6.1): every setting has its value, the registry is frozen, the simulation's catalog, the presentation documents and
the intents are built and every mod's `OnLoad` has run; it is where a mod reads its settings and the registry for work
that depends on them. Both default to nothing, as `OnUnload` does; an exception in either is a load error of the mod.

**Services** [implemented, 0.4.0]: `ctx.Services` is the set's `ServiceContainer` (§14.5): the engine offers the set's
`ModSettings`, `Registry`, `VirtualFileSystem`, `RegistrySet` and, where the run has them, `AssetCache`, `TextService`,
`MapGate` and `MapAdmission`, from the load on also the `SimulationCatalog` and the `PresentationDocuments`; a mod offers
its own (`ctx.Services.Provide<IWeatherForecast>(forecast)` in `OnLoad`), which a mod that depends on it reads in
`OnReady` or takes as a constructor parameter. The classes the engine makes for a mod (modes, overlays, handlers,
listeners, registry entries declared by attribute) get their constructor parameters filled from the mod's own
`ModContext`, `IntentEmitter` and `ModLog`, then the set's services, then the mod's entry points and its other classes
(`ModObjects`). The services go with the set.

`ModContext` gives
the mod its id, its logger, its settings, its folder in the virtual file system and the registration APIs of
§6.7. A client assembly has its own entry point (`IClientMod.OnLoad(ModContext)`), called after the
simulation entry points, with the presentation registrations (render kinds, UI parts, input actions, audio). Modes,
overlays and client code read the mod set's frozen registry (`ModContext.Registry`) and its merged and patched
presentation documents (`ModContext.Documents`, set once the data stage is done) [implemented]; with them any mod
draws maps through `core.game`'s renderer (`new RenderContext(ctx)`, [renderer.md](renderer.md) §2.1). A client entry
point takes back in `OnUnload` what it gave Godot (global shader parameters, input actions), so nothing of it is left
after an in-process unload (§9.3).

### 7.3 Harmony [draft]

- The engine ships one Harmony and loads it into the shared context; mods do not bundle their own. [implemented]
  It is **HarmonyX 2.16.1** (BepInEx's fork, Harmony 2's API): Lib.Harmony 2.4.3 keeps an unloaded mod's code alive
  after `UnpatchAll` (its shared state keeps the replacement methods, which call the mod's patches), HarmonyX and
  Lib.Harmony 3.0 (release candidate) release it [tested 2026-10-15]. A test loads, patches, unloads and collects a
  mod in three rounds, so an update cannot bring the leak back unnoticed.
- At start-up the engine writes a **patch report** to the log: every patched method with the mods that patch it
  and the patch kinds (prefix, postfix, transpiler, finalizer). Two transpilers on one method are listed as a
  warning. This replaces sadkmod's "conflicts stop the game" rule, which fits fixed-address byte patches but not
  Harmony's composable patches.
- Engine code follows rules that keep it patchable: no `const` values [binding §5]; extension points are
  virtual methods or interfaces; tiny hot methods that mods are expected to change are marked
  `[MethodImpl(MethodImplOptions.NoInlining)]`.

### 7.4 Trust [draft]

Code mods run with full trust, as in RimWorld and Factorio's native-free world has no equivalent: a mod can do
anything the game process can. Therefore:

- a mod received from a peer (§9.2) that contains code (assemblies or source parts) is loaded only after the player
  confirmed it (mod id, version, content hash, which peer sent it); the confirmation is remembered per content hash;
- a map's code, its mods' and its C# scripts, runs only after the player allowed it, per content hash [implemented:
  [map-editor.md](map-editor.md) §6.3];
- source mods (§7.5) have the same full trust as built ones: the compiler gives no sandbox, and the compiled code runs
  like any mod's;
- data-only mods (no assemblies, no source parts) can be accepted automatically, as today's `AcceptServerMods=true`;
- Lua is sandboxed: no `io`, `os`, `debug`, `loadlib` ([lua.md](lua.md) §2.4).

### 7.5 Source mods [implemented 2026-10-27]

A mod may ship its C# as plain `.cs` files: no project, no build step, no SDK. The game compiles them with Roslyn when
the mod loads and loads the result like a built assembly (§7.1, §7.2): the mod's collectible context, its entry
points, unloading with Harmony unpatching and the leak check (§9.3) are the same.

- **Manifest.** Under `<Assemblies>`, `<SimulationSources name="Salzfeld">src/</SimulationSources>` and
  `<ClientSources name="Salzfeld.Client">src/Client/</ClientSources>`. Each element is one assembly named `name`
  (`A-Z a-z 0-9 . - _`; by default the mod's id, for a client part the id with `.client`) of the `.cs` files below its
  folder, a folder inside the mod, except those below a deeper folder another part names and those below a `bin/` or
  `obj/` folder (an editor's build output). The parts of a side load after its assemblies and may use them;
  simulation code loads before client code, so a client part may use the mod's simulation parts. Simulation sources
  make the mod a simulation mod (§2).
- **The compiler** (`Sadk.Engine.Mods.SourceCompiler`): Microsoft.CodeAnalysis.CSharp 5.9.0, about 10.2 MB in the
  export's `data_` folder. A part compiles as the SDK's `Mod.props` builds a project: net10.0 and C# 14, warning level
  10, nullable on, the SDK's implicit usings and preprocessor symbols, release optimisation,
  `CS1701`/`CS1702` off, deterministic.
- **References**: what a built mod's references resolve to when it loads (§7.1): the running runtime's assemblies;
  `Sadk.Engine`, `Sadk.Formats`, `Sadk.Lua`, `Sadk.Session`, the base game's `Sadk.Simulation` and HarmonyX; for a client
  part also `Sadk.Presentation`, `Sadk.Client`, `Sadk.MainMenu` and GodotSharp; the code of the mods it depends on
  (the dependency rule of §7.1; a simulation part sees only their simulation code); the mod's own code loaded before
  it; the libraries in the mod's `bin/`. In a game run from the Godot project the engine's assemblies, which Godot loads
  from their bytes, are taken from the program's folder (`AssemblyFiles`). A simulation part has no Godot: `using Godot` there is a compile error, which
  the load errors explain with a pointer to client parts; the check of §7.1 still runs on the compiled assembly.
- **Godot node types** in a client part: the game runs Godot's source generators and analyzers (the SDK's
  `sdk/analyzers/Godot.SourceGenerators.dll`, in an exported game's folder and, after a build, in the development game's)
  with the "tools project" properties of §7.1, so a node type gets its bridges and a missing `partial` is Godot's
  `GD0001` error, as in the editor. A game without them refuses a client part that defines a `GodotObject` type, naming
  the type, instead of loading a node whose `_Ready` would never be called.
- **Cache.** The build (dll and portable PDB) is kept in `<user data>/cache/mods/<id>/<name>-<key>.dll` (a map's script: `map-<name>` in place of the id); the key is a
  SHA-256 over the build rules' version, the engine version, the compiler's version, the part's side and name, every
  reference's identity (name and module version id; an image's name and content hash; the runtime as one identity of
  its version, runtime identifier and `System.Private.CoreLib`'s module version id), the analyzers' content hashes and
  every source file's path and content hash. A new engine build, a changed dependency or a changed file therefore
  compiles again; a hit reads two files and never starts the compiler, and a new build replaces the part's older one.
  Measured with the Salzfeld as a source mod (one file; headless `validate-mods`, debug build of the engine,
  2026-10-27): 1.3 s to compile in a fresh process (Roslyn's first use), 6 ms from the cache.
- **Diagnostics.** A compile error fails the mod's load, each error as `[mod] src/File.cs(line,col): error CSxxxx: …`
  among the load errors that the mods screen and `validate-mods` show; warnings go to the log. The symbols carry the
  sources, so stack traces name the mod's files and lines.
- **Multiplayer.** The content hash (§9.1) covers the simulation sources, not the build: the build is deterministic, so
  peers with the same sources on the same game version run the same code. [inferred] Peers on different systems
  compile against their own builds of the same runtime release, whose API is the same; the cache key keeps each
  machine's builds apart.
- **A map's C# script** ([map-editor.md](map-editor.md) §6.2) compiles with the same compiler, references and cache. `SourceRules` gives it usings and
  checks of its own (a pass over the syntax trees, whose findings are listed with the compiler's) and counts in the cache key.
- **Trust**: full, as for a built mod (§7.4).
- [TODO] A changed file compiles its whole part again (one to a few seconds; no incremental compilation).

The Salzfeld (§14.1) runs its whole cycle as a source mod too: sadk-remake's `SalzfeldTests` copies its package without
`bin/`, with `SaltWork.cs` under `src/`, and checks the same cycle; `SourceModTests` load, patch and unload a source mod
in three rounds (the first compiles, the next two hit the cache) and check the errors.

### 7.6 Client code and the simulation [draft]

Client code reads the simulation only through the read interfaces and the event stream of
[sim-boundary.md](sim-boundary.md) and changes it only by sending game commands. The engine cannot enforce this
against Harmony; it is a rule for mod authors, and the per-tick checksum shows a peer whose client code broke it.

## 8. What mods can change, by layer

### 8.1 Simulation

Registry entries (data stage), new components and systems (assemblies), Harmony patches on any simulation method,
Lua libraries for map scripts, new game commands. The tick order, the hex grid, the number model and the tick
rate are not abstracted [binding §4]; a mod that changes them breaks lockstep and takes responsibility
for it.

### 8.2 Presentation

- **Assets**: a file at the same logical path shadows the earlier one (texture packs, replaced models, sounds); new
  assets under the mod's own folder ([assets.md](assets.md) §5).
- **Visuals**: visual descriptors map a registry entry's gfx name to model, material, shader, render kind and
  animation set ([renderer.md](renderer.md) §5); added or patched as presentation documents (§6.6).
- **Shaders**: object shaders and the shared include files are assets, so a mod can replace one object kind's
  shader or the light model for all of them ([renderer.md](renderer.md) §7).
- **Render kinds**: new drawing techniques as C# classes registered from a client assembly
  ([renderer.md](renderer.md) §4.4). This is code registration, not a registry entry, in line with [binding] §3.
- **UI**: layouts and UI parts (XML plus patches), component panels through `IInspectable` [binding §6].
- **Audio**: sounds are assets and `sound` records; the music tables, the remake's own sounds and the interface sounds by
  role are presentation documents (`audio/music.xml`, `audio/sounds.xml`, `audio/ui.xml`); the decisions (audibility,
  emitter volume, ducking, the playlist's pick, the battle music) are presentation rules and every sound started a
  `SoundStarted` (§14.5); the audio (`AudioService`) is a service of the set and of a running match.
- **Localisation, fonts**: assets and merged tables; texts per key in a game and a map scope
  ([assets.md](assets.md) §8), maps' texts and files through overlay folders (assets.md §5.6).

### 8.3 The simulation never reads an asset [draft]

The simulation takes everything from the registry, never from an asset file. The original's simulation reads no
presentation file either as far as the documents show: it never waits for an animation
(`../sim/animation-models.md` §8), and sizes, door offsets and timings come from the property scripts. Should a value
turn up that the original's simulation takes from a presentation file (the settings XML is covered by the original's
build checksum, `../data-loading.md` §3, which makes it worth checking), `core.game` extracts it into registry data during
the data stage, where the registry checksum covers it. A texture pack or a replaced model therefore can never
desynchronise a match, and the simulation runs headless without any asset.

## 9. Mod sets in multiplayer

### 9.1 Identity [draft]

A mod in a match is `(id, version, content hash)`. The content hash covers the simulation-relevant files: the
manifest, `data/`, `defs/`, `scripts/`, the simulation assemblies and the libraries in `bin/` (not a declared client
assembly), the sources of the simulation parts (§7.5), and the values of the mod's `startup` settings. Client
assemblies and sources and assets are not covered: client-only differences are allowed. The files' part is
`ModSource.ContentHash` in sadk-remake [implemented 2026-10-27]. Which files of a mod's folder count is one table,
`ModContentKinds`: each kind (the data-stage scripts, the rest of `data/`, `defs/*.xml`, the rest of `defs/`, `scripts/`,
the libraries in `bin/`) says whether a mod with such a file is in the match set (§2) and whether the file is in the
content hash, and both decisions read it, so a new kind cannot reach one and miss the other [implemented, R1 of the code
review]. The match identity records the hashes of the match
set's mods that are not built in as its own part (`MatchIdentity.ContentHashes`, form 4), and a mod that patches
simulation code is hashed with its client code (its patches may sit there); the startup settings' values are the
identity's `StartupSettings` part [implemented, sadk-remake 3a3d690, mod-surface.md P8].

The **match set** is the list of simulation mods in load order with their identities; its hash is exchanged when
a peer joins, together with the registry checksum (§6.5) and the engine version. The join hash
(`NetSession.ContentHash`) also folds in the **lockstep build id** (`LockstepBuild.Id`, a SHA-256 over the sources of the
lockstep assemblies), so two builds whose simulation code differs do not join; it is not in saves, replays or the match
identity [implemented, sadk-remake 1ff850e].

A map's bundled mods ([assets.md](assets.md) §7.1) belong to the match set while the map is played; they travel
with the map.

### 9.2 Joining [implemented: [multiplayer.md](multiplayer.md) §4]

**A room on a map with mods** [[map-editor.md](map-editor.md) §6.3]: host and players load the map's set before the room is opened or
joined, and a room says which mods it plays with (`RoomNeeds`), so a refused player is told which mods differ instead of
`!CHECKSUM MISMATCH`.

The host's simulation set wins, as with the server mods (`server-mods` design, 2026-10-08):

1. a joiner refused over the content hash compares the host's match set (`RoomNeeds`) with its own (`RoomFetch.Wanted`,
   `MapModSet.For` with the room's set, `RoomMods`);
2. the mods it lacks, or has in another version or hash, it gets from the host on the session's file channel (assetshare,
   `AssetFetcher`, `AssetServer`): the zip `ModPack.Pack` makes, packed, resumable, checked by hash; they are stored under
   `<game folder>/mods/received/<id>-<version>-<hash>/` (§4) after their manifest's id and version are checked; a mod with
   `Transfer` = `forbidden` is not sent and the player is told the mod's name; a mod with code needs the player's confirmation
   (`MapGate`'s question, §7.4);
3. the match's set is then the host's: a received copy is the one loaded for the match (`ModCatalog.With`), and the player's
   own simulation mods the host does not play with are left out; the player's game switches to that set in the process through
   the map gate, as for a map's mods (§9.3), and joins again by itself (up to three rounds); the gates compare the registry
   checksum and match-set hash once more: any difference refuses the join.

Client-only mods of either side are untouched.

### 9.3 Changing the mod set unloads it in the process [implemented, maintainer 2026-10-15]

The maintainer chose in-process unloading over the draft's restart. A mod set (`ModSet`) is loaded and unloaded as a
whole; nothing of a mod may outlive its set:

- every registration goes through the mod's `ModContext` and carries the mod as owner: Lua libraries, asset loaders
  (a replaced loader comes back when the replacing mod goes), settings and data stages; systems, commands and render
  kinds follow the same rule when they exist;
- unloading runs in reverse load order: `OnUnload` of every entry point, registrations removed, Harmony patches
  removed by owner (`UnpatchSelf`), the mods' layers unmounted, the registry, presentation documents and asset
  cache dropped, then every mod's load context unloaded;
- **the leak check**: afterwards the engine collects and checks every context through a weak reference. A mod whose
  code is still referenced (a static event of the engine it never left, an object of it some screen still holds) is
  named; its code stays in memory until the game restarts, and the mods screen says so. Code that keeps mod objects
  must not outlive the set: a stack frame that holds a mod's object while unloading pins it, too;
- the registry is rebuilt from scratch for the new set (data stage again).

Measured in a release build (Linux, 2026-12-12; core.game, the menu, the map editor and one tool, with a map's source mod and its data mod
coming and going; `map: the mod set switched …` in the log): unloading 104–109 ms on the way into a map and 211–259 ms on the way back, loading
410–423 ms. A source mod that was not compiled before adds its compilation: 2.5 s for the first load.

A different simulation set for a match (§9.2) is the same unload-and-load; the game does not restart. A map's own mods come and go
this way [implemented: [map-editor.md](map-editor.md) §6.1]; the host switches between two frames, so no stack frame holds a
mod's object. What must outlive the set, such as the online lobby's connection, goes from the old set's overlay to the new one's
through `ctx.Maps.Handover` (`SetHandover`): objects of the engine's and the base game's types, without handlers.

### 9.4 The base game's rules [implemented, sadk-remake 1ff850e]

There is one base simulation, `core.game`, and no faithful mode (the maintainer, 2026-12-10): the original's bugs are
fixed in its rules, always on, and the original's behaviour is named as `[original-bug] S <address>` in the rule's
doc comment. A change of taste is a match setting, off by default. The remake plays only with other remakes; it does
not play with the original client. Ten fixes are core.game's own rules, one is data:

| Fix | core.game rule |
|---|---|
| Blessing of the bountiful fields doubles every farm's grain, not only `corn` | `CoreGameProductAmount` |
| a need whose building type is no entry of the good's group is admitted (olympic flames receive grouped goods) | `CoreGameGroupMembership` |
| a paved street split by a flag keeps both halves paved | `CoreGameStreetSplit` |
| a paved street without its first carrier orders one (the original orders only the second) | `CoreGameStreetUpgrade` |
| a place command places only what the sender's build menu offers (tribe, lock, construction time) | `CoreGamePlaceBuilding` |
| a fortress's plot levels its six neighbour cells, as every large plot (the original: the size mask 4 alone) | `CoreGameLevelPlot` |
| the pattern flush | `CoreGamePatternFlush` |
| soldier promotion | `CoreGameSoldierUpgrade` |
| a strike rolls against the defender's blocking chance | `CoreGameStrike` |
| a sea attack counts a ship only if it can carry the fight | the `SeaLink` base |
| a forester plants on lava ground too, whose tree type no tree of the original has (S 005477e0): the meadow's trees | `src/Base/core.game/defs/lava-ground-trees.xml` |

The names `OriginalStreetSplit`, `OriginalStreetUpgrade`, `OriginalPlaceBuilding`, `OriginalPatternFlush` and
`OriginalSoldierUpgrade` stay one release as obsolete aliases (diagnostic SADK0002). Refined's one change of taste, water
streets of any depth limited by their length, is not part of the game (the maintainer, 2026-12-10); a mod can layer it
over `net.waterStreet`. A change of taste core.game takes up becomes a core.game match setting, off by default. A profile
that names the retired mod `refined` loads with a warning. Presentation options are not part of the simulation: they stay switches
([binding] rendering §2.3), and the faithful look stays a renderer preset.

Simulation mods turn a match into a modded match (§9.1).

## 10. Saves and mods [draft]

- A save records the match set (identities and order), the registry checksum, the `startup` and `match` settings and
  the engine version, and the content hash of every mod that is not built in [implemented: `MatchIdentity`].
- Loading needs the same simulation set; otherwise the game offers to restart into it (§9.3). A newer version of a
  mod loads a save if the save's version is at least the new version's `SaveCompatible`.
- **The save of a match on a map with mods of its own** [implemented] loads the map's set first ([map-editor.md](map-editor.md) §6.1): the
  save names its map (`SaveGame.ReadStart`), and the package is asked as when the map is entered. The save has its own ground and
  state; the scripts, texts and mods are those of the package as it is now. When something is not what the save was made with, a box
  over the match says so when it starts, and the match goes on (`MatchView.NoteLoad`), what is lost first: a mod's state nothing
  reads (`World.DroppedMods`), a mod is missing (`World.MissingMods`), the package is gone (the match then runs without its script and
  mods) or changed (`LoadedMap.SinceSave`), a mod is new to the save (`World.AddedMods`), a mod has another version or other files
  (`World.ChangedMods`). The box names mods by title and version; content hashes stand in the log. A replay
  refuses a changed package, since its result would be another.
- Saved state is keyed by registry keys and component type names, never by runtime indices, so an added entry does
  not shift anything. Each component state writes a version number with its `Save` and reads older versions in
  `Load`.
- **State in an older form** [implemented]: `[Saved]` members come and go by name. State that moved (a system's table that became
  components, a system that is gone, numbered states that got names) is read by an `ISaveUpgrade` of the mod, called on every
  load after all sections were read: it takes the old section from `SaveLoad.Former(id)`. The shipped mods read their 0.3
  saves so. A section nobody reads is dropped with a warning and its mod named in the box.
- A component state of a mod that is absent is not dropped silently: the load is refused, naming the mod.
  [implemented 2026-11-11, coarsely] A save whose records do not read without its mods fails with a message naming the
  mods of its match set that are not loaded; a save that does read names them in the box, and the match runs
  on without them (`World.MissingMods`).
- **File names** [decided by the maintainer 2026-11-11; implemented]: a save is `.aav` when no mod of the match changes the
  simulation (the base game alone, or mods of the presentation only: the match set holds no mod but the built-in ones),
  and the remake's extended `.aavx` when one does (`SimulationCatalog.ExtendedBy`). Both are the original's container keyed
  as a `.aav` (renaming keeps them readable); a save name stands for one file, so saving under a name removes the same
  name under the other extension; the load panel lists both. The original is not meant to load a remake save: the `.aav` keeps the original's layout only up to the end of its
  logic part, so one reader loads both the original's saves and the remake's.
- Saves of the original (`../sim/save-format.md`, which the remake loads) store original ids; `core.game` maps them to keys
  through the original ids it keeps.

## 11. Tooling for mod authors [draft]

- **SDK** [implemented 2026-10-15]: the game's `sdk/` folder holds `Mod.props`, Godot's source generator and an
  example mod. A mod's project sets `ModId` and imports `sdk/Mod.props`; it then references the game's assemblies
  (from the exported `data_` folder, never copied), the generator (as a "tools project", §7.1; `ModUsesGodot=false`
  for simulation-only code) and the engine's assemblies, the base game's among them (`Sadk.Simulation`; for client code `Sadk.Client` and
  `Sadk.MainMenu`), and the assemblies of every other mod its `mod.xml` names as `Requires` or `Optional` (from the
  game's `mods/`, in a step the editor's design-time build runs too, so IntelliSense completes their types). A build
  copies the mod into `mods/<id>/`; `dotnet run` starts the game with the mod switched on for that run (the game's
  `--enable=<id>`; `GameArguments` and `GameEngineArguments` add the game's and Godot's options, for instance the
  installation and conversion folder when the game folder has no `settings.xml` yet). `sdk/README.md` is the guide
  for mod authors, `sdk/surface.md` the generated reference of the marked surface by mechanism, `sdk/api/migrating-0.4.md` what a mod of 0.3 changes, by symptom. **One `Mod.props`** [implemented, 0.4.0]: the same file builds a mod outside the game, the
  example, the mods that ship with the game (`src/Mods`) and a project kept in the game's `mods/<id>/` beside a source mod.
  It tells the source repository by `../Sadk.Engine/Sadk.Engine.csproj` beside it: there it references the repository's
  projects (and the game's project, so `dotnet run` builds the game first, except for the mods under `src/Mods`, which the
  game builds itself) and `dotnet run` starts the development game through the Godot editor; in a game folder it
  references the exported assemblies. A project whose folder is a folder of the game's `mods/` copies nothing (it is
  the mod there, checked by its build); every other project copies `mod.xml`, `intents.xml`, `assets/`, `patches/`,
  `defs/`, `data/`, `scripts/` and its build into `mods/<id>/`, and a project with `ModHasCode` false (a mod of data
  alone) copies its folders without a `bin/`. A mod without a project is a source mod (§7.5); the guide's "Source
  mods" section describes it.
  **The editor's view is checked** [implemented]: `tools/check-sdk.sh <game folder>` opens mod projects with Roslyn's
  `MSBuildWorkspace`, the loader of the editor's language server (a design-time build, then the compiler with the
  generators and analyzers), and compares references and diagnostics: the shipped example clean with the engine
  referenced, a misspelled `TribeDef` member exactly CS0117, a client mod with its own node type clean, the same
  without `partial` exactly Godot's GD0001, the repository's example clean. `tools/export-game.sh` runs it after
  every export; with only the SDK and the game files, a mod author's machine needs nothing else but .NET's
  reference packs. **Descriptions** [implemented]: the code's doc comments are XML (`<summary>`, `<para>`, `<c>`,
  `<code>`), every assembly writes its documentation file, and the files travel with the dlls (the mods' `bin/`, the
  export's `data_` folder, Godot's and Harmony's from their packages), so the editor shows the engine's, core.game's
  and Godot's descriptions; the check probes them. Checked with two mods built outside the repository: a tribe in C# with
  the engine's `TribeDef` (the example requires no mod since the content model moved into the engine), and a client mod
with its own node type, an overlay and a menu entry. The mods in the
  repository use the same `src/Sdk/Mod.props`; the base game is built with the game (`src/Sadk.Simulation`,
  `src/Sadk.Client`, `src/Sadk.MainMenu`, data in `src/Base`). [planned] Typed constants and emit
  helpers for the intents of the required mods (a source generator over their declarations), XML schemas for
  `mod.xml` and `intents.xml`, the mods' XML doc files next to their assemblies, a `dotnet new` template.
- **The supported surface** [decided 2026-10-26]: every type stays public, so a mod can reach anything (with HarmonyX
  where it must change it); the part mod authors can rely on across versions carries `[ModApi]` (`Sadk.Engine`),
  which the SDK guide lists and the editor shows in its descriptions. A change to a `[ModApi]` member is a breaking
  change named in the release notes; anything unmarked may change without notice. The base game's simulation has one
  namespace per folder (`Core.Game.Village`, `Core.Game.Settlers`, …), so the namespace says where a type lives.
- **Lua API reference** generated from the binding attributes ([lua.md](lua.md) §10), one page per table.
- **`Sadk.Headless validate-mods [--game-folder=] [--mod-dir=] [--enable=a,b]`** [implemented]: loads a mod set like
  the game (without client code), prints the load order, the layers, the patch report, the startup settings, every
  patched document with the patches that miss, the data-stage errors and the registry checksum, then unloads it and
  checks the leak check; exit code 1 on any problem; also usable in a mod's CI.
- **Development mode**: assets and presentation documents reload when their files change; the data stage reruns on
  request (registry rebuilt, current match ended).
- **Logs**: one log file; every line from mod code carries the mod id; Lua errors with file and line (the original
  discards them, [lua.md](lua.md) §2.7).

## 11a. The built-in base game, modes and intents [agreed with the maintainer 2026-10-15, the base game built into the engine 2026-10-22; implemented in sadk-remake d49188c and the core merge]

### 11a.1 The game is a host; the base game is built in

`Sadk.Game` and the engine are a host: the first-start conversion, the virtual file system, the registry, the mod
loader, the Lua host, the asset loaders and instantiation helpers, the intent bus with its mode host (below), and the
game's own `engine.shell` (when no mod enters a mode) and `engine.mods` (the mods screen). After the start the game
emits `engine.start`; from there the mods decide what shows. The base game is part of the engine as **built-in
mods** (maintainer's decision 2026-10-22): the host names their folders to the mod loader (`ModSource.BuiltIn`),
their data is in `<game folder>/base/<id>/` (`mod.xml`, `intents.xml`, `assets/`), and their `mod.xml` names their
assemblies. Only where their code comes from differs from a mod's: the loader takes the assemblies of those names from
the engine's load context (compiled with the game, never collected, no source parts) instead of a collectible context
of their own; from there they take a mod's path, entry points found in each assembly, the check that a simulation
assembly does not reference Godot, intents, systems and commands from their assemblies [implemented]. They are always loaded, first, are
not listed on the mods screen and never stored in a profile; everything else about them is a mod's: the id that owns
their intents, settings, systems, commands and rule layers, their place in the match set, their asset layers (directly
above the installation, below every other mod), and dependencies on them by id. Game rules stay overridable by name.

| Mod | Side | Holds |
|---|---|---|
| `core.game` | simulation + client | the game's content (it fills the engine's registry from the original's property scripts) and the logic that uses it, systems, `logic.*`, rendering and HUD, and the match networking: it behaves like a server already (lockstep, joining, the referee). Its assemblies are the engine's `Sadk.Simulation` (no Godot, namespace `Core.Game` with one sub-namespace per folder, `Core.Game.Village`, …) and `Sadk.Client` (Godot, `Core.Game.Rendering`), so another mod (a map editor) can require core.game and use its renderer. [implemented: the data stage (the original's property scripts, 892 records) and the renderer's entry point; the rest planned] |
| `core.mainmenu` | client | the main menu of `menumain.xml` over the 3D lobby village, made entirely of the panels and entries the mods declare through intents, its own included (§11a.4) [implemented]. Its assembly: `Sadk.MainMenu` (an assembly of its own: the loader reads a mod's entry points, intents and registrations from its assemblies, one mod id per assembly) |
| `core.mapeditor` | client | the map editor ([map-editor.md](map-editor.md)): the map's world standing still, edited through core.game's set-up mode (`Core.Game.Editing`, in core.game's simulation assembly), shown by core.game's renderer, its screen built from `mapeditor/screen.xml` and the open registries of `Core.MapEditor.MapEditorParts`, its menus and icons declared through intents like the main menu's entries [version 1 in progress]. Its assembly: `Sadk.MapEditor` |
| `core.lobby` | client + network | the lobby world only: the traffic while the player is in the lobby (village, chat, rooms); it starts matches through `core.game`'s intents [planned] |

The engine holds the vocabulary every mod builds on [the maintainer's decision
2026-10-15]: the content model (record types, kinds, the `properties` API, §6.3), and the world renderer base with
the shared shaders, global shader parameters and camera actions ([renderer.md](renderer.md) §2.1, the engine asset
layer of [assets.md](assets.md) §5.3a). `core.game`'s client entry point only registers its map layers; a mod adds
layers to maps with `ctx.Register(MapLayers.Registry, …)` and to other worlds with `ctx.Register(WorldLayers.Of(kind), …)`;
the entries are the mod's and go with it (§14.5).

`core.game` is the only built-in mod with simulation code, so of the base game it alone enters the match set (§9.1).
Its simulation needs no Godot, so the headless runner loads it (tests, replays, the checksum comparison, a dedicated
host) with its client code left out, as every mod's is there.

The development tools are mods in `mods/`, on by default. `tools.assetbrowser` (requires the built-in `core.mainmenu`)
adds "Asset browser" (a mode), "Check all assets" and "Write mod reference" (overlays) to the main menu's "Mods & tools" panel
(`core.mainmenu.extras`, §11a.4) [implemented]. Maps are viewed in the built-in map editor `core.mapeditor`
([map-editor.md](map-editor.md)), which adds "Map editor" there: its View menu holds the overlays of what the map
stores (grid bits, resources, deposits, blocking doodads, animals and roam ranges, spawn points, ship routes, harbours
with exits and docks, start and chest positions, ambient sounds, continents, patterns; optionally through the hills),
their legend and the cell under the cursor [implemented].

`core.game` adds "Free game" and "Load game" to the main menu's single-player panel the same way (listeners in its
`intents.xml` on `engine.start` emit `core.mainmenu.addmenuitem`), and starts a campaign map on the menu's event
`core.mainmenu.campaignmap` (§11a.4). Its `mod.xml` names `core.mainmenu` as an `Optional`
dependency, which orders the two built-in mods; the load order is `core.mainmenu` → `core.game` → every other mod
(`tools.assetbrowser`, …) [implemented, sadk-remake 636da4c; the screens in [sim-boundary.md](sim-boundary.md) §6.16].

### 11a.2 Modes, overlays, handlers, events, listeners, routes [implemented]

An **intent** is a request as plain data: a key and named parameters of type `string`, `int`, `float` or `bool`
(`core.lobby.world { frommatch: true }`). Plain data, because an intent may cross a mod-set reload, arrive over the
network or be logged; nothing of a mod travels in it. Godot signals are not used for this: they bind to live objects,
which would keep an unloaded mod's code alive (§9.3). Every intent is declared once, as one of four kinds:

| Kind | Answers its own id by | Example |
|---|---|---|
| **mode** | replacing the current mode: exactly one at a time (the main menu, the lobby world, a match). Pause or option menus are UI inside a mode | `core.mainmenu.main` |
| **overlay** | opening over the current mode. It belongs to that mode and closes when the mode is left, unless declared `keep`; a `modal` one gets a shade that takes the input below. Emitting an open overlay's id again calls `Reopen` instead of opening a second one (a minimized setup window comes back); minimizing is the overlay's own business | `tools.assetbrowser.check` |
| **handler** | running code, without a view and without leaving the mode: a command with one doer | `core.mainmenu.addmenuitem` |
| **event** | nothing: it announces that something happened; **listeners** react to it | `engine.start`, `core.game.matchended` |

**Every change of mode sweeps the managed heap** [implemented] (`MemorySweep`, `Sadk.Presentation.Diagnostics`): what
the mode just left held is dead, and a blocking collection of every generation, the large objects' heap compacted and the
finalizers run (which gives back Godot's objects only C# still held), takes it at once instead of in pauses while the
player is in the next part of the game. The host asks for it when the next mode's view is shown and runs it two frames
later: a node freed with `QueueFree` lives to the end of its frame and keeps its C# object alive with all its fields
hold, so a sweep in the frame of the change would miss it. A mode with a load of its own sweeps again at the load's
end, behind its loading screen (`MemorySweep.Now`; a match does, sim-boundary.md). The log's line:
`memory: swept after <what> in N ms, the heap A to B MB`.

A **listener** reacts to an event, when its condition holds (`when="type=network"`, `name=value` or `name!=value`,
several joined by `;`), by emitting one intent: the event's parameters that the target declares, plus constants
(`<Set>`). A listener written in C# runs its method instead, which may return the intent to emit. Whether that intent
switches the mode or runs a handler follows from its declaration. Its `id` is optional: it only lets other mods and
reports name it. A **route** sends an intent of a mode, overlay or handler somewhere else (one winner per key; events
are not routed, they are listened to).

**Two equal forms.** A mod writes its intents as C# attributes, in its `intents.xml` (at the top of the mod, next to
`mod.xml`), or both; a Lua form (registration calls) is [planned]. The loader turns the attributes into elements of the
same document, so both merge, patch and validate the same way; the same id twice within one mod is a load error.

```csharp
// core.mainmenu
[assembly: On("engine.start", Id = "core.mainmenu.boot", Emit = "core.mainmenu.main")]

public sealed class MainMenuMod : IClientMod                // the entry point keeps the menu's panels and entries
{
    [Handler("core.mainmenu.addmenuitem")]
    void AddMenuItem(MenuItem item) { … }
}
public sealed record MenuItem(string Id, string? Text = null, string? Emit = null, string? Params = null, int Order = 900,
    string? Panel = null, string? Button = null, string? Tip = null, string? Hotkey = null, string? Enabled = null);

[Mode("core.mainmenu.main")]
public sealed class MainMenuMode : Mode<MainMenuParams>     // a new object per entry; the constructor asks for
{                                                           // the entry point and the mod's context
    public MainMenuMode(MainMenuMod mod, ModContext ctx) { … }
    protected override object? Enter(MainMenuParams p) => new MainMenuView(…);   // a node type of the mod's own
}

// tools.assetbrowser
[Overlay("tools.assetbrowser.check", Modal = true)]
public sealed class CheckOverlay : Overlay<CheckParams> { … }
public sealed record CheckParams(bool Quit = false);       // the record's constructor is the parameter list
```

```xml
<!-- tools.assetbrowser: intents.xml (pure wiring, so written as data) -->
<Intents>
  <Listeners>
    <On id="tools.assetbrowser.menu.check" event="engine.start" emit="core.mainmenu.addmenuitem">
      <Set name="id" value="tools.assetbrowser.check"/>
      <Set name="panel" value="core.mainmenu.extras"/>
      <Set name="text" value="Check all assets"/>
      <Set name="emit" value="tools.assetbrowser.check"/>
      <Set name="order" value="110"/>
    </On>
  </Listeners>
</Intents>
```

The whole document has six groups; a mode, overlay or handler written in XML names its C# code (`class=`,
`method="Namespace.Type::Method"`), and the declared parameters must match the code's record (the drift check):

```xml
<Intents>
  <Modes><Mode id="mod.screen" class="Mod.ScreenMode"><Param name="map" type="string" required="true"/></Mode></Modes>
  <Overlays><Overlay id="mod.panel" class="Mod.Panel" modal="true" keep="false"/></Overlays>
  <Handlers><Handler id="mod.count" method="Mod.Entry::Count"><Param name="by" type="int" default="1"/></Handler></Handlers>
  <Events><Event id="mod.done"><Param name="ok" type="bool"/></Event></Events>
  <Listeners><On id="mod.afterMatch" event="core.game.matchended" when="type=network" emit="mod.screen"><Set name="map" value="x"/></On></Listeners>
  <Routes><Route key="other.screen" to="mod.screen"/></Routes>
</Intents>
```

Attribute forms: `[Mode]`, `[Overlay]` on a class deriving from `Mode`/`Mode<TParams>` or `Overlay`/`Overlay<TParams>`
(`Replaces = "…"` adds a route to it); `[Handler]` on a method taking nothing, an `Intent` (any parameters) or a
record; `[Event]` on the record an event carries (`Intents.Emit(new MatchEnded(…))`); `[On]` on a method or on the
assembly (pure wiring, `Emit` and `Set = new[] { "name=value" }`); `[Route(key, to)]` on the assembly. A record's
constructor parameters are the declared parameters (names in lower case, compared without regard to case); one without
a default that is not nullable is required. Modes and overlays are made new for each entry; handler and listener
methods run on the mod's one object of their class (the entry point when it is that class). Constructors may ask for
the mod's `ModContext`, `IntentEmitter`, `VirtualFileSystem`, `AssetCache`, entry point or another class of the mod.

### 11a.3 Rules [implemented]

- **Merging.** Each mod's attributes and `intents.xml` make one document of that mod. The mods' documents are merged
  in load order: a later mod's listener of the same `id` or route of the same `key` replaces the earlier one, and
  `remove="true"` takes it away. Then patches apply as to any presentation document (`<Patch file="intents.xml">`,
  §6.6), so a data-only mod can change even an attribute's listener (`SetAttribute` on its `when`, say).
- **Namespaces.** A mod declares modes, overlays, handlers and events only under its own id (`core.game.*` belongs to
  `core.game`); a listener with an id outside its namespace must replace an existing one. `engine.*` is the game's:
  `engine.start` (event, emitted after the mods load and by the mods screen's "Back"), `engine.quit { code }`,
  `engine.close { overlay }`, `engine.mods`, `engine.shell { reason }`, `engine.language { code }` (switches the
  text language, [assets.md](assets.md) §8), `engine.message { title?, text }` (a message box over any mode), `engine.mapcode` (the
  question before a map's code runs, opened by the engine), `engine.update { tag? }` (the question whether to install a newer
  release, opened by the engine in the main menu; docs/development.md "Releases"), `engine.options { tab? }` (the Options screen, a modal overlay the game
  hosts; core.mainmenu's "!SETTINGS" entry and the map view open it, [renderer.md](renderer.md) §19).
- **Dependencies.** A mod whose listener or route emits another mod's intent names that mod among its dependencies
  (`tools.assetbrowser` requires `core.mainmenu`), else a warning; the version range is the contract's version. Mods
  share no types: another mod's intent is emitted as a key and plain data, never with its record.
- **At load** (step 8): problems in a mod's own declarations are errors (the set does not load): a declaration
  without code, a class or method not found, a parameter list that differs from the record, a namespace broken, an id
  twice. A listener or route that names an intent nobody declares is a warning and is left out. `validate-mods`
  prints the table; a headless run does not load client code, so the ids of mods with client code are not checked
  there.
- **The bus.** `Emit` only queues; the game processes the queue once a frame, so a mode switch never happens inside a
  button's own signal. An undeclared intent, a missing required parameter or a value of the wrong type drops the
  intent with an error naming the emitter; an undeclared parameter is a warning. Of the intents one event's listeners
  produce, all handler and overlay intents go on, but only **one mode switch**: a conditional listener's beats an
  unconditional one's, a later listener's an earlier one's; the overruled ones are logged. A mode switch closes the
  overlays that belong to the mode and leaves it (`Exit`) before the next enters. A mode or overlay whose code throws
  is logged; a mode that fails falls back to `engine.shell`, as does an `engine.start` that enters no mode. A handler
  or listener that throws is logged and the rest goes on. More than 256 intents in one frame wait for the next; a queue
  sixteen times that is dropped as a loop.
- **Unloading.** Before the mod set unloads (§9.3) the bus closes the mods' overlays, leaves a mod's mode (the game's
  own `engine.mods` stays) and drops everything of the mods; the game frees their views at once, so the leak check
  finds nothing.
- **The game's options** for unattended runs: `--emit=<key>[?name=value&…][;…]` once the start has settled,
  `--press=<button text>[;…]` presses buttons as the player would, `--trace-intents` logs every intent and where it
  went, `--shot=<png>` once the intents have settled.

### 11a.4 The main menu as data [the maintainer's decision 2026-11-26; implemented in sadk-remake]

The main menu is made entirely of what the mods declare through intents; core.mainmenu's own panels and buttons are
declared the same way, by listeners in its `intents.xml` (free game and load game in core.game's), so the original's menu
is one set of entries any mod extends, replaces or takes away, and nothing of it is a branch in code. The layout
(`menumain.xml`; frontend-screens.md §3.2–§3.8) gives the looks and the places; the original's per-button actions
(`HandleButtonClicks` S 005e27c0) are intents the entries emit. Rules:

- **Panels** (`core.mainmenu.addmenupanel { id, back?, preset?, limit?, rows? }`): the layout's element of that name below
  `Banner` (`PanelMain`, `PanelSinglePlayer`, `PanelCampaign`), or a panel made as `PanelSinglePlayer` is for any other
  id. A layout panel no declaration names is not built. `back` is where `core.mainmenu.back` goes from it
  (`GoBackPanel` S 005dfc00; default `PanelMain`), `preset` the lobby camera preset showing it cuts to (`SwitchPanel`
  S 005df8b0; −1 none). core.mainmenu declares the original's three (preset 0, 1, none; the campaign panel back to the
  single-player panel) and its own `core.mainmenu.extras` ("Mods & tools": the mods screen and the tools' entries).
- **Entries** (`core.mainmenu.addmenuitem { id, text?, emit?, params?, order?, panel?, button?, tip?, hotkey?, enabled? }`):
  a button on `panel` (default `PanelMain`) that emits `emit` with `params`. `button` names a button of the layout whose
  element (look, caption, hover help, hotkey) the entry takes; `text`, `tip`, `hotkey` replace the layout's when given.
  An entry of the same id replaces the earlier; of the entries on one panel naming the same layout button the one added
  last stands (a mod takes a button over); one is taken away by removing the listener that adds it, or with
  `core.mainmenu.removemenuitem { id }`. An entry without `emit` is shown disabled (the lobby button until the lobby
  exists); `enabled` names a condition code registers (`MainMenuConditions.Register`, disposed on unload;
  core.mainmenu's `core.mainmenu.lastsave` keeps "Continue" disabled without a last save, S 005e1dfd).
- **Places.** A rows panel stacks its entries by `order` (then as added) in the layout's rows: the panel's own buttons'
  first row and spacing (`PanelMain`'s for a panel the layout lacks), so the original's set stands in the original's
  rows. The original's buttons have orders 100, 200, …, a panel's last ("Exit", "Back") 1000, and an entry without one
  900 (above the last). Rows run down to where the panel's `limit` element (`LogoSettlers`) starts to draw (its
  picture's first row that is not fully transparent); entries that do not fit scroll above the last one, which stays
  in the lowest row [the remake's own: the original's panels have a fixed set]. On a panel declared `rows=false` (the
  campaign panel) an entry stands where its layout button stands; one without a layout button is not shown.
- **The menu's actions** are handlers any entry may emit: `core.mainmenu.panel { id }` (`SwitchPanel`; without an open
  menu the menu opens on that panel), `core.mainmenu.back`, `core.mainmenu.credits`, `core.mainmenu.continue`
  (`ContinueLastSavegame` S 005dfef0), `core.mainmenu.exit`. The mode `core.mainmenu.main { panel? }` takes a panel id
  (or the original's numbers 0..2).
- **The campaign.** The mission tiles are the campaign's maps (`campaigns.xml`), not entries; a tile's click
  (`StartCampaignMap` S 005df2c0) is the event `core.mainmenu.campaignmap { map, resources, campaign, index }`, and
  core.game's listener `core.game.campaignmap` turns it into `core.game.match` (map and resources pass through, the
  loading screen, the menu as the way back). A mod replaces that listener by its id or adds a conditional one for its
  own campaign.

## 12. Examples

| Goal | Level | How |
|---|---|---|
| The brewery also makes yeast | 1 | `data-updates.lua`: `registry.get("building","brauhaus").Production.Output["yeast"] = 1`, plus a `good` entry for yeast with its gfx name and a visual descriptor |
| Higher-resolution tree textures | assets | files at the same logical paths in `assets/`; client-only, no effect on multiplayer |
| A brewery panel shows its yeast stock | 2 | a component `YeastStockDef` implementing `IInspectable`; its section appears in every panel that shows the component |
| Settlers avoid swamps when pathfinding | 3 | Harmony prefix on the pathfinder's cost function in a simulation assembly; simulation mod |
| A new campaign | maps | map packages under `maps/`, with scripts using `logic.*` and the mod's `scripts/` library |
| An existing sadkmod property mod | 1 | its `scripts\properties\*.lua` as `data-updates.lua`, unchanged |

## 13. Open decisions

1. Decided 2026-10-15 (instead of the draft's restart): unloading in the process, with the leak check (§9.3).
2. Decided 2026-10-27: a mod defines registry entries in C# or in XML definitions (RimWorld style; an entry names
   a parent by key, `parent="woodCutter"`, and states only what differs); Lua stays the format of the original's
   property scripts, from which the base game's definitions are converted out of the player's installation (no game
   data is shipped). The base definitions as XML for reference are written into the player's data folder on request
   (§14.1 "The reference"), never shipped. Unifying the original's per-tribe variants of a good (`stoneBav`/`stoneScots`,
   `pretzel`/`bread`, `halberd`/`claymore`) is deferred: their original ids are in maps, saves, commands and
   checksums, which the remake keeps (§6.3; answers [binding] §13 item 1).
3. XML for manifests and every patchable presentation document; JSON only for machine-written files (§3).
4. Decided 2026-12-10: the original's bug fixes are core.game's own rules, always on; there is no `refined` mod
   (§9.4, §14 item 7).
5. Consent per content hash for received code mods; data-only mods automatic (§7.4).
6. Command ids of mod commands from a name hash (§6.7) versus a registry assigned at match start.
7. Confirm that the original's simulation reads no value from the settings XML (§8.3).

## 14. TODO: a mod-friendly engine [the maintainer's priority 2026-10-18]

The next widening, the choices still inside ported code (orders, picks, thresholds, exe constants), the stability
of the marked surface and Harmony's visibility, is planned in [mod-surface.md](mod-surface.md).

Modding is the remake's top priority (`../remake-architecture.md` §1). Today the engine is mostly a data store
(definitions, registry, property scripts) and a rendering base; the game's behaviour is closed code inside core.game.
State of `sadk-remake` a923aeb:
- `BuildingDef` is a flat port of the original's `BuildingProperty`; the component model of architecture §5
  (`ComponentDef` on the type, `ComponentState` per instance, capability interfaces) is not built.
- What a worker does is chosen by `Production.WorkingMode`, the original's 12 modes, dispatched by `switch`
  statements in core.game (`Settlers/WorkerJobs.cs`, `GathererJobs.cs`). A mod cannot add a mode.
- Placement (`Village/VillageSystem.Placement.cs`) has no rule a definition or a mod can add.
- The generic building panel (`IInspectable`, `<ComponentSections/>`, §6 of the architecture) is not built.
- What does exist: mods add `SimSystem`s by position (`[SimSystem(After, Before)]`) with their own checksum and save
  data, entries through the data stage, and Harmony on anything.

**Acceptance scenario: the Salzfeld** (the maintainer's proof of concept, 2026-10-27). A Bavarian building with the
Oxen Breeding's model (`Bavarian_Donkeybreeding`, `PB_B_Cowbreeder01`), placed only near a shore. Its worker, the
plain building helper (`good_buildingHelperBav`), walks to the water, waits there a moment (the pick-up clip stands in
for fetching water, which has no clip of its own), walks back, works for a while and then produces the Bavarians' salt
(`saltBav`, which the pretzel needs). It is very slow on purpose (balance): a cycle takes many times a salt mine's
333 + 55 ticks. It must be possible as **one small mod without Harmony**: an XML definition, one behaviour class, a
presentation patch, no client code. It goes into the SDK as the example mod and into the tests. The evaporation slots
and their panel rows of the first draft wait for components and panel sections (items 1 and 4).

Work, in this order:
1. **Components on types.** Named component types (`IComponentType`) / `ComponentState` with `Tick`, `Save`, `Load`,
   `WriteChecksum`, named by building types (later settlers, map objects); state saved and checksummed by the base game,
   not by each mod (done, §14.2).
2. **Placement rules.** A list of rules on the building definition (distance to water, terrain, neighbours, …) that the
   site check runs and that build mode shows, so valid sites appear without renderer code.
3. **Named work behaviours.** The 12 original modes become registered behaviours (core.game keeps the original's
   code and order); `Production.Behaviour` names one; a mod registers its own. The original's job steps (walk to a
   cell, search a water or resource cell, play an animation, carry, take from and put into a building) become a step
   library behaviours are built from.
4. **Panel sections.** `IInspectable` components bring their rows and buttons into the building panel (done, §14.2).
5. **Audit core.game for closed dispatch.** Every `switch` on a type, mode or kind enum is a candidate seam; each one
   becomes a registry or stays, with the reason written down.
6. **Move the mechanisms into the engine.** The frameworks of 1 to 4 live in `Sadk.Engine` (simulation side) and
   `Sadk.Presentation` (panels, build-mode display); core.game keeps the original's content and behaviours.

7. **Game rules** [implemented, sadk-remake cc7eb02]. The engine (`Sadk.Engine.Simulation`) declares decisions of
   the simulation as rules: `[Slot("area.decision")]` on a small interface whose query is a readonly record
   struct of engine vocabulary. Implementations are `[SlotImplementation]` classes in simulation assemblies, found like systems.
   One spelling marks every slot: `[Slot]` on the contract interface (a piece registry with `Pieces = true`, §14.1) and
   `[SlotImplementation]` on the class, the registry telling a rule from a piece. The old names (`[GameRule]`, `[Rule]`,
   `[NamedContract]`, `[Named]` and the attributes derived from it) are deprecated names of the same thing (SADK0005, the
   maintainer's decision of 2026-12-17): a mod written with them loads and runs, the load logs it and the game's start
   names it (`DeprecatedNames`), and they stop working in a future version. A
   parameterless constructor replaces the layer below; a constructor taking the rule interface wraps it; a class with
   both wraps when a layer is below it, else replaces (the maintainer's decision, 2026-12-17). The mod load order stacks
   them, within a mod by class full name. Rules and named implementations (§14.1) share one resolver, the engine's
   internal `SlotSet` [implemented, r3-b]: one discovery, switch, parameter injection, per-match rebuild, record and
   fingerprint; `RuleSet` and `NamedImplementations` are its two views and keep their records and diagnostics byte for
   byte (`SlotGoldenTests`). Every layer derives from the engine's `Layer<TContract>` (`Below`): a rule's layer class
   from `StackedRule<TRule>`, a named piece with steps from `StackedPiece<TSelf, TContract>`, a command's handler from
   `CommandHandler<T>`. A rule's layer class (`StrikeLayer` for `IStrikeRule`) is written by the slots' source generator
   `Sadk.Slots.Generator` [implemented, r3-b] for every `[Slot]` interface of an assembly that references it (the
   engine, core.game, a mod through the SDK's `Mod.props`), one forwarding virtual per member, unless the assembly writes a
   class of that name itself. `[SlotImplementation(Setting = "x")]` names a bool setting, startup or match,
   that switches an implementation off. Wrong shapes are load errors naming the mod (no rule interface or two, a bad
   constructor, a wrapper with nothing below it, one rule name used twice).
   - The set is resolved once per mod set, after the settings stage (`SimulationCatalog.Rules`, `World.Rules`,
     `IWorldView.Rules`); systems take each rule once (`Get<T>()`, or the handle `Slot<T>()`, a `RuleSlot<T>` with
     `Top` and `IsBase`), so a call costs one interface call, no lookup by name and no allocation (`SlotCoreTests`).
   - Rules are pure functions of their query: no match state, no randomness, no state of their own. So the
     presentation may evaluate them, and the simulation thread needs no lock. Numeric parameters read from settings
     are a later extension.
   - core.game implements every base rule as the original's rule with its bugs fixed (§9.4), with addresses; the
     original's behaviour is named `[original-bug] S <address>` in the doc comment (`Core.Game.Rules`).
   - Saves (remake part v3) and command logs (format 6) record the layers of each rule that goes beyond the base game (a
     mod's layer, or one a match setting decides; [mod-api.md](mod-api.md) U4) with the rest of the match identity
     ([sim-boundary.md](sim-boundary.md) §9.1); a load or replay with other rules warns. A rule of core.game's layers alone is
     not recorded, so a rule core.game opens changes no save. The rule set's fingerprint enters the world checksum and state
     hash only when a rule has more than one layer or a layer reads a match setting, so a match with core.game's rules alone
     writes none.
   - Mods may declare rules of their own under their id.
   - First rules: `production.productAmount` (`GetEntryWithModifiers` S 00661c50 with its literal-`corn` compare at
     S 00661c6f, `ApplyAmountDoubling` S 00663450; read by `DeliverProducts` S 00565990, `PutDownPackage::Update`
     S 0077a8e0 and the buff in `Building::Update` S 006abcf0) and `transport.groupMembership` (`SelectByArrangement`
     S 00652b70 → `ReleaseId` S 005c3220, from `SelectOrderForNode` S 00652e00; groups from `InitFromTribe`
     S 005c1370, entries by `AddEntry` S 005c38a0).
   - Further seams in core.game, candidates for rules: the sacrifice effects (`ApplyOwnEffect` S 006630b0); the
     initial group membership (`InitFromTribe`) and `ArrangementGroup.PickNext` S 005c30c0; the stock-and-age score
     (S 00651330, factor 10); `DefaultBuildingType` S 00533b20; the literal-id good rules in `GoodRulesDef`
     (TimedWhileWorked, FreeDepositNeedsNoTimer, StreetCarrier, GroundResourceOnWater, FoundOnBuildableGround).

8. **UI definitions as moddable assets** [the maintainer, 2026-10-19]. The original's layouts
   (`game/ui/layout/*.xml`) reach core.game as presentation documents, and a mod can patch them (§6.6). But each panel
   has its own reader (`PausePanelLayout.Read`, `BuildMenuLayout`, `SelectionLayout`, `OptionsLayout`, …) that picks
   out the elements it knows and builds everything else in code. A mod can move an element, change its picture or its
   text. It cannot add, remove or replace one, or bring a panel of its own, without C#. The options tabs
   (`OptionsLayout`), the HUD's widget set (`HudFrame`) and the minimap (built directly in `MatchMode`) are fixed in
   code. Wanted:
   - **One layout interpreter** in `Sadk.Presentation` that builds a node tree from any layout document. It covers the
     original's element types (frames, sprites, buttons, bars, combo boxes, sliders, tabs, lists, texts), each with its
     attributes read as the original reads them (per-element sources from Ghidra). Element types it does not know come
     from a registry of widget types that mods extend. It places elements as the original does, whole-pixel truncation
     included, so the faithful look is unchanged.
   - **Behaviour bound by name.** An element's actions and data are named intents, handlers and data bindings that
     mods register; no panel class wires up fields. core.game registers the original's (`OnItemClicked` and the rest).
   - **HUD elements and panels as registry entries** (id, layout, controller), so a mod can replace the minimap or add
     a panel by its id.
   - **The remake's own screens** (options tabs, mods screen, the free-game setup's additions) become layout documents
     in core.game's `assets/`, so they are modded the same way. The original's layouts stay the files read from the
     installation.

   Acceptance: a mod without C# moves the minimap, adds a button that sends an intent and replaces a panel's layout. A
   mod with C# replaces the minimap's view by its id.

   Built (0.4.0, mod-api.md M12): the one interpreter (`UiBuilder`) with every widget kind global (`engine.widgetKinds`),
   open widgets (`IUiWidget`), an element's `action="intent"`, fonts and button styles as registries. Open: the panels'
   own readers (`BuildMenuLayout`, `SelectionLayout`, `OptionsLayout`) still pick their elements out in code.

Constraint: the registered original behaviours run in the original's order with the original's random draws (the
regression capture holds them; every difference is a named, intended change); a mod that adds a behaviour makes the
match a modded match (§9.1).

### 14.1 The first slice [decided 2026-10-27; planned]

Items 2 and 3 with the Salzfeld as the first user (migration steps 1 and 2 of the data-driven concept: the frameworks
in the engine, core.game's behaviours wrapped coarse, as the original's code; splitting them finer comes later).

- **Named work behaviours** [implemented, sadk-remake r3-behaviours]. A work behaviour is core.game's contract
  (`Core.Game.Work.IWorkBehaviour`, `[ModApi]`; its members drive core.game's `Worker` at its `Building`, so it is not an
  engine type), implemented through the base class `WorkBehaviour` and registered by name with `[SlotImplementation("name")]`.
  The mechanism is the engine's: a class with a `[SlotImplementation("name")]` attribute (or one of its deprecated names:
  `[Named]` and the contracts' own attributes derived from it) that implements one `[Slot("registry", Pieces = true)]`
  interface is collected, as rules and systems are, into a `NamedRegistry`
  per contract owned by the simulation catalog (`SimulationCatalog.Named`), owner by owner in load order. A later mod's
  class under a name stands to the earlier one as a rule's implementation does: a public constructor taking the contract
  wraps it (the class gets that object), one without parameters replaces it, a class with both wraps when something is
  registered under the name before it, else replaces [implemented, sadk-remake b792f00]; core.game's
  overridable base classes derive from the engine's `StackedPiece<TSelf, TContract>`, whose steps run the piece below
  unless overridden and whose base-game code calls its steps on the uppermost piece, so the steps several mods override
  all take part, as hooks that call the next (replacing or wrapping a base behaviour makes the match remake-only, §9.4). One object
  of each class serves every match of the mod set: a behaviour keeps no match state. `BuildingDef.Production.Behaviour`
  names one with the parameters it reads (a `SlotUse`, as a placement rule: `<Behaviour use="mymod.saltWork"
  workTicks="3500"/>`; left out of the registry checksum while empty); when a definition names none, the original's working mode
  gives its base name (`work.foresting`, `work.mining`, `work.farming`, `work.fishing`, `work.settlerBreeding`,
  `work.catapult`, `work.producing`, `work.hunting`, `work.idling`, `work.sacrifice`, `work.animalBreeding`,
  `work.scholar`; `WorkBehaviourNames`). A type whose behaviour no mod registers is a load error of the mod set naming
  the type. The contract extends the engine's `ISlotUseCheck` (`CheckParameters(SlotUse, Registry)`, the problems of a
  use's parameters and children, none by default in `WorkBehaviour`): `WorkBehaviourNames.Check` runs it for every type
  that names its behaviour when the mod set loads and when a world starts, so a malformed use is a load error naming the
  type's owner, the type and the use, never an exception inside a tick. The contract has the decision points the original's worker passes through (`Start`: step 3 of
  `ChooseNextWork` S 0065d660; `UpdateJob`: the job's states before the worker's own in `Worker::Update` S 0065d7f0;
  `UpdateWork`, `UpdateSecondWork`, `Release`: states 0x1d, 0x1e, 0x24; `BringOutFinished`; `WorkActionKind` and
  `FinishWorking`: `NMovie::Working` S 0077eda0 / S 0077ebf0; `ProductGood`: `PickupProduct::Start` S 00777f80;
  `Progress`: `GetWorkProgress` S 0065ce80; `WorkTarget`) and the properties other code asks of a mode
  (`ScalesWithProductionSpeed`: `GetProductionDuration` S 00565ed0; `IsMine(type)`; `LimitsAnimalsInBlock`: S 00565bd0;
  `LinksDeposit`: S 0055bfb0; `HuntsAnimal`: S 0055c050; `PutsDownExtraUnits`: the transport handover's gatherer test,
  S 0077a8e0; `IsSacrifice`; `StartsInWork`: S 0065c710; `WorksAtDeposit`; `IsScholar`). The presentation reads the ones
  it needs (the info box's sacrifice, mine and scholar tests in `BuildingKind`, the minimap's sacrifice mark, the worker
  figure's work object) through the engine view `IWorkBehaviourView.TraitsOf(type)`. core.game's 12 behaviours
  (`src/Sadk.Simulation/Work/`) are the former `switch` branches moved as they were, with their addresses;
  `BuildingWorkingMode` stays the original's data value, which the computer player's port, the definition's validation,
  the product-buff test and the product-amount rules still read. The match identity records the names a mod's class stands
  under or a match setting decides (form 2, a part `Named`; mod-api.md U4) and the world checksum adds the fingerprint of every
  name only when more than one mod registered, so the base game's saves and checksums are the original's. Proof: per-tick checksums, state hashes and saves of sessions with every
  working mode byte-identical before and after.
- **The step library** [implemented, sadk-remake r3-salzfeld]: core.game's `StepBehaviour : WorkBehaviour` (`[ModApi]`,
  `src/Sadk.Simulation/Work/StepBehaviour.cs`), whose subclass plans the worker's `Job` (`Plan(in WorkContext)`, a function
  of the building's definition only) from steps: `Find(query, out target)` (a target cell by an `ITargetQuery`; the
  library's first, `TargetQueries.NearestShore(radius)`, the fisher's shore search from the entrance flag cell, the cell
  `placement.nearWater` tests for), `WalkTo(target)` (out: the worker's `LeaveBuilding`, then `MoveToCell` with the plain
  and then the free-path search, in state 0x1d; `WalkTo(JobTarget.Door)`: the gatherers' `ReturnHome` in state 0x21),
  `Act(kind, ticks)` (the worker's action timer in state 0x1d; the presentation picks the clip of the action kind:
  handling-second-half shows `Pickup`, work shows `WorkLoop0`; the simulation never names a clip), `Carry(good)` (a
  transport package in the worker's hands, `CreateCarriedPackage` S 0064cce0; a walk with it plays the good's carrying
  clip, as a carrier's), `Deliver` (the carried unit into the input stock), `Consume` (the carried unit used up, into no
  stock), `Produce(product)` (units into the output stock as `OnProductionFinished` delivers: the production event, the
  product-amount rule when the good is a product slot, the goods statistic) and `Rest(ticks)` (state 0x23); the steps
  after `Otherwise()` run instead when a step cannot be done (a find without a result, a walk that cannot start). `Start`
  plans the job, puts its state on the worker (`Worker.StepJob`) and runs it to its first step that takes time;
  `UpdateJob` runs it while the worker has it; at its end the job is dropped and the worker rests or idles outside
  (`RestOrIdleOutside`), walking home first when outside. A job's cycle time is the sum of its steps (the `Act` ticks,
  and the walks once their targets are known, a cell of a walk counted as a tick) and `Progress` is the share of that sum
  done (0 in the otherwise steps), so a step-built behaviour needs no `ProductionTime`: the ticks are its parameters,
  given on the definition and read by the behaviour, not by the engine. A behaviour that is speed-scaled has the
  production-speed factor of S 00565ed0 applied to its `Act` ticks (float32, truncated). The productivity statistic gains 0.25
  per production event and loses 0.05 every 600 ticks (`RegisterProductionEvent` S 00538460, `Statistics::Update`
  S 00537ba0): it counts products, and every original building produces well within 3000 ticks, so it reads full while
  it works. A step-built `Produce` registers one event per 600 ticks of its branch's `Act` ticks (at least one),
  counting a long work as the short cycles it stands for; no original building runs a step list, so the behaviour is
  unchanged. Steps count in integers and draw
  only the simulation's random generator. The job saves (the village's remake section, `VillageRemakeStateSystem`, a
  second record `Remake Work Jobs` v0 after `Remake Buildings`, written only while a worker has a job: per worker in
  building and slot order its id, the behaviour's name, the branch, the step, the step's phase, the timer, the done and
  current cost, the targets) and enters the checksum and state hash only while one exists, so the base game's saves and
  checksums are the original's; a load rebuilds the plan by the behaviour's name and puts the rest back. The worker's own
  record and the walks' movies are saved as for every worker. The base behaviours keep the original's data and formulas
  (`ProductionTime` as the producing timer; the gatherers' fixed progress per stage, S 0077d1f0).
- **Placement rules** [implemented, sadk-remake r3-defs]. `BuildingDef.Placement.Rules` lists rules by name with
  parameters (data: `SlotUse`, a name, its parameters as an ordered string map and its children, an ordered list of
  nested `SlotUse`s, `[OmitWhenEmpty]` so a use without children keeps its canonical form; the type behaviours take too;
  the section is `[OmitWhenEmpty]`, so the base records' canonical form and the registry checksum stay the original data's).
  A rule is the engine contract `IPlacementRule` (`Sadk.Engine.Simulation`, beside the world and map views it reads), a
  named contract (`[Slot("placement", Pieces = true)]`) registered with `[SlotImplementation("name")]` in a simulation assembly on
  the named implementations of the work behaviours (`SimulationCatalog.Named`; a later mod's registration of a name wraps
  or replaces the earlier one, the registry goes with the catalog when the set unloads, and a match records a mod's rules
  with the other named implementations, each name's stack bottom first). `GameQuery.CanPlaceBuildingTypeAt` runs a type's rules after the
  original's tests, so the place command and an upgrade see them; build mode asks them through the placement view
  (`IBuildingPlacementQueries.PlacementRulesAllow`) for the cursor's mark and the build menu opened at a cell, and the
  computer player's site test (`SearchConstructionPlace.FitsCellFlags` S 0052eab0, its candidate scan and its re-check
  before placing) asks them after the original's flags test, while
  the overlay stays the cell's construction flags (the original's icon is the cell's alone, S 006b36d0). A rule name
  no loaded mod registers, or parameters the rule refuses (`CheckParameters`), is a load error naming the building.
  First rule, core.game's `placement.nearWater(distance)`: a shore cell (`GridBits.Shore`) within the distance over
  walkable ground from the entrance cell (anchor + direction 1), the fisher's flood fill without its fish test
  (`GroundResources.SearchShore` / `NearestShoreCell`, shared with `FindFishingSpots`).
- **XML definitions** [implemented, sadk-remake r3-defs]. A mod's `defs/*.xml` (root `<Defs>`, files in ordinal name
  order) are read in each sub-stage after the mod's C# part and before its Lua file: in the definitions stage an
  element per entry kind (`<Building key="…" parent="…" type="…">`, element names matched to the kind names without
  case) defines an entry; in the updates stage `<Update kind="…" key="…">` changes an existing one in the same form; in
  the final fixes the `<Update>` elements inside a `<FinalFixes>` element of the root change entries after every mod's
  updates (anything else in it is an error) [final fixes implemented, 0.4.0].
  Attributes and children are the definition's members by name (without case), mapped with the registry's own walker,
  so a mod's subclass fields work too (`type` names a definition class of the engine or of the simulation code of the
  mods loaded so far). Scalars and references are attributes or text (a typed reference is a key, an untyped one
  `kind:key`, empty text is none); a section is a child changing only what it states; an immutable record
  (`GoodAmount`) is built from its constructor's parameters and the properties it has besides (`SacrificeEffect.Good`), the
  unstated ones kept from the value it replaces; a
  list's children (`<Item>` by convention) replace its items, `<Add>` children append by the list's own rule and
  `<Remove>` children remove the items matching what they state; a map is the same with a `key` attribute per child;
  an element mapped to a `SlotUse` takes `use` and its parameters as attributes and its children as child elements (each
  child named by its element, its attributes its parameters, recursively; `SlotUse.Source`, not walked by the registry,
  keeps the file and line for the load's errors). `parent` makes the entry a deep copy
  of an entry defined before it (any mod's), then applies the element. Every reference must name an entry by the end of
  the mod's XML of the sub-stage. Errors (an unknown kind, member, entry or key, a bad value, a parent not defined yet)
  are load errors naming mod, file, line, entry and member path. The Salzfeld adds itself to the Bavarians' buildings
  with an `<Update>`.
- **The reference** [implemented] (the maintainer's tester, 2026-12-12: "a list with all modifiable XML entries"): the guide to
  the fields, `src/Sdk/definitions.md` (shipped in `sdk/`), lists every definition type with every member a mod can state, what
  it takes, its default and the code's description of it; it is made from the types (`DefinitionGuide`), holds nothing of the
  game's data, and a test keeps it current (`DefinitionReferenceTests`; `Sadk.Headless defs --guide=…` writes it). What the
  loaded game holds is written on the player's own machine (`ModdingReference`: "Write mod reference" in the main menu's "Mods &
  tools", `tools.assetbrowser.reference`, or `Sadk.Headless defs`) into `<user data>/reference/`: every entry as an `<Update>`
  with all its values (`DefinitionWriter`; read back onto blank entries it gives the base game's registry checksum), the same
  guide with the loaded mods' types, and every XML document merged and patched, under the path a patch names.
- **The step list** [implemented, sadk-remake r4-steps]: core.game's built-in behaviour `work.steps` (`StepListWork`,
  `src/Sadk.Simulation/Work/StepListWork.cs`), a `StepBehaviour` whose `Plan` reads the definition's
  `Production.Behaviour` children in order, one `Job` builder call each (once per production section, the plan kept beside
  it and shared by every worker of the type: `StepListWork.PlanOf`), so a linear job without decisions needs no code:
  `<Find shore="n|radius"/>` (a registered query named by the step's one parameter, its value the argument: the piece
  registry `work.targetQuery`, `ITargetQueryKind`, core.game's `work.query.shore` for the word `shore`, a mod's under its own
  name, `<Find salzfeld.well="radius"/>`; `radius` the building's `WorkingRadius`; a coded `StepBehaviour`'s `Find` takes any
  `ITargetQuery`, `TargetQueries.Named(name, argument)` a registered one) [implemented, 0.4.0],
  `<WalkTo target="found|door"/>` (the last `Find`'s target, or home), `<Act kind="…" ticks="n"/>` (kinds `handlingFirstHalf`
  2, `handling` 3, `work` 4, `alternativeWork` 5 of `ActionKinds`), `<Carry good="key"/>`, `<Deliver/>`,
  `<Consume/>`, `<Produce good="key" amount="n"/>` (without `good` the building's product, its amount unless `amount` says otherwise;
  with it 1 unit unless `amount` says otherwise), `<Rest ticks="n|rest"/>` (`rest` the building's `RestTime`) and
  `<Otherwise/>` (once, with steps before and after it). Its `CheckParameters` is the same reading, collecting every
  problem: an unknown step, kind, query or good, a missing, malformed or unknown parameter, a step with children, a
  `WalkTo target="found"` without a `Find` before it, a misplaced or second `Otherwise`, each an error
  `[owner] building 'key': work behaviour work.steps: file:line: step n <Step …/>: what is wrong`. The behaviour is
  speed-scaled (`ScalesWithProductionSpeed`, one answer per behaviour as `GetProductionDuration` S 00565ed0 asks it): the
  production-speed factor shortens every `Act`, not the walks and rests. A behaviour that decides (between targets, on
  counted state) stays C#, as RimWorld's job drivers do.
- **Reacting to the game** [implemented, sadk-remake 1cb6bec]: a mod's system subscribes to the world's events in its
  `Start` (`SimSystem.On<T>`, sim-boundary.md §5.2: delivered right after the command or system that emitted them, inside
  the tick; a handler gets its type and every type derived from it, one event's handlers in subscription order, by the
  engine's one `EventDispatcher`, which the match's `MatchContext.Events` uses too; `On<T>` returns the subscription,
  disposed to stop) and acts through core.game's `[ModApi]` operations. The first one: `VillageSystem.ChangeType(building,
  type)`, `Building::SetType` S 0055c110 with the hit-point rescale as an upgrade finishes (a type without hit points,
  health 0 as the original's non-military types, takes the new type's health: the original's rescale would divide by
  0 and remove it). The SDK guide's section "Reacting to the game". Those handlers run on the simulation thread
  (sim-boundary.md §4.3) and touch no Godot object; the main thread's twin [implemented, sadk-remake 3cc8402] is the match's
  events, `MatchContext.Events.On<T>` (`MatchEvents`): every event of the published tick records after the ticks, in order,
  after the base game's consumers, where a match part changes nodes from what the events say. A mod shows what it did in the
  tick by emitting an event of its own there and handling it here. The moments that happen often (a good delivered, a need
  served, a stroke on a site) are made only while they are wanted [implemented, 0.4.0]: a handler of either side wants its
  type, a record consumer declares it (`MatchEvents.Want<T>`, `World.Interest`), and a base match makes none of them
  (mod-api.md M5). What a part needs of the world beyond its events it
  asks (`MatchContext.Ask`, a standing `MatchContext.Watch`) or takes from what the main thread has (the fixed values, the
  grid mirror, the roster `MatchContext.Players`): the main thread of a match reads no live world (sim-boundary.md §4.4;
  the SDK guide's "What a part reads of the world"; `ClientBoundaryTests.TheModsInterfaceCodeReadsNoLiveWorld` keeps the
  shipped mods to it) [implemented, P3-2 phase A].
- **Per-building recipes and `Take`** [implemented, sadk-remake 1cb6bec]: `ProductionSection.Recipe` (`<Recipe><Item
  Good="water" Amount="1"/></Recipe>`) in place of the product's costs, resolved by `ProductionSection.Inputs()` for
  every reader (`RecipeOf`, the goods arrangement, production on/off, the computer players' needs, the info box's input
  slots, the building tip); empty for every original type and then left out of the registry checksum. The step
  `<Take good="key"/>` (`Job.Take`): a unit from the input stock, requested again at once (as `StartProductionCycle`
  S 005657c0 does with the recipe); none there: the step cannot be done.
- **The Salzfeld mod** [implemented, sadk-remake r3-salzfeld; its worker data only since r4-steps; a simulation
  assembly since 2026-10-28; two kinds since 1cb6bec: the build menu offers `salzfeld.saltworksLandlocked` (no
  placement rule, recipe water, `Take`), and its code (`Salzfeld.cs`, a handler of `BuildingAdded`) turns one placed
  where the coastal type's rules allow into `salzfeld.saltworks` in the tick it was placed] (`src/Mods/Salzfeld`, `Salzfeld.csproj` against core.game's simulation, shipped in the
  game's `mods/`; the SDK guide's example of a content mod): `defs/salzfeld.xml`
  (the building, parent `oxenBreeding`, its own key `salzfeld.saltworks` and `Name` (its text key), `GfxName`
  `Saltworks`, working mode `Producing`, no produced settler, product `saltBav`, `IgnoreGoodCosts` (the salt's recipe is
  the salt mine's fish), `StockLimit` -1, `RestTime` 400, `WorkingRadius` 8, placement `placement.nearWater` 6, an
  `<Update>` adding it to the Bavarians' buildings, and its worker as the step list: `Find shore="radius"`,
  `WalkTo found`, `Act handlingFirstHalf 4`, `Carry water`, `Act handling 4` (the original's pick-up, `NMovie::Pickup`
  S 007781e0: the put-down clip, the good in hand, the pick-up clip), `WalkTo door` (with the bucket: `WalkWater`),
  `Consume`, `Act work 3500`, `Produce`, `Otherwise`, `Rest rest`),
  `patches/salzfeld.xml` (its descriptor `Bavarian_Saltworks` in `buildings.xml`: `Bavarian_Donkeybreeding`'s mesh,
  frame and doors without the oxen of its production and their sounds; its build-menu icon in `iconconfig.xml`, the Oxen
  Breeding's) and its texts (`assets/game/language/{en,de}/salzfeld.txt`: "Salt Works", "Salzfeld"). A mod of the game
  without code is a project with `ModHasCode` false that imports the SDK's `Mod.props` (none at present): its build
  mirrors the folder into the game's `mods/<id>/` (the export copies that folder as for every mod). The same job as code,
  `SaltWork : StepBehaviour` (`salzfeld.saltWork` with `handlingTicks` and `workTicks`), is the SDK guide's example of a
  coded behaviour and the tests' source-mod variant. Acceptance, in `SalzfeldTests` over the shipped package through the
  loader (MP_2P_ladybird_isle, player 0 Bavarian with god mode): placed only near water; one cycle (the shore cell, kinds 2
  and 3 for 4 ticks each there, the second from tick 92, the water in hand to the door, kind 4 for 3500 inside from tick
  190, the salt at tick 3690, the productivity full), the same from the coded
  behaviour compiled as a source mod; a save in the work phase loads and finishes the cycle tick by tick in step with the
  uninterrupted match; the computer player's site test refuses a site the rule refuses; the base game's registry
  checksum, record, saves and checksums unchanged with the mod off.

The Salzfeld's panel is the original's production info box, chosen from its data (a product with a stock); a
building's own panel is presentation, keyed by its key, never part of the definition.

Open after the slice: components with their own state (item 1, the evaporation slots), panel sections (item 4), the
other closed dispatch (settler classes, sacrifice effects, victory conditions, info boxes, actions, HUD widgets), and
splitting the base behaviours into steps.
A candidate mod for then: congestion-aware routing of packages (the maintainer's idea, 2026-10-27): a named slot
`transport.nextHop` whose base is the original's next-hop cache, wrapped by a mod whose own system keeps the smoothed
load per flag, the reservations and each package's detour budget (saved and checksummed), plus backpressure for
single-path networks.

### 14.2 The second slice [decided 2026-10-27; planned]

Items 1 and 4 (components, panel sections) and the carriers' decision points, on the pattern of the first slice: a
definition names a piece and its parameters (`SlotUse`), an implementation registers by that name on the engine's
named implementations, the base game's code moves into its base implementation unchanged.

- **Components with their own state** [implemented, sadk-remake s2-components]. A definition lists components by name
  with parameters: `Def.Components`, a list of `SlotUse` (`<Components><Component use="brewery.yeast" limit="6"/></Components>`),
  `[OmitWhenEmpty]`, so the base records' canonical form and the registry checksum stay the original data's. The typed
  sections code attaches to a definition (core.game's `GoodRulesDef` and `AiGoodRolesDef`, the rules the original ties
  to literal good ids) are data, not components: they are `Def.Attached` (`AttachedSection`, found by type with
  `TryGet<T>`), written under their old canonical name `Components` (`[CanonicalName]`), so the checksum keeps them as
  before. A component type is the engine contract `IComponentType` (`[Slot("component", Pieces = true)]`, `[ModApi]`),
  registered with `[SlotImplementation("name")]`; it checks a use's parameters at load (`ISlotUseCheck`; `ComponentTypes.Check`
  also refuses an unknown name and a name listed twice, on any kind of definition) and creates one
  `ComponentState` (`[ModApi]`: `Tick`, `Save`, `Load`, `WriteChecksum`, `WriteState`) per instance from a
  `ComponentContext` (the world, the entity, the use, the holder); integers and the simulation's random generator only.
  A state class's setting properties (`[StartupSetting]`, `[MatchSetting]`, `[SlotSetting]`) take the match's values on every
  state the type makes, as a system's do when its world makes it [implemented, 0.4.0]: the catalog finds them among the set's
  `ComponentState` classes (`SimulationCatalog.StateParameters`; one that names a setting no mod declares is a load error)
  and the store sets them right after `IComponentType.Create`, a load's states included.
  The states are kept by the engine's **component store** (`World.Components`, `ComponentStore`; below), for every kind
  of holder. The village of core.game owns the buildings' (`ComponentStore.Claim`) and makes the states when a building's construction
  completes (`IComponentType.OnConstructionSite` makes them at placement), brings them in line with the type when it
  changes (an upgrade: kept by name, the new type's made, the ones it lacks dropped) and after a load, removes them with
  the building and hands them to the new building on a change of owner (`TransferBuildingOwnership`). They live on the
  building (`Building.ComponentStates`; a work behaviour reaches them with `job.Building.Component<T>("name")`).
  `VillageRemakeStateSystem` (no new system: the match's systems list is recorded in saves) ticks them right after the
  village's update, building by building in vector order, a building's in its type's order, and saves them as a third
  record of its section, `Remake Components` v0 after `Remake Buildings` and the optional `Remake Work Jobs`, only while
  some building has one: the count of such buildings, per building in vector order its id and its count, per component
  its name and the state's own length-prefixed block, so a load that does not know a component skips it with a warning.
  The same content without the counts of buildings enters the checksum (`WriteChecksum`) and the state hash
  (`WriteState`) only while one exists. With no component anywhere every match's checksums, state hashes and saves are
  byte-identical to before (sp04_hayfield with a god player and 69 buildings, MP_2P_steinfjord with a god player,
  MP_6P_middle_of_nowhere with computer players: per-tick checksums, state hashes every 25 ticks, saves every 500; the
  regression capture holds the three).
- **The component store: state on everything that exists** [implemented, 0.4]. `ComponentStore` (engine,
  `World.Components`) holds the components of every holder (`ComponentHolder`): an entity of any kind, a player, the
  world. A component comes to a holder by its type's definition (`Def.Components` on any definition: every entity of that
  type), by its kind (`IComponentType.AttachTo`: an entity kind's name, `player` or `world`; every holder of the kind) or
  by operation (`Attach(id, name)`, `Detach`; `ComponentAttached`, `ComponentDetached`). A holder's set
  (`ComponentSet`) lists the definition's components in the definition's order, then the others by name.
  - *Life.* The store follows the world's events at their delivery: `EntityAdded` (and `PlayerAdded`) makes the holder's
    components before the event's handlers run; `EntityRemoved` (and `PlayerRemoved`) drops them after the handlers ran, so
    a handler still reads them; a removal with `RemoveReason.TypeChanged` keeps them, and the `EntityAdded` that follows
    brings them in line with the new type; so do the map editor's `Detached` (put back as `Reattached`) and a
    `Reannounced`. At the end of the world's build it follows the build's events the same way
    (a map's entities, a save's entities that the save holds no state for) and gives the world its own. A kind a system
    claims (`Claim`, `IComponentKindOwner`: core.game's buildings) follows that system instead: `Sync`, `Remove`, `Take` and
    `Give` (a building that changes hands is a new entity), `Restore` for its load.
  - *Tick.* After the last system of a tick the world ticks the states whose class overrides `ComponentState.Tick`, in
    the holders' order: the world, the players by index, the entities by kind name (ordinal) and id; a holder's in its
    set's order. The order follows from names and ids, so it needs no record in the save. A claimed kind's sets are
    ticked by their system (`ComponentSet.Tick`; the buildings' in the village's vector order, as before the store).
  - *Save and lockstep.* The sets no system claims are saved in the extension section `world.components` (`Components` v0:
    per holder its kind, id and count, per component its name and the state's own length-prefixed block), written only
    while one exists, and enter the world's own part of the lockstep check (`World.CheckParts[0]`), the state hash and
    `ComputeStateHashes`' `world` entry in the same form, only while one exists. A load reads each block into a state its
    type makes (`Restore`: listed, by kind, else attached); a component no mod of the set registers and the components of
    an entity that is not in the world are skipped with a warning.
  - *Cost.* A mod set without a component type leaves the store inactive: no work per event or tick. Otherwise an entity
    costs one dictionary read when it appears and when it goes; the tick walks an array of the ticking states that is
    rebuilt only when one comes or goes; a lookup and a tick allocate nothing (`ComponentStoreTests`).
  - *Read.* `IComponentView` answers for any entity id and any holder (the store implements it; core.game's village
    offers it as the world's view). `ComponentAction` reaches any holder's component (its kind and id, version 2).
  - *The shipped mods on it:* Archery's wounds (`archery.wounds` on a settler), Guild's planks (`guild.planks` on a
    sawmill), WarehouseBan's bans (`warehouseban.bans` on a depot), NavalCombatFix's lent ships, defence holds and waits
    (`navalcombatfix.lent`, `.hold`, `.pickup`, `.invasionWait` on a ship), BuilderProfession's promise
    (`builderprofession.promise` on a builder; his look only draws it) and Hill's victory condition (`hill.held` on a
    player: the ticks it held the hill). A victory condition keeps what it remembers of a player as a component of the
    player (`ComponentHolder.Player`), of the match as one of the world (`ComponentHolder.World`).
  - *On screen* [implemented, 0.4.0]: the rows' kinds as a registry (`core.game.componentRows`), an entity's sections in
    its info box whatever its kind, a player's in the top bar's panel, the world's beside the quest log, each asked only
    while it is shown ([mod-api.md](mod-api.md) §5.6).
- **Mod states by name** [implemented, 0.4]. A state machine of the base game that a mod's piece extends (the ship's
  ferry `navy.ferry`, mission `navy.militaryMission` and expedition `navy.expedition`, the street carrier `carrier.street`,
  the soldier `military.soldierJobs`, a mod's own settler class `NamedSettler`) takes states of the mod's own as `ModState`s: declared once by name, the mod's
  id first (`new ModState("fleet.docked")`), numbered by the name alone (`ModStates.IdOf`: 0x100 plus the low 30 bits of the
  name's FNV-1a hash), so a state's number is the same in every load order and every mod set, two mods extending one piece
  never share one, and the ship's or settler's own state field saves it in the original's four bytes with no record of
  names. The base game's states keep the original's numbers, all below 0x100. The catalog's load (`SimulationCatalog`)
  reads every static `ModState` field of a mod's simulation types and refuses a name two mods declare and two names with
  one number (`ModStateTests`); a save holding a mod state loads in it under the other load order (`NavyPieceTests`). The
  shipped mods' states: Fleet's `fleet.docked`, NavalCombatFix's `navalcombatfix.pickup` and its invasion's eight
  `navalcombatfix.invasion.*`, Heralds' `heralds.walking` and `heralds.calling`. The soldier's states are dispatched through a
  table the match builds once from the piece (`SoldierStateTable`, the mod's states declared by name beside the base game's),
  and without a mod's piece the base game's switch runs directly (`MilitarySoldierStatesTests`).
- **Grid layers** [implemented, 0.4.0; mod-api.md M7, api-15]. A mod's per-cell state of the map is a declared layer: a piece
  of `map.gridLayer` (`IGridLayerType`, usually over `GridLayerType<T>`: an unmanaged element type, `PerPlayer`, `Extent`
  cells or vertices), `[SlotImplementation("alchemy.heat")]`. The world keeps its values (`World.GridLayers`,
  `GridLayerStore`; a system takes the handle `GridLayer<T>` once), sized to the map, a plane made when it is first written
  (so a per-player layer costs memory only for the players it is written for); writes through the handle (`Set`, `Fill`,
  `Write` with the changed rectangle) mark their 16 × 16 tiles (`DirtyTiles`). The store saves the held planes in its own
  section (`world.grids`, only while one is held), writes the layers into the state hash and into parts of the lockstep's
  check of their own (`world.grids`, in pieces of 65,536 cells as the map's grids), and publishes each layer beside the map's
  grids (`GridLayerStore.Published`, which the tick driver's patcher takes), so its changes travel as grid patches and the
  main thread reads the grid mirror's copy by name (`IMapView.Layer<T>(layer, player)`, which the live map answers too, for
  the map's own grids as well). An entity kind's object layer is the grid of its name (`MapLayer.ObjectsOf(kind)`,
  `objects.<kind>`): the map's own for flag, building, street and deposit, a layer of `EntityId` a mod declares under that
  name for its kind, read by the kind with `IMapView.ObjectAt(cell, kind)` (on the live map also `MapSystem.ObjectsInRow(y,
  kind)`) and written with `MapSystem.SetObject(cell, kind, id)` and `ClearObject(cell, kind)`; core.game's own readers ask
  by the kind they mean (each the one base kind the original's code path reads; a geologist's dig reservation, which has a
  layer but no kind, stays `CellLayer.DigReservation`). A load skips a plane of a layer the set lacks, of another value size or map size, with a
  warning. A map of the remake's format keeps each layer's held planes in a section of its own (`world.grids.<layer>`, owned by
  the declaring mod), which a world built from the map starts with and the map editor's Resize moves (docs/remake/map-editor.md
  §6). The catalog refuses a layer of a type with a reference inside, one that takes a map grid's name and an object layer
  by its name that holds no `EntityId`. The listing is
  one by name: the map's own grids (the `[PublishedGrid]` classes, their values the map system's, saved in the map part as the
  original's) first, the declared layers after them. A match that declares none has no section, part or patch of them
  (`GridLayerTests`).
- **Panel sections** [implemented, sadk-remake s2-components]. A component state that implements `IInspectable`
  (`[ModApi]`) has a title (a text key) and describes rows: `ComponentText` (a text key), `ComponentBar` (a label, a value
  and its maximum, drawn as `value/maximum` and a bar), `ComponentGood` (a good and a count) and `ComponentButton` (a text
  key and an action id), and a mod's own rows drawn by the kinds of `core.game.componentRows`. The simulation evaluates
  them and the presentation reads them through the view `IComponentView.SectionsOf(holder)` (the village offers it), plain
  records, so the client stays on views (ClientBoundaryTests); every info box part has the selected entity's as
  `InfoBoxPart.Sections` with their `Holder`. The info boxes get a
  `<ComponentSections template="componentSection"/>` slot (core.game's `patches/component-sections.xml` adds it to the
  production, mine, catapult, default, store, territory, barracks, construction, ship, flag and street boxes of `menuingame.xml` and puts the
  section template `componentSection` into `templates.xml`: its margins and line heights as attributes, the elements of
  a title, a text, a value, a bar, a good's picture and a button as children); the box grows by the selected building's
  sections below the original's members and is built again when their shape changes; a box without components looks as
  before. A player's sections show in the top bar's panel, the world's beside the quest log (`patches/component-panels.xml`,
  [mod-api.md](mod-api.md) §5.6). A button sends the core.game command `ComponentAction(Entity, Component, Action, Kind)`
  (`core.game.componentaction` version 2, the holder's kind and id), validated and executed by the component type
  (`IComponentType.Validate`, `Execute`) like any command.
- **The carriers' decision points.** Named contracts in core.game with today's code as the base implementation, moved
  as it is with its addresses and proven byte-identical: `transport.flagAdmission` (may a settler put his package down
  here: `Transport_CarrierTryPlacePackageOnFlag` S 0064dae0, asked by carriers, workers and builders alike),
  `transport.nextHop` (the package's next flag: the search `GetNextHopFlagCell` S 006666d0 that the package's
  one-entry next-hop cache, `ComputeNextHop` S 0064f3a0, and the free packages' return search ask; the cache stays the
  transport's), `transport.choosePackage` (which package a carrier takes: `WaitForPackage` S 0077ac50 with
  `FindBestPackageToCarry` S 0064d7e0, and the exchange choice `FindBestSwapPackageOnFlag` S 0064d2f0), and the street
  carrier's state machine `carrier.street` (`UpdateStreetTransport` S 0065b200) as a carrier behaviour a mod can replace
  or extend: one virtual handler per state, a mod's own states numbered from 0x100. Each base implementation is a class
  with virtual steps; a mod derives from it and registers under the same name. The drop's own stack test
  (`PutDownCarriedPackage` S 0064d590) is not part of the admission: a package admitted to a full flag stays in the
  carrier's hands, so a mod that hands packages over at a full flag does it in a state of its own with the transport's
  link operations. State such a mod keeps (a congestion load per flag, an overflow slot) lives in the mod's own
  system (saved and checksummed by it, §7.2). The base game's carriers do not change.
- **Acceptance.** A test mod gives the brewery (`brauhaus`) a yeast stock component whose section shows in its info box
  (the table of §12: "A brewery panel shows its yeast stock") and whose button empties it by command (done:
  `tests/TestMods/ComponentMod`, `ComponentModTests`: the stock grows while the brewery produces, a save in between loads
  and goes on in step, the mod unloads cleanly); a test mod
  replaces `transport.flagAdmission` and changes where packages wait; with no mod, every match test's checksums and
  saves are byte-identical to before. Then the maintainer's transport ideas (the overflow slot, congestion routing)
  can be built as a mod on these seams.

### 14.3 Info boxes and actions by name [decided 2026-10-27; planned]

The in-match selection's closed sets become open registries, before the panel sections of §14.2 build on them.

- **Info boxes.** What box a selection gets is a name (`MenuSelection.Kind`; the base game's `SelectionKind.*`,
  `core.game.flag`, `core.game.production`, …, one per original kind 0..0x14). An info box type (`IInfoBox`,
  `[ModApi]`; `InfoBox` a ready implementation) gives its layout element (the original's `menuingame.xml` element, e.g.
  `infoboxProduction`, none for the attack slider's kind), its members (`BoxMember`, the constructor's table), its four
  actions by name for a selection (`SetSelectionKind` S 00616f40), its step when chosen (the attack slider's binding),
  its per-frame keep test (the boxes' `Update` closing with `ResetAndRefresh(0)`), whether it chooses again every frame
  (the sacrifice boxes), and its shown instance (`InfoBoxPart`, `[ModApi]`, one per opening): `Update` reads its content
  from the views every frame into its own fields and buffers (no content record per frame), `Build` makes its members,
  `Refresh` writes them through the view, which writes a list or a picture only when it changed. The boxes register by
  name (`InfoBoxes.Registry`, §14.5) from core.game's client entry (`OriginalInfoBoxes`, the original's
  boxes moved as they are with their addresses); a mod's entry is its own and goes with it. The
  choice is the presentation rule `selection.box` (`ISelectionBoxRule`), whose base is the original's rule
  (`SelectionRules.Compute`, `MenuSelection_ComputeSelectionKind` S 006156a0, moved as it is) and returns a name; a mod's
  layer gives its own box's name or leaves the choice to the rule below it. The base game's boxes take their actions from
  the presentation rule `selection.actions` (`ISelectionActionsRule`, base `SelectionRules.ActionsFor`). Both reach the menu
  selection and its copies on the simulation thread as `SelectionDecisions`, fetched once per match. Nothing changes on
  screen.
- **Actions.** An action of the four buttons (`SelectionAction`, `[ModApi]`) has a name (the base game's are the original's
  `g_ActionNames`, `Action_Building_Destroy`, …, which also key the layout's failure texts `<Name>_<code>`), the
  original's number where it has one, its tooltip, its icon cell (or an own picture), red or green, whether it asks for
  confirmation, its availability with the failure code for a selection (`RefreshAvailability` S 00623da0), the typed
  command it sends or its own step (`ExecuteAction` S 00623730), and the action a button shows instead (the swaps of
  6/7 and 15..20). They register by name (`SelectionActions.Registry`; `GameActions.Original` the original's 30); a box
  lists its actions by name, and a mod adds an action to any box by name (`SelectionActions.BoxActions`), which takes the
  box's first hidden buttons. No command goes by its hex id through reflection.
- **HUD widgets** [implemented 2026-10-27]. Each widget of the HUD (`HudFrame`, the original's `SetupHud` S 005ed700 reading
  `menuingame.xml`) is a HUD widget (`IHudWidget`, `[ModApi]`) registered by its layout element's name with an order
  (`HudWidgets.Registry`, §14.5, the entry the registering mod's): it builds and wires that element (where it goes, its intent, its hotkey, its per-frame refresh, what
  it takes from the match's records). The frame makes one widget per registered name its layout has, in order (the
  order is the drawing order; the base game's follow `SetupHud`'s attach order); the elements under a widget's element
  are built with it, and an element of the layout's root without a widget is left to its owner (the selection's info
  boxes, the pause bar). The base widgets are the frame's former code moved as it is; a mod adds a widget for an
  element its layout patch adds, or replaces one by name. A base widget that needs another built first names it as its
  anchor (`after:`); what the widgets reach of one another at run time they offer and ask for by interface in the
  frame's services (`HudFrame.Services`: `IMinimapHud`, `IMessagesHud`, `IGameMenuHud`, `IQuestLogHud`, `IChatHud`, …;
  `HudWidgetContext.Offer`, `HudFrame.Need`), so a replacement that offers the same interface keeps them working. The
  in-game menu's entries are a registry (`GameMenu.Registry`: text, intent, order, `OfferedWhen`, `EnabledWhen`; the base
  game's five emit `core.game.gamemenu.*`), the chat's typed commands too (`TypedCommands.Registry` by line); the intents
  that click a widget's parts for unattended runs are a handler class of their own (`HudTestHandlers`), apart from the
  frame's real intents (`HudHandlers`).

### 14.4 TODO after the refactor [the maintainer, 2026-10-27: to be done, not deferred]

The closed dispatch and seams still left after §14.1–§14.3, each on the same pattern (a name with parameters on the
definition, an implementation registered by name, the base game's code moved as it is and proven byte-identical):

- **Settler classes** [implemented, sadk-remake 6f69bbb]: a good names its class (`GoodDef.SettlerClass`, else the base
  class of its `SettlerType`); `ISettlerClass`/`[SlotImplementation]`, core.game's six as `settler.*` (the creators of
  S 00656500, the leave rule of S 005ae160, the class destructors S 0065afb0, S 0065a4e0, S 0065e600); a save reads a
  settler back by its profession's class; `NamedSettler` is a mod's base (its own states from 0x100, `[Saved]` state,
  `WalkTo`/`Act`/`GoHome`). The mod `src/Mods/Heralds` uses them.
- **Sacrifice effects** [implemented, sadk-remake 5778b7d]: effects by name (`ISacrificeEffect`, `[SlotImplementation]`,
  `NamedSacrificeEffect` with `Fire`, `Modify`, `Started`, `Ended`); core.game registers the original's effect types under
  names (`sacrifice.soldierDamage`, … `SacrificeEffectNames`, S 00660960, S 00660500, S 00663560, S 006630b0,
  S 006631e0), a definition names more in `NamedEffects`; the modifiers of the tables are a kind (§14.6): a mod's
  modifier is set by its effect and read by its rules; a tribe's `OfferedSacrifices` offer a mod's sacrifice at its
  temples.
- **Victory conditions** [implemented, sadk-remake 6f69bbb]: `IVictoryCondition` (`[SlotImplementation]`, a stacked piece:
  `Begin`, `IsEliminated`, `UpdateProgress`, `IsReached`, `Progress`, `ShowsProgress`, `UpdateLocalQuest`; S 00535d70 and its
  callees, the scenario's S 0052da20, S 0052da60, S 00535fd0); the original's modes are `victory.endless`,
  `victory.destroyAllEnemies`, `victory.conquer`, `victory.coin`, `victory.scenario`, and the rule `victory.condition` names
  a match's condition from its win condition number. The mod `src/Mods/Hill` (hold the hill). The lobby offers the conditions a
  mod set adds after the original's four (`[SlotImplementation(name), VictoryConditionTitle(…)]`) and names the choice in the set-up
  (`MatchSetup.Victory`, `VictoryConditionQuery.Chosen`; the base rule runs it unless a map script sets the scenario mode)
  [implemented, sadk-remake e284c54].
- **Soldier kinds as data** [implemented, sadk-remake 6f69bbb]: `SoldierSection.Reach` (`OfKind`, the default, `Melee`,
  `Ranged`); `IsRanged` keys the soldier's own fighting (S 007798d0, S 00779980, S 005721a0, S 005735b0, S 00576b80,
  S 00570c90, S 00572060); the kind's number is the soldier's place in the MilitaryConfig table, a building's garrison kind,
  the fight's per-kind counts and its groups. The kinds themselves are open (§14.6 "Soldier kinds"): a mod's third kind is
  garrisoned, sent and fought with; the base game's toggle, barracks and computer players keep the original's two.
- **Replaceable systems and command handlers** [implemented, sadk-remake cfd8337, 6bcb4f4]: `[SimSystem(Replaces = "…")]`
  takes a system's slot in the tick (the replaced system keeps its state, operations, save section and checksum; one
  replacement per system, a later mod replaces the replacement); command handlers by command id (`ICommandHandler`,
  `[SlotImplementation("<command id>")]`, a named implementation over the record's own `Validate`/`Execute`, stacked as every
  named piece; `CommandHandler<T>` for one command type; the command record stays data).
- **System periods and capabilities** [implemented, r3-b]: `[SimSystem(Every = N)]` runs a system's update on the ticks
  whose number is a multiple of N (the phase from `World.Tick`, which a save keeps; no counter of the system's own; N below 1
  is a load error). An interface marked `[Capability]` is served by `World.Capabilities<T>()`: every system that implements
  it, in tick order, one list per world (the engine's `IEntityProvider` is one). core.game's systems still keep their own
  period counters, which are saved state, and still find each other's services with `Systems.OfType<T>()` [TODO]: each moves
  in the round that owns its files, a counter only where the ticks it fires on are shown to be the same
  ([mod-api.md](mod-api.md) M2, M4).
- **Combat and AI formulas as rules**: strike value, hit chance, reach, the attack decision and the strength estimate
  as named game rules (`MilitarySystem.Combat`, `AiPlayer` scoring), like `production.productAmount`. The sword group's
  superiority is one [implemented, sadk-remake 5778b7d]: `military.groupSuperiority` (S 005735b0), its query carrying
  the striker's owner and the sacrifices' view. The computer players' are [implemented, sadk-remake 6f69bbb]: `ai.attack`
  (S 005a0dd0; the mode's draw stays with the attack execution), `ai.strength` (S 0059e6c0, S 0059f0b0), `ai.goodPriority`
  (S 00554bc0), `ai.producer` (S 005936e0, S 00592c40); a mod's building is built through `ai.Want(good)` (S 0058d370) and
  those rules. A computer player's AI tick is a list of named tasks [implemented, sadk-remake 71bf1b7]: `IAiTask`
  (`[SlotImplementation]`), the steps of `Player::Update` S 00582af0 as core.game's eleven base tasks in their order (`AiTaskNames`;
  the last, `ai.sacrifices`, the sacrifice manager S 0058a4a0 with the temple planner S 005a1e30, sadk-remake 4ab5478), each
  wrappable or replaceable by its name; a mod's task runs for the profiles that name it in `AiProfileDef.Tasks` (a use with
  its parameters as the profile's preferences), after the base task its attribute names, inside the tick on the world's
  random stream; `AiPlayer.TryUpgrade` is the original's per-building upgrade test. The original's `MilitaryUpgrade`
  (S 005982a0, with `AiMilitary_ChooseSoldierKind` S 0059f370) is ported with it. The AI's role finders ask
  `ai.buildingRole` by name (`AiRoleNames`, a good's roles by `AiGoodRolesDef.Has`) [implemented, 0.4.0, api-32]; the
  construction's order owners by name, the tasks' priorities, radii and limits as profile data (`AiProfileDef.Orders`,
  `.Limits`), which profile a computer slot plays (`ai.profile`) and the pure rules `ai.constructionScore`,
  `ai.militaryRanking`, `ai.siteRank`, `ai.soldierKind`, and the pieces by name of the build order (`ai.buildOrder`), the
  attack's targets (`ai.attackTargeting`) and the sacrifices' policy (`ai.sacrificePolicy`) [implemented, 0.4.0, api-32];
  open: its scoring by working mode. The strike is [implemented, sadk-remake 5e5ea68]: `military.strike`
  (`IStrikeRule`: `HitThreshold` S 007798d0, the query carrying the opponent's blocking chance as well as the striker's;
  `StrikeValue` S 005721a0; `Damage` S 00659260, a projectile's too); a mod's own shot asks it
  (`StrikeRules.HitThresholdOf`, `DamageOf`). Open: the reach (where a soldier may fight from).
- **The presentation's remaining concrete reads** [implemented, sadk-remake e952365]: the interface reads map objects,
  characters, ships, buildings and the build overlay through services (`IObjectPlaces`, `ICharacterPlaces`,
  `IBuildingPlaces`, `IBuildOverlay`; renderer.md §2.2), and the particle service hands out `IEffectHandle` and
  `IMovieHandle`. Open: shader time per renderer (the time globals are the process's, shared by a gallery's renderer).
- **Declarative panel bindings** [implemented, sadk-remake 809dc12]: a component's panel section as data,
  `<ComponentSection key="brewery.yeast" Title="!YEAST"><Rows><Bar label="…" value="{Yeast}" max="{limit}"/>…`, the rows
  (`Text`, `Bar`, `Good`, `Button`, each with `if`/`unless`) bound to the state's public properties and the use's
  parameters; it takes the place of the rows `IInspectable` describes, so a section is XML only and another mod changes it
  with an `Update`. The kind is presentation (out of the registry checksum). Open: bindings in the original's layouts
  themselves (the building boxes' own members), which need the presentation's reads as views first (the item above).
- **The maintainer's transport mod**: congestion-aware routing and the overflow slot over the §14.2 seams
  (`transport.nextHop`, `transport.flagAdmission`, `carrier.street`). The seams it needs exist [implemented, sadk-remake
  5778b7d]: `NextHopContext.Purpose` (a route or a probe), `IFlagAdmission.CanDrop`, the rule `transport.flagOverflow`
  (an overflow place beyond the six stacks, 0 in the original), the carrier's retry and swap at a refused flag as
  `StreetCarrier` virtuals (step 0x14 of S 0077a2f0); the mod `src/Mods/AntiStall` uses them.
- **The accessibility pass** (the maintainer, 2026-10-28: "a wide, sweeping change to the codebase once more to make
  things far more accessible"). Its goal is the reason the base game is a built-in mod: the engine's surface so open
  that any mod can change any other thing. Its measure: **core.game uses only what any mod can use.** Wherever the base
  game reaches private code, a closed switch, a sealed panel or a hard-coded limit, that is a hole in the surface: every
  rule replaceable by name, every moment an event, every action an opened `[ModApi]` operation, every panel and menu
  extensible, every limit data or a setting, the original's code staying the base implementation (the regression capture
  identical). The history: making the Salzfeld's second kind took about 80 lines in the engine and core.game,
  because a mod could neither react to the game (events went to the presentation only; now `World.On`) nor call what
  core.game's systems can do (their operations are private; `ChangeType` is the first opened). The pass is driven by
  the maintainer's examples of what a mod must be able to do (to come); each example becomes a test mod, and what it
  needs is opened as `[ModApi]` operations on core.game's systems (placing, removing, changing and capturing
  buildings, handing out and taking goods, spawning settlers and soldiers, starting attacks and expeditions, map
  edits) and as events where a moment has none yet, each a port of the original's code path with its address. The
  first sweep before the examples: list every system's operations a mod would call and whether the original has them as
  one function.
  The examples arrived the same day (eleven: an archery tower upgrade, a warehouse that refuses a good, several ships per
  sea route with a dock action, a radial menu with any number of buttons, a deposit-restoring sacrifice, a Scots street
  upgrade, garrison slots by soldier level, the anti-stall router and overflow slot, longer water streets, a
  first-person mode, a HUD toggle). Assessed against sadk-remake 1cb6bec: possible on the supported surface today only
  the water-street depth (`GameConfigDef.MaxWaterStreetWaterDepth`, data); on public but unmarked members the deposit
  sacrifice, most of the archery tower, the router and swaps, the first-person mode; blocked the rest. The work list,
  each item serving the ideas in brackets:
  - mechanisms: match-setting switches for named implementations, systems and components, numeric startup settings
    into rules (2, 3, 6, 8, 9); a typed component view for the client (1, 7);
  - named seams and rules (the original's code moved unchanged into the base implementation, proven byte-identical):
    `transport.returnDepot` with an `Accepts` test (2, 8); `FlagAdmission.CanDrop` and an overflow place in `FlagStacks`
    (8); the carrier's wait-and-swap decision as a `StreetCarrier` virtual and `NextHopContext.Purpose` (8);
    `net.streetUpgrade`, `movement.stepSpeed` (6); a garrison policy `IGarrisonPolicy` named by `MilitarySection` (7);
    `navy.routeCapacity`, the ship state machine as a named `navy.ferry` piece, `sacrifice.sinksShip` (3); sacrifice
    effects by name (5); optionally `streets.waterStreetCell` (9);
  - operations opened as `[ModApi]`: a projectile shot from a building and `TakeDamage` (1); `SendOut(depot, good)`, the
    good flags, `TryStreetSwap`, `ComputeNextHop` (2, 8); taking a ship off its route, sailing it to a harbour (3);
    sacrifice offers and map resources with a write that emits `MapChanged` (5); the match's client surface
    (`MatchContext`, `MapGeometry`, the renderer's camera and services, `InputActions`) (10);
  - client seams: a military-flag provider (1); the military and warehouse info-box parts and a good button's indicator
    opened (2, 7); the radial action menu with any number of buttons, pixel-identical up to four (4, base game); one
    owner of the mouse cursor, `MatchView.HideHud`, `MatchView.TakeCamera` (10, 11); a radial-menu widget for mods (7).
    The military-flag provider (`BuildingFlags.Register`), the info-box parts (`InfoBoxes.Extend` with stacking
    extensions, the store and military boxes, `UiGoodButton.SetIndicator`) and the ring widget (`UiRadialMenu`) are
    implemented [sadk-remake 7305fa7]: the garrison slots by group with a ring of levels, the warehouse's refusal and
    the archery tower's bow flag are the client parts of the mods `GarrisonSlots`, `WarehouseBan` and `Archery` (`src/Mods`).
  The radial action menu (4) is implemented [sadk-remake b25d6fe]: up to four buttons the original's panel (`btAction1..4`,
  the strip by `LayoutVisibleButtons` S 005f0df0 and its jump table S 005f0ef0, `PositionAtCursor` S 005f0880), more
  buttons on the half circle the four span (190.3°, 63.4° apart; `ActionPanelRules.Arc`) over a generated background
  (`ActionPanelArcBackground`), keys 5–0 for actions 5–10; a mod adds an action to a selection kind with
  `SelectionActions.Add` (its availability and command like the base game's). The fleet mod's client part (`src/Mods/Fleet/Client`) docks and undocks
  a ship by it and lists every ship of a sea route in the route box (`ShipBoxContent.Ships`); a sacrifice definition
  names its own icon (`SacrificeDef.IconTexture`, `IconRegion`, `SacrificeIcons.Of`) for the mods' sacrifices.
  The seams of 10 and 11 are implemented [sadk-remake b25d6fe]: `MatchView.TakeCamera(owner)` (the match camera steps
  aside until the handle is disposed), `MatchView.HideHud(reason)`, one owner of the mouse pointer
  (`CursorMode.Request(reason, Hidden|Captured)`, the camera's look-around through it), the marked `MatchContext`
  (`World`, `Renderer`, `Geometry` with heights and water, `Local`) and `InputActions` for a mod's keys; the mod
  `src/Mods/FirstPerson` (F7: walk, jump, sprint, swim and dive, the fog of war keeping you out) uses only them.
  The HUD toggle (11) is a base-game feature (F10, `core.game.hud.toggle`, the original's hidden "Hide UI" developer
  switch S 005ed700): through `HideHud` and the pointer owner it hides the panels and the mouse pointer, which the
  original's `ui.Hide UI` leaves shown (S 00491660 does not draw it).
  Steps 1 and 2 (the audit tool `Sadk.Headless audit` and the friendly foundation) are in sadk-remake 31ae102.
  **Round 1** [implemented, sadk-remake 5778b7d] covers transport and streets, military, navy, sacrifices and the map, each
  idea a mod in `src/Mods` that builds without Harmony on the `[ModApi]` surface, the regression capture identical
  (the six capture sessions' checksums, state hashes and save sections):
  - transport and streets: `transport.returnDepot` (`ReturnDepotChooser`, virtual `Accepts`; S 00557ef0), `SendOut`
    (`depot.SendOut(good)`), the good flags (`depot.PullsIn`), the overflow and carrier seams above, the rules
    `net.streetUpgrade` (S 00668e10), `movement.stepSpeed` (S 00773a40, S 00773ec0) and `net.waterStreet` (S 0052e550,
    the length asked by the street planner, S 00663bf0).
    Mods `WarehouseBan` (2), `ScotsRoads` (6), `AntiStall` (8); 9 in core.game;
  - military: the garrison policy `IGarrisonPolicy` named by `MilitarySection.Garrison` (capacity, wanted size, orders,
    surplus, fits and exchange, promotion, conquest, the computer players' threat), `military.groupSuperiority`,
    `MilitarySystem.ShootAt` (`b.ShootAt`), a non-soldier settler killed through the dying path (`Settler.Kill`). Mods
    `Archery` (1), `GarrisonSlots` (7), `HumanWave` (13);
  - navy, sacrifices and map: the rule `navy.routeCapacity` (S 005b6d30), the ship state machine as the named piece
    `navy.ferry` (S 005bb500), `ship.TakeOffRoute`, `SailTo`, `MoveTo`, `ReturnToOwnHarbour`, the event `ShipCompleted`,
    the sacrifice effects by name (above; the sink sacrifice's `Sinks` replaces the planned `sacrifice.sinksShip`),
    `MapSystem.ChangeResource(s)` announcing `MapChanged(GroundResources)`. Mods `Fleet` (3), `Alchemy` (5). Since 0.4.0
    the sacrifice checks are rules over the facts the original reads: `sacrifice.order` (S 00561240), `sacrifice.start`
    (S 00560f20), `sacrifice.abort` (S 00560ed0) and `sacrifice.research` (S 005610c0), every caller asking through the
    sacrifice system; who a sacrifice may be aimed at is `sacrifice.targets` (the original's two branches of
    `SacrificeDef.Target`, a definition's own group in `SacrificeDef.TargetGroup`), asked only while a mod layers it, the
    computer players' choice of a target included.
  A save's or log's identity lists the rules beyond the base game (mod-api.md U4); a rule one side records alone compares as
  equal while its layers are the base game's (`MatchIdentity.Compare` with `SimulationCatalog.BaseOwners`), so files from
  before a new rule, and files of before U4 that listed the base game's rules, load without a warning. Left in these
  areas: the remaining fixed decisions (the supplier search S 00557da0, a step of `transport.goodsOrders` since 0.4.0; the stack and swap tests, the catapults, the fight
  cell search, the coast and expedition queries), setters of packages, flags, fights and ships, and the systems' own
  cross-system calls turned into events.
  **Round 2** [implemented, sadk-remake 6f69bbb] covers the village, the settlers and the simulation core, the computer
  players, map scripts, statistics and victory, each area with a mod that proves it, the regression capture identical (the capture's
  checksums, state hashes and save sections; a reloaded save's whole bytes differ by the rules its remake part lists):
  - a mod's state: `[Saved]` members of its system or a `SavedComponentState` are saved by name in the save's extension
    part, loaded (an older or newer version of the state still loads) and in the checksum and state hash (`SavedFields`);
  - the village: the production cycle as the stacked named piece `village.production` (`ProductionCycle`: `CanStart`
    S 00565bd0, `Start` S 005657c0, `Duration` S 00565ed0, `Finish` S 00565f80 with `Products` S 00565990, `RequestInputs`
    S 00565a70, `RebalanceInputs` S 00565f00; the context's recipe lets a mod run the base rules over an alternative input;
    since 0.4.0 a building type names its cycle, `ProductionSection.Cycle`, and the casern branches of the same calls are
    the piece `village.training`, `TrainingCycle`, the cycle of a type that trains soldiers and names none)
    and the settler orders as `village.orders` (`SettlerOrderService`: `FindSupplier` S 00562280, `CanSupply` S 00562440,
    `Select` S 00569430 / S 00569290, `Spawn` S 005624f0, `Deliver` S 00561e20; the loop S 005626c0 stays the village's);
    since 0.4.0 the upgrade target is the rule `village.upgradeTarget` (the type's `upgrade` in core.game; asked by the
    block reason S 005670c0 and the start S 005671a0);
    since 0.4.0 a placement chooses the original's branches by its `PlaceOptions` (batch editing, the land taken quietly,
    the ground kept, the set-up; `VillageSystem.PlaceBuilding(owner, type, cell, options)`, S 0055a090, S 0055d980);
    the events `ProductsDelivered`, `SettlerOrderCreated`, `SettlerOrderServed`, `SettlerOrderRemoved`; the operations other
    systems called privately opened (construction, territory, damage and healing, stock in and out, orders, settler spawns,
    messages) with friendly forms on the building. The mod `src/Mods/Guild`. The step list's vocabulary is open: a mod's
    `[SlotImplementation]` (`IJobStepKind`: `Begin`, `Continue`, `Cost`, its parameter check) is a step by its name in a list and
    `Job.Do` in code, its progress in the job's saved phase, timer and cost [implemented, sadk-remake 89fdab3]; the library's
    own steps are core.game's step kinds under `work.step.find` … `work.step.take` (`LibrarySteps`, `JobStepKinds`), resolved
    once per world (`JobStepKindSet`), so a mod replaces or wraps a library step for every job [implemented, 0.4.0]. Left: the
    store's settler acceptance, occupancy, the stock-keeping and decay ticks;
  - the settlers and core: settler classes and soldier kinds (above); the settlers' friendly forms (`SpawnSettler`,
    `SendHome`, `Remove`, `Npc.MoveTo`, `SpawnAnimal`, `Kill`), `OnSettlerSpawned`/`OnSettlerRemoved`,
    `PlayerTable.ChangeTeam` (S 00527b30) and `Rename` (the map scripts call them), the job operations of work behaviours.
    A settler's profession changed in place [implemented, sadk-remake 86096bb]: `SettlerSystem.ChangeProfession` (the same
    id, a settler of the new good's class), `VillageSystem.TakeAsWorker`, the piece `construction.builder` (the end
    of a builder's work, S 0065e1d0) and the event `SettlerProfessionChanged`, proven by the mod `builderprofession`. The
    original never changes a settler in place: an order always makes a new settler at a depot (S 005624f0 → S 00564e00),
    and a settler that returns gives back its cost goods (S 00564eb0). A settler drawn as another profession while it
    keeps its own [implemented, sadk-remake 021c9cf]: `Settler.Look`, `SettlerSystem.SetLook`, the event
    `SettlerLookChanged` and `EntityRemoved.Look`, saved and in the state hash, not in the original's checksum;
    `builderprofession` decides at dispatch as the original's order system does: the worker's missing tool is paid at the
    depot the builder leaves (S 00564360), he walks out in the worker's look, which is the whole promise, and gives the
    tool back if he enters a depot instead (S 00564eb0). Left: more than two soldier kinds (decided 2026-11-03: not now);
  - the computer players, map scripts, statistics and victory: victory conditions and the AI's rules (above); a mod's
    map-script functions in core.game's tables (`ModContext.ExtendLuaTable`); statistics series (since 0.4 a kind,
    `statistics.series`, `IStatisticSeries`, sampled on the S 00537ba0 schedule).
  Round 3, the client (ideas 4, 10, 11 and the ideas' client parts), is implemented
  [sadk-remake 7305fa7, b25d6fe].
- **Step-list fallbacks** (the maintainer, 2026-10-28) [implemented, sadk-remake 941fef4: `Job.Branches`, `JobState.Branch`
  saved in the place of the old flag; the `Take` step and the landlocked Salt Works came before]: several `<Otherwise/>` branches tried in order (a failed step
  goes to the next branch, the last one's failure ends the job; the branch index in the saved job state), and a step
  `<Take good="key"/>` that takes a unit from the building's input stock and cannot be done when it holds none. The
  carriers bring the good because the input stock asks for it (the recipe and the stock limit), never the step. First
  use: a Salt Works built where no shore is in reach takes water as an input good and works from its stock.


### 14.5 The open registries [implemented, 0.4.0]

Every place where the presentation takes parts by name is one shape, `Registry<T>` (`Sadk.Engine.Mods`), and every mod,
core.game, core.mainmenu and core.mapeditor among them, registers through the same door: its `ModContext`.

```csharp
public void OnLoad(ModContext ctx)
{
    ctx.Register(HudWidgets.Registry, "mymod.btHello", () => new HelloButton(), order: 1000);
    ctx.Register(MatchParts.Registry, "mymod.view", c => new MyView(c));
    ctx.Wrap(MapLayers.Registry, "core.game.water", below => () => new Tinted(below()));
}
```

- **A key names a registry.** A facade holds a `RegistryKey<T>` (`HudWidgets.Registry`): the registry's name
  (`core.game.hudWidgets`), its entry type, how entries of one order are listed (`RegistryTie.Name`: by name;
  `RegistryTie.Registration`: as their names were first registered) and the order of an entry registered without one
  (`DefaultOrder`). A mod's own registry is a key of its own; nothing else is declared.
- **An entry has a name, a value, an owner and an order.** The owner is the id of the mod that registered it. The
  latest registration of a name covers the earlier ones while it stands and takes the name's place in the listing; when
  it goes, the one below is back. `Wrap` registers a function over the entry of a name instead: it gets the value below
  (with the wrappers registered before it applied) and returns the value in effect; the entry keeps its owner and order.
  `after:` and `before:` put an entry right after or before the entry of another name. A key that keeps them as
  constraints of the order (`RegistryKey.Anchors = RegistryAnchors.Constraints`, the world layers') sorts its entries
  stably by their orders and their constraints: an entry without an order of its own stands right beside the one it names,
  one with an order stays at it where that keeps the constraint, else it moves just past the named entry, which stays.
  A key can refuse a registration beside the one below it (`RegistryKey.Conflict`: a shader global of another type); the
  one below stays in effect. A name nobody registers, a cycle of constraints and a refused registration are the
  registry's problems (`Registry.Problems`, `RegistrySet.Problems()`), naming the owners; the game logs them after a set
  loads (`mods: registry …`) and the renderer's report lists its layers'.
- **The owner is the lifetime.** Unloading a mod set takes every mod's entries away by its id
  (`RegistrySet.RemoveOwner`), after `OnUnload` and after what the mod handed to `ctx.Own`. A mod keeps no handle and
  cannot leak a registration. `Register` and `Wrap` return a handle all the same, for a part that takes its entry away
  earlier.
- **Scopes.** The registries of a loaded mod set are one `RegistrySet` (`ModSet.Registries`, the scope `set`), which
  the game makes before the set loads and ends after it is unloaded (`PresentationCatalog`, Sadk.Presentation). A match,
  an open map editor and the main menu's screen each open a scope inside it (`PresentationCatalog.OpenScope`: `match`,
  `editor`, `screen`): it lists the set's entries and over them what is registered in the scope
  (`MatchContext.Registries`, `EditorContext.Registries`, naming the owner), which goes when the match, the editor or
  the screen closes. A registration in the set while a scope is open reaches the scope.
- **The current scope.** The facades' read methods (`InfoBoxes.Find`, `HudWidgets.CreateAll`, `key.Current`) read
  `RegistrySet.Current`: the scope a thread chose for itself (`RegistrySet.Use`: a test, a tool), else the one the game
  made active (the set's, the open match's or editor's), else the process's own (`RegistrySet.Default`, for a run
  without a mod set). Reading takes no lock: a registry's listing is an immutable snapshot, rebuilt after a change, so
  the simulation's thread reads the info boxes' rules while the main thread registers.
- **By attribute.** A class that is one entry may say so: a `RegistryEntryAttribute` on it (`[WorldLayer(world,
  name)]`, `[MapLayer(name)]`, `[HudWidget(element)]`, each with `Order`; a world layer's with `After` and `Before`) is registered for its mod when the set loads,
  after the client entry points ran, and the class is made through the mod's `ModObjects` (constructor injection). A
  class that cannot be made is a load error naming it. The map editor's `[EditorMode(id, text)]` and
  `[EditorDialog(id, text)]` make their class for each open editor with its constructor taking the `EditorContext`. The
  attributes are for mods: a built-in mod registers its own entries in its entry point (`RendererMod.RegisterEntries`,
  `MapEditorMod.RegisterEntries`), the one door a tool or a test without a mod set calls too.
- **Services per scope.** What the parts of one renderer, one HUD frame or one match offer each other is a
  `ServiceContainer` (`Get<T>`, `Provide<T>`, `Wrap<T>`): `WorldRenderer.Services` (`RenderServices`),
  `HudFrame.Services`, `MatchContext.Services`. A mod wraps or replaces a service of every such scope with an entry of
  the scope kind's registry (`ScopeService<TScope>.Of<T>((scope, below) => …)`, returning null to leave the one in
  place): `MapServices.Registry` / `WorldServices.Of(world)` after a world's layers offered theirs, `HudServices.Registry`
  after a frame's widgets are built, `MatchServices.Registry` after the match's parts below 1000 (the base game's range)
  are installed and before the others.
- **The match through the same door.** A match is its view's context (`MatchContext`: the renderer, the HUD's root, the
  world's host, the players, the shown map) and the registered match parts, installed in order and undone in reverse: the
  base game's are entries of `MatchParts.Registry` like any mod's (`BaseMatchParts`: `core.game.feeds` 100, `.effects`
  110, `.audio` 200, `.scriptUi` 210, `.debugCommands` 300, `.camera` 310, `.autosave` 400, `.quickSave` 410,
  `.session` 420, `.build` 500, `.settings` 600, `.hud` 700, `.netInfo` 710, `.gameEnd` 720, `.environment` 800), sharing
  what they make through `MatchContext.Services` (the session's `MatchSession`, the build mode, the `MatchHud`, the
  `IMatchOutcome`). A tick record goes to its consumers in the order of `MatchEvents.Records` (`BaseRecordConsumers`:
  `core.game.mapChanges` 100, `.messages` 200, `.quests` 300, `.hud` 400, `.scriptUi` 500, `.feeds` 600, `.outcome` 700,
  `.debugCommands` 800, `.build` 900, a mod's at 1000), then to the typed handlers of `MatchEvents.On<T>`; after a frame's
  records come `MatchEvents.Frames` (`core.game.answers` 100, `.mapChanges` 200, `.hud` 300). The consumers are entries of
  the match's scope, registered by the parts that make them: a mod's part replaces one by name, wraps it, leaves it out
  or puts its own between two (`c.Events.OnRecord(name, handler, owner, after: …)`). The view's log names the parts in
  the order a close undid them (`core.game.match: closed: …`).
- **The dump.** `RegistrySet.Dump()` lists every registry with its entries as `name owner order`. The base game's is
  kept in `tests/Sadk.Tests/Mods/registries.txt` and compared by `RegistryDumpTests`; `RegistryTests` keeps the shape,
  `HudWidgetTests` and `SelectionModTests` that a mod which keeps no handle unloads cleanly with its entries gone.

The registries, each with its key:

| Registry (key name) | Key | Entries |
|---|---|---|
| `engine.worldLayers.<world>` | `WorldLayers.Of(world)`; the map's `MapLayers.Registry` (`core.game.map`) | layer factories, lower order shown first; `after:` and `before:` are constraints of the order (`RegistryAnchors.Constraints`: a layer without an order of its own right beside the one it names, one with an order where that keeps the constraint; a missing name or a cycle reported with the owners, the layer at its order); core.game's fifteen by name in `MapLayers` (`Fog` 50 … `BuildOverlay` 700) with the constraints that are the reasons of their orders (`RendererMod.RegisterLayers`) |
| `engine.shaderGlobals` | `RenderGlobals.Registry` (`Sadk.Presentation.Rendering`) | Godot's global shader parameters by name (`ShaderGlobal`: type and default), in the process's scope the engine's (`RenderGlobals.All`, the lobby's), in the set's core.game's (`RendererMod.RegisterGlobals`) and the mods'; `ShaderGlobalServer` keeps the rendering server's declarations to them (declared while the set loads, removed when the last owner goes, held between two sets); a second declaration of a name with another type is refused (`RegistryKey.Conflict`) and reported with both owners |
| `engine.worldServices.<world>` | `WorldServices.Of(world)`, `MapServices.Registry` | services over a world's layers' |
| `engine.uiTips` | `UiTips.Providers` | the rich tips' providers by kind |
| `engine.widgetKinds` | `UiWidgetKinds.Registry` | a layout's `controltype` → a control, for every `UiBuilder`, before the interpreter's own (`UiWidgetKinds.Base`) |
| `engine.layoutFonts` | `UiLayoutFonts.Registry` | a font name the layouts give → the UI theme's variation and Garamond role, before the original's six |
| `engine.buttonStyles` | `UiButtonStyles.Registry` | a button's `type` (as text) → its caption's font, colours, alignment and place, before the original's |
| `engine.modSetConsumers` | `ModSetConsumers.Registry` (`Sadk.Engine.Mods`) | what takes a loaded set, in order (the host's at 100 to 700, a mod's at 1000 by default); released in the reverse order |
| `engine.lobbyCameraPresets` | `LobbyCameraPresets.Registry` (`Sadk.Presentation.Lobby`) | the main menu camera's presets by index (as text), before the exe's three |
| `engine.lobbyLodClasses`, `engine.lobbyGfxClasses` | `LobbyLodClasses.Registry`, `LobbyGfxClasses.Registry` | a `lod_class` → its render category, a `gfx_class` → whether it is drawn as a static mesh, before the exe's |
| `core.mainmenu.panelControllers` | `MenuPanelControllers.Registry` (`Core.MainMenu`) | the main menu panels' controllers by the name a panel declares (`controller`) |
| `engine.lobbyMaterials` | `LobbyMaterialProviders.Registry` | the lobby village's materials; the last registered is used |
| `engine.performanceSources` | `PerformanceHud.Sources` | the rows of the performance display (F3) |
| `engine.conversionKinds`, `engine.conversionIgnored` | `ConversionKinds.Registry`, `ConversionKinds.Ignored` (`Sadk.Convert`) | kinds of conversion jobs and ignore rules after the engine's own (assets.md §4.2) |
| `engine.assetKinds`, `engine.assetExtensions` | `AssetKinds.Registry`, `AssetKinds.Extensions` (`AssetKinds.AddExtension`) | asset kinds of a mod's own; extensions after a kind's own (assets.md §5.2) |
| `engine.vfsResourceFactories` | `VfsResourceFactories.Registry` (`Sadk.Presentation.Assets`) | what a `vfs://` load of a kind gives Godot (assets.md §5.3b) |
| `engine.sessionMessages` | `SessionMessages.Registry` (`Sadk.Session.Net`) | a mod's session messages by name: the record and who may send it (multiplayer.md §5 "Session messages"); a session takes the entries when it is made |
| `engine.netLinks` | `NetLinks.Registry` (`Sadk.Session.Net`) | the links a session runs on by name (multiplayer.md §2 "Links"): a host's listen and a joiner's connect; an entry under `engine.udp` or `engine.tcp` takes the engine's place, the LAN's rooms open `engine.udp` |
| `engine.commandTransports` | `CommandTransports.Registry` (`Sadk.Session`) | the mods' transports of a match's commands, in order: each wraps or replaces the transport chosen so far before the tick driver takes it (multiplayer.md §2 "Links") |
| `core.game.gameSettingsSections` | `GameSettingsSections.Registry` (`Core.Game.Rendering`) | readers of a mod's own elements of the settings files (assets.md §6.1) |
| `core.game.hudWidgets`, `core.game.hudServices` | `HudWidgets.Registry`, `HudServices.Registry` | the HUD's widgets by layout element; a frame's services |
| `core.game.gameMenu` | `GameMenu.Registry` | the in-game menu `cbMenu`'s entries (text, intent, conditions), the base game's 100..500, a mod's default 1000 |
| `core.game.typedCommands` | `TypedCommands.Registry` | the chat's typed commands by their line (offline), the base game's five cheats 100..500 |
| `core.game.matchParts`, `core.game.matchServices` | `MatchParts.Registry`, `MatchServices.Registry` | a match's parts (the base game's `BaseMatchParts` below 1000, a mod's default order 1000); a match's services |
| `core.game.matchRecords`, `core.game.matchFrames` | `MatchEvents.Records`, `MatchEvents.Frames` | a match's consumers of tick records and of frames, in the match's scope (the base game's `BaseRecordConsumers` below 1000) |
| `core.game.infoBoxes`, `core.game.infoBoxExtensions` | `InfoBoxes.Registry`, `.Extensions` | the boxes by name; a box's extensions (`BoxExtension`: the shown part and the content's reader); which box a selection opens is the presentation rule `selection.box` |
| `core.game.hoverTips` | `HoverTips.Registry` | the world hover tooltip's sources in order (`HoverTipSource`), the base game's five tests of `UpdateWorldHoverTooltip` S 005ef740 100..500; the first that answers gives the tip |
| `core.game.plotLooks` | `PlotLooks.Registry` | a placement class's presentation by the class's name (`PlotLook`: build menu tab, overlay icon, help key, info overlay lift, demolition dust, picked from the extent), read through a `PlotLookSet` of the world's classes |
| `core.game.messageKinds` | `MessageKinds.Registry` | the message list's kinds by type (`MessageKind`: icon, sound, minimap symbol, filter entry); a type without a kind is not shown |
| `core.game.cameraModes` | `CameraModes.Registry` (`Core.Game.Rendering.Camera`) | the original match camera's modes by name (`CameraModeKind`: a frame's step, the wheel, the entry), the original's four under `core.game.camera.standard`, `.lookAround`, `.freeFlight`, `.cutscene` (`CoreGameCameraMode`, the ported steps); a mod wraps or replaces one, or registers its own and enters it (`IMatchCamera.EnterMode`, `CameraRules.Enter`); without an entry the camera runs the original's step, a mod's mode whose entry is gone falls back to the standard mode |
| `core.game.slotControls` | `SlotControlKinds.Registry` (`Core.Game.Rendering.FreeGame`) | the set-ups' slot column's control kinds (`SlotControlKind`: which slot setting it shows, its layout element, its binding), a mod's tried before the base four (switch, list, range, text) |
| `core.game.scriptUiHandlers` | `ScriptUiHandlers.Registry` | the map scripts' requests to the interface by function (`menu.startCinematic`, …), each a `ScriptUiHandler` |
| `core.game.selectionActions`, `core.game.boxActions` | `SelectionActions.Registry`, `.BoxActions` | the actions by name; an action added to a box (`SelectionActions.Add(ctx.Registrar, action, boxes…)` registers both) |
| `core.game.characterFamilies` | `CharacterFamilies.Registry` | a character family's render class: what resolves a type's visual and the flags its figures are drawn and picked by (`CharacterClass`) |
| `core.game.clipEventKinds` | `ClipEventKinds.Registry` | what makes a clip's child element of a name into an event (`ClipEventKind`; the base game's `Sound` and `Particle`) |
| `core.game.minimapContributors` | `MinimapContributors.Registry` | the minimap's parts in their order (`IMinimapContributor`; the base game's picture, exploration mask, territory, buildings, ships and fights, view frame and list symbols) |
| `core.game.buildingFlags` | `BuildingFlags.Providers` | military flag providers, the last registered asked first, then the original's rule |
| `core.game.editObjectKinds` | `EditObjectKinds.Registry` | the editor undo's entity kinds over core.game's six built-in ones |
| `core.mainmenu.conditions` | `MainMenuConditions.Registry` | the conditions menu entries are enabled by |
| `core.mapeditor.modes`, `.tabs`, `.regions`, `.statusFields`, `.overlays`, `.sidecar`, `.dialogs` | `MapEditorParts.*` | the editor's parts, each entry under its `Id` with its `Order` (`ctx.Register(key, entry)`, `EditorEntries`) |
| `core.mapeditor.hooks` | `MapEditorParts.Hooks` | what a part does when an editor opens and closes (`EditorHook`) |
| `core.mapeditor.logicConditions`, `.logicOperations`, `.logicObjectKinds`, `.logicGridFlags` | `LogicParts.*`, `LogicBase.GridFlagEntries` | the logical editor's parts |
| `core.mapeditor.checks`, `.generators`, `.sectionParts`, `.objectSections` | `MapChecks.Registry`, `MapGenerators.Registry`, `MapSectionParts.Registry`, `ObjectParts.Sections` | Check map's checks, the generators, the sections' parts, the object list's sections |
| `core.mapeditor.dataLayers` | `MapDataLayers.Registry` (`MapDataLayers.Register` adds the layer and its overlay) | the Map data window's layers |
| `core.mapeditor.presetReaders` | `EditorPresets.Readers` | readers of preset files that are not XML, by `<kind>/<extension>` |
| `core.mapeditor.contentKinds` | `MapContentKinds.Registry` | the kinds of a map's content (`MapContentKind`: a registry kind and the entity kind its objects are under), which the format survey and its replacement, a map's mod uses, Check map's original rules, the status bar, Resize (`MapContentKind.Carry`, through a `MapPlacer`) and the DnG import go over |
| `core.mapeditor.pictureKinds` | `ObjectPictures.Kinds` | what the object list's picture of a registry entry shows (`PictureKind`: a definition to a `PictureSubject`) |
| `core.mapeditor.statisticsSources`, `.statisticsGroups` | `MapStatistics.Sources`, `MapStatistics.Groups` | what Tools, Statistics counts (`StatisticsSource`, into a `StatisticsCount`) and its rows' groups (`StatisticsGroup`: order, heading, card) |
| `core.mapeditor.swapKinds` | `Swaps.Kinds` | the kinds of the cells' content Edit, Swap goes over beside the logical editor's object kinds (`SwapKind`: entries, rule, counts) |
| `core.mapeditor.menuChecks` | `MapEditorParts.MenuChecks` | what a menu entry's check mark asks, by the kind before the colon of its `check` (`MenuCheck`) |
| `core.mapeditor.formats` | `MapFormats.Registry` | the map formats File, Set map format offers (`MapFormat`: what it holds of the remake's additions by flags, whether the original loads it, what Save writes beside the package) |
| `core.mapeditor.importers` | `MapImporters.Registry` | File, Import's importers (`MapImporter`: a file to a new map with its report; the DnG import its first), chosen by `core.mapeditor.import {id}` |
| `core.mapeditor.brushForms` | `BrushForms.Registry` | the forms a brush paints in, named by a brush file's `form` (`BrushForm`: its flags, cursor and painting; `spread`, `scatter`, a mod's) |
| `core.mapeditor.mirrorShortcuts`, `.mirrorRows` | `MirrorShortcuts.Registry`, `MirrorRowKinds.Registry` | Mirror's shortcuts of "Make the map fair" (`MirrorShortcut`: a symmetry the grid offers) and the rows of what it applies to that are entries (`MirrorRow`: the zones, a mod's) |
| `core.mapeditor.environmentTabs` | `EnvironmentTabs.Registry` | the tabs of Edit, Environment (`EnvironmentTab`: its page and its filling) |
| `core.mapeditor.generatorParameterKinds`, `.logicParamKinds` | `GeneratorParameterKinds.Registry`, `LogicParamKinds.Registry` | the kinds of the generators' and the logical editor's parameters, each building its row (a mod's kind, or core.mapeditor's row replaced by its id) |

A helper that registers several entries takes a `Registrar` (`ctx.Registrar`: the scope and the owner) and returns
nothing: `SelectionActions.Add`, `EditorOverlays.RegisterKind`, `MapDataLayers.Register`, `EditObjectKinds.Register`,
and the base game's own (`RendererMod.RegisterEntries`, `MapEditorMod.RegisterEntries`, which a tool or a test without
a client mod set calls for an owner of its choice; `MapEditorMod.RegisterMapContent` registers only what copying, mirroring,
resizing and surveying a map need: the object list's sections, the content kinds, the picture kinds, the parts beside the
map).

A mode keeps its own options between sessions (`EditorModeType.Keep`), so a mod's mode is remembered as core.mapeditor's are.

An object list section (`ObjectSection`) carries its objects through the shaping tools itself: Copy, Rotate and Mirror
capture and put down what it holds (`CopyText`, `Capture`, `PasteOrder`, `Put`, `Clear`, `TypeOf`, over the generic
`MapCopy.Parts`), File, Set map format counts it (`Count`), Resize carries it and lists what its edge cuts off (`Carry`,
`Cut`), and its pictures go through `Subject`. A sidecar part moves with a resized map (`SidecarPart.Move`).

Not registries, and still handed to `ctx.Own`: an input action (`InputActions.Declare`, Godot's input map), a C# event
subscription, a Harmony patch outside `ctx.Harmony`. The simulation's named implementations (`NamedRegistry<T>` in `NamedImplementations`, one
per catalog) are built per mod set from attributes and are not part of this.

A decision of the presentation (a query in, an answer out) is not a registry entry or a service but a **presentation
rule**: `[Slot("area.decision", Presentation = true)]` on its contract, `[SlotImplementation]` on a class of a client
assembly, layered like a simulation rule, resolved once per mod set (`ModSet.PresentationRules`) and recorded nowhere
([mod-api.md](mod-api.md) M2, M11); the audio's are the first (`audio.audible`, `audio.emitterTarget`, `audio.ducking`,
`audio.pickTrack`, `audio.battleMusic`), then the selection's (`selection.box`, `selection.actions`). A moment of the presentation that mods hear is a registry of consumers read in the
current scope (the audio's `SoundEvents.Started`: every sound started, typed `SoundStarted`), so a consumer goes with its
mod or scope and needs no `ctx.Own`. The registries' place among the other
mechanisms, and what is left of them, is [mod-api.md](mod-api.md) M11.

### 14.6 Kinds [implemented, 0.4.0]

A **kind** is a set of things of one sort that the original keeps as numbers in its code: the order categories 0..6, the
sacrifice modifier types 0..14, the building buffs, the statistics series. Where a mod could add one, the kind is an open
registry, and the rules for it are these:

- **An entry per member.** Each member is an entry of the kind's registry under a name (`village.order.restock`); the
  base game's members are core.game's entries, registered as any mod registers its own.
- **The original's number is the entry's id.** Saves, the wire, checksums and the original's tables keep their numbers:
  the base entries carry them (`Id`), keep their save order and their places in arrays; a mod's entry takes a number above
  the base game's, refused when two entries share one.
- **Code reads flags and slot names, never an id.** What the original's code decides by comparing a number
  (`category == 3`) is a flag or a slot name on the entry (`OrderCategory.Restock`), so a mod's entry chooses the base
  game's behaviour by its flags and brings its own by name. Where the original passes a number as a constant argument the
  port indexes the entry by it, with a comment that names the number.
- **Behaviour is a piece; data is a definition.** A kind whose entries are behaviour (a test, a sampler, an effect) is a
  piece registry (`[Slot(…, Pieces = true)]`): its entries are `[SlotImplementation(name)]` classes, found in every world's
  catalog, recorded in the match identity only when a mod registers one, out of the registry checksum. A kind whose
  entries are content data a mod could write in XML is a registry kind (`Def`), checksummed. A world resolves a kind once,
  into fields and arrays: a hot loop reads a field, never a dictionary.
- **An enum stays only for a contract nobody extends**: the original's state codes, file formats, wire tags. Its doc
  comment says so.
- **The base game records nothing.** With only the base entries, saves, state hashes and the match identity are the bytes
  they were; a mod's entry adds its part after the base game's (a record tail, a hash part), and only while it exists.

The kinds built on this pattern:

| Kind | Registry | Base entries | What a mod's entry does |
|---|---|---|---|
| Order categories | `village.orderCategory` (`IOrderCategory`, base class `OrderCategoryKind`; resolved: `VillageSystem.Categories`, `OrderCategory`) | `village.order.common` 0, `promotionNear` 1, `promotionFar` 2, `restock` 3, `kindExchange` 4, `replacement` 5, `expedition` 6 (`CoreGame…Orders`) | a bucket of the order index served after the base game's (id 7 or more), its orders made with `VillageSystem.CreateBuildingOrder(b, good, category)` (`SettlerOrder.OwnCategory`); its flags (`AlsoIndexedUnder`, `Restock`, `PromotionZone`, `ReleasesUnsupplied`, `Replacement`, `EverySoldierKind`) choose the original's rules; its buckets and its orders' categories go into the order system's second record tail (`VillageSystem.OrderCategoriesTail`) |
| Sacrifice modifiers | `sacrifice.modifier` (`ISacrificeModifier`, base class `SacrificeModifierKind` and the original's combiners `RaisedPercentModifier`, `LoweredPercentModifier`, `RaisedValueModifier`, `SwitchModifier`, `FlagValueModifier`, `InversePercentModifier`; resolved: `SacrificeSystem.ModifierKinds`, `SacrificeModifierSet`, `SacrificeModifier`) | the original's types 0..14 under their effects' names (`sacrifice.carrierSpeed` …, `CoreGame…Modifier`), the typed handles `SacrificeModifierSet.CarrierSpeed` … that the base rules read | a value of every player's table (id 15 or more) with its own and hostile combiner, set by an effect (`ModifierEffect("mymod.x")` or `c.Table.Apply(modifier, c)` in `Modify`) and read through its handle (`table.Effective(modifier)`); it enters the state hash after the base game's part, only while it exists (the tables are rebuilt from the running sacrifices at a load, so nothing is saved) |
| Building buffs | `village.buildingBuff` (`IBuildingBuff`, base class `BuildingBuffKind`; resolved: `VillageSystem.BuffKinds`, `BuildingBuffSet`; the client resolves the same from `SimHost.Named`) | `village.buff.minersFed` 0, `armor` 1, `territory` 2, `product` 3, `productionTime` 4, `workerPause` 5 (`CoreGame…Buff`), the tests of `Building::Update` S 006abcf0 over the modifiers' handles, each with its effect name (`ShipSpeedUp`, `BuildingArmor`, `WorkerPause`) as data | a test of a building over its owner's modifiers (id 6 or more, at most 32 in a mod set: the tests travel as the bits of `BuildingBuffState`) and the particle effect the presentation plays while it holds (`IBuildingBuff.Effect`) |
| Ship types | `config` entries of the type `ShipTypeDef` (a definition: data only; resolved: `NavySystem.Types`, `ShipType`, `Ship.Type`) | the `config` entry `ship` (`ShipConfigDef`, the original's `ShipConfig`, `PropertiesDb+0x68`, ctor S 005556c0, filled by `sh_*`) as type 0 | a type with its own speed per tribe, cargo, wait, sinking and construction times and expedition building (`parent="ship"` starts from the converted values), the shipyards that build it (`Shipyards`); every rule that read the configuration for a ship reads its type (`Movement::GetSpeed` S 005b93b0, `NavyCargo_IsFull` S 005bcc30, the loading wait of S 005bb500, `Ship::BeginSinking` S 005bb010, `ShipConstruct::Start` S 0077fa30, `GetExpeditionBuilding` S 00555510). A definition and not a piece because a type has no behaviour of its own; an entry of the `config` kind and not a kind of its own so that the base registry and its checksum stay as they were (a new kind is in the checksum even when empty). A ship of a mod's type keeps it through an owner's change (S 005b42f0's re-creation); the navy's section names it (version 2 only with such a ship) and so does the state hash |
| Soldier kinds | `military.soldierKind` (`ISoldierKind`, base class `SoldierKindBase`; resolved: `MilitarySystem.Kinds`, `SoldierKind`, with `MeleeKinds`, `TargetOrder`, `HasNoMelee`, `TargetKindAgainst`) | `military.soldier.sword` 0 (close quarters, `GroupCap` 6, two per depot round), `military.soldier.bow` 1 (`Ranged`, one per round) (`CoreGameSwordSoldiers`, `CoreGameBowSoldiers`); the numbers the original's fight compares (`FightAssigner::Update` S 00577ec0, `FightGroupSizePlan::Init` S 00578aa0, `Fight::IsCellFree` S 005711e0, `IsCellFreeForGroup` S 00571300, S 00577210, S 005715a0, S 00576fb0, S 005728e0, S 005707d0, S 005750e0) read as the flags | a kind of soldiers with the next number (2, no gap in a mod set): goods that name it (`SoldierSection.Kind`, `gp_setSoldierType`'s number; the registry checksum keeps the field's original name), its table in the military config (`MilitaryConfigDef.SoldierKinds`), its flags choosing the original's fight rules, its own group strike and gathering slot; the fight's per-kind counts are sized by the kinds, a mod's kinds' counts go into the fight's record tail (`Fight.KindsTail`) and its state hash after the base game's, only while one exists. A piece and not a definition because a kind is behaviour (its group's strike, its gathering place) and its data lives in the definitions that name it (the goods, the military table). The base game's interface, barracks, buildings and computer players know its two kinds (mod-api.md §4, decision 5): `Garrisons.ChangeSoldierKind` and `Garrisons.SpawnSoldier(b, kind, level)` are a mod's doors |
| Expansion producers | `ai.expansionProducer` (`IExpansionProducer`; resolved: `ComputerPlayerSystem.ExpansionProducers`) | `ai.expansion.resources` 1, `cells` 2, `needsArrangement` 3, `attackFallback` 4 (`CoreGame…Producer`), the sources `ExpansionSystem::Update` S 00590fd0 asks in this order and drops on the result (S 00590c30, S 00590cd0) | a source of a computer player's expansion requests (id 5 or more, asked after the base game's; its request kept per player by the mod), saved as its id in `ExpansionSystem.Source` |
| Order owners | `aiOrderOwner` (`IAiOrderOwner`, base class `AiOrderOwner`; resolved: `ComputerPlayerSystem.BaseOrderOwners`, a player's `ConstructionSystem.Owners`) | `ai.order.forester` 4, `ships` 7, `hunter` 8, `needs` 2, `depots` 1, `clearing` 6, `militaryBuildings` 3, `catapults` 5, `casern` 9 (`CoreGame…Orders`), the modules whose requests `ConstructionSystem::Tick` S 00592210 polls, in the order `ConstructionSystem::Activate` S 00592a20 and `Player::Activate` S 00582870 register them (which decides ties) | a source of construction requests (id 10 or more) polled after the base game's nine by the computer players whose profile lists it (`AiProfileDef.OrderOwners`, omitted while empty), told where its building was placed or why its order ended; its request kept per player by the mod; the active owner saved as its id (`ConstructionSystem.ActiveOwnerId`, the original's field) |
| Placement classes | `placement.class` (`IPlacementClass`, base class `PlacementClassKind`; resolved: `MapSystem.PlacementClasses`, `PlacementClassSet`, `PlacementClass`) | `placement.class.small` 0, `medium` 1, `large` 2, `mine` 3, `ship` 4 (`CoreGame…Plot`), the plots of the size mask's bits 1, 2, 4, 8, 0x10 with the values `CanPlaceBuildingAt` S 0052fbe0, `CanUseEntranceFlagCell` S 0052fa00, `IsBuildingFootprintFree` S 0052f460 and `FootprintIter` S 0055ac80 hold as code, probed for the construction flags in the original's order (S 00675610) | a plot of its own (id 7 to 30; a building of it carries the bit `1 << Id` in its size mask): footprint, ground and entrance bits, slope tests with their radii and limit, clearance, shore; asked on its own, its plot added to a cell's construction flags where it fits; nothing saved (the construction flags are recomputed) |
| Street kinds | `net.streetKind` (`IStreetKind`, base class `StreetKindPiece`; resolved: `StreetNetSystem.StreetKinds`, `StreetKindSet`, `StreetKind`; a street's `StreetKind`) and its searches `net.streetSearch` (`IStreetSearchRule`, over `StreetSearch`) | `net.streetKind.land` 0, `upgraded` 1, `water` 2, `sea` 3 (`CoreGame…Street`), the original's street types (`NNet::Street +0xe4`) with what its code does with each: carriers and usable (S 00669cd0), the map and the ground (S 006695a0), the split (S 0052f980), upgrade and orders (S 00668e10); the searches `net.streetSearch.land`, `water`, `sea` (`CoreGame…StreetSearch`, S 00776180, S 00776500, S 00776330, S 00776260, S 007761f0) | a street of its own (id 4 to 255, its `StreetType`): carriers, a second carrier, on water, a ship route, levelled ground, split by flags, its upgrade, its carriers' speed factor, its search (a base one or its own); saved as its type's int, which a world without the mod refuses |
| Statistics series | `statistics.series` (`IStatisticSeries`, base class `StatisticSeriesKind`; resolved: `StatisticsSystem.Series`, `StatisticSeries`) | `statistics.territory` 0 (phase 0, with the region size), `buildings` 1 (phase 2), `population` 2 (phase 3), `storedGoods` 3 (phase 1), `strength` 4 (phase 3), `coins` 5 (phase 1), `productivity` 6 (phase 4), `kills` 7 (at the history commit) (`CoreGame…Series`), the series `NLogic::Statistics::Update` S 00537ba0 samples; within a phase sampled by id and appended per player, so the samples come in the original's order | a series sampled once per 600-tick period at its phase (id 8 or more), kept beside the original's eight in each player's record, its samples in the records' tail (`PlayerStatistics.SeriesTail`) and in the state hash after the base game's, only while one exists; read by id through `IStatisticsView`. The statistics screen draws the eight (known-bugs.md) |
| Projectile ends | `military.projectileEnd` (`IProjectileEnd`, base class `ProjectileEndKind`; resolved: `MilitarySystem.ProjectileEnds`, `ProjectileEndOf(kind)`, `ProjectileEndId(name)`) | `military.projectileEnd.settler` 0 (a soldier takes the damage, another settler is killed), `building` 1 (the catapult's hit), `position` 2 (nothing) (`CoreGame…End`), the target kinds `MilitaryProjectile::Update` S 00572fa0 and its destructor S 00572ca0 branch on; a kind no end has lands as a position (the original's `else`) | what a projectile does where it lands and which link at its target goes with it (id 3 or more), shot with `ProjectileList.ShootAt(source, cell, damage, type, end)` or at a settler or a building (the overloads, the friendly forms `Building.ShootAt(…, end)`), the target linked while it flies and a target that goes first leaving the projectile its end and its cell; the kind is saved as the target's kind in the projectile's record. The base landings are public (`LandOnSettler`, `LandOnBuilding`) for a mod's end to reuse |
| Chest contents | `chests.content` (`IChestContent`, base class `ChestContentKind`; resolved: `ChestSystem.Contents`, `ContentOf(kind)`, `ContentId(name)`) | `chests.content.referee` 0 (a network match's chest, the referee's; [TODO] S 00782a60), `goods` 1 (`HoldsGoods`: into the owner's headquarters, S 005587c0) (`CoreGame…Content`), the content kinds `LogicChest::Store` S 00539360 and the village's observer branch on | what a chest gives when it opens (id 2 or more), placed with `ChestSystem.AddChest(name, cell)`; the base opening rule `chests.opened` asks the content; the record holds the good and its count for a content that holds goods, else the chest number; a save naming a kind the match has not is refused |

A placement class is a piece and not a definition although it holds only values: they are the executable's (the original keeps
them as code), not converted data, and a definition kind would enter the registry checksum with the base game's five, where
pieces leave the checksum and the match identity as they were. One evaluator (`GameQuery.CanPlaceBuildingAt`,
`ComputeCellFlags`) reads the resolved fields, sharing a cell's average heights between the classes; a type is tested by the
lowest class of its size mask, which for every mask of the original's data is what the original's bit tests ask (a mask
that mixes the mine's or the ship site's bit with another is not of its data). What a type needs beyond its class's ground
stays a placement rule of the type (`IPlacementRule`, `placement.nearWater`).

A street kind is a piece for the same reasons; a street keeps its type's number (`StreetType`, an enum whose values beyond the
original's four are the mods' kinds), so saves and the marked surface stay, and the code reads the kind's flags. The searches
are pieces of their own because a kind names one by name and a search holds code: `StreetSearch` keeps the parameters of the
street under construction and its own state between questions and calls the base game's three searches directly.

The statistics series, the projectile's ends and the chest's content are still closed numbers (docs/known-bugs.md, "Kinds
still closed").

## 15. Moddable by construction [part 3 implemented; parts 1, 2 and 4 planned]

The port pieces are mechanism M3 of [mod-api.md](mod-api.md), with their state; this section keeps the reasoning.

**The problem.** The mod surface grows by demand. §14 and [mod-surface.md](mod-surface.md) open a choice when a mod
needs it (the promotion order, navalcombatfix, the tester's AI mods), each as a small design of its own: a contract, its
layer class, a registration, the SDK guide, tests, a version bump. What comes out is an uneven map: core.game's
simulation cites about 2,800 distinct addresses of the original (functions and data); the engine and core.game declare
45 named contracts (rules and pieces); and 652 methods of core.game's simulation are `internal`, against
`../design-principles.md` §4.7 ("Everything is public"). Whether a rule is moddable depends on whether someone asked for
it. The computer players' tick shows the floor written by hand: its bundled base tasks run the original's functions as
named steps (`ai.economy.lockSmith` for `NAI::LockSmith::Update` S 0058d130 beside the food and goods arrangement and the
production control, mod-api.md api-32), so a mod leaves out the free tool alone; a generator would make every ported
function such a piece.

**The goal.** Invert the default: every ported rule is reachable by a mod unless it is closed on purpose, with the reason
written down. The surfaces of mod-surface.md §2 (data, rules, pieces, events, operations) stay the fine-grained, stable
layer above that floor.

**The proposal**, in four parts:

1. **The unit: one ported function of the original, one piece.** Each ported function becomes a stackable piece, named
   by what it does and recorded with the original's function and address (`ai.lockSmith`: `NAI::LockSmith::Update`
   S 0058d130). The original's binary never changes, so its function list is a fixed namespace: a port that is
   refactored inside keeps its piece's name and meaning. Base tasks and systems that bundle several of the original's
   functions (`ai.economy`) are split along the original's calls.
2. **Generated, not written.** A Roslyn source generator in the engine makes a marked method of a system a stackable
   piece: `[Port("ai.lockSmith", "S 0058d130")]`. A mod replaces it, runs before or after it, and calls `base` (the
   layer below, the port at the bottom). The generator writes the contract interface, the layer class with mod-surface.md
   P2's forwarding rule, the registration and the dispatch, and carries the port's doc comment over. Where no mod stacks
   the piece, the call site calls the port directly behind one null test [inferred: a static field read and a branch
   per call; to be measured on the regression capture's matches]. Opening a function costs one attribute.
3. **Open by default, closed by reason** [built: `src/Sadk.Analyzers`, error SADK1001, with today's closed ports in its
   suppression file; docs/development.md "Code"]. An analyzer in the build, an error as CS1570, reports every method in
   core.game's simulation that cites an `S` address and is neither a `[Port]` piece nor visible to a mod, nor marked
   `[decision: closed — <reason>]` (mod-surface.md P12's tag). The 652 `internal` methods either become public (§4.7) or
   name why they stay closed: an invariant a mod could break (a list in the middle of an update, a cache, the load path)
   or a hot path (below).
4. **Coverage measured against the original.** The accessibility audit (`Sadk.Headless audit`) gains a report per area
   of sadk-resurrected `docs/sim/`: the ported functions cited, and of them reachable (a `[Port]` piece, or a rule,
   named piece or event at their decision), closed with a reason, and unreachable. The map becomes a table that shows
   the gaps before a modder finds them; P12's decision points are its finer column.

**How it fits with what exists.**
- mod-surface.md §2 stays the guide for stable surfaces: a choice with a clean query still becomes a rule, a moment an
  event, a transition an operation. The `[Port]` piece is the floor below them: access at a function's grain where
  nothing finer exists yet. The pieces mods stack most show where a finer surface pays off.
- Stacking, the match identity's record of stacks (P17), saves, the join hash and the checksum work as for named pieces
  today: a stacked `[Port]` piece is a named implementation in the identity, an unstacked one writes nothing, so the
  base game's bytes stay the same.
- Stability: a generated surface is large. `[Port]` pieces would be reachable but unmarked by default ("may change
  between versions"); the ones mods use get `[ModApi]` and P4's baseline, as marked members do today. P6's reference
  check names a mod that uses one that changed.
- Harmony stays the last resort: for the remake's own code that is no port, and for what a function's grain cannot
  reach. P7 to P10 keep it visible.

**Costs and risks.**
- Lockstep: a piece runs inside the tick on the world's random stream, under the rules that hold for pieces now (P15: no
  match state in a piece; P16: an operation emits its event).
- Speed: hot loops (path search steps, the settlers' per-tick update, the territory fill) call ported functions per
  item. Each needs a measurement; some may stay closed for speed, with that reason
  (`[decision: closed — hot path, <n> calls per tick]`).
- Grain: a long function of the original (an update of several hundred lines) is one piece. A mod that wants one choice
  inside it still waits for the finer surface (P12). The floor is coarse, not fine.
- Splitting a bundled task keeps the order of the original's calls, so saves and checksums should not change
  [inferred]; each split is proven on the regression capture.
- The sweep: the generator makes a function cheap to open; the review of each one (its invariants, whether it is a hot
  path) is the work. Ordered by demand: the computer players, the village, the military first.

**Decided** (the maintainer, 2026-12-17): open unless closed, the analyzer an error (mod-api.md §4, decision 3).

**Open questions.**
1. Names: by what a piece does (`ai.lockSmith`) or by the original's function (`NAI::LockSmith::Update`)? mod-api.md
   §3.2 proposes the first, with the original's name and address in the doc comment.
2. Scope: the simulation first. The client's own track is the layout interpreter (§14 item 8); the same principle for
   panels and widgets?
3. A pilot of the generator: the computer players' tick (`Player::Update` S 00582af0) is split by hand into the original's
   functions (the steps of `AiTaskNames.StepsOf`, api-32); the generator would reach the functions below the steps.
