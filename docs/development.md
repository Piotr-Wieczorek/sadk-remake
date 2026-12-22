# Development notes

The full reference for building, running and testing the remake (moved out of the README). How the code is designed,
and why: [design-principles.md](design-principles.md).

## Layout

| Path | What |
|---|---|
| `Sadk.sln` | All projects except the viewer. |
| `src/Sadk.Formats/` | Readers (and the converter's writers) for the original's files, no engine dependency: `.KEX` scenes (`Kex/`), glTF (`Gltf/`), the encrypted data files (`Container/`), maps (`Map/`), particle effects (`Effects/`, `.pfx` and `.pfx.json`), pictures (`Images/`: DDS, block compression, TGA, BMP, PNG), sounds (`Audio/`), bitmap fonts (`Fonts/`), texts (`Text/`: Windows-1252, text tables), Lua 5.0 sources (`Lua/`), the original's bare-name file lookup (`Install/`), the presentation settings XML (`Settings/`) and the property-script stopgap (`Properties/`). |
| `src/Sadk.Engine/` | The engine without Godot: the virtual file system (`Assets/`: logical paths, layers, kinds, loaders, cache), the user-data folder, the mod loader (`Mods/`), the registry (`Registry/`), the simulation's core (`Simulation/`: the world with its systems in tick order, game commands and their binary forms, the simulation random generator, events, checksums), the game's content model (`Content/`: the record types, the registry's kinds and, in `Content/Properties/`, the `properties` data-stage API every mod writes records with), the Lua host (`Lua/`) and the intents (`Intents/`: modes, overlays, handlers, events, listeners, routes). |
| `src/Sadk.Lua/` | MoonSharp in a fork of our own (docs/remake/lua.md §2.1). |
| `src/Sadk.ReadModel.Generator/` | The read model's source generator (netstandard2.0, a Roslyn component; sim-boundary.md §4.4, mod-api.md §5.3): the stream members and the change event of every value struct marked `[Stream]`. An analyzer of Sadk.Engine, Sadk.Simulation and every mod (the SDK's `src/Sdk/Mod.props`); the game's `sdk/analyzers/` carries it, and the game runs it over source mods. |
| `src/Sadk.Slots.Generator/` | The slots' source generator (netstandard2.0, a Roslyn component; mods.md §14 item 7): the layer class of every game rule interface marked `[Slot]` (`StrikeLayer` for `IStrikeRule`), one forwarding virtual per member, unless the assembly writes a class of that name. An analyzer of Sadk.Engine, Sadk.Simulation and of mods through the SDK's Mod.props; the game's `sdk/analyzers/` carries it, and the game runs it over source mods. |
| `src/Sadk.Session/` | The game server in the process, without Godot (sim-boundary.md §3, §4): the tick driver `SimHost` with the original's clock and net ticks, the command transports (`ICommandTransport`; offline now, the lockstep network later), the command log and replays. |
| `src/Sadk.Convert/` | The first-start conversion: the installation and its identity, the start check, the job runner with its record (`conversion.json`), one job per kind (`Jobs/`). |
| `src/Sadk.Presentation/` | The Godot side: loaders that make engine resources (textures, models, sounds, fonts, shaders), the engine's settings sections (`Settings/`, `Rendering/RenderSettings.cs`), the audio (`Audio/`: the mixer's channel table, the interface sounds, the music, the 3D sounds and a match's audio, `MatchAudio` and `GameMusicState`), the layout UI (`Ui/`) and the renderer's shared parts. |
| `src/Sadk.Game/` | Godot project, the executable and nothing more than a host: finds and checks the installation, converts it, mounts the file system, loads the built-in base game and the mods, shows their modes and overlays; its own `engine.shell` and mods screen. |
| `src/Sadk.Simulation/` | The base game's simulation, without Godot: the built-in mod `core.game`'s data stage (the original's content through the engine's `properties` API), its systems, game rules, commands and the match logic. Part of the engine and always loaded; its rules stay overridable by name. One namespace per folder (`Core.Game.Village`, `Core.Game.Settlers`, `Core.Game.AI.Economy`, …; the files at the root `Core.Game`): a type's namespace is the folder of its main declaration, and a partial class's files in other folders declare that namespace too (`SimulationNamespaceTests`). |
| `src/Sadk.Client/` | The base game's Godot side: `core.game`'s renderer, HUD, panels and options (namespace `Core.Game.Rendering`). |
| `src/Sadk.MainMenu/` | `core.mainmenu`, the main menu (namespace `Core.MainMenu`); an assembly of its own, since each assembly belongs to one mod id. |
| `src/Sadk.MapEditor/` | `core.mapeditor`, the map editor (namespace `Core.MapEditor`, docs/remake/map-editor.md); its set-up mode lives in core.game's simulation (`src/Sadk.Simulation/Editing/`, `Core.Game.Editing`). |
| `src/Base/` | The built-in mods' data, `core.game/`, `core.mainmenu/` and `core.mapeditor/` (`mod.xml`, `intents.xml`, `assets/`), copied into the game folder's `base/` and next to the headless runner. Their assets are mod layers directly above the installation and below every other mod; their ids, intents, settings and text keys are those of the mods they were. |
| `src/Mods/` | The mods that ship with the game, built into `src/Sadk.Game/mods/` (`src/Sdk/README.md` "Mods that already exist" says what each does): the gameplay mods `Alchemy`, `AntiStall`, `Archery`, `BalancePatch`, `BuilderProfession`, `FirstPerson`, `Fleet`, `GarrisonSlots`, `Guild`, `Heralds`, `HighestFirst`, `Hill`, `HumanWave`, `NavalCombatFix`, `Salzfeld` (a building in XML whose worker runs the step list, with a simulation assembly against core.game), `ScotsRoads`, `WarehouseBan`, each off until ticked on the Mods screen (a release ships those of the accessibility rounds as source mods, `tools/export-game.sh`); `Tools.AssetBrowser` (the asset browser), on by default; each project imports the SDK's `src/Sdk/Mod.props`, as a mod outside the repository does (a mod of data alone sets `ModHasCode` false; none at present). |
| `src/Sdk/` | The mod SDK shipped in the game's `sdk/` folder: `Mod.props` (the one set of build rules of every mod, in a game folder and in this repository), `README.md` (the guide by mechanism, its examples kept equal to built mods by `GuideExcerptTests`), `surface.md` (the marked surface by mechanism, generated), `definitions.md` (every definition field, generated), `api/` (the baseline `modapi.txt`, `breaking.md`, `migrating-0.4.md`: what a mod of 0.3 changes, by symptom), an example mod. |
| `src/Sadk.Headless/` | Command line without Godot: `convert`, `check`, `verify`, `compare`, `validate-mods`, `reference`, `replay`, `world`, `audit`, `defs` (the reference for modders, mods.md §14.1; `--guide=src/Sdk/definitions.md` after a change to a definition type). |
| `src/Sadk.Audit/` | The accessibility audit (`Sadk.Headless audit [--out=<file>] [--format=md\|json]`, `docs/remake/mods.md` §14.4): compiles the repository's projects from their sources with Roslyn and lists where the base game does something a mod could not (cross-system non-public calls, closed dispatch over content, sealed and static extension points, entity state, fixed limits, unmarked members the repository's mods use, the events with their emitters and handlers); `tests/Sadk.Tests/Repository/AuditTests.cs` checks known cases. A project's role comes from its MSBuild property `SadkAuditRole` (`Engine`: read for marks, events and as callees; `BaseGame`: audited; `Mod`: what it calls is the surface mods use), set in its project file, in `src/Mods/Mod.props` for the shipped mods or in `tests/TestMods/Directory.Build.props`; a project without one is not read. Its Roslyn is the source-mod compiler's (5.9); the Roslyn components stay on 4.12. |
| `src/Sadk.Analyzers/` | The repository's analyzers, build time only: `OpenByDefaultAnalyzer` (error SADK1001, docs/remake/mods.md §15) over the projects that set `SadkOpenByDefault` (core.game's simulation), with its suppression file `OpenByDefault.suppressions.txt` ("Code"). |
| `src/Sadk.Viewer/` | Godot project: the testbed model viewer. |
| `tests/Sadk.Tests/` | xunit tests; the integration tests run over `~/sadk_game` when it exists. |
| `docs/ui-coverage.md` | Every element of the original's UI layout files and what the remake builds of it (built, partial, missing); `tests/Sadk.Tests/Renderer/UiCoverageTests.cs` keeps it complete against the layouts. |
| `tools/KexCheck/` | The viewer's whole-install model check (its checks also run inside the conversion; the maps' full parse is `Sadk.Headless verify`'s). |
| `tools/PbrPrototype/` | A prototype outside `Sadk.sln`: PBR maps (base colour, height, normal, AO, roughness) generated from one picture of the converted data (`Pbr.Core`, `Pbr.Proto`; its README says how to run it). Its AI upscaler (`Pbr.Upscale`, `viewer/`) is abandoned and kept for reference. docs/remake/renderer.md §25 item 5. |
| `tools/export-game.sh` | Exports the game for Windows, Linux and/or macOS from a scratch copy of the files git tracks (with their uncommitted changes; a new file that is not added is named and left out), so an export made here holds what the release workflow makes of a clean checkout, then runs `tools/check-sdk.sh` (for macOS only on a Mac). On macOS the executable, its `.pck` and the assemblies are the app bundle `SAdK Remake.app`, and the game folders lie beside it. What lies beside the executable comes from the game project's export plugin (`src/Sadk.Game/addons/sadk_export`, `GameFolders`), which runs on every export, the Godot editor's Export dialog included, so an export made in the editor on Windows is the whole game too: `engine/`, `base/`, `mods/` (the built mods and the source mods), `sdk/`, the remake's licence `LICENSE.txt` and `licenses/` (`THIRD-PARTY-NOTICES.md`, MoonSharp's licence, and Godot's with its components', written from the exporting Godot), and on macOS `READ ME FIRST - macOS.txt` (`src/Sadk.Game/addons/sadk_export/macos-read-me-first.txt`). An export fails when a shipped mod lacks an assembly its `mod.xml` names; the mods an older export shipped that are gone (`refined`, `tools.mapviewer`) are removed. The mods' code lies in `mods/<id>/bin/`: a copy of the export that leaves `bin` folders out (a sync rule for build output) gives "cannot load its code". |
| `.github/workflows/` | `release.yml`: a GitHub release for Windows, Linux and macOS from a push to `master` with a commit marked `BUILD` ("Releases" below); `claude.yml`: Claude Code on new issues and on "@claude" (its rules: `.github/claude-ci.md`). |
| `tools/AllocBench/` | Outside `Sadk.sln`: the allocation bench's report over a trace (TraceEvent) and the static scan of the client assemblies for the sites that make garbage (Mono.Cecil); "Allocation bench" below. |
| `tools/build.sh` | The fast build for the loop of an edit and a test ("Building fast" below); its settings are `Directory.Build.targets`. |
| `tools/check-sdk.sh`, `tools/SdkCheck/` | Opens mod projects against a game's SDK the way an editor does (Roslyn's MSBuildWorkspace) and checks references, diagnostics and descriptions. |

## Code

Doc comments are XML, so editors show them (and through the SDK, mod authors' editors): `<summary>` around the
text, `<para>` for further paragraphs, `<c>` for code in a sentence, `<code><![CDATA[ ... ]]></code>` for an example
written as is, `<list type="bullet">` / `"number"` for lists, `<param>` where a parameter needs words. Every assembly
writes its documentation file (`Directory.Build.props`); a missing comment is no warning, malformed XML is (CS1570),
and the build stays free of it. The root `.editorconfig` turns a set of cheap, unambiguous performance rules (CA18xx: a
concrete type over an interface nothing plugs into, no constant array per call, no LINQ where the collection's own member
does it, one lookup instead of two, ...) into warnings for the repository's own code (the vendored `src/Sadk.Lua` keeps
upstream's; the tests leave out CA1859 and CA1861), and the build stays free of those too: a hit is fixed, or suppressed in
place with its reason where the interface is the point (the presentation's views of the world).

**Open by default.** core.game's simulation is built with `src/Sadk.Analyzers`' `OpenByDefaultAnalyzer` (wired in
`Directory.Build.props` for a project that sets `SadkOpenByDefault` to true): a method that cites the original (`S
<address>` in its doc comment, its comments or its body) and that a mod cannot see (not public or protected, or inside a
type that is not) is the error SADK1001, unless it is a `[Port]` piece or its doc comment closes it with a reason,
`[decision: closed — <reason>]` (mod-surface.md P12; for a hot path `[decision: closed — hot path, <n> calls per tick]`).
The closed ports of the day the rule came are listed by documentation id in
`src/Sadk.Analyzers/OpenByDefault.suppressions.txt`; the sweep opens or closes them and removes their lines, and a line
that names no closed port any more is the warning SADK1002. The game's own analyzer diagnostics are numbered from SADK1001;
SADK0001 to SADK0999 are the deprecations of the marked surface.

**Hot paths.** A method or property marked `[HotPath]` (`Sadk.Engine.HotPathAttribute`, on the marked surface since 0.4)
runs every frame or every tick, and so do Godot's overrides that need no mark: `_Process`, `_PhysicsProcess`, `_Draw` and the
input handlers `_Input`, `_UnhandledInput`, `_UnhandledKeyInput`, `_ShortcutInput`, `_GuiInput` (every event passes through
them, mouse motion once a frame while the mouse moves). What such a member allocates is garbage the collector pays for later:
the allocation bench of 2026-12-21 measured 13 KB a frame with the statistics panel open, most of it Godot paths made from
strings to look up the same labels every frame. `src/Sadk.Analyzers`' `HotPathAnalyzer` warns of it, one id per kind:

- SADK1004: a string made a Godot `StringName` or `NodePath` (`GetNode("Rows/Header")`, `IsActionPressed("ui_cancel")`).
  Keep the node, or the handle, once found; an input action's name is kept by the actions' registry
  (`e.IsActionPressed(InputActions.Name("ui_cancel"))`, `Sadk.Presentation.Settings`). A `static readonly` name written only
  to avoid the conversion is not the fix (C# interceptors cannot remove the conversion, which the call site makes before the
  call: measured 2026-12-21).
- SADK1005: LINQ (`System.Linq.Enumerable`, the lazy queries of `System.Xml.Linq` such as `Elements()`).
- SADK1006: a lambda or local function that captures (its closure and delegate), an instance method made a delegate (a
  static method's delegate and a lambda that captures nothing are cached by the compiler).
- SADK1007: `new` of a reference type, an array (a `params` array too), a collection expression that allocates (not
  `stackalloc`, not one made a span), a record's copy by `with`.
- SADK1008: boxing (to `object`, an interface, `ValueType`, `Enum`).
- SADK1009: a string made: concatenation, interpolation, `ToString()`, `string.Format`/`Concat`/`Join`, a Godot name read
  as a string.
- SADK1010: a `foreach` whose enumerator is an object: a collection typed as an interface (`IReadOnlyList<T>`, its
  enumerator boxed), an iterator, a Godot collection.
- SADK1011: reflection (`System.Type`'s and `System.Reflection`'s methods, `Activator`, `Enum.GetValues`).

The lambdas and local functions inside a hot member are part of it; the methods it calls are not, so a method a hot path calls
every time carries the mark itself. A throw path (a `throw`, a block that ends in one), code under `#if DEBUG` and the
arguments of a `[Conditional]` call are not checked. A warning that is acceptable where it stands is suppressed with its
reason, `[SuppressMessage("Sadk.HotPath", "SADK1009", Justification = "…")]` or `#pragma warning disable SADK1009 // …` (the
reason after it on the line, `#pragma warning restore` after the line); a suppression of one of these rules without a reason
is the warning SADK1012. The rules are warnings: the editor and the build log show them and the build does not fail on them;
what they find in Godot's overrides today is the backlog of `docs/known-bugs.md` ("Hot paths"). The analyzers run over
Sadk.Presentation, Sadk.Client, Sadk.MainMenu, Sadk.MapEditor, Sadk.Game, core.game's simulation and every mod (the SDK's
`Mod.props`).

**Start-up speed.** .NET first compiles a method quickly (tier 0) and recompiles it optimized once it is called often,
but by default only after 100 ms without a new first compilation. A match keeps compiling new methods for minutes
(computer players, settlers, generics), so the simulation used to run on tier-0 code meanwhile: C01's first 6,000 ticks
took 5 s instead of 2 s. The game and the headless runner set `System.Runtime.TieredCompilation.CallCountingDelayMs` to
0 (a `RuntimeHostConfigurationOption` in their project files, written to their `runtimeconfig.json`), which promotes a
method as soon as it is called often. ReadyToRun (precompiled code) measured slower than this (4.3 s) and is not used.

Comments cite the original as `S <address>` and mark what differs from it with one greppable vocabulary:

- `[TODO] S <address>`: an omission, original behaviour not ported yet; a few words say what is missing.
- `[deviation: crash] S <address>`: a guard where the original would crash or read out of bounds; the comment says what
  the original does and what the remake does instead.
- `[original-bug] S <address>`: a bug of the original; the comment says what the original does and that the remake fixes
  it (the code around it is the fix), or that the fix is an open decision (`docs/known-bugs.md`).

`Repository/StatusTagTests` keeps this: omission prose ("not built", "stub", "not yet here", a parked mode switch)
needs a `[TODO]` in the same comment block, and the crash-guard wordings the mark replaced ("refined deviation", `[refined:`) fail.

A mesh surface is added through `MeshSurfaces.Add` (Sadk.Presentation), not `ArrayMesh.AddSurfaceFromArrays`: Godot's C#
binding hands the native call only the collections' native values, so the surface's array and the empty blend-shape list
and LOD dictionary it makes for `null` can be collected during the call and destroyed while Godot copies them (rare, on
worker threads under load: `Condition "!success" is true` at `array.cpp` `_ref`); the helper keeps them alive.

A mesh or multimesh a layer makes in code and later replaces is freed when it is replaced, through `OwnedMeshes.Replace` /
`OwnedMeshes.Free` (Sadk.Presentation), not by assigning the node's `Mesh` and dropping the old one: the old resource (its
buffers in video memory and Godot's copy of its arrays) lives until the collector finalizes its wrapper, and a wrapper that
lived long enough to be promoted is finalized only by a full collection, which the small managed heap seldom runs. The
terrain's former region meshes, rebuilt whenever the camera moved the levels, piled up so: about 100 MB of Godot memory and
110 MB of video memory a minute of panning, zoomed out over MP_6P_ship_ahoi, all of it released at once by the next full
collection. A Godot collection a builder fills and hands to Godot (the arrays of a surface) is disposed after the call
(`using var`). Only what the layer made and shares with no one is disposed: a library's shared mesh is not.

Nothing on a frame's path reads data back from the graphics processor or frees a drawing instance. `RenderingServer.MeshGetSurface`
and `Texture2D.GetImage` copy from video memory and wait for the graphics processor to finish its frame (up to 65 ms on
integrated graphics); a surface is added from the model's CPU data instead (`ModelAsset.AddSurfaceTo`), a picture read
while the match loads. `RenderingServer.FreeRid` of a drawing instance waited about 30 ms the same way (an emptied
character batch is kept for reuse instead, `CharacterLayer.LeaveBatch`). And nothing a match can show is loaded when it
first shows: the match's load prepares the buildings, characters, settler colours, goods and tools
(`BuildingLayer.Prepare`, `CharacterLayer.Prepare`, `ItemLayer.Prepare`); a type built mid-frame read its files and
compiled its shader there (40 to 85 ms). The map objects' part: one object of every object shader the map does not use
is built and drawn once under the loading panel (`ObjectLayer`, `WorldRenderer.Warmup`, renderer.md §8.7), and the
ground patterns a match can sow are loaded with the map's (renderer.md §10.6 "Pictures"). The `SLOW FRAME` line's parts
(`--stats`) name such a hitch in the driver's share of a frame; the `LONG FRAME` line names the engine's.

A simulation type's serialisation lives in one place, next to the type: its Store file (`Building.Store.cs`,
`Ship.Store.cs`, `VillageSystem.Store.cs`), or the type's own file for a small type without one (a movie, a training
slot). It holds all four forms, each in the field order its format has: `Save` and `Load` (the original's save layout,
or the remake's extension record), `WriteChecksum` (the record in the original's checksum form; a part inside a system's record
is `WriteChecksumRecord` on the save writer, as `Building.WriteChecksumRecord`) and `WriteState` (the remake's state hash: the
record, then what it leaves out; the lockstep checks it a system at a time, docs/remake/multiplayer.md §6). The three formats
stay distinct; a system's methods loop over its entities and call theirs. Where
the original's checksum writer is its `Store` without the tag (its `StoreUntagged` calls the members' own `Store` on the
checksum stream), the remake's does the same: the record goes through the save writer in the checksum's form
(`ChecksumWriter.Record`: no section tags, a bool one byte), so the two cannot drift apart; every system of the original's
checksum is written so (`Worker.Store.cs`, `Soldier.Store.cs`, `Building.Store.cs`, `TransportSystem.Store.cs`, ...), the
ones with a checksum function of their own through their save record with a `checksum` switch or the global id counter,
each leaving out what its original leaves out. A
new field: `Save` + `Load` + (if the original checksums it) `WriteChecksum` + `WriteState`, all in the type's Store
file. `Simulation/StateHashCoverageTests` changes every mutable field of the main entities in a running match and
catches a field the state hash misses.

An operation opened to mods (the measure of the accessibility pass: core.game uses only what any mod can use) comes
whole: it is a port of the original's code path with its `S <address>` (or says it is a remake addition), carries
`[ModApi]` and an XML doc comment, has a test, an entry in the SDK guide (`src/Sdk/README.md`), and a **friendly form on
the object it acts on**, so a mod reads as the game is spoken about: `building.ChangeType(coastal)`,
`type.CanPlaceAt(World, cell, player)`, `World.Registry!.Building("woodcutter")`, `OnBuildingPlaced(b => …)`. The form
calls the operation and adds nothing. Where the object is core.game's (`Building`), the form is a member; where it is
the engine's (a definition, the registry, the world), which knows nothing of core.game, it is an extension method in
core.game (`Core.Game.Village.BuildingExtensions`); what a system does with the world (subscriptions that hand over the
entity) is a member of core.game's `GameSystem`. Events stay plain records, since the presentation reads them: a form
that hands a handler the entity resolves it from the event's id when the handler runs. The SDK guide's "Friendly forms"
lists them.

**Versions.** The game has one version, `SadkVersion` in `Directory.Build.props`: the engine's (`EngineInfo.Version`, stamped
into Sadk.Engine as assembly metadata) and the built-in mods' (`src/Base/core.game/mod.xml`, `src/Base/core.mainmenu/mod.xml`
carry it). It stays 0.x until milestone 4 and lockstep with mods are done (mod-surface.md §7, decision 4). In 0.x a break
of the marked surface (`[ModApi]`: a removed or changed member, a new interface member without a default body, a new
positional parameter of a marked record, a renumbered enum value) bumps the minor, an addition the patch; from 1.0 the
major and the minor. A release that bumps the version changes `SadkVersion`, the two built-in manifests and the
`<Requires id="core.game">`/`"core.mainmenu"` ranges of the repository's mods (`src/Mods`, `tests/TestMods`) when the
minor moved; `Repository/VersionTests` names each one left behind. A mark added after 0.2 names its version
(`[ModApi(Since = "0.3")]`). A marked member to be removed first carries `[Obsolete("use …; removed in 0.4",
DiagnosticId = "SADKnnnn")]` (the next free number) for one released version (decision 8) and goes in the release after;
`ModApiSurfaceTests` checks the id's form, and that every type a marked member names in its signature is marked too or
listed with its reason in `tests/Sadk.Tests/Repository/ModApiClosureExceptions.txt` (the signature closure; the list only
shrinks: an entry marked since, or named by no marked member any more, fails the test). Marked records grow by `{ get; init; }` properties whose default means "as the
original", never by a positional parameter, and marked enums only at their end (P3); a rule grows by a member only as a
fuller answer to its question, in three places: the interface with a default body over the old members, the rule's layer
class as a virtual that asks below, and its `Original…` implementation explicitly (P2, `RuleLayerTests`). The SDK guide
states the same for mod authors ("The supported surface").

**The marked surface's baseline and the shipped mods' references.** `src/Sdk/api/modapi.txt` holds one line per signature
of the marked surface (types with kind, modifiers, bases and the game's own attributes; members with modifiers, ref kinds,
nullability, `default` for an interface member with a body, constant values, enum numbers). `Repository/ModApiBaselineTests`
generates it by reflection and compares: an added line fails until the file is written again, a removed or changed line
fails unless `src/Sdk/api/breaking.md` names it under the version that breaks it. Write the file after a review with
`SADK_API_WRITE=1 dotnet test tests/Sadk.Tests --no-build --filter FullyQualifiedName~ModApiBaselineTests` (through
`heavy.sh` on the maintainer's machine). The SDK's reference `src/Sdk/surface.md` (the marked surface by mechanism: rules
and presentation rules with their layers and base implementations, piece registries with the base game's pieces, services,
capabilities, systems in tick order, events, commands, operations, definitions, settings, the open registries with their
entries, and every mark by namespace) is generated from the same code by `Repository/SurfaceReferenceTests` and written by
the same variable: `SADK_API_WRITE=1 … --filter "FullyQualifiedName~ModApiBaselineTests|FullyQualifiedName~SurfaceReferenceTests"`
writes both. It is never edited by hand; a merge that conflicts in it takes either side and writes it again. `Repository/ModReferenceTests` reads the compiled assemblies of `src/Mods/**` with
Mono.Cecil (in the tests only; it comes with HarmonyX) and fails on a reference into the engine's or a built-in mod's
assemblies that is not marked and not on `tests/Sadk.Tests/Repository/ModReferences.allowed.txt`; that list holds today's
unmarked uses and only shrinks (a line no mod needs any more fails too). The test needs the mods built: a build
of `tests/Sadk.Tests` builds them all.

**The lockstep build.** Two builds of one version may compute different results, so games join only when their lockstep
build is the same: `LockstepBuild.Id` (Sadk.Session), a SHA-256 over the sources of the assemblies that run in lockstep
or on the wire (Sadk.Engine, Sadk.Formats, Sadk.Lua, Sadk.Net, Sadk.Session, Sadk.Simulation: their `*.cs` and project
files, and `Directory.Build.props`), stamped at build by `src/Sadk.Session/LockstepBuild.targets` and folded into the join
hash (`NetSession.ContentHash`). It is a hash of sources, not a git commit: the same sources give the same id on Windows
and Linux, with or without `.git`, carriage returns are left out, and a change to the renderer or the UI keeps it. The
value is a private constant, outside Sadk.Session's reference assembly, so a new id recompiles only Sadk.Session. It is
not written to saves, replays or the match identity. `Repository/LockstepBuildTests` recomputes it from the sources: a
test run on a build older than its sources fails there.

**Releases.** A push to `master` that holds a commit whose message carries the word `BUILD` (in capitals, as a word of its
own: `BUILD`, `[BUILD]`; not `build` or `REBUILD`) makes a GitHub release (`.github/workflows/release.yml`): one Linux
runner exports Windows, Linux and macOS with `tools/export-game.sh` and publishes the three archives, each holding the game
folder `SAdK Remake`, as the release `v<SadkVersion>-<commit>` with the commit's message as its notes. The runner caches the
Godot editor with the three export templates and the NuGet packages between runs. It runs no tests and no SDK check, so the
full suite and `tools/check-sdk.sh` run on the maintainer's machine before a commit is marked. The macOS game is a universal
app bundle (`SAdK Remake.app`, not notarized) with the game folders beside it, where `Boot.GameFolder` looks; its SDK finds
the assemblies inside the bundle (`SadkGameData` in `Mod.props`) and is checked only on a Mac. `tools/export-game.sh` signs
the bundle with rcodesign (apple-codesign 0.29: `$RCODESIGN`, on the `PATH` or `~/tools/rcodesign/rcodesign`; the workflow
downloads it with a pinned checksum), ad hoc and as Apple's `codesign --force --deep --sign -` does: the executable without
hardened runtime and entitlements, the .NET libraries in `Resources/data_*` with Microsoft's signatures, sealed as
resources. Godot's own signature is off in the preset: macOS 27 killed the bundle as Godot's built-in signer signs it at
launch, with and without the download mark, and started it once Apple's `codesign` had signed it again (2026-12-15, one
Mac; Godot's signature files both its code directories under slot 0 and keeps hardened runtime and entitlements, which
difference macOS refuses is not known). An export from the Godot editor's Export dialog is therefore unsigned until it is
signed so. A player takes the download mark off the game folder once (`xattr -dr com.apple.quarantine`, as
`READ ME FIRST - macOS.txt` beside the app says), since the app is not notarized. `.github/workflows/claude.yml` runs Claude Code on every issue opened by someone with write access and on
"@claude" in comments; the rules of those runs are `.github/claude-ci.md`.

**Updates.** The workflow writes `build.json` into each game folder: the repository, the release's tag, the commit, when it
was packed and the end of the platform's archive name (`Sadk.Engine.Updates.GameBuild`). Only a game with it updates itself;
a game run from the editor or exported by hand does not. Once the main menu is entered (not in a run with `--quit`, `--script`,
`--emit` or `--shot`), the game asks GitHub for the repository's latest release (`GameRelease`); a release with another tag,
published after this one was packed, is newer. The setting `<Update mode>` (the options' game tab, `UpdateSettings`)
decides: `Ask` (the default) opens `engine.update` in the main menu (Update and restart, Later, Skip this version, which
`<Update skipped>` keeps, Release notes), `Automatic` downloads it at once and installs it when the game ends, `Off` never
asks. A running game cannot replace its own files (Windows keeps them open), so the new release installs itself
(`Sadk.Game.GameUpdater`): it is downloaded into the game folder's `.update/` (its size and GitHub's SHA-256 checked),
unpacked there (on macOS with the download mark taken off, `GameInstall.ClearQuarantine`, though the game's own download
carries none), and its executable is started headless with `--apply-update=<game folder> --wait-pid=<pid>` (and `--restart`);
the old game quits. That run waits for it to end, installs its folder over the game folder (`GameInstall.Install`: the
executable or app bundle, the `.pck`, every `data_` folder, `engine/`, `base/`, `sdk/`, `build.json`, each mod the release
ships and the retired ones are replaced; `settings.xml`, `profiles/` and every other mod stay; a failed copy puts the old
files back), starts the game again and ends. The next start removes `.update/` and says why an install failed. A game
folder that is not writable cannot update itself: the box says so and offers the release page.

*Trust model.* The updater trusts GitHub and the repository's account, nothing else: the release, its archives and their
SHA-256 (`digest`) come from the same API answer over HTTPS, so the check catches a broken or cut download, not an archive
replaced by someone who can publish to the repository. "Newer" compares the release's publication time with the time this
build was packed (`build.json`), both GitHub's and the workflow's clocks. A signed manifest (a key in the game, the
signature beside the archives) is needed before the updater may fetch from anywhere but the repository's own releases.

### Building fast

```bash
tools/build.sh                      # tests/Sadk.Tests and everything it needs, every mod too: the loop of an edit and a test
tools/build.sh -c Release           # the same in Release
tools/build.sh game                 # src/Sadk.Game with its mods, before a game run
tools/build.sh all                  # Sadk.sln
tools/build.sh Sadk.Client          # one project and what it needs: "does it compile"
tools/build.sh all --plain          # the plain build (dotnet build Sadk.sln -m:2): analyzers and all warnings
dotnet test tests/Sadk.Tests --no-build --filter "FullyQualifiedName~ShipTests"
```

`tools/build.sh` writes to the same folders as `dotnet build`, so everything that takes `--no-build` works after it, and it
says so at once when nothing changed. It differs from the plain build in these points:

- **No analyzers.** The compiler's own warnings are errors, except a doc comment's reference that does not resolve or is
  ambiguous (CS0419, CS1574, CS1580, CS1734). The CA, SADK and xUnit rules, those four, and SADK1001 (an error) show in the
  plain build only.
- **A cache of compiled outputs**, by content, for every worktree of the machine (`~/.local/share/sadk-build-cache`, on Windows
  `%LOCALAPPDATA%\sadk-build-cache`; Roslyn's `use-global-cache`, an experiment of the compiler's). What one worktree has
  compiled, another one copies: a fresh worktree of a known commit compiles only what differs. Entries no build used for
  three days go; `-- -p:SadkCompileCache=false` builds without it, and deleting the folder is always safe. The sources'
  paths are mapped to `/_/` for it, which a stack trace shows (`/_/src/Sadk.Engine/...`).
- **MSBuild stays loaded** for 15 minutes (its server), a restore runs only when a project file changed, and an edit inside
  `tests/Sadk.Tests` alone builds that project alone. `--force` asks MSBuild whatever the files' times say.
- **Builds take turns** through a lock (`~/.cache/sadk-remake/build.lock`), the script's plain builds too: no need to look for
  other builds first. A `dotnet build` typed by hand does not take it.

**The plain build is the one that counts**: `dotnet build Sadk.sln -c Release -m:2` (or `tools/build.sh -c Release all --plain`) once
when a unit is complete and before a merge, the full suite after it. It compiles again whatever a fast build compiled, and so
reports the warnings. A plain build that finds a project up to date does not repeat that project's warnings; a build of a
fresh worktree, or `--no-incremental`, shows all of them. CI, a release (`tools/export-game.sh` copies the sources without
`Directory.Build.targets`) and `tools/check-sdk.sh` never use the fast settings.

What the tests need built: `tests/Sadk.Tests` references every shipped mod, the test mods and the audited projects, so the light
suite and the full suite run after `tools/build.sh` alone. `Sadk.Game`, `Sadk.Headless` and the tools under `tools/` are outside it:
a change to a signature they call shows in `tools/build.sh all`.

- `dotnet build-server shutdown` stops the compiler and MSBuild servers of every build on the machine, other sessions'
  running builds included. It is never needed here.
- The commit is not written into the assemblies (`Directory.Build.props`): with the SDK's default every commit, merge and rebase
  changes every assembly and compiles all of them again.
- A test finds the repository through `TestPaths.Repository`. `[CallerFilePath]` gives `/_/...` after a fast build.

## Game

Needs **Godot 4.7.2 (.NET build)** and the **.NET 10 SDK or newer**. On Windows: open Godot, *Import*, choose
`src\Sadk.Game\project.godot` of this folder (over the share as for the viewer), then run it (F5).

The game keeps its settings in `settings.xml` in its own folder (run from the editor: `src/Sadk.Game`); `-- --settings=<file>`
reads and writes another file instead, e.g. an exported game's, with its installation and conversion folders. From the
editor: Project Settings, Editor, Run, *Main Run Args* (`-- --settings=C:\...\settings.xml`); a relative conversion
folder in that file is relative to the folder the game runs in, so give it as a full path.

At its first start the game looks for the original game: the folder given with `-- --install=<folder>`, the one it
recorded last time, the retail folders on drives C to F, `~/sadk_game`; if none holds `data/game`, it asks for the
folder. It then converts the installation into its user folder (`%APPDATA%\sadk-remake` on Windows,
`~/.local/share/sadk-remake` on Linux): `converted/<install id>/` holds `data/` (the bottom layer of the virtual file
system), `maps/` (map packages, `.sadkmap`), `conversion.json` (sources and outputs) and `report.md` (what was
converted, skipped, rewritten or failed). Later starts compare the installation with the record and convert only what
changed (milliseconds when nothing did). Each kind of job has a version (the engine's in `src/Sadk.Convert/BuiltInJobs.cs`,
a mod's with its `ConversionKind`), raised whenever that kind's output changes; the next start then converts that
kind's jobs again and nothing else, so a converted folder never needs a manual reconversion. Fonts are at version 2: a
glyph whose padded rectangle reaches past its page's edge reads the opposite edge in the original (its font passes in
`ui_shader.fx` wrap), so the converted page carries a border holding what that wrap reads (`BmFont.WrapBorder`), and the
glyph positions and `scaleW`/`scaleH` move by the border's width.

**The user profile** (`profile.xml` in the user folder; `Sadk.Presentation/Campaign/UserProfile.cs`) holds what the
original keeps in `users\settings.cfg` and `users\data.cfg` for the front end: the last save's name (the main menu's
*Continue*), the campaign difficulty (the campaign panel's marked difficulty button) and one state per map ever loaded
(the campaign's unlock rule and badges). It is presentation state, never simulation state, and is written after every
change; elements the remake does not know are kept, and a mod's section (`UserProfile.Section`) is such an element:

```xml
<Profile version="1">
  <LastSave name="2026-11-20 12-00-00 Moing! (Guten Morgen)" />   <!-- UserProfile +0x08; "" for none -->
  <Campaign difficulty="2" />                                     <!-- +0x3c: 0..3, default 2 -->
  <MapStates>                                                     <!-- +0xb0, by map name (MapInfo +0x24) -->
    <MapState name="C01" state="1" completed="true" difficulty="2" />
  </MapStates>
  <mymod visits="3" />                                            <!-- a mod's section -->
</Profile>
```

`state` is 2 for started (every load sets it), 0 for won with the end dialog pending, 1 for won and shown; `completed`
says the map was ever won (the unlock rule reads only this); `difficulty` is the highest one it was won with (−1 for
never), whose badge the mission tile shows. Deleting the file resets the campaign. The main menu opens on a panel with
`--emit=core.mainmenu.main?panel=<id>` (`PanelMain`, `PanelSinglePlayer`, `PanelCampaign`, `core.mainmenu.extras`, a mod's
panel; the original's numbers 0..2 work too).

The main menu is made of the panels and entries the mods declare (`core.mainmenu.addmenupanel`,
`core.mainmenu.addmenuitem`), core.mainmenu's own in `src/Base/core.mainmenu/intents.xml`; `sdk/README.md` (the main-menu
entry) lists their parameters.

The development menu ("Mods & tools") has an **asset browser** (every asset of the file system by kind, loaded and shown) and **Check
all assets**, which loads every asset with the game's own loaders and every map package as a mounted layer, and
writes `asset-check.txt` into the user folder.

Unattended (Linux, compatibility renderer, no window manager needed):

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility \
    -- --install=$HOME/sadk_game "--emit=tools.assetbrowser.check?quit=true" --quit
```

On a Linux machine with a graphics processor and no desktop the same runs go through a headless Weston, which gives Godot the
processor and so the renderer the game uses (Vulkan, Forward+); the account needs access to the render node (the group `render`):

```
weston --backend=headless --renderer=gl --width=1600 --height=900 --socket=wayland-sadk --idle-time=0 &
WAYLAND_DISPLAY=wayland-sadk godot --display-driver wayland --path src/Sadk.Game --rendering-driver vulkan \
    --rendering-method forward_plus --audio-driver Dummy --resolution 1600x900 \
    -- --install=$HOME/sadk_game --no-border-scroll --script=flow.txt
```

The exit code of the check (`tools.assetbrowser.check?quit=true`) is 0 when every asset loaded. The mode `core.game.match` builds a free game's world from a map in the tick
driver (the map's own slots, or `slots=human:bavarians,computer:egyptians::2`; `resources`, `reveal`, `win`; `seed=N` a network
match's game seed, which distributes the map's chests) and shows it,
the map objects coming from the world's events. Its ticks run on a thread of their own, paced by that thread's own clock and
never waiting for a frame (sim-boundary.md §4.3), and the main thread reads no live world while that thread runs: the world it is given refuses any
read of the live world, in every build (sim-boundary.md §4.4). `thread=false` runs the ticks inside the frame (no
simulation thread, every read live), and `guard=true` gives a release build the fences of a debug build: the world itself
then throws on any use from another thread than the simulation's, a main-thread read that went around the facade included (a debug build always does; `stats=true` logs the share of its time the simulation thread spends in ticks as `sim`, and the due ticks that had not run at a frame as `owed`). The launch option `--no-border-scroll` keeps the cursor at the window's edge from scrolling the view (for unattended
runs: the machine's real cursor may rest at a screen edge and scroll the view off the map before a screenshot). The launch option `--stats` (after Godot's `--`) gives every match the statistics of `stats=true`, a free
game started from the menu too: slow frames, slow interface frames and the pictures drawn through viewports of their own
(`PREVIEW` lines), into the log (`%APPDATA%\sadk-remake\logs\godot.log` on Windows). A campaign map (`map=C01` .. `C11`) starts as the original starts it (map type 1, the map's own slots) and runs its map script: the quest messages and letters go to the message list, the tutorial pages to the tutorial panel (key T), the minimap symbols to the minimap, the book to the briefing book, and a cinematic plays on the cinematic screen with its camera paths and voices (Escape skips it, Space the page) and ends with `core.game.cinematicfinished`; the log has a `core.game: cinematic page` line per page. A cinematic slows the game to speed 1 and back as the original's screen does (`nMenu::Cinematic::Update` S 005fb3e0): the presentation's local time scale (the match's `IMatchDriver.SetLocalTimeScale`, reported as `SimClock.TimeScale` over the session's `SimClock.GameSpeed`), never a command; `logic.getSpeed` answers 1.0 while the simulation's cinematic runs. A blocking doodad a map script creates or removes rebuilds the continents (`MapSystem.RebuildContinents`, announced as `MapChanged` on `MapLayer.Continents`) and refreshes the computer players (`ComputerPlayerSystem.RefreshPlayersAndResourceMap`); the NPC bindings `logic.se_*` drive the map's NPC settlers. The headless world runner ends every cinematic at once. The goods are drawn as the original draws them (sadk-resurrected
`docs/remake/renderer.md` §14): piles of six stacks at flags, the carried good on the carrier's hand bone, the material
pile of a construction site. Its HUD is the original's game screen frame from `menuingame.xml` (sadk-resurrected
`docs/sim/ingame-ui.md` §3.4, `hud-panels.md` §3.1, §3.5, §3.7): the selection picture with its buttons (settings L,
statistics: the player rows and curves, the inventory with its goods' curves, the building rows and the tech tree), the minimap with its buttons (info map, speed V; a click or drag
moves the camera; territory, buildings and the view frame, the unexplored part black), the message list (a left
click on a row goes to its cell, a right click deletes it), the top right bar (the goods bar of `goodinfosets.xml` with
stock and trend, the drop-downs `cbMessages` and `cbMenu` with the load panel, the options and the leave requester), the
sacrifice bar below it (`sacrificePanel`: the local player's running, prepared, ready and researched sacrifices with their
times, bars and fans, a click selects the site; the sacrifices aimed at the local player in a second row; the screen frame
`sacrificestartedeffect` when one starts), the quest lines at the right edge and the quest log behind the `!` right of the
minimap, and the sacrifice target chooser of action 22; `hud=false` hides it for pictures, `debug=true` adds the build's
report and the debug panel. The intents `core.game.statistics {series, tab}`, `core.game.statistics.click {list, row}` (0 goods, 1 soldiers, 2 players: a row out of view is scrolled in first, 3 buildings), `core.game.settings.player {row}` (the diplomacy's rows scrolled to that slot's), `core.game.messages.goto {row}`,
`.messages.delete {row}`, `core.game.minimap {u, v}` (a left click), `.minimap.wheel {u, v, notches}`, `.minimap.pan {dx, dy}`
(the middle-button drag), `core.game.quests`, `core.game.components` (the player's components panel), `core.game.topbar {menu, entry}` (an entry of `cbMenu` emits its own intent,
`core.game.gamemenu.save` .. `.quit`), `core.game.requester {yes}`,
`core.game.loadpanel {row, load}` (the match's load panel; the main menu's opens with `core.game.loadgame {back?}`), `core.game.sacrificetarget {player}` and `core.game.sacrificebar {button, mouse}`
(`mouse=true`: a real click through the viewport's input) drive them unattended. The tick driver also runs a world without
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
on focus loss, each door that opens or closes (its building, cell and position), each change of mod set with the music
channels it hands over, and the music's channels and volumes while they fade (every 200 ms, each line ending in
`(at <ms> ms)`, the engine's clock); Godot's own `--audio-driver Dummy` (before the `--`) runs the audio without a sound
device, as on the build machine. `--record-audio=<wav file>` records the Master bus (`--record-bus=Music` another) into a
16-bit WAV until the game ends, its first line `audio: recording the <bus> bus … from <ms> ms` on the same clock: what the
mixer made, not the device's underruns. `tools/audio-probe/music-levels.py <wav> <log>` reads such a recording beside the
run's log (each line led by its seconds, as a wrapper stamps it) and prints the music's level around every change of mod
set, change of mode (with `--trace-intents`) and track start: the level before, the lowest after, the largest fall within
50 ms (a cut falls by tens of dB, a fade by a few), and the trace's fade lines.
**The performance display** (F3, or Options > Game > Interface > Performance display; `InterfaceSettings.Performance`,
`Sadk.Presentation.Diagnostics.PerformanceHud`) is a panel over every screen: the main menu, a loading screen, a match, the
map editor. Its graph holds the last 300 frames, one column each, to the scale of its 60 and 30 fps lines: the main thread's
updates (blue: from the first node's update to the start of the drawing, so every node's `_Process` and the deferred calls
after it), the renderer's work on the processor (green) and the rest of the frame up to its real length (grey: the wait for
the graphics processor, V-Sync or the frame limit, and the input handlers and physics steps between two frames), a mark at the graphics processor's time
(orange) and a red foot in a frame the collector paused. Its rows, made again twice a second: the frame rate with the mean
frame and the slowest hundredth; the three times as bars against the frame and what limits the frame rate (the graphics
processor's time counts the views of the registered sources too, the match's mirror; a frame well above what V-Sync or the
frame limit allows is named by its larger share, "V-Sync rounds up" beside it); what of a frame the main thread worked and
what it waited, from the system's count of the thread's processor time (`ThreadCpuTime`: a long update with little work is
a wait inside it, for the graphics processor or a lock; Windows counts in steps of up to 15.6 ms, good over the half
second, not for one frame); the slowest update of the last five seconds with its timed parts of 1 ms and more
(`FrameProfile`, watched while the display is shown: "tick changes" is the tick driver's hand-over, with what its consumers
time inside it as `core.game.feeds.*` and `sample.*`, then every layer's `Frame` and every node's `_Process` of the match; a part
holds the parts timed inside it, "after the nodes" is the time from the last node's update to the drawing, where the
deferred calls and the interface's redraws run, and "not timed" is what lies in none); the processor time of the whole process in cores
(every thread: the simulation's and the workers' too); the managed garbage a second, the collections per generation and the longest pause; the methods the runtime compiled
in the window and the time that took (code that runs for the first time waits for its compilation: a single long frame); the
managed heap, the process's memory and the video memory; draw calls, triangles and nodes. A part of the game adds rows of
its own with an entry of `PerformanceHud.Sources` (an `IPerformanceSource`; mods.md §14.5); a match adds, in its scope, its
simulation's (`MatchPerformance`: ticks a second, the time of one tick on the simulation's thread from
`ISimHost.TickTotalMs`, how busy that thread is, what the main thread waits for a tick and spends taking over the ticks'
changes, the mirror view's time). The display's own texts are plain English in the code, not text keys: a diagnostic is
not translated. Hidden it costs one test a frame. An unattended run from the project (`godot --path src/Sadk.Game`) runs
the C# assemblies of the Debug build, so its processor times are well above a release's (`tools/export-game.sh`).

`core.game.match?stats=true` logs a `STATS` line every two seconds (the frame rate, the longest frame and process step,
the terrain's main-thread share, the collector, the render times; the memory: `rss` the process's resident set, `godot`
Godot's own allocations, `objects`, `nodes` and `orphans` Godot's object and node counts, `resources` the resources
loaded by path, `vram` the video memory, so a growth shows whose it is; `MapViewStats`) and profiles the tick driver
(`SimDriver.Profile`): a frame in which the simulation's advance and the consumers of its records take 10 ms or more is
logged as `SLOW FRAME <ms> ticks=<n> records=<n> owed=<n> jit=<ms>/<n>` (the ticks whose records the frame took, their
records, the due ticks that had not run then, the time the main thread spent in it compiling methods that ran for the first
time and how many: a long frame of first runs, not of work) with its parts of 1 ms and more, the longest first: `advance` (taking the records: no tick runs
in it and it waits for none), each handler of the
driver, each record consumer by its name, the renderer's feeds among them (`core.game.feeds.streets`,
`core.game.feeds.settlers`, ..., `BaseFeeds`), and each layer's map-change handler
(`TerrainLayer.MapChanged`, ...); a part holds the parts timed inside it. A step anywhere on the main thread is timed by
`using (FrameProfile.Time("name")) ...`, which costs a test when no profile runs. The match UI's own per-frame work, which
runs outside the driver's frame (the selection, the info box, the cursor's pick and marker, the hover tooltip, the selection
ring following a ship), is timed by `UiFrameProfile` the same way and logged as `SLOW UI <ms>` when its parts reach 4 ms.
A left click on the world logs `core.game.select: click at (x, y), ray building <id>: <what it selected>`.

The engine's share of a frame, which no section of ours times, has a line of its own with `--stats`: a frame of 50 ms or
more, or one in which the graphics driver built pipelines while drawing or for the surface cache (the two causes that hold
a frame: a look drawn for the first time), is logged as `LONG FRAME t=<s> frame=<ms> setup=<ms> main cpu=<ms> mirror
cpu=<ms> pipelines draw/surface/mesh/background=<n>/<n>/<n>/<n> gc=<ms>` (`MapViewStats`; Godot's
`RenderingServer.RenderingInfo.PipelineCompilations*`, also in the `STATS` line per window). `gc` is the collector's pause
time since the frame before (`GC.GetTotalPauseDuration`), so the line says whether a long frame was the collector's; the
`STATS` line has the window's longest pause as `gc` and the pause inside its longest frame as `gc in worst frame`, which
can be two different frames (`Sadk.Presentation.Diagnostics.FrameWindow`). A look that builds pipelines
in the middle of play belongs into the warm-up (renderer.md §8.7).

`--frame-log=<file>` beside `--stats` (or a match's `stats=true`) records every frame of the match, from the stats' start
on (its first three seconds settle, as for the `STATS` lines, but are recorded), into a ring of numbers made at the start
(`Sadk.Presentation.Diagnostics.FrameLog`: no strings and no printing in a frame); a thread of its own writes them as
comma-separated lines after every `STATS` window and at the match's end. The sample is taken in the stats node's update,
which runs after every other node's (`ProcessPriority`), so `interval_ms` (the time since the sample before, from
`timestamp`, the `Stopwatch` clock that the runtime's event traces use too) and `gc_ms` (the collector's pause time since
the sample before) cover the same interval, and the driver's hand-over of that frame belongs to it. The columns: `seq`,
Godot's `process_frame`, `timestamp`, `interval_ms`, `real_ms` (the presentation clock's step), `gc_ms`, `gen0`..`gen2`
(collections since the sample before), `alloc_kb` (the whole process's allocations), `jit_ms` (the main thread's
compiling), `drawing_ms` (the last drawing, Godot's frame signals), `driver_frame` (the process frame the driver's columns
come from; -1 outside a match), `waiting_before` and `kept_back_before` (the records waiting for the main thread and those
kept back on the simulation's side, read before the advance takes any), `records`, `ticks`, `owed`, `advance_ms`,
`consumers_ms`, the host's hand-over counts since the sample before (`keep_backs`, `thinned`, `thinned_again`,
`compacted_arrays`, `samples_copied`, `releases`: `SimHost.Handovers`), and `main_alloc_b`, the bytes the main thread
allocated since the sample before (`GC.GetAllocatedBytesForCurrentThread`: exact, the frame's own garbage without the
simulation's and the workers'; a frame without records shows the per-frame garbage of the nodes alone). The host counts the hand-over always
(`Sadk.Session.HandoverCounts`): the turns that handed records over, those kept back behind a full queue
(`SimHostOptions.RecordQueueLimit`, sim-boundary.md §4.3), the kept-back records whose superseded motion samples were dropped
(and of those the ones compacted before), the arrays and samples the compaction made and copied, the lists of pooled arrays
made again, the releases of the kept-back records and the most released at once, the most records waiting and kept back,
and the main thread's takes, their records and the most in one; each count is written by one thread only and is no part of
the simulation's state (not hashed, not saved, in no record).

A quit that has not ended 10 s after it began (`SADK_QUIT_WATCH=<seconds>` sets the time) writes a report to the standard
error and to `<user data>/logs/quit-hang-<time>.txt` (`Sadk.Game.QuitWatch`): the quit's last step, every thread of the process
with its state and the system call it waits in, and, where `dotnet-stack` is found (`SADK_DOTNET_STACK=<path>`, the `PATH` or
`~/.dotnet/tools`; `dotnet tool install dotnet-stack --tool-path <folder>`), the managed stack of every thread that has one. A
quit that ends in time writes nothing.

`--map-code=allow|without` answers the question before a map's code runs (`docs/remake/map-editor.md` §6.3) for a run nobody
watches; the answer is not remembered.

`--script=<file>` runs a flow across modes as a player goes through it (`Boot.RunScript`): one step per line at its time in
real seconds from the end of the start (whatever the game speed, also while paused). A script run is unattended as a
`--quit` run is: the start asks nothing (after a reconversion it does not wait for the conversion screen's Continue,
differences with the original are only logged). The steps: `<seconds> <intent>` emits an
intent, `press <button text>` presses a visible button as `--press` does, `click <x> <y> [right]` clicks at a point of the
window through the viewport's input, `key <name>` presses and releases a key (Godot's key names: `Escape`, `Space`, `V`;
modifiers before it: `Shift+Enter`, `Ctrl+A`), `type <text>` types the rest of the line character by character (into the
focused edit field, e.g. the chat's), `hold <name> <seconds>` holds a key that long, `move <x> <y>` moves the mouse there, `drag <x0> <y0> <x1> <y1>
left|right|middle [frames]` presses a button at the first point and moves the mouse by the way to the second in even steps
from wherever the pointer is each frame (10 by default; the original camera's drag and look-around capture the pointer and
read each frame's motion, and put it back where the drag began when the button is let go), then releases it; with a display the mouse moves are the system pointer's (the viewport's mouse position
follows only that), `focus out|in` sends the window's focus loss or gain, `shot <file>` saves the window's picture, `tree <file>` writes the interface's node tree (every `Control`, as `name: class`
indented by depth; the proof that a change of the HUD's registries leaves its nodes as they were), `quit [code]` ends the game; empty lines and `#`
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
preview follows the cursor (the planned street, the hovered extension pale, a part a click would cut back red; a water
street as buoys), the cursor shows the street marker on its cell and the slope arrows around the last waypoint (unattended
runs print them as `core.game.build: street cursor on ...`), a click on a flag finishes it, a second click on the last
waypoint gives the create-flag button for a free end, a right click cancels
(0x20007). Unattended, the intents `core.game.select {x, y}`, `.action {button, confirm}`, `.street {x, y}`, `.cancel`,
`.hover {x, y}` drive it, `core.game.infoboxtab {page}` clicks the open info box's tab button (the store's soldier tab is
page 1). Info boxes: the view keeps the box it built per box type and shows it again for the next object of the type
(mod-api.md M12 "Kept info boxes"); `core.game.infobox.check {frames=3}` builds the shown box anew beside it for the same
object, writes both for `frames` frames and prints whether the two node trees show the same (kind, name, visibility, place,
size, colours, mouse filter, tooltip, rich tip, text, picture, button and tab state, bar value, by path);
`core.game.infobox.walk {rounds=2, wait=20, gap=40, per=2, direct, site, shots, measure, furnish}` (with `furnish=true` and a
god player it first places one building of each type of the tribe's build menu around the home building, those that widen the
territory first) selects the local player's buildings in turn (by id, at most `per` of each box type, 0 all; then back, forward,
… for its rounds), checks each box `wait` frames after its selection, saves a picture into the folder `shots` when one is given,
clears the selection and waits `gap` frames (longer than the box's fade; with `direct=true` the next building is selected while
the box shows), with `site=true` then places a site of a type it showed (production first, the first with room) beside the home
building with god mode off, joins the home building's flag to its flag by a street, checks its box, lets it be built (god mode
on, speed 20) and checks the finished building's box, and prints a sum (`core.game.infobox.walk: done: …`); with `measure=true`
it prints the kept boxes' controls, Godot's memory, its nodes and objects and the managed heap twice 30 frames apart (the
readings' noise), drops the boxes and prints them twice again. A walk asked while another runs starts after it;
`core.game.infobox.kept {drop}` prints the kept boxes, their controls, Godot's memory and the managed heap, and drops them
with `drop=true` (two calls a few frames apart give the bytes they held). `core.game.pointer {x, y, up, settler, sx, sy, widget, ship, route, end, click}` moves the mouse onto a cell's point (raised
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
and player count, the options (start resources, win condition, fog of war) and the eight player rows (the original's six and
core.game's seventh and eighth, `patches/free-game-rows.xml`; type and computer level, tribe, team, colour, start position) with
the original's rules, a map offering the rows of its start positions. Start emits `core.game.match` with the setup and
`loading=true`, which shows the original's loading panel (`menuLoading.xml`) while the match is built, its bar moving by
the original's stages and staying until the match's first picture stands (the log's `core.game.match: loaded in N ms, F
frames`, `memory: swept after the match's load in N ms, the heap A to B MB` and `core.game.match: the loading panel fades
N s after the load` lines; the start on a converted installation shows the same panel from its first frame to the finished
main menu: `start: the loading panel made in N ms`, `memory: swept after the start …` and `start: the loading panel fades N s
after the load`; `--verbose` logs every report as `loading: <fraction> <key> at <ms> ms`); the back button and the end-of-game dialogs (`menuGameEnd.xml`, whose "Quit"
leaves once the statistics close) return to the main menu. The first row's type offers, after the player, the computer
levels too (the remake's own): a computer plays the row and the match is **watched** (`core.game.match?watch=<slot>`, the
row's start position): the fog of war off, the view and HUD the watched player's, and only the commands a watcher may send
(`GameCommandAttribute.Watcher`: the game speed, a cinematic's end, the debug commands). A match without a local human
watches the slot `watch` names, else its first player.
Unattended, `core.game.freegame {map?}` opens it and `.map {map}`, `.row {row, type, level, tribe, team, colour, hq}`,
`.options {resources, win, fog, god}`, `.choosemap {row, ok}` and `.start` work its controls (`type` 0 closes a row, row 0's
the player, 1 a computer; `level` an entry of a computer's difficulty list, the levels and then the offered profiles that are
no level; `team`, `colour`, `hq` the presses of their buttons; a LAN room's `core.game.lan.room {row, type, level, ...}` alike):

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility -- --install=$HOME/sadk_game \
    --quit "--emit=core.game.freegame;core.game.freegame.choosemap?row=8&ok=true;core.game.freegame.row?row=1&type=1&level=1&tribe=2;core.game.freegame.start" \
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

**Chat and typed cheats.** The in-match chat (`Hud/ChatPanel.cs`, `menuingame.xml` `chat`) opens with Enter; Enter sends
the line (Shift+Enter to the team) and closes it, Esc empties it. Lines travel through the session's chat seam
(`Sadk.Session/ChatTransport.cs`: `IChatTransport`; offline `OfflineChat` sends each line back at once as the local player's,
`default (All): text`, as the original's offline manager does). Offline, the line is first compared with the original's five
cheats (`Hud/TypedCommands.cs`, the registry `core.game.typedCommands` by line, exact and case-sensitive; the line is still shown): `WhatTheHell` (game speed 20, the command
`core.game.speed`), `WhatCanEyeSee` (the map explored, `core.game.cheat.explore`), `ItsLikeAJackpot` (10 of each good into the
first finished depot, `core.game.cheat.jackpot`), `ThatsANiceView` (the original camera's free flight on and off, arrows
and middle-button look, the wheel moves up and down) and `DontWantToLose` (the victory dialog). The world's cheats are commands
of the local player, so they are in the command log and replay; the cheat commands are refused in a network match. The god
mode shares their rules (`Simulation/Debug/Cheats.cs`). A smoke run:

```
printf '2 core.game.match?map=MP_2P_steinfjord\n28 key Enter\n29 type ItsLikeAJackpot\n30 key Enter\n32 shot jackpot.png\n33 quit\n' > chat.txt
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility --audio-driver Dummy \
    -- --install=$HOME/sadk_game --script=chat.txt
```

**Options, camera and autosave.** The options panel is a tabbed menu in the original's look: the frame and close button
of `menuoptions.xml`, the tab control of `menuIngameSettings.xml` (`UiTabs`, the original's page fade), the original's
bars, combo boxes and sliders (sadk-resurrected `docs/sim/frontend-screens.md` §3.7, its settings fields
`docs/sim/app-shell.md` §2.7; core.game's overlay `core.game.options`, which `engine.options` is routed to). It opens from
the main menu, the game menu `cbMenu` (Options toggles it; Save, Load, Main Menu and Quit fade it out), `btOptions` and its
key O. Every change applies at once and is written to the settings; there is no apply or cancel. A new panel is made at
each opening and freed after its fade-out; while it exists an offline match stands still. The tabs and their groups come
from the options registry (`EngineOptions.Build`, `Sadk.Engine.Settings.OptionsRegistry`), after the original's groups
VIDEO, AUDIO, INPUT, GAME and NETWORK: the engine's tabs Display (`display`: the original's VIDEO group with the window,
the graphics preset, the render scale and upscaler, anti-aliasing, texture filtering; Effects: SSAO and depth of field;
Performance: the terrain cache and the batching), Graphics (`graphics`: Landscape, Objects, Shadows, Water and
reflections), Sound, Controls (`keys`: core.game's INPUT group with the camera and cursor first, then the key bindings:
the engine's camera keys and one group per mod), Game (`game`: the interface's language, font and cursor, then the mods'
game sections: core.mainmenu's menu background, core.game's GAME group with its match settings), then the mods' own tabs in
load order (core.game's Multiplayer). A mod's user settings stand first in its section, then its match settings under a
note (they apply to new matches, a running match keeps the values it started with), then its startup settings under a note
(they apply when the mods load again); a mod that names no place gets a tab of its own. There is no Mods tab, and no
simple or advanced view: every setting is always shown. The preset stands in the VIDEO group after the window: one of the five quality
presets (`GraphicsPresets`: the original's presets 0..4, `Settings::ApplyQualityPreset` S 00695860, extended to the remake's
settings that cost; the first start picks one by the adapter kind, `GraphicsPresets.Detected`: discrete 4, integrated
and unknown 1, virtual or CPU 0) sets every value it covers on both graphics tabs at once, and the box shows Custom when
the settings hold none of them. Every setting appears exactly once: of the original's 27 options, 11
keep their own control, 7 are shown as the remake's finer control for the same value, and 9 are not shown (`cDetail` and `cTextureQuality` have no
effect yet, the lobby options and the connection type have no lobby or network yet; `OptionsLayout.OriginalPlaces`). The
camera: `core.game.camera.zoom` is `Unlocked` (default: the original camera's zoom goes continuously from its nearest step
to 3000 units, the tilt following the original's curve) or `Steps` (the original's five steps); the engine action
`engine.camera.reset_orientation` (key R) turns the camera back to its default heading and tilt and keeps zoom and focus. Where a
setting lives: what is not specific to this game is the engine's (`WindowSettings`: resolution, display mode, screen,
V-Sync, frame limit; `RenderSettings`: the original's eight graphics values and every renderer setting; `AudioSettings`;
`InputSettings`: key bindings; `InterfaceSettings`: language and font; `NetworkSettings`: connection type, all in
`settings.xml`); what belongs to core.game's screens and rules is core.game's user settings (`CoreGameSettings`, kept in the
mod profile: `core.game.camera.style`, `.camera.scrollSpeed`, `.camera.invertScrolling`, `.camera.borderScrolling`,
`.camera.invertLook`, `core.game.smartCursor`, `core.game.pauseBar`, `core.game.pauseMinimised` (a match without other
machines stands while its window is minimised, on by default), `core.game.autosave` and the six stored-only
`core.game.lobby.*` options); core.game declares no match settings (a change of taste to the original's rules would be
one, off by default). The old `<Interface smartCursor pauseBar>`
values of a `settings.xml` are not carried over. A slider of a setting with a range (an engine setting's or a mod's)
has an edit field in its middle (`OptionsLayout.TypedValue`): a number of the range typed there sets the setting as
typed, not snapped to the slider's positions. Unattended: `--emit=engine.options?tab=audio` opens it at a tab (tab
ids, their aliases or a group's or section's name), `core.game.options.tab {name}` (alias `.group`) switches tabs,
`core.game.options.change {control, index, value}` chooses entry `index` of a combo box or moves a slider to `value` (0..1)
by the control's name (a shown original control such as `musicVol` or `sScrollSpeed`, or a remake element's), `.close` is the close
button, `.hide` and `.toggle` are the game menu's; the `--script` runner also takes `wheel x y up|down [n] [shift]`,
`look dx dy` (a relative mouse motion: the first person's and the look-around's turn) and `shot <file>`:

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

**Game rules** (`docs/remake/mods.md` §14). Decisions of the simulation that a mod
may change are game rules: an interface with `[Slot("name")]` in the engine (`src/Sadk.Engine/Simulation/Rules/`;
`production.productAmount`, `transport.groupMembership` so far), implemented by classes with `[SlotImplementation]` in a mod's
simulation assembly. core.game implements each from the original's code, with the original's bugs fixed
(`src/Sadk.Simulation/Rules/` and beside each rule; `docs/known-bugs.md` "Bugs of the original that core.game fixes"); a later mod's
implementation replaces it (a constructor without parameters) or wraps it (a constructor taking the rule's interface), in
load order, optionally switched by a bool startup or match setting (`[SlotImplementation(Setting = "…")]`). The set is resolved once per
mod set (`SimulationCatalog.Rules`); a set whose layers read match settings is stacked again for each world and bound to the
world's match settings (`World.Rules`, `World.MatchSettings`, fixed for the match): a match with a switch off does not have
its layer, and a parameter is set when the layer is made. Saves and command logs record the layers of every rule that goes
beyond the base game (a mod's layer, or one a match setting decides; docs/remake/mod-api.md U4), and when a rule has more than
one layer, or a layer reads a match setting, the fingerprint of every rule enters the world's checksum (with every switched
layer off, nothing).
Named pieces and systems take the same switches and parameters (`[SlotImplementation(…, Setting = "…")]`, `[MatchSetting]` properties,
`[SimSystem(…, Setting = "…")]`): a piece switched or parametrised by a match setting is in the catalog's recipe
(`SimulationCatalog.Named`, with the profile's values, for the load's checks), and each world makes the stacks of the names
it is under anew with its match settings (`World.Named`, `NamedImplementations.ForMatch`; simulation code asks
`World.Named`); a match-switched system is placed in the tick with the others and made only by a world whose match has it
on (`SystemType.Switch`). The match records the stacks with their values (`registry:name` and
`owner:class[name=value]>…`, as a rule's layers) and the systems it made; the switched systems' ids enter its checksum, and
the settings these read are not hashed by value (`tests/TestMods/MatchPieceMod`, `MatchPieceTests`). A mod's match settings stand in its section of the options' Game tab (they apply to new matches, a
running match keeps the values it started with, and so do its saves and logs). Unattended,
`--setting=builderprofession.builderUsesBuildingProfession=false` (headless) sets a setting as the profile would, `--enable=<mod>` adds a mod;
the headless `world` and `validate-mods` print the resolved rules. The `builderprofession`
mod (`src/Mods/BuilderProfession`, "Builder uses building profession") decides at dispatch: a builder made for a new
building with a free worker slot pays the worker's missing tool at the depot he leaves and is drawn as that worker
(`SettlerSystem.SetLook`, `Settler.Look`, the event `SettlerLookChanged`); its class over core.game's piece
`construction.builder` takes him as the building's first worker in place (`VillageSystem.TakeAsWorker` over
`SettlerSystem.ChangeProfession`, the same id, the event `SettlerProfessionChanged`), and one who walks home instead gives
the tool back when he enters a depot (`EntityRemoved.Look`); an upgrade's builder is never promised. It is switched by its
match setting `builderprofession.builderUsesBuildingProfession` on the Game tab (`--enable=builderprofession`):

```
dotnet run --no-build --project src/Sadk.Headless -- world --install=$HOME/sadk_game --conversion=$HOME/.local/share/sadk-remake/converted \
    --game-folder=src/Sadk.Game --map=MP_2P_steinfjord --enable=builderprofession --ticks=1000
```

The `navalcombatfix` mod (`src/Mods/NavalCombatFix`, "Naval combat fix") is the maintainer's mod for the original game
(sadk-resurrected `mods/navalcombatfix`, its rules in `docs/navy-and-military.md` §7) on the marked surface, without
Harmony: a simulation half (`Simulation/`, no Godot) and a client half (`Client/`, the sea route's "Prepare naval invasion"
button) under one `mod.xml`. Its combat half (`Simulation/Combat/`) stacks on `military.seaLink` (`OwnHarbourSeaLink`:
own-harbour links for attackers and defenders, own and neutral landings, the route's, an idle or another street's ship, the
waiting invasion ship; the enemy distance over own routes), `navy.militaryMission` (`NavalMission`: own-route ends, the
defence's wait, the pickup state, the sinking of a lost fight's ship), `navy.ferry` (`NavalFerry`: a lent ship goes back to
its street) and `settlers.noHome` (`RetreatByShip`: stranded soldiers picked up by ship), its state in components of the
ships (`navalcombatfix.lent`, `.hold`, `.pickup`), reached through the system `navalcombatfix.combat` (`CombatBook`). Its invasion half (`Simulation/Invasion/`) stacks on `navy.expedition`
(`InvasionExpedition`: scouting, the invasion's states `InvasionStates`, the takeover of an unguarded harbour through
`HarbourTakeover`), with the command `navalcombatfix.prepareinvasion` and the system `navalcombatfix.invasion` (a waiting
ship's start in its component `navalcombatfix.invasionWait`). The
twelve keys of the original's `navalcombatfix.ini` are its match settings with the ini's defaults (`NavalSettings`); a key
switched off passes that case to core.game. The tests are in `tests/Sadk.Tests/Mods/NavalCombatFix` (`SimKit.NavalCombatFix`);
`--enable=navalcombatfix` switches it on for a run.

Every load stage reports its problems as `Diagnostic`s (owner, severity, source, message; `ModSet.Diagnostics`); `validate-mods --mod=<id>`
prints only the problems of that mod.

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
patch them), the map's ambient emitters (`Renderer/Audio/MapAmbients.cs`) and the world's triggers (`Clips/ClipEventRunner.cs` with `Audio/ClipSoundEvent.cs`: the
clips' `<Sound>` events; `WorldSounds.cs`). It runs on Godot's buses Master, Music, Ambience, Effects, Interface and Voice
(`AudioBuses`; mods can route sound types to other buses or add buses). The options panel's AUDIO group has six sliders
(`AudioSettings`, the game folder's `settings.xml`): the original's master, music (0.3 by default, as the original),
effects and interface and notifications (the clicks, dialogs and the message list's sounds), then the remake's ambience and
voice (its own splits of the original's `effectVol` and `interfaceVol`) and the mute when the window loses focus (on by
default; the original's only mute, `WM_ACTIVATE`).

The characters (GPU-skinned settlers, oxen, animals, ships; `docs/remake/renderer.md` §9) have a mode of
their own without a simulation, `core.game.charactergallery`: every settler type of a tribe in a grid playing a clip, the
animals, the ox and the tribe's ship, settlers walking to and fro on synthetic samples at 10 ticks per second, a row for
the levels of detail; switches for the clip, Godot's levels, the notifiers and own walk cycles; `field=1000&stats=true`
measures (the parameters are in `CharacterGalleryMode`):

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility \
    -- --install=$HOME/sadk_game --quit "--emit=core.game.charactergallery?map=MP_2P_steinfjord&tribe=Scots&clip=Walk&hud=false" \
    --shot-after=14 --shot=gallery.png
```

The 3D village behind the original's main menu (sadk-resurrected `docs/sim/lobby-world-client.md`, `lobby-rendering.md`) is
`Sadk.Presentation.Lobby.LobbyWorldView`: one node per zone built from `LobbyData` (the converted `lobby/` folder through
the virtual file system), objects per class with the class's model and mesh, `instancing="true"` classes as `MultiMesh`
cells, `fadeout_start`/`fadeout_end` as visibility ranges with fade, the render-mask categories as nodes the option
"object details" switches, the zone's linear fog, ambient light and sun (`LobbyZoneEnvironment`), and the menu camera
(`LobbyMenuCamera`, mode 5: the three presets, yaw sway, a horizontal fov of 72°; the arithmetic is `LobbyCameraMath`). Placements map the
engine's axes to Godot's by negating z (`LobbyAxes`). The materials are behind `ILobbyMaterials`; the default is the
original's shaders (`OriginalLobbyMaterials`): per surface the `materials.xml` pass table (`LobbyMaterialVariants`), the
variant of the game's settings and a chain of Godot materials, one per technique, each drawing only in the views (main,
mirror, shadow map) and for the objects (all, opaque, fading) that pick it (`LobbyMaterialPlan`). A technique is the
shader `shaders/lobby/<effect>/<technique>.gdshader` (pass n + 1 of a multi-pass technique `<technique>.<n>.gdshader`)
over one include per effect file (`lobby_shader`, `lobby_parallax_shader`, `lobby_plants`, `lobby_terrain_shader`,
`lobby_sky_shader`, `lobby_water`; `lobby_common.gdshaderinc` holds the globals `sadk_lobby_*`, the pass test, the fade
and the fog); a mod replaces a technique or adds an effect by shipping the file at that path. The water's reflection is
`LobbyMirror` (a planar mirror about y = +0.1, sized as the match's), the static `skyWaterReflection.dds` when the
reflections are off. The shaders compute in gamma space; on the Compatibility renderer an unshaded material's output is
shown as stored, so they hand it the gamma value there (`lobby_unshaded`). A mod registers other materials with
`LobbyMaterialProviders.Register`. The mode `core.mainmenu.lobbyview` shows the world alone
(`preset`, `zone`, `details`, `time` to fix the sway's clock; `x`, `y`, `z`, `pitch`, `yaw`, `distance` for another pose in
the engine's axes; `stats=true` prints fps, draw calls and primitives every two seconds):

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility \
    -- --install=$HOME/sadk_game --quit "--emit=core.mainmenu.lobbyview?preset=2&time=0&stats=true" --shot-after=14 --shot=lobby.png
```

Behind the main menu the same world is drawn by `Core.MainMenu.MainMenuBackdrop` (zone 0, camera preset 0 on the main panel,
1 on the single-player panel, the campaign panel leaves it: `SwitchPanel` S 005df8b0). The menu's layout `BG_3D` sets the
flag `nMenu::System.worldActive` (`MainMenuRules.WorldActiveAfter`, with the writes the menu makes: S 0060cb80, S 005e27c0,
S 005df2c0), and while it is set and the user setting `core.mainmenu.backdrop` ("3D menu background", Interface tab of
the options, on by default) is on, the world stands under the menu instead of the plain colour. It is built once per
menu, two frames after the menu's first (the menu appears with the plain colour, then the village is there after one step
of about half a second), kept through the menu's rebuilds and freed with the menu. Its graphics options are the game's own
settings (`Sadk.Presentation.Lobby.LobbyGraphics`: object details, shadows, reflections, per-pixel light, and the
zone's fog unless the game's fog is off). Unattended: a `--script` flow with `click 1320 78` presses the first button of the
panel (single player); `engine.options?tab=interface` and
`core.game.options.change?control=modcore_mainmenu_backdrop&index=0` switch the setting off (stored in the profile).

Without Godot:

```
dotnet run --project src/Sadk.Headless -- convert --install=$HOME/sadk_game     # start check + conversion
dotnet run --project src/Sadk.Headless -- verify --install=$HOME/sadk_game      # loads every converted asset
    # and parses every map package's world part to its last byte with the base game's registry (the doodad lifetimes
    # the property scripts set decide the record sizes), every type id it names known
dotnet run --project src/Sadk.Headless -- convert --full --out=<a>; ... --out=<b>; ... compare <a> <b>   # determinism
dotnet run --project src/Sadk.Headless -- replay --log=<file.sadkreplay> --game-folder=src/Sadk.Game   # a session again
dotnet run --project src/Sadk.Headless -- world --map=MP_6P_ship_ahoi --game-folder=src/Sadk.Game   # a world from a map
dotnet run --project src/Sadk.Headless -- world --load=<file.aav> --ticks=3000 --navy --game-folder=src/Sadk.Game
    # a world from a save, run on; --navy prints the sea routes (harbours, owners, ends, ships) and the ships at the end;
    # a save of a map with a script runs it again (MatchMaps.ForSave: the package the save was started from) and prints
    # its quests, onLoaded's calls and the script's events tick by tick, every cinematic finished at once, as --map does;
    # --slow=<ms> prints, for every tick slower than that, its systems' times of 1 ms or more (World.MeasureSystems: where a
    # slow tick's time went; a tick far above the sum of its systems lost the time outside them, to the collector or to
    # another process); --census prints at the end the settlers per owner and each player's buildings, flags and streets;
    # with --ticks it prints the tick times and the bytes the ticks allocated on the tick thread ("allocated a tick": the
    # systems, the net tick check, the records; the first ticks after a load include the searches' map-sized arrays), and the
    # same for the steps after the warm-up ("steady from step 1001"; --steady-from=<steps> sets the warm-up, default 1,000);
    # --events[=<rows>] counts the events of the steps' records by their concrete type (after each step, outside its
    # measurement) with each type's instance size, the records' arrays of references and the motion samples; --gc prints the
    # collector during the steps (collections per generation, pauses, the longest inside one step, the process's allocations)
    # and the heap after a full collection taken after the last step, while the run still holds what it keeps
    # (--map and --load alike); --stream (--map without --commands) reads each step's records as it returns them and keeps
    # none, where the run by default keeps every record for its end report: the same report, for a long run's measurement
dotnet run --project src/Sadk.Headless -- world --map=C01 --ticks=5000 --game-folder=src/Sadk.Game
    # a campaign map (map type 1, its own slots) with its map script: the quests, messages and script requests per tick,
    # every cinematic finished at once (core.game.cinematicfinished), the sd_ store and the script's reports at the end
dotnet run --project src/Sadk.Headless -- world --map=MP_4P_icicles --seed=123456 --ticks=3000 --game-folder=src/Sadk.Game
    # a world with a game seed (decimal or 0x hex; invalid: exit 2): its chests are distributed as in a network match
    # (S 00775dd0), a test setup the original makes only for a network match
dotnet run --project src/Sadk.Headless -- world --map=MP_2P_steinfjord --game-folder=src/Sadk.Game --commands=<file> --ticks=100 --log=<file.sadkreplay>
    # a scripted session, one command per line: "<tick> core.game.startstreet {\"X\": 46, \"Y\": 55, \"Water\": false}", then
    # --ticks more; its milestones (settlers, packages, completions) and the end summary cover both; the match
    # mode shows a logged session with "--emit=core.game.match?map=MP_2P_steinfjord&replay=<file.sadkreplay>"
dotnet test tests/Sadk.Tests --no-build --filter "Category!=Heavy"   # the light suite (~30 s)
dotnet test tests/Sadk.Tests --no-build                              # the full suite; tools/test.sh runs it by segment ("Tests")
```

### Allocation bench (`--alloc-bench`)

The launch option `--alloc-bench[=<folder>]` (after Godot's separator), with a match loaded from a save
(`--emit=core.game.match?load=<save>`), runs a scripted bench over that match that measures the managed garbage per frame
(`src/Sadk.Client/MatchView.AllocBench.cs`) and then ends the game; nothing else in the game reads the option. After the match's
first picture it waits through a warm-up (twice the segment's frames idle, then one unmeasured pass of the panning, zooming,
building and interface actions on a lane north of the home building) and then measures eight segments of 300 frames
(`--alloc-bench-frames=<n>` for a short run) with the simulation running and the same eight with it paused (held,
`SimDriver.Hold`: no tick becomes due, while the scene tree, the input and the commands go on; the player's pause would stop
the tree and the world's input too):
`idle` (the start view on the local player's first storage building), `pan-new` (the camera moved by the scroll step of a
60 Hz frame, half the arrow keys' speed, along a lane it has not panned over: east of the home building while running, west
while paused), `pan-cached`
(the same lane again from the same start), `zoom` (wheel notches over the original's zoom steps), `crowded` (the home building
at the farthest zoom step), `build` (the info map on; once a second a left click on a free cell, the build menu's button of the
first type of its first tab, a click on the site, its destroy action confirmed, a right click) and `ui` (the home building's
info box and a tab of it, the statistics' tabs, the quest log, the pointer over cells) and `pan-far` (the farthest zoom step and
the arrow keys' speed over ground no other segment shows: running east along the map's top rows, paused south along its east
columns; the log names the view's ground in cells). `--alloc-bench-segments=<name,...>` measures only the segments named (the
warm-up always runs). `--alloc-bench-shots` saves pictures of the running `build` and `ui` segments into the bench's folder
(`build-044.png`: a site selected; `ui-025.png`, `ui-055.png`: the home building's box and its second page; `ui-100.png` to
`ui-190.png`: the statistics' tabs; `ui-230.png`: the quest log), a look check whose pictures fall into the measured frames. The mouse moves and clicks through
input events, as `--script` does on Wayland. Each segment starts after 60 frames that set it up. The info boxes the view keeps
(mod-api.md M12 "Kept info boxes") stand from the warm-up on, so every measured selection shows a kept box;
`--alloc-bench-cold-boxes` drops them as each segment is set up, so a segment's first selection of a type builds its box
(`build`'s first site at frame 36, `ui`'s home building at frame 1) and the later ones (`build` frames 96 to 276) show it again.

Per frame the bench takes the main thread's allocated bytes (`GC.GetAllocatedBytesForCurrentThread`) as the frame's last node
(the highest process priority), so each value covers one whole frame; per segment the process's bytes
(`GC.GetTotalAllocatedBytes(true)`) and the collections per generation. It writes `frames.csv`, `segments.csv` and
`summary.md` into the folder (empty: the user folder's `alloc-bench/`), and the same through the EventSource `AllocBench`
(`AllocBenchEvents`: `SegmentBegin`, `Frame`, `SegmentEnd` right after the closing readings, `SegmentBytes`,
`SegmentCollections`, `BenchEnd`), so a trace's events fall into the segments and frames by their time stamps. 20 real
seconds after `BenchEnd` the game ends. In a running segment the simulation keeps its own wall clock (sim-boundary.md §4.3),
so its records per frame, and with them the bytes, follow the real frame time; `frames.csv` has each frame's real time and
ticks.

A trace of a run: an export with the assemblies' PDBs (`DEBUG_SYMBOLS=1 tools/export-game.sh <folder> linux`), launched by
`dotnet-trace` (the sampled allocation events exist only when their keywords are on as the runtime starts, so an attach
does not get them; with both keywords on the runtime raises one for every allocation, with its stack). `dotnet-trace` waits
10 s for its child's runtime to connect. In a headless Weston, which offers no server-side window decorations, Godot's
Wayland start loads libdecor's GTK plugin, and its GTK start waits about 25 s on the session's D-Bus, so the runtime comes too
late; `LIBDECOR_PLUGIN_DIR` naming an empty folder leaves the plugin out (a headless window needs no frame), and Godot's start
takes about a second. The runtime writes the type names into its type events only with the keyword `gcheapandtypenames`.
`++` is Godot's other separator for the game's arguments, since `dotnet-trace` takes the `--`. The trace stops on `BenchEnd`
(`dotnet-trace` then ends the game):

```
LIBDECOR_PLUGIN_DIR=<an empty folder> dotnet-trace collect --providers AllocBench --clreventlevel verbose \
    --clrevents gc+gcsampledobjectallocationhigh+gcsampledobjectallocationlow+type+loader+jit+jittedmethodiltonativemap+gcheapandtypenames \
    --buffersize 1024 --stopping-event-provider-name AllocBench --stopping-event-event-name BenchEnd --show-child-io -o run.nettrace \
    -- <export>/linux/SAdK_Remake.x86_64 --fixed-fps 60 --disable-vsync --resolution 1920x1080 \
    ++ --install=$HOME/sadk_game --no-border-scroll --quit "--emit=core.game.match?load=<save.aav>" --alloc-bench=<folder>
dotnet run --project tools/AllocBench -c Release -- trace run.nettrace <report folder> --symbols=<export>/linux/data_Sadk.Game_linuxbsd_x86_64
dotnet run --project tools/AllocBench -c Release -- scan <export>/linux/data_Sadk.Game_linuxbsd_x86_64 <static-sites.csv>
```

Without the time limit: `dotnet-trace collect ... --diagnostic-port <folder>/diag.sock` (it listens), then the game started
with `DOTNET_DiagnosticPorts=<folder>/diag.sock`: its runtime connects as it starts and waits, suspended, for the session.

The game's window settings (`settings.xml` beside an export, `<Window>`) apply over Godot's `--resolution`: a bench at a
given size sets them there (`mode="Windowed" width=... height=... vsync="Off"`).

`tools/AllocBench` (outside `Sadk.sln`): `trace` turns the trace into an `.etlx` beside its report (once) and writes
`segments.csv` (per segment the bench's counters against the sum of the sampled allocations, main thread and process, with the
gap in per cent, the allocation ticks and the collections both ways; the sums once with each object's size rounded up to the
heap's 8 bytes, which is what the counters count, and once with the events' own sizes), `frames.csv` (per frame of the main
thread), `big.csv` (every single object of at least `--big=<bytes>`, default 1 MB, with its time, where in the bench it fell
and its whole stack), `sites.csv`
(by segment, thread, type and the first frame in the game's own code, a module `Sadk.*`, with its source line and the allocating
frame), `detail.csv` (the same with the path through the game's own frames, the outermost of them as the entry, and for the
main thread the frames a site allocated in and its worst frame), `lines.csv` (the main thread by source line, all types of a
line together, its frames and worst frame summed per frame), `worst-frames.csv` (each segment's frame with the most main-thread
bytes, by the lines that made it), `threads.csv` and `summary.txt`; the threads are named by the root-most frame of the game's own
code their allocations come through (`sim` for the simulation's thread). `--stacks-of=<text>|<text>...` adds `stacks.txt`: the
whole stacks, Godot's and the runtime's frames included, of the allocations whose type or allocating method contains a text,
for a site whose own frames do not say what allocates below them. `scan` lists every IL site of the client assemblies (default
`Sadk.Client`, `Sadk.Presentation`, `Sadk.Game`, `Sadk.MainMenu`, `Sadk.MapEditor`) that makes managed garbage or may, with its
source line from the PDB: `newobj` of reference types (delegates, closures and iterators apart), `newarr`, `box`, the
conversions of a string to `StringName` and `NodePath`, Godot calls that return arrays, collections, strings,
`StringName`/`NodePath` or objects, `Godot.Collections` constructors, `Callable.From`, calls through `params Variant[]`, a
`Variant` made of a value it keeps on the heap, and Godot calls that take a managed array or string (`interop-in-array`,
`interop-in-string`: a native copy per call, no garbage). `finalizable <assembly folder> <out.txt>` lists the types of the
folder's assemblies with a finalizer in their hierarchy (Godot's wrappers among them).

### A network match without Godot (`host`, `join`)

Two (or more) headless processes play one match in lockstep over the UDP link on 127.0.0.1 (the session layer of
`src/Sadk.Session/Net/`, the original's protocol of sadk-resurrected `docs/sim/network-session.md` §3, over the remake's
transport of docs/remake/multiplayer.md §2):

```bash
dotnet run --project src/Sadk.Headless -- host --map=MP_2P_steinfjord --slots=human,remote --game-folder=src/Sadk.Game \
    --commands=<host script> --ticks=2000 [--port=5479] [--password=<text>]
dotnet run --project src/Sadk.Headless -- join --game-folder=src/Sadk.Game --commands=<join script> --ticks=2000 \
    [--port=5479] [--password=<text>]
```

- `host` opens the session on the map: the `--slots` entries `remote` are the joiners' slots, `computer` slots play as
  computers on every side (`MP_4P_icicles --slots=human,remote,computer,computer`). It starts the loading when every
  human slot is filled and ready (`--wait`, 60 s): a joiner says ready once it has its slot and the room's map, so one that
  fetches first (below) is waited for.
- `join` connects to the port. The host refuses it with the original's kick reasons: `!VERSION MISMATCH` (the protocol),
  `!CHECKSUM MISMATCH` (the content hash of the mod set's identity: the registry, the mods with their versions and, for mods
  that are not built in, their files' hashes, the rules and the Harmony patches on simulation code: `--enable` and the mods
  must match),
  `!PASSWORD_MISMATCH`, `!GAME FULL`. The match settings (`--setting`) are the host's: the content hash is taken of the mod
  set's identity with every match setting at its declared default (`MatchIdentity.Of(catalog, registry)`), so the sides'
  own values part nothing. A room of the game (LAN or lobby) carries the host's match settings to the joiners the same way
  (`NetSession.HostRoom`, the description's remake part); a `join` to such a room builds its world from the room's slots
  as the original's `SetupSession` S 004562d0 does (`NetSession.BuildRoomSetup`), since a room carries no match setup.
- Each side runs `--ticks` ticks with its own `--commands` script (the `world` format; the commands are its player's and
  run two net ticks after they are submitted), prints the session's notices, then the sides exchange their per-system
  state hashes and print a summary. Exit code 0: in sync and equal (also after a desync a resync mended); 3: a desync;
  1: an error or a refusal.
- A joiner refused for a map it does not have (`!MAP NOT EXISTING`) or a mod set that differs (`!CHECKSUM MISMATCH`) fetches
  what it lacks from the host (assetshare, docs/remake/multiplayer.md §4) and joins again, up to three rounds (`--no-fetch`:
  not). Received maps go to `<SADK_USER_DATA>/maps-received/`, mods to `<game folder>/mods/received/`; a mod with code needs
  `--map-code=allow`. The host prints what it sends (`[host] assetshare: ...`).
- `--desync-at=<tick>` is the test switch: one side adds a unit to its own stock at that tick, the session reports
  `!DESYNC DETECTED` when the village's part of the check comes round (docs/remake/multiplayer.md §6) and two net ticks
  later, names the differing systems, and the host resyncs the side (its world as a save, docs/remake/multiplayer.md §5;
  `!RESYNC DETECTED` follows). `--desync-at=<tick>:<part>` plays a difference in one part of the check instead (a name of
  `World.CheckParts`, or `random`, `ids`): this side's check and state hashes differ there from the tick on, until a resync,
  so how soon each part's difference is seen can be measured. `--cut-at=<tick>:<s>` makes this side's socket deaf both ways
  for that long, so the connection ends and the player comes back; `--die-at=<tick>` ends this side's process without a word,
  so its players change host (three processes: `--slots=human,remote,remote` on `MP_4P_icicles`). `--reconnect=<s>` is how long
  a host keeps a dropped player's slot (60; `0`: the original's rules), `--reconnector=<host wait>,<client waits>,<retries>,
  <waits failed>` stands in for `network.ini`'s `[Reconnector]` (30, 3, 5, 4; `15,1,5,1` for a quicker test). `--ping=<s>` is the host's ping and net tick
  length period (2.5 s; `0`: off; on 127.0.0.1 the length goes to 1), `--stall-timeout=<s>` the seconds before a silent
  peer is dropped (30; `0`: wait for ever, as the original). `--seed=<n>` gives the host's session that game seed
  (decimal or `0x` hex; without it a random one), so a run's chests can be placed again.
- `--save-at=<tick>:<file>` saves this side's world to the file after the tick; `--load-at=<tick>:<file>` has the host load
  the save file into the running match at the tick (`NetSession.LoadIntoMatch`, docs/remake/multiplayer.md §9): every side
  is held, the host loads it, the players get the loaded world as a resync's, and the match goes on from the save's tick.
  With the game as the joined player (`core.game.lan?address=127.0.0.1:<port>&join=true`) this runs the host's load against
  the game.
- `--transport=tcp` carries the session over the plain TCP link of the tests instead of UDP; any other name opens that link
  of the registry (`engine.udp`, `engine.tcp` or a mod's, `NetLinks`, docs/remake/multiplayer.md §2 "Links"), without the
  runner's loss options; `--host=<ip>` is the address
  the host binds and the joiner connects to (127.0.0.1). `--loss=<percent>` (`--loss-seed=<n>`) drops that share of the
  datagrams that arrive at this side's socket.
- `--lan` (both sides) runs the LAN game: the host listens on every network (unless `--host` says) and announces its room
  from its game socket to `network.ini`'s broadcast port (UDP 6582, the limited and each network's directed broadcast, once a
  second); the joiner needs no address: it listens there and joins the first game it hears of (`--game=<name>`: the one of
  that name), at the address the record came from and the record's game port. The host prints when its announcement closes
  (at the start of the loading).
- `--rendezvous=<host[:port]> --game-id=<n>` (both sides) runs a lobby game's connection ladder against a lobby's rendezvous
  (UDP 7074 by default): the host registers its socket for the game id, the joiner tries the address, then hole punching,
  then the relay, and prints the way that worked; `--ladder=direct,punch,relay` leaves rungs out. Test against a private copy
  of the lobby (below), never the public one.
- Run both through `.claude/tools/heavy.sh` on this machine (one Godot-free job each). Headless takes its user folder from
  `SADK_USER_DATA`; the game does not (it uses Godot's user folder): two games on one machine get their own with
  `XDG_DATA_HOME=<folder>` each.

### A LAN match in the game (`core.game.lan`)

The main menu's `BtMultiplayer` opens core.game's multiplayer panel (`core.game.multiplayer`, declared in core.game's
`intents.xml` with core.mainmenu's `addmenupanel` and `addmenuitem`, as any mod declares a panel): `BtLobby` (the
online lobby, below) and `BtLan`, the games of the local network (`src/Sadk.Client/Lobby/LanOverlay.cs`). The options'
Multiplayer tab holds the network games' settings: the callsign (`core.game.multiplayer.callsign`, default and empty:
"Player"), the host port (`core.game.multiplayer.port`, 5479, the exe's `gamePort`; outside 1..65535: `network.ini`'s) and
"Make LAN game public" (`core.game.multiplayer.public`, off). The list hears the hosts' records on UDP `broadcastPort` (6582,
`network.ini`), each host sending its room's record from its game socket once a second (docs/remake/multiplayer.md §2); a game
not heard of for a while is dropped; a row is a host's record (name, humans of players, map, host address and port). The buttons are Close (Esc), Join (Enter: the selected row), Join with IP (an `<ip>:<port>` typed into a dialog;
nothing else is taken), Create and Refresh list. Create opens a room on the host port (a free port when it is taken, e.g. by
a second game on the machine) and announces it until the match starts loading; a game that is not public turns away a peer
from outside the host's own networks (its interfaces' subnets and the loopback) before its logon, a public one takes anyone
who reaches the port (from outside, the port the router forwards: a public game asks the router itself by UPnP for as long as it
is hosted, docs/remake/multiplayer.md §3). A join is asked for the password when the host refuses
with `!PASSWORD_MISMATCH`. The room and the match are the online lobby's, without lobby server and referee: the match loads
as soon as every slot is ready, with game seed 0 (no lobby chests). The sessions speak the remake's protocol, so the mod
sets must match (a refused player is told which mods differ). Unattended steps: `core.game.lan?name=<callsign>&host=true` opens a room at
once, `core.game.lan?address=<ip>:<port>&join=true` joins at once, `core.game.lan.browse?select=<row>&join=true` joins a
listed game (`refresh=true`, `create=true` and `joinip=<ip>:<port>` as the buttons), `core.game.lan.room?ready=true` presses
ready (`map=<name>` chooses the host's map, `save=<name>` a save of the saves folder instead (docs/remake/multiplayer.md §9),
`picker=true` presses the room's Load save button, `row=<n>&type=<entry>` chooses a row's type, `row=<n>&level=<entry>` a
computer row's difficulty (the host's: the levels, then the offered profiles that are no level), `row=<n>&more=true` opens the
row's slot column's rest, `leave=true` leaves). `map=<name>` with `host` or `join` loads that map's mods first
(docs/remake/map-editor.md §6.3); `--map-code=allow` answers the question about its code. The firewall must let in UDP on the
host port on a host and UDP 6582 on every side. A joiner (LAN and lobby) finds the room's map by the GUID and the room's
hash among its installed and received maps (`MatchMaps.FindByGuid`); without it, or without a mod of the room's set, it gets
them from the host (assetshare, docs/remake/multiplayer.md §4: the room says what comes, with the progress) and joins again. In
the match a player whose connection ends comes back by itself, a desync is resynced from the host, and a lost host is
replaced by the next player (§5).

### A lobby match in the game (`core.game.lobby`)

`BtLobby` (on the multiplayer panel) opens the lobby overlay: the login against a TinCat lobby server (the stub of sadk-resurrected `lobby/`), the
game list, the pre-game room, then the referee's registration and the match. The match loads only when the referee has
answered with the game seed (`RegisterGameResult 0xDB8`); a failed referee login is tried again up to five times, then the
start is aborted back to the game list. Unattended steps: `core.game.lobby?host=<ip>&port=<port>&user=<name>&password=<pw>&autoconnect=true`
logs in, `core.game.lobby.browse?create=true` opens a room as host, `core.game.lobby.browse?select=<row>&join=true` joins a
listed game, `core.game.lobby.room?ready=true` presses ready (`map=<name>` and `leave=true` as in the LAN's room; the host starts the loading once every slot is ready). The
rooms are the remake's, as the LAN's (`Lobby/LobbyRooms.cs`): a host opens its room on the remake's protocol with the mod
set's content hash and the profile's match settings and announces the protocol in the game's description, which the lobby
server keeps and hands to every browser unread; the game list shows only the rooms with the remake's protocol (an original
client's game is not listed), and a join speaks it, so the mod sets must match (a refused player is told which mods differ). Two
games on one machine: start them a while apart (the resource cache race) with a `--script` each. Test against a private
copy of the lobby stub, never against a public server: copy `lobby/sadk_lobby` to a scratch folder, give its `config.py`
ports of their own and bind it to 127.0.0.1, and start it with `SADK_ADVERTISE_IP=127.0.0.1` and `SADK_STORE_PATH` in that
folder; its `config.py`'s `RENDEZVOUS_PORT` (7074) is the rendezvous of the connection ladder (docs/remake/multiplayer.md §3),
which a joiner reaches at the lobby server's address. In a network match the match logs the session's notices, a stall while it lasts (what the lockstep waits for) and
its state once a minute (`core.game.match: session ...`); the joins, leaves, a kick and the checksum letters also stand in
the message list as letters, as the original's game screen shows them.

### Tests

`tests/Sadk.Tests` holds two kinds of test. Most check one rule, one reader or one model in milliseconds. The others play
whole matches on the shipped maps or convert the whole installation (every free-game map with its computer players, the
campaign maps' scripts, save round trips over every map, fights to their end, the texture conversion); they take seconds to
minutes each and carry `[Heavy]` (`tests/Sadk.Tests/HeavyAttribute.cs`, trait `Category=Heavy`).

| while | run | takes |
|---|---|---|
| working on one thing | the tests of its class: `dotnet test tests/Sadk.Tests --no-build --filter "FullyQualifiedName~Simulation.TransportTests"` | about 6 s (Debug) |
| a unit is done | `tools/test.sh --near`: the light tests of the segments the changed sources name, and the changed test files whole | 15 to 30 s |
| the change is wider | the light suite, `--filter "Category!=Heavy"` | about 2 min |
| the task is complete, before the merge | the full suite, `tools/test.sh --all -c Release` | 7 to 8 min |

(Release, 6 cores at 45 W; on the 15 W profile two to three times as long.)

- **The segments** (`tests/segments.txt`, run by `tools/test.sh`) cut the suite by component, so a change also runs the
  heavy tests of what it touched and not the others'. A line of the map is `name | tests | sources`: the parts of test
  names that belong to the segment (a test belongs to the first segment that fits, so the narrow ones stand first) and
  the starts of the source paths that name it. `tools/test.sh` without arguments takes the changed files (the working
  tree against the merge base with `master`, untracked files included; `--changed=HEAD` or `--near=HEAD` for what is not
  committed yet) and runs the light suite of everything plus the heavy tests of the segments those files name; `--near` runs
  only what is near the change; `tools/test.sh sim.navy renderer` runs segments whole, `--light` and `--heavy` narrow a run,
  `--all` is the full suite, `--list` shows the map, `--dry-run` the `dotnet test` command (`--build` builds first, `-c Release`,
  arguments after `--` go to `dotnet test`). A changed file no segment names runs everything. `Repository/TestSegmentsTests`
  keeps the map whole: every test class in a segment, every folder with code named by one, no dead entry. A new test folder or
  source project gets its entry there.
- **The full suite** runs once, when a task is complete: a segment run is a selection by the files touched, and a change can
  break a test of a segment it did not name (a save test after a change to a system's fields).
- A new test that takes more than about two seconds gets `[Heavy]`.
- **What runs beside what.** xunit runs collections in parallel, as many as there are cores, and the tests of one collection one
  after another. A class's light tests are one collection; every `[Heavy]` test case is one of its own
  (`ParallelHeavyTests`), so a long theory needs no classes of its own. A class with a fixture (`IClassFixture`) or a named
  `[Collection]` stays whole. `HeavyFirstOrderer` starts the longest first, by the seconds in `tests/Sadk.Tests/timings.txt`;
  a test that file does not name counts as 8 s when it is heavy. Write the file again when the suite's tail runs few tests at once
  (below).
- **Tests that register.** A test that registers what a mod would (mods.md §14.5), or loads a mod set, does it in a registry
  scope of its own, `TestScope` (`TestRegistrar.cs`; `ModTestKit` opens one), so it runs beside the others. Only the tests that
  patch with Harmony are in the collection `harmony`, which runs alone at the end: from the first patch on HarmonyX runs managed
  code on every thread that compiles a method, and the tests that measure allocations would count it.
- **Compare states once.** `World.ComputeStateHash()` walks the whole world; a test that follows two runs tick by tick takes it
  once per tick and side (`ComputeStateHashes()` when a difference shall name its part), and a test that compares only the end
  only there.
- **Texts for a failure only.** `Check.True(condition, $"…")` puts its text together when the condition fails; `Assert.True`
  does it for every call. A test that compares every entity of every tick uses `Check`: the long record-by-record runs took
  35 s with `Assert` and 15 s with `Check`.
- **The catalog is shared.** `MatchKit.Catalog()` gives core.game's own simulation catalog, built once for the process; it does not
  change once it is built.
- The test process runs without the JIT's profiles (`TieredPGO` in `Sadk.Tests.csproj`): its code runs too short for them to pay
  (measured on a subset: 87 CPU seconds in place of 122).

**Where the time goes.** A run with `--logger "trx;LogFileName=<path>"` (an absolute path) writes every test's time;
`tools/test-times.py <path>` prints how many tests ran at once over the run and the time by namespace, class and test, and
`--write` writes `timings.txt` from a full run.

The integration tests (light and heavy) read `~/sadk_game` (or `SADK_INSTALL`, `TestPaths`) and pass without checking anything when it is missing.

**The network soak.** With `SADK_NET_SOAK=<seed>` the tests that drive matches over the UDP link on 127.0.0.1 (`RejoinTests`,
`NetSaveTests`) lose 5 % of the datagrams each node receives and stop one machine now and then for 0.2 to 3 s
(`Session/NetFaults.cs`): the whole machine (its node deaf both ways, its ticks and its session not run, as in a pause of the
runtime) or its ticks alone (as in a long frame or a save), shorter and longer than their disconnect timeouts. Their matches must
reach their ticks and end in step and in sync; what a stop changes (a player back with the host and its resync, a save its return
skipped) is then not asserted. `SADK_NET_SOAK_LOG=<file>` adds a line per match: the stops, and per peer its tick, returns,
resyncs and drops; for a match that did not get there (every match with `SADK_NET_SOAK_TRACE=1`) the stops and every peer's
notices by the second they came, which names a race between two machines' waits. The stops follow the seed: a seed's stops come
again when its test runs alone (their timing against the match varies a little). On Windows the test process asks for a timer of
one millisecond (`TimerResolution.cs`): with the system's 15.6 ms a test's `Thread.Sleep(1)` between rounds lasts as long, and
a seed took about four times as long there (that it no longer does is `[TODO]`: not measured on Windows). `tools/soak.sh` runs
many seeds, several at a time (every match takes free ports; three seeds in Release took 65 s together, 132 matches), and names the matches that stalled or ended with two hosts and
the seeds that failed:

```bash
tools/soak.sh 1 50              # -j 4 at a time, -o <folder> for the logs, --trace for the notices of every match
```

**Save files.** The game saves as `.aav` when no mod of the match changes the simulation (the base game alone, or mods of
the presentation only) and as the remake's extended `.aavx` when one does (`SimulationCatalog.ExtendedBy`,
`SaveGame.FileExtensionFor`); both are keyed as a `.aav`, so a renamed save still opens, and the load panel lists both.
A save whose mods are off now either fails to load with a message naming them or loads and names them in a box over the match
(`World.MissingMods`). Remake saves from before `core.game.village.remakestate` (2026-10-26) load as well: their building
records still carry that state. `RemakeSaveFileTests` runs over every save of the folder `SADK_REMAKE_SAVES` names, or of
`~/sadk_saves_remake`. A `.aav` is the original's save layout up to the end of its logic part, so one reader loads the
original's saves and the remake's (the original's game is not meant to load the remake's), but for the exploration, which the
remake writes in its own form: `Map Exploration` v2, the planes of the player slots that hold one, a byte a cell, any number
of slots (the original's v1, eight planes of four bytes a cell, loads as before; a map file keeps v1): the ships in the map part's
`Navy System`, every record of the logic part as the original's `Store` writes it, and what the remake keeps beyond
those records in its own part (the record tails,
`RecordTails`: a record asks `SaveWriter.Tail(kind, key)` for its own fields and its load `SaveReader.Tail`, null for a
save of the original; and the extension sections). `OriginalLayoutTests` proves it here: the original part read in the
original's mode, the original saves resaved section by section (the differences that remain are listed in the test),
a 3000-tick round trip. Remake saves before `Remake Save` v5 carry those fields inline behind
the records and load as well (`Tail` then returns the reader itself). The remake's part of a save (`Remake Save` v5,
`SaveGame`) and a command log's header (format 8,
`CommandLog`) record the match identity (`MatchIdentity`, `World.Identity`): the registry checksum, the mods with
their versions, the systems the match made, the game rules' layers, the startup settings, the named implementations (each
name's stack with its parameters' values, when a mod registered one), the engine's version (`EngineInfo.Version`) and the
match settings with their values (`World.MatchSettings`: fixed for the match, as it started): form 3. Form 4 adds the
content hash of each mod of the match set that is not built in (`SimulationCatalog.ContentHashes`, `ModSource.ContentHashOf`) and the
Harmony patches on simulation code (target, owner, kind: `World.SimulationPatches`, taken when the world is made, so a patch
made after the load is in it; they also enter the world's checksum); it is written only when one of them has an entry, so
the base game alone writes form 3 with the bytes it always had. A mod whose client code patches simulation code is in the
match set (`ModSet.MatchSet`), its client code in its content hash, and its saves are `.aavx`. A load or a replay takes the
recorded match settings rather than the profile's, makes its rules, pieces and systems from them, and warns of each other
part that differs from the running mod set's (of the match settings only names declared on one side; a missing patch part
counts as none). An older save (v3 and before) or log (format 7 and before) records no match settings: its match starts
with each one's default.

**A loaded world is the saved one.** Every part of the state hash (`World.ComputeStateHashes`) of a world loaded from a save
equals the uninterrupted world's at the save's tick and after both ran on, since the lockstep's check compares the whole state
between machines and a resynced player loads the host's save (docs/remake/multiplayer.md §5, §6). Where the original's load
loses state its game then decides by, core.game keeps it (docs/known-bugs.md, "Bugs of the original that core.game fixes"): a
stock's unit total equals its entries (`Stock`), and the record tails hold the sacrifices' cinematic pause and lock maps
(`SacrificeSystem.TailKind`), the players' building counts (`Player.TailKind`) and the order index
(`VillageSystem.OrderIndexTail`). A match loaded while a map's cinematic played ends it at once, as a skipped one.
`SaveLoadStateHashTests` saves free games with their computer players and campaign maps with their scripts at several ticks,
loads them and names the part that differs.

**A save's map script.** A load runs the map script again, as `GameFile_LoadMap` S 005aa7b0 does: `MatchMaps.ForSave` finds
the package the save was started from (the setup's map, or `maps/<name>.sadkmap` for an original's save) and gives its script,
script files and texts, with the save's own world part; `World.Load` with that script runs the top-level chunk before the
logic part and `onLoaded` after it. A save whose package is not installed loads without a script, as the original does when
the `.lua` is missing. The player lists, names and avatars ask the map info's type (`IMapInfoView.MapType`, `MapInfo+0x1d0`),
which a save keeps, not the loaded setup's 110.

**Saves of the original.** A save of the original (`.aav` without the remake's part) loads as any save: `core.game.match?load=<file>`,
the load panel, headless `world --load=<file>`. Its ships come from the map part (`S2mReader.ReadShip`), the fields the
remake's own saves keep in their record tails are set by the post-load (`SaveReader.Tail` is null,
`SettlerMovement.PostLoadOfOriginal`), and the remake's own sections start from their defaults (one warning each).
`OriginalSaveTests` runs over every `*.aav` of the folder `SADK_ORIGINAL_SAVES` names, or of `~/sadk_saves_original`
(the player's own saves; none are in the repository).

**The regression capture.** A round that touches the simulation's code shows what it changed by a capture before and
after: every difference must be a change the round names (a fixed bug of the original, a port that corrects the
simulation, a renamed rule class); one it cannot name is a bug to find. `Simulation/FaithfulCapture` (eight `[Heavy]`
sessions of core.game alone: a god building every type of its tribe on sp04_hayfield, six computer players on
MP_6P_middle_of_nowhere and on MP_6P_ship_ahoi, fights with bows and sacrifices on MP_2P_steinfjord, an expedition and an
attack by sea, the campaign map C01 with its script) writes per session the lockstep's check of every net tick, the state
hash every 25 ticks, every save section's hash every 500 and a save, reload and resave every 2000 (continued from the
loaded world) into the folder `SADK_FAITHFUL_CAPTURE` names; without it the tests do nothing. The resave is `same`, or
`same-without-N-open-streets` where the saved world held a street a player was still laying: a load removes those
(`NNet::System::PostLoad` S 006654f0), and the loaded world's save then loads and saves to itself. The `reload` line
hashes the whole save, whose match identity records the match settings and the classes of the rules and pieces that go
beyond the base game (none of core.game's alone), so declaring a match setting changes it from tick 0 without any change of
the simulation; the other lines are the simulation.
Capture `origin/master` in a worktree of its own, then the branch, and compare:

```bash
git worktree add ~/scratch/base origin/master           # a worktree that has the capture
dotnet build ~/scratch/base/tests/Sadk.Tests -c Release -m:2
SADK_FAITHFUL_CAPTURE=~/scratch/capture/before heavy.sh dotnet test ~/scratch/base/tests/Sadk.Tests -c Release \
    --no-build --filter "FullyQualifiedName~FaithfulCapture"
# the same with the branch's worktree into ~/scratch/capture/after, then
diff -r ~/scratch/capture/before ~/scratch/capture/after && echo "no change"
```

One capture at a time per build folder: a build while a capture runs changes the assemblies under it. The sessions take
about two minutes in Release. A difference names the session and the first tick and system that part; the round's message
names the change that explains each session's first differing line. The capture's `note` lines (buildings per player,
fights, running sacrifices) show that each session does what it is meant to.

### Map editor overlays

A map is viewed in the map editor (below; docs/remake/map-editor.md §1, §3 View): it shows the map with core.game's renderer
outside a match, and its overlays (`MapEditorParts.Overlays`, switched by the View menu or `core.mapeditor.overlay {id}`) are
drawn again after every edit:

- **The View menu's**: start positions (`P1`, `P2`, …), ambient sounds (with their 3D range), blocked heights (the cliff
  cells), resources (ground resources by good, alpha by amount), building spots (the game's construction icons where a
  building of each size may stand, every cell counted as a player's; in blue a dash on every water cell a waterway may
  cross, the game's `net.waterStreet` rule), the logical grid (the cells), the detailed grid (the vertices, around the
  cursor), deposits, doodads, blocking doodads, caves and animals (each kind hidden while its entry is off), the ghost object,
  fog, and whether the overlays are drawn through the hills. What the View menu shows is kept for the next session.
- **View, Map data** (a window; overlays `core.mapeditor.overlay.data.<key>`): the viewer's layers of what the map stores,
  drawn from the map as Save would write it. Grid bits (sadk-resurrected `docs/map-format.md` §5.4: `blocked`, `water`,
  `shore`, `mining`, `cliff`, `depositbit`, `buildable`, `logicobject`, `dockbit`, `harborbit`, `exitbit`, `routebit`,
  `shipground`), `resources`, `deposits`, `doodads` (blocking), `animals`, `ranges` (roam ranges), `spawns`, `routes`,
  `harbors` (with exits and docks), `starts`, `chests`, `ambients`, `continents`, `patterns`; with the legend of those
  shown (counts, names from the registry) and everything the map stores about the cell under the cursor.

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility \
    -- --install=$HOME/sadk_game --quit "--emit=core.mapeditor.open?map=MP_6P_ship_ahoi&overlay=data.routes,data.harbors,ontop&distance=250" \
    --shot-after=15 --shot=out.png
```

`overlay` names the overlays shown at the start, comma-separated, by id or without `core.mapeditor.overlay.`
(`data.all` for every layer of the map's data). Placing buildings and characters on a map is the match's:
`core.game.match` with `place=` and `god=` (above).

### Map editor (`core.mapeditor`)

The built-in map editor (docs/remake/map-editor.md; version 1 built, version 2 in progress), *MAP EDITOR* on the main menu's Extras panel.
It opens a map package's world without running a tick and edits it in set-up mode; the menus, icons and status fields
come from `src/Base/core.mapeditor` (`intents.xml`, `assets/mapeditor/screen.xml`, `assets/game/language/*/core.mapeditor.txt`).
The camera is the map view's: the middle button drags the map, Shift + middle turns it, the wheel zooms; Ctrl + wheel
changes the tool's radius, Ctrl + Z and Ctrl + Y undo and redo.

```
xvfb-run -a godot --path src/Sadk.Game --rendering-driver opengl3 --rendering-method gl_compatibility \
    -- --install=$HOME/sadk_game --quit "--emit=core.mapeditor.open?map=MP_2P_steinfjord&distance=150" \
    --shot-after=25 --shot=editor.png
```

`core.mapeditor.open {map, mode?, back?, overlay?, x?, z?, yaw?, pitch?, distance?}`: `map` a package's logical path or name, `mode` the
editing mode to start in (`core.mapeditor.heights`, …), `back` the intent "Exit editor" emits (the main menu without it).
In the editor: `core.mapeditor.mode {id}`, `.undo`, `.redo`, `.overlay {id}`, `.region {id}` (shows or hides a region),
`.exit`. A `--script` flow drives a mode with `drag` (a stroke) and `key Ctrl+Z`; `tests/Sadk.Tests/MapEditor` tests the
set-up mode and undo without Godot.

The File, View, Tools, Move to and Help menus as intents (each one a menu entry; without its parameters a dialog asks):

| Intent | Does |
|---|---|
| `core.mapeditor.new {width?, height?, ground?, name?, elevation?}` | a new map (map-editor.md §3, File) |
| `core.mapeditor.openmap {map?}` | opens a package (`maps/<name>.sadkmap` or a name); asks about unsaved changes |
| `core.mapeditor.save`, `.saveas {name?}` | the package into the user folder's `maps/` (the layer `core.mapeditor:maps`) |
| `core.mapeditor.recent {index}` | one of the four maps opened last |
| `core.mapeditor.render {width?, height?, file?, overlays?}` | Render map (§3.1) into a PNG |
| `core.mapeditor.testplay`, `.resume` | test play (§8, F5) and the way back from the match |
| `core.mapeditor.testplay.setup` | test play with the free game's setup first (§8, Shift + F5); its Start emits `core.mapeditor.testplay.start` with `core.game.match`'s parameters |
| `core.mapeditor.mapdata` | the window of the map's data layers |
| `core.mapeditor.dialog {id}` | opens an Edit or Generate dialog (`MapEditorParts.Dialogs`: `core.mapeditor.swap`, `.logic`, `.heightmap`, …) |
| `core.mapeditor.dialog.collect {id}`, `.apply {id}`, `.close {id}`, `.preset {id, preset}` | the open dialog's buttons and its presets row, for script flows |
| `core.mapeditor.dialog {id=core.mapeditor.brusheditor}` | the brush editor (Edit, Brush editor, Ctrl + B; map-editor.md §4.2) |
| `core.mapeditor.routes.connectall` | Routes, Connect all harbours, one undo step (map-editor.md §4.3) |
| `core.mapeditor.routes.recompute` | Routes, Recompute all paths: every route laid again together by DnG's joint search, one undo step (map-editor.md §4.3) |
| `core.mapeditor.check`, `.statistics` | Check map, Statistics |
| `core.mapeditor.help`, `.help.keys` | Help (F1): the handbook (below) as one HTML file in the user's cache folder, opened with the system's default program; Help, Keys and mouse buttons: the list of what is bound, in a window |
| `core.mapeditor.speed {value?}`, `.cursor` | Game speed (0.1 … 10; presentation only), Hardware cursor |
| `core.mapeditor.moveto {player?}` | the view to a start position (1, 2, …) or the map's centre (0) |
| `core.mapeditor.format.set {format}` | File, Set map format without the dialog: `original` or `remake` (a mod's texture or object replaced by its default); Save then also writes the original files into `<user data>/maps/original/<name>/` (map-editor.md §6.4) |
| `core.mapeditor.generate.use {id}`, `.value {id, value}` | Generate: the generator chosen (`core.mapeditor.noise`, `core.mapeditor.infomap`, a mod's) and one of its parameters, as the Settings dialog's rows set them |
| `core.mapeditor.generate.target {new, width?, height?, elevation?, name?}` | the open Generate map dialog's target: the open map, or a new map of that size |
| `core.mapeditor.heightmap.picture {file, black?, white?}` | the open Apply heightmap dialog's picture and the heights of black and white |
| `core.mapeditor.environment.zone {x, z, inner, outer, partial?}` | an environment zone added at a point of the original's axes (Godot's x, −z), the map's values (`partial`: only its fog), one undo step (map-editor.md §3.3) |
| `core.mapeditor.water.set {preset}` | Edit, Water shader without the dialog: the map's water preset (the index of a `graphics.xml` `<WaterProperty>`), one undo step |
| `core.mapeditor.tribes.sacrifice {tribe, sacrifice, on?}` | a tribe's temples offer a sacrifice on the open map, or (`on=false`) no longer; the registry's keys, one undo step (map-editor.md §3.8) |
| `core.mapeditor.tribes.good {tribe, good, amount}` | how much of a good a tribe starts with on the open map (0: none); the registry's keys, one undo step |
| `core.mapeditor.tribes.preset {id}` | a sacrifice preset (`core.mapeditor.sacrifices.dng.standard`, a user's) taken on the open map: every tribe it names gets its list, one undo step |
| `core.mapeditor.mirror.fair {preset, fit?, original?, across?, off?}` | Mirror's "Make the map fair" (map-editor.md §3.4): `preset` `leftright`, `topbottom`, `halfturn`, `quartersmirrored` or `quartersturned`, `fit` the line's choice (0 the recommended), `original` the part (halves 0, 1; quarters 0 .. 3, x side + 2 · y side), `across` the half turn's line between top and bottom, `off` the parts whose copies are off (`1,3`) |
| `core.mapeditor.mirror.turn {x0, y0, x1, y1, flipx?, flipy?, x?, y?}` | Mirror's "Turn a part over": the rectangle of cells, the flips (left to right at first), the cell its centre lands on (back in place without) |
| `core.mapeditor.mirror.apply` | Mirror's Apply, one undo step |
| `core.mapeditor.objects.place {section, entry, x, y, player?}` | an entry of the object list placed at a cell, one undo step, as a click of Add does (map-editor.md §4.2): `core.mapeditor.objects.buildings` with `entry=castle`, a ship (`.ships`, `entry=ship`), a chest (`.chests`, the good's key); `player` from 1 |
| `core.mapeditor.starts.tribe {player, tribe}` | a player's tribe on the open map, one undo step; refused while the player has buildings on it |
| `core.mapeditor.resize.set {width?, height?, stretch?, place?, x?, y?, odd?, heights?, total?, density?, seed?, ground?, elevation?, blend?}` | the open Resize map dialog's values (map-editor.md §3.5): the size, Stretch to fit with its rules (`heights` scaled, `total` per field, `density`, `seed`), or placed freely at one of the nine places (`topleft` … `centre` … `bottomright`, the top the map's far side) or with the old centre on the cell `x`, `y`, odd row moves, the added land's `ground` (a pattern key), `elevation` and `blend` |
| `core.mapeditor.mods.set {mod, use, accepts?}` | Edit, Mods of this map without the window (map-editor.md §6.1): `use` is `none`, `carried` or `required`, `accepts` the version range; saves and opens the map again without asking when it then needs another mod set |
| `core.mapeditor.mods.addfile {file}` | Edit, Mods of this map, Add from file… without the dialog: the mod in a ZIP of the disk comes with the map, applied at once (the map saved and opened again where it needs other mods loaded) |
| `core.mapeditor.scripts.new {name?}` | Edit, Scripts…, New script without the dialog: the template under `script/` (`Start` without a name), one undo step (map-editor.md §6.2); the dialog is `core.mapeditor.dialog?id=core.mapeditor.scripts` |
| `core.mapeditor.scripts.add {file, name?}`, `.remove {name}` | a `.cs` file of the disk into the map's scripts (in place of one of that name), or one out of them; one undo step |
| `core.mapeditor.content.texture {name?, picture?, normal?, depth?, strength?, tile?, depthunits?, type?, look?, edge?, blocked?, building?, mining?, ship?, planting?, colour?, key?}` | New texture without the dialog (map-editor.md §4.4): a texture of the map's own from a picture file, `normal` and `depth` each `none`, `generated` (the default) or a file, `tile` the world units one picture covers, `depthunits` the parallax depth, `edge` the transition from 1, the ground flags `true`/`false`, `colour` `#rrggbb`; with `key` the own texture of that key changed (what is not given kept); saves and opens the map again without asking |
| `core.mapeditor.content.preview {…}` | the New texture dialog opened with the same values and the texture shown on the ground around the view's centre (the test patch); nothing kept |
| `core.mapeditor.content.sound {name?, file?, range?, volume?, key?}` | New sound without the dialog (map-editor.md §4.2): an ambient sound of the map's own from an Ogg Vorbis or WAVE file, or with `key` the own sound of that key changed; saves and opens the map again without asking |
| `core.mapeditor.content.remove {key, replacement?}` | an own texture or sound removed, its places given the base entry of the registry key `replacement` (a texture that the map uses needs one; a sound's places go without one); saves and opens the map again without asking |
| `core.mapeditor.looks.preview {look?, from?, title?, part?, light?, cube?, mirror?, on?}`, `.keep {…}` | Edit, Ground looks (map-editor.md §4.5) with the map's own look of the key `look` or a new one started from the types table's look `from` (a number or a name), `part` a file whose text is the type part, `light` a light part's name, `cube`/`mirror` `true`/`false`, `on` the texture it is tried on (a pattern's name): tried on the ground (`preview`), or kept once it compiles, the map saved and opened again without asking (`keep`); a texture gets the look with `core.mapeditor.content.texture`'s `look` (the own look's key) |
| `core.mapeditor.environment.water {r, g, b, strength?, zone?}` | the water colour of the map (`zone` −1, the default) or of a zone (its index from 0), `strength` 0 takes it away; one undo step, Remake format only (map-editor.md §3.3) |
| `core.mapeditor.environment.weather {kind, strength?, wind?, windSpeed?, zone?}` | the standing weather of the map or a zone (a kind of core.game's `shaders/weather/weather.xml`; empty: none) |
| `core.mapeditor.environment.spell {kind, from, length, strength?, wind?, windSpeed?}` | a weather spell added to the map's (minutes of the match's clock) |
| `core.mapeditor.environment.day {length?, start?, fixed?, off?}` | the map's day: its length in minutes, the start hour, a fixed hour (−1: none); `off` takes it away |
| `core.mapeditor.environment.hour {hour, preset?}` | an hour of the day with an environment preset's values (`core.mapeditor.evening`, a DnG preset such as `Autumn`) or the light shown at that hour |
| `core.mapeditor.environment.preset {id, zone?}` | an environment preset's values as the map's own (the zones stay), or with `zone` (from 0) as that zone's |
| `core.mapeditor.environment.preview {minute}` | the minute of a match the view shows: the day's hour and the spells' weather then |
| `core.mapeditor.import.dng {file?, format?}` | File, Import DnG map (map-editor.md §6.5): the DnG map `file` (`.s2m`, in DnG's container or decrypted) as a new unsaved map in the format `remake` (default) or `original`, then the report; without a file the file dialog; asks about unsaved changes first |

```
# save, open again, test play and come back (a --script flow; times in seconds from the start)
6 core.mapeditor.open?map=MP_2P_steinfjord&distance=150
22 core.mapeditor.saveas?name=my_test
28 core.mapeditor.openmap?map=maps/my_test.sadkmap
42 core.mapeditor.testplay
77 core.mapeditor.resume
```

The handbook (`src/Base/core.mapeditor/assets/mapeditor/handbook/handbook.en.md` and `.de.md`, converted by `Core.MapEditor.Handbook` with
Markdig at the Help menu's click) shows pictures of the editor. `tools/handbook-shots.sh` takes them, one game run per picture and
language, into `.../handbook/pictures/` and `pictures/de/` (JPEG, 1200 px wide; the folder is in `.gitignore`: the pictures show the
installation's art). Its table names each picture and the intents that bring the editor to it; a new picture is a row of it and a line
of the Markdown (`HandbookTests` keeps the two together). `HANDBOOK_RUN` names a command that starts the game with a display (a
GPU's Wayland or X session; the default is Godot under `xvfb-run`), `HANDBOOK_LANGS` and the picture names on the command line narrow
a run, `tools/handbook-shots.sh --list` lists the pictures.

The editor's settings (the status bar's fields, the maps opened last, the render's size and file) are core.mapeditor's mod
settings in the profile (`core.mapeditor.*`).

## Viewer

The testbed model viewer (maps are viewed in the game: [Map editor overlays](#map-editor-overlays)).

Needs **Godot 4.7.2 (.NET build)** and the **.NET 10 SDK or newer**.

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

Shaders are files in `src/Sadk.Viewer/shaders/`; `ShaderFiles.cs` loads them and picks the object shader's variant by
preprocessor defines.

Unattended checks (used during development, with a virtual display on Linux):

```
godot --path src/Sadk.Viewer -- --model=game/character/meshes/bavarian_baker_mesh.KEX --anim=60 --time=0.3 --shot=out.png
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
```

On Windows the Godot editor registers its own copy of those packages when it starts. If a build reports that
`Godot.NET.Sdk` cannot be found offline, run the same `dotnet nuget add source` with the editor's
`GodotSharp\Tools\nupkgs` folder.
