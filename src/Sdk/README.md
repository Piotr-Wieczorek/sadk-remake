# Writing mods for SAdK Remake

The base game is built into the engine as two built-in mods that always load first: `core.game` (the game's content,
rules and how it looks) and `core.mainmenu` (the main menu). They keep everything a mod has: your mod names them as
dependencies by id, listens to and replaces their intents, overrides their game rules by name, patches their layouts
and assets (their files lie directly above the installation, below every mod), and changes their registry entries in
the data stage. Your mod sits in the game's `mods` folder and can use, extend or replace what they do. The full design is in
[docs/remake/mods.md](https://github.com/S2-modders/sadk-remake/blob/master/docs/remake/mods.md).

This folder is the SDK: `Mod.props` (the build rules your project imports), `analyzers/` (Godot's source generator,
which the game also runs over [source mods](#source-mods)) and `example/` (a mod that adds a tribe). The game's own `salzfeld` mod (`mods\salzfeld`) is the example of a content mod:
a building in XML with its worker's job as a step list, a presentation patch and its texts, without any code
([Work behaviours](#work-behaviours) shows its job, and the same job in C#).

## What you need

- the .NET 10 SDK or newer (`dotnet --version`). Nothing else is downloaded: the game's assemblies, Godot's and the
  source generator come from the game folder. With an SDK newer than 10, the first build fetches .NET 10's reference
  packs from nuget.org once. Mods are written in C# 14, the language of .NET 10;
- this game folder, started once, so the converted files exist;
- an editor with C# support (VS Code with C# Dev Kit, Visual Studio, Rider).

## Quick start

1. Copy `example` anywhere, for instance to `C:\Mods\vikings`.
2. In `Example.Tribe.csproj`, point the import at this folder's `Mod.props`:
   `<Import Project="C:\Games\SAdK Remake\sdk\Mod.props" />`. Rename the project and set `ModId` to your mod's id.
3. Change `mod.xml`: the same `id`, your title, the `Assemblies` entry naming your project's dll.
4. `dotnet build` (or build in the editor). The mod is copied into the game's `mods\<id>\`.
5. Start the game, open "Mods", tick your mod, "Apply". The mods screen loads and unloads mods while the game runs,
   so after the next build "Apply" again picks up the new version.

Keep your project out of the game's `mods\` folder: the build copies the finished mod there. In the remake's source
repository, put it under `src/Mods/<Name>/` and import `../Mod.props` there (as `src/Mods/BuilderProfession` does): it
builds into `src/Sadk.Game/mods/<id>/`.

## Mods that already exist

Before you write a mod, look whether one already does it, or most of it: extending one is quicker than starting again,
and each is written on the supported surface. The game ships these (`mods\`; their sources in the source repository's
`src/Mods/`):

| Folder | id | What it does |
|---|---|---|
| `Alchemy` | `alchemy` | a sacrifice that refills the deposits of its owner's territory |
| `AntiStall` | `antistall` | every flag holds one package beyond its places, and a carrier stuck before a full flag tries the street swap at once |
| `Archery` | `archery` | the watchtower upgrades to an archery tower that shoots enemy settlers in range |
| `BalancePatch` | `balance-patch` | new values for barracks, watchtowers, soldiers and sacrifices; scholars search farther from their flag |
| `BuilderProfession` | `builderprofession` | a finished building's builder becomes its first worker instead of walking home |
| `FirstPerson` | `firstperson` | walk the map in first person (F7) |
| `Fleet` | `fleet` | several ferries per sea route sharing the docks, a ship docked off the routes |
| `GarrisonSlots` | `garrisonslots` | a military building's places as slots by soldier level, a slot set by hand keeps its level |
| `Guild` | `guild` | the Bavarian guilds: a bakery that bakes with corn when it has no flour, sawmill offcuts as wood, the guild workshops' workers first |
| `Heralds` | `heralds` | a profession of its own: a herald walks from building to building (no button: other mods hire one) |
| `HighestFirst` | `highestfirst` | a barracks promotes its highest soldier first |
| `Hill` | `hill` | the victory condition "Hold the Hill" |
| `HumanWave` | `humanwave` | a sacrifice: the owner's sword groups lose less to the group dampening |
| `NavalCombatFix` | `navalcombatfix` | soldiers cross the water through their own harbours; ships pick up stranded soldiers; the naval invasion and the harbour takeover |
| `Salzfeld` | `salzfeld` | the Bavarians' salt works by the shore |
| `ScotsRoads` | `scotsroads` | the Scots' busy streets are upgraded too: their carrier runs a fifth faster and keeps his speed on slopes |
| `WarehouseBan` | `warehouseban` | a depot refuses a good: no free good goes there, its stock of it is carried to the nearest depot that takes it; the refusal buttons in the depot's info box |
| `SadkMcp` | `sadk-mcp` | an MCP server through which an AI agent plays a free game |
| `Tools.AssetBrowser` | `tools.assetbrowser` | the asset browser |

Each is off until you tick it on the Mods screen (the tool is on by default). Maps are viewed and edited in the built-in
map editor (`core.mapeditor`, *MAP EDITOR* in the main menu). The gameplay mods ship as source mods
(below: plain `.cs` files in `mods\<id>\src\`), so you can read their code and change it without a build; the tool,
`navalcombatfix`, `builderprofession`, `salzfeld` and `sadk-mcp` ship built. The source repository's
`tests/TestMods/` shows one technique each: `ComponentMod` (a building component with its own state, info box section and
command), `XmlDefsMod` (a data-only mod: a tribe from XML definitions), `RuleLayersMod` (rule layers switched by match
settings), `MatchPieceMod` (a named piece switched per match), `DemoMod` and `CombatDemoMod` (scripted demonstrations of
the shipped mods above); the rest of the folder are fixtures of the tests.

## The project file

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <ModId>vikings</ModId>
    <!-- for a mod whose code is simulation only (it must run without Godot): -->
    <!-- <ModUsesGodot>false</ModUsesGodot> -->
  </PropertyGroup>
  <Import Project="C:\Games\SAdK Remake\sdk\Mod.props" />
</Project>
```

`Mod.props` gives the project:

- the game's assemblies (`Sadk.Engine`, `Sadk.Presentation`, Godot as `GodotSharp`, Harmony) as references. They are
  never copied into your mod: the game provides them;
- the assemblies of every mod your `mod.xml` lists under `<Dependencies>` as `<Requires>` or `<Optional>`. Their
  types complete in the editor and are checked by the build; in the game your code uses the copies those mods loaded;
- Godot's source generator, so you can write your own node types;
- after each build, `mod.xml`, `intents.xml`, `assets\`, `patches\` and your dll copied into `mods\<id>\`.

One build runs everywhere the game runs: your dll is .NET code (IL) for any processor, so the same `mods\<id>\` works on
Windows and Linux. Only a native library makes a mod platform-specific: a C or C++ library (`.dll`, `.so`) or a NuGet
package that brings one runs only on the system it was built for. Keep mods to managed code; if you need a native
library, ship it for every platform and say so in your description.

Properties you may set before the import:

| Property | Default | |
|---|---|---|
| `ModId` | (required) | your mod's id, as in `mod.xml` |
| `GameFolder` | the folder above `sdk` | the game this project builds against |
| `SadkGameData` | `data_Sadk.Game_*` in `GameFolder` (on macOS inside `SAdK Remake.app`) | where that game's assemblies are |
| `ModUsesGodot` | `true` | `false` for simulation-only code: no Godot references (the game refuses a simulation assembly that uses Godot) |
| `CopyModToGame` | `true` | `false` to build without copying |
| `ModRoot` | the project's folder | the folder with `mod.xml`, `intents.xml`, `assets\` and `patches\`, for a mod of several projects (below) |
| `GameArguments`, `GameEngineArguments` | | options for the game `dotnet run` starts (below) |

## Starting the game from your project

`dotnet run` (or Run in the editor) builds the mod and starts the game of `GameFolder` with your mod switched on for
that run; the profile stays as it is. The game takes its installation and conversion folder from `settings.xml`
next to its executable (written at its first start); give them as arguments when it has none yet:

| Property | |
|---|---|
| `GameArguments` | the game's own options: `--install=<the original's folder>`, `--conversion=<folder>` (the converted files; the game picks its subfolder), `--trace-intents`, `--emit=<intent>`, `--press=<button>` |
| `GameEngineArguments` | Godot's options, e.g. `--rendering-driver opengl3 --rendering-method gl_compatibility` when the window stays black |

Paths of your machine belong in `<project>.csproj.user` next to the project file (keep it out of version control):

```xml
<Project>
  <PropertyGroup>
    <GameArguments>"--install=D:\Games\Die Siedler - Aufbruch der Kulturen" "--conversion=D:\SAdK\converted" --trace-intents</GameArguments>
  </PropertyGroup>
</Project>
```

Put an option whose path has spaces in double quotes, as above.

The game runs where the build runs: a project built in a remote session (VS Code over SSH) starts the game on that
machine, without a window there unless it has a desktop.

## mod.xml

```xml
<Mod id="vikings" version="1.0.0">
  <Title>Vikings</Title>
  <Description>A fourth tribe.</Description>
  <Dependencies>
    <Requires id="core.game" version="^0.4"/>   <!-- only to read or change the base game's entries -->
    <Optional id="other.mod"/>                   <!-- loaded before yours when present -->
    <Incompatible id="old.vikings"/>
    <LoadBefore id="vikings.raids"/>             <!-- loaded after yours when present: no dependency -->
  </Dependencies>
  <Assemblies>
    <Simulation>bin/Vikings.dll</Simulation>    <!-- simulation code, no Godot -->
    <!-- <Client>bin/Vikings.Client.dll</Client>   presentation code, may use Godot -->
  </Assemblies>
</Mod>
```

A mod may have several assemblies of each kind: list them in the order they load. The base game's code is part of the
game's own assemblies, which `Mod.props` references for every mod: `Sadk.Simulation` (core.game's simulation, one
namespace per folder: `Core.Game.Village`, `Core.Game.Settlers`, …), `Sadk.Client` (its renderer, `Core.Game.Rendering`) and `Sadk.MainMenu` (`Core.MainMenu`); a mod that
requires core.game may use them (a map editor uses the renderer). For a mod of several assemblies, keep one `mod.xml` in a folder and a project per assembly below it, each
with the same `ModId` and `<ModRoot>$(MSBuildProjectDirectory)/..</ModRoot>`; a client project references its
simulation project with `Private="false"`, and in the game both share one copy of the simulation assembly.

Ids use `a-z 0-9 . - _`. Name the mod's folder (or `.zip`) like its id; the mods screen warns otherwise.

The load order puts every `Requires` and every present `Optional` before your mod, and every present `LoadBefore` after it
(so that mod wraps your rules and its files cover yours), ties by id; the built-in mods come first, and no mod can load
before them.

## The entry point

A class of your simulation assembly that implements `IMod` (and of a client assembly, `IClientMod`) is called three times:

- `OnLoad(ctx)` when your code is loaded, before the settings and the data: Harmony patches and registrations (stages, Lua
  libraries, open registries, services). Your settings have no values yet and the registry is empty.
- `OnReady(ctx)` once the whole set is loaded: every setting has its value, the registry is frozen (`ctx.Registry`), the
  simulation's catalog (`ctx.Simulation`), the presentation documents (`ctx.Documents`) and the intents are built, and every
  mod's `OnLoad` has run. Read your settings and the registry here.
- `OnUnload(ctx)` before the set goes: undo what the engine cannot (an event subscription of your own).

`ctx.Services` holds the set's services by type: the engine's (`ModSettings`, `Registry`, `VirtualFileSystem`, `RegistrySet`,
in the game also `AssetCache`, `TextService`, `MapGate`, `MapAdmission`; from the load on `SimulationCatalog` and
`PresentationDocuments`) and what a mod offers the others. The classes the game makes for you (modes, overlays, handlers,
listeners, registry entries declared by attribute) take them as constructor parameters, beside your `ModContext`,
`IntentEmitter`, `ModLog`, your entry point and your other classes:

```csharp
public sealed class Vikings : IMod
{
    public void OnLoad(ModContext ctx) => ctx.Services.Provide<IRaidCalendar>(new RaidCalendar());

    public void OnReady(ModContext ctx) => ctx.Log.Info($"{ctx.Registry.Entries("tribe").Count} tribes");
}

public sealed class RaidOverlay(IRaidCalendar calendar, ModSettings settings) { /* … */ }   // a mod that requires vikings
```

Give every mod you build on a range, `core.game` and `core.mainmenu` too: they carry the game's version ("The supported surface" below),
and `^0.4` refuses the first version that may break your mod, at load and with a message, instead of failing when the
changed code first runs, perhaps in a match. `validate-mods` warns of a mod that names a built-in mod, or whose code uses
one's assembly, without a range.

## Source mods

A mod may ship its C# as plain `.cs` files instead of a built dll: no project, no build step, no SDK. The game compiles
them when the mod loads, as `Mod.props` would build them (.NET 10, C# 14, nullable on, the usual implicit usings),
against the same assemblies a built mod sees: the engine's, Harmony, the base game's (`Sadk.Simulation`; for client code
also `Sadk.Presentation`, `Sadk.Client`, `Sadk.MainMenu` and Godot), the mods yours depends on and any library in your
`bin\`. Name the folders in `mod.xml`:

```xml
<Assemblies>
  <SimulationSources name="Vikings">src/</SimulationSources>              <!-- simulation code, no Godot -->
  <ClientSources name="Vikings.Client">src/Client/</ClientSources>       <!-- presentation code, may use Godot -->
</Assemblies>
```

Each element is one assembly, named by `name` (by default your mod's id, and the id with `.client` for client code); it
takes every `.cs` file below its folder, except those below a deeper folder another element names and those below a
`bin\` or `obj\` folder. Source parts load after the dlls of the same side, so they may use them, and a client part may
use the simulation parts. The result is kept in the user folder's `cache\mods\<id>\` (`%APPDATA%\sadk-remake` on
Windows): the first start compiles (about a second for a small mod), the next ones load the kept build (a few
milliseconds) until a file, the game or a dependency changes. The build is deterministic, so players with the same
sources run the same code; in a match your sources count as the mod's content, like a built mod's dll.

A compile error stops the mod's load with each error as `[vikings] src/Raid.cs(12,9): error CS0103: …`, on the mods
screen, in the log and in `validate-mods`; warnings go to the log. A simulation part is compiled without Godot, so
`using Godot;` there is an error. Node types of your own in a client part need Godot's source generators: the game
runs the ones in this folder's `analyzers\` (as `Mod.props` does); a game without them refuses such a part. Stack traces
name your files and lines (the symbols carry the sources). Source mods are code mods: they run with the same full trust
as a built mod.

Ship a source mod when the code is small or should be read and changed by players; build it with the SDK when you
want the editor's checks at build time, or when it is large (every new version of the files compiles once).

## What goes where

| You want to | Use |
|---|---|
| add or change content: tribes, goods, buildings, AI profiles, sounds | the **data stage**: XML (`defs\*.xml`, below), C# (`IDataStage`) or Lua (`data\data.lua`, `data\data-updates.lua`, `data\data-final-fixes.lua`). Content is defined while the mods load, in load order, then frozen; a match compares it between players |
| change how something works | **Harmony** (`ctx.Harmony`) on the engine's or another mod's methods |
| let a player act in a match | a **game command**: a record with `[GameCommand]` (below) |
| run simulation code every tick | a **system**: a class with `[SimSystem]`, placed between two named systems (below) |
| show a screen, a window, a menu entry; react to what happens | **intents**: modes, overlays, handlers, events, listeners (below) |
| replace or add files: textures, sounds, layouts | `assets\` with the same logical path as the file you replace |
| change how the UI looks (colours, panels, check boxes, spacing) | `assets\ui\theme.tres`, a Godot theme merged over the engine's (below) |
| change an XML document of the game or of another mod | `patches\*.xml` (XPath: `Add`, `Insert`, `Replace`, `Remove`, `SetAttribute`) |

### Content in C#

The record types (`TribeDef`, `GoodDef`, `BuildingDef`, ...), the registry's kinds (`BaseKinds`) and the `properties`
API are the engine's (`Sadk.Engine.Content`), so a mod that adds a tribe needs no other mod. It requires `core.game`
only when it reads or changes the base game's entries: a tribe that uses the base goods, a change to a base building.

```csharp
public sealed class VikingsMod : IMod, IDataStage
{
    public void OnLoad(ModContext ctx) => ctx.AddDataStage(this);

    public void Definitions(DataStageContext ctx) =>
        ctx.Registry.Define(BaseKinds.Tribe, "vikings", new TribeDef { Name = "Wikinger" }, ctx.ModId);

    public void Updates(DataStageContext ctx) { /* change other mods' entries here */ }
}
```

### Content in XML

A mod's `defs\*.xml` define and change entries without code. They are read in each sub-stage of the data stage after the
mod's C# part and before its Lua file, files in name order. The root is `<Defs>`; an element named after a kind
(`<Building>`, `<Good>`, `<Tribe>`, ...) defines an entry with its `key`, and `parent` starts it as a copy of an entry
defined before (any mod's, a base-game one too), so it states only what differs. `<Update kind="…" key="…">` changes an
existing entry in the same form, in the updates sub-stage; the `<Update>` elements inside a `<FinalFixes>` element change
entries in the final fixes, after every mod's updates. Attributes and child elements are the definition's C# members
by name (case does not matter); a mod's own subclass of a definition (`type="MyBuildingDef"`) has its own members too.

**What there is to change**: [definitions.md](definitions.md) lists every kind with every field, what it takes, its default and
its meaning. The entries themselves, with their keys and all their values, come from your own installation: "Write mod
reference" in the main menu's "Mods & tools" writes them into the user folder (`%APPDATA%\sadk-remake\reference` on Windows),
each as an `<Update>` ready to copy, together with every XML document `patches\*.xml` can change.

```xml
<Defs>
  <Building key="salzfeld.saltworks" parent="oxenBreeding" Name="Salzfeld">
    <Production ProducedSettler="">                   <!-- empty: no reference -->
      <Product Good="saltBav"/>                       <!-- a record: what it leaves out stays (Amount) -->
      <Behaviour use="work.steps">                  <!-- a use with children: the worker's steps -->
        <Find shore="radius"/>
        <WalkTo target="found"/>
        <!-- ... -->
      </Behaviour>
    </Production>
    <Construction>
      <Cost><Item Good="plank" Amount="2"/></Cost>    <!-- items replace the list -->
    </Construction>
    <Placement>
      <Rules><Rule use="placement.nearWater" distance="6"/></Rules>
    </Placement>
  </Building>
  <Update kind="tribe" key="bavarians">
    <Buildings><Add>salzfeld.saltworks</Add></Buildings> <!-- <Add> appends, <Remove> takes out what matches -->
  </Update>
</Defs>
```

- Scalars (text, numbers, `true`/`false`, enum names) and references are attributes or a child's text; a reference is the
  target's key (`kind:key` where the member may name several kinds, `ProducedSettler="good:cow"`).
- A section (`Production`) is a child whose attributes and children change only what they name.
- A list's children (any name, `<Item>` by convention) replace its items; `<Add>` and `<Remove>` children change it
  instead (`<Remove Good="plank"/>` removes the items whose `Good` is `plank`). A map (`DoorOffsetDirection`) is the same
  with `key="bavarians"` on each child: `<Add key="bavarians">3</Add>`.
- An element with `use` (a placement rule, a work behaviour) names registered code; its other attributes are the
  parameters and its child elements (each a name, attributes and children of its own) the children, which that code
  reads and checks when the mods load.

Every reference must name an entry that exists by the end of your XML of that sub-stage. A mistake stops the load with
your mod, the file, the line and the member: `[salzfeld] defs/salzfeld.xml:3: building 'salzfeld.saltworks':
Production.Prodcut: no such member of ProductionSection`.

### The executable's constants (since 0.4)

The numbers the original keeps in its code rather than in its data are definition fields too, with the executable's values
as defaults and the address that holds each in its doc comment (`sdk/definitions.md` lists them): the military's zone limits,
cooldowns, periods and target weights (`MilitaryConfigDef.Limits`, the `config` entry `military`), the gatherers' radii and
counts and the update at which a depleted deposit is removed (`GameConfigDef.Gatherers`, entry `game`), the homeless
settlers' strays and the street carriers' look, retry and swap periods (`GameConfigDef.Settlers`), the buildings' timings
(`GameConfigDef.Buildings`), the animals' block limits and roam searches (`GameConfigDef.Animals`), an animal type's step
costs and roaming (`AnimalDef.Limits`), and a computer-player profile's periods of work and build-order stages
(`AiProfileDef.Periods`, `.BuildOrder`; a period of 0 turns that work off), the priorities and radii of its construction
requests (`.Orders`) and the stock limits, distances, counts and search bounds of its tasks, with its scoring thresholds:
the site spacings, the attack's weak ratios, the retreat ratio, the exchange stock (`.Limits`). Change them as any
other field:

```xml
<Defs>
  <Update kind="config" key="military"><Limits UpkeepPeriod="10" NearZone="15"/></Update>
  <Update kind="config" key="game"><Gatherers DigSearchRadius="8"/><Animals BreedingBlockLimit="30"/></Update>
  <Update kind="animal" key="deer"><Limits StreetStepCost="0"/></Update>
  <Update kind="aiProfile" key="ai_strong"><Periods MilitaryCreation="150"/><BuildOrder SecondStageAfter="200"/>
    <Orders CasernPriority="60"/><Limits ToolStock="5" FrontLineDistance="48"/></Update>
</Defs>
```

Such a section stays out of the registry checksum while it holds the executable's values (`[OmitWhenDefault]`, for a
section of your own kind too), so the base game's checksum does not change; once your mod changes a value, it is in. A
value the game cannot use (a period of 0) stops the load naming the field.

### Your own kinds of definitions

A mod may bring a kind of content the game does not have: a definition type of its own (a class derived from `Def`,
its members properties, a scalar one with a setter through `Set`) and a kind for it, defined in your C# data stage's
`Definitions`. Every mod's `Definitions` run before any mod's `Updates`, in load order, and within a mod C# runs before
its XML, so the mods that require yours can define entries of the kind in their own `Definitions`, in C# and in XML,
and change them in `Updates`:

```csharp
public sealed class TraitDef : Def                       // in the mod "traits"
{
    int strength = 1;
    Ref<TraitDef>? opposite;
    public int Strength { get => strength; set => Set(ref strength, value); }
    public Ref<TraitDef>? Opposite { get => opposite; set => Set(ref opposite, value); }
}

public void Definitions(DataStageContext ctx)
{
    ctx.Registry.DefineKind<TraitDef>("trait", ctx.ModId);
    ctx.Registry.Define("trait", "traits.brave", new TraitDef { Strength = 1 }, ctx.ModId);
}
```

A mod that requires `traits` (and references its assembly with `Private="false"` in its project, as it references the
game's) uses the kind like any other:

```csharp
public void Definitions(DataStageContext ctx) =>
    ctx.Registry.Define("trait", "heroes.timid", new TraitDef { Strength = 2, Opposite = Ref<TraitDef>.ByKey("traits.brave") }, ctx.ModId);

public void Updates(DataStageContext ctx) => ctx.Registry.Get<TraitDef>("traits.brave").Strength = 4;
```

```xml
<Defs>                                                   <!-- the element is the kind's name -->
  <Trait key="heroes.bold" parent="traits.brave" Opposite="heroes.timid"/>
  <Update kind="trait" key="heroes.timid" Strength="7"/>
</Defs>
```

`Registry.Get<TraitDef>(key)` finds the kind from the type. A definition of another kind refers to a trait with a
`Ref<TraitDef>` member (a key in XML), checked when your XML of that sub-stage ends and resolved at the freeze. The kind is
part of the simulation: its entries enter the registry's checksum, so players of a match must have the same; a type with
`[Presentation]` makes a kind the simulation does not see. `tests/TestMods/TraitKindMod` and `TraitUserMod` are the
example.

**A definition that names pieces.** A member of your definition type (or of a section of it) that names a piece of a
registry, as a building names its work behaviour, carries `[SlotOf("registry")]`: a `SlotUse`, a list of them, or a
string with the bare name. The load then checks every definition of the kind as it checks the base game's: a name no mod
of the set registers is an error naming the mod, the kind and the entry (`unknown blessing 'shrine.snow'`), and a piece
whose contract is an `ISlotUseCheck` checks the use's parameters. `What` gives the word of the message, `Unique` refuses a
second listing, `Unknown` and `Problem` replace the default sentences:

```csharp
[Slot("shrine.blessing", Pieces = true)]
public interface IBlessing : ISlotUseCheck { void Bless(World world, int player, SlotUse use); }

public sealed class ShrineDef : Def
{
    [SlotOf("shrine.blessing", What = "blessing", Unique = true)]
    public DefList<SlotUse> Blessings { get; } = new();
}
```

A check that is not a name's (two entries that exclude each other, a value out of a range another entry gives) is an
`ILoadCheck`, registered in `OnLoad` with `ctx.AddLoadCheck(…)`: it runs once the registry is frozen and the set's rules
and pieces are resolved, and an error it reports stops the load like any other.


Every mod's `data\*.lua` has the engine's `properties` table, the original's API (`tp_create`, `gp_setName`, ...) plus
`X_createNamed(name)`, which derives the id from the name so a mod needs no hex id of its own:

```lua
vikings = properties.tp_createNamed("vikings")
properties.tp_setName(vikings, "Wikinger")
```

The original game's property mods run unchanged as `data\data-updates.lua` of a mod that requires `core.game` (they
change its entries):

```lua
properties.bp_setProductionTime(brauhaus, 300)
```

### Intents

An intent is a name with plain parameters (`string`, `int`, `float`, `bool`). Declare yours with attributes or in
`intents.xml`; both work the same, and your ids must start with your mod's id.

- **Mode**: replaces the current screen (`[Mode("vikings.overview")]` on a class deriving from `Mode`).
  A mode that shows or plays a map also implements `IMapMode` and names the map, so the mods the map brings are loaded and the
  player is asked before its code runs (`docs/remake/map-editor.md` §6); any other mode has the player's own mods.
  A mode's view that makes its first picture in the background after it is shown (a world, a 3D backdrop) implements
  `IPreparingView`: a loading panel over it (the start's, a match's) waits while `Preparing` is true, at most ten seconds,
  sweeps the load's garbage (`MemorySweep`; `MemorySweep.Cancel` drops a sweep asked for with `After` that your own sweep
  covers) and fades out over it once the picture stands.
- **Overlay**: opens over the current screen and closes with it (`[Overlay("vikings.panel", Modal = true)]`, a class
  deriving from `Overlay`). Emitting it while it is open calls `Reopen`.
- **Handler**: a command without a view (`[Handler("vikings.reset")]` on a method).
- **Event**: something happened (`[Event("vikings.raided")]` on a record); other mods listen to it.
- **Listener**: reacts to an event by emitting an intent (`[On("engine.start", Emit = "…")]`, or `<On>` in
  `intents.xml`).
- **Route**: sends another mod's intent to yours instead (`Replaces = "core.mainmenu.main"` on your mode).

Parameters come from a record: `class Panel : Overlay<PanelParams>` with `record PanelParams(string Title, int Page = 1)`
declares `title` (required) and `page`. Emit with `Intents.Emit("vikings.panel", ("title", "Raids"))`.

A main-menu entry, written as data in `intents.xml`:

```xml
<Intents>
  <Listeners>
    <On id="vikings.menu" event="engine.start" emit="core.mainmenu.addmenuitem">
      <Set name="id" value="vikings.overview"/>
      <Set name="text" value="Vikings"/>
      <Set name="emit" value="vikings.overview"/>
    </On>
  </Listeners>
</Intents>
```

The entry becomes a button of the main menu made like the original's: without `panel` and `order` it stands on the main
panel above "Exit". The whole menu is made of such entries: the original's buttons are entries too, declared the same way
in core.mainmenu's `intents.xml` (and core.game's, for free game and load game), so your mod can put its entries anywhere
among them, replace them or take them away:

| Parameter | What it does |
|---|---|
| `id` | the entry; adding one of the same id again replaces it |
| `text`, `tip` | its caption and what the hover help shows (a text or a text key) |
| `emit`, `params` | the intent its click emits, with `name=value&name=value` (`&amp;` in XML); an entry without `emit` is shown disabled |
| `panel` | the panel it stands on: `PanelMain` (the default), `PanelSinglePlayer`, `PanelCampaign`, `core.mainmenu.extras` ("Mods & tools", where the tools go), or a panel of yours |
| `order` | its place on the panel, lower first: the original's buttons are 100, 200, …, the panel's last button ("Exit", "Back") 1000; without one it stands above that last button (900) |
| `button` | a button of `menumain.xml` (`BtSinglePlayer`, `BtFreegame`, `BtCampaign`, `CampaignBack0`, …) whose look, caption, hover help and hotkey it takes; of the entries on one panel naming the same button the one added last stands, so naming `BtFreegame` replaces core.game's free game |
| `hotkey` | a key that clicks it: one character, or two digits for a key code (`27` Esc) |
| `enabled` | a condition it is enabled by (below) |

The panels stack their entries in the layout's rows; entries that do not fit above the banner's logo scroll above the
panel's last one. To take one of the base game's buttons away, remove the listener that adds it
(`<On id="core.mainmenu.menu.credits" remove="true"/>`; the ids are in core.mainmenu's `intents.xml`), or emit
`core.mainmenu.removemenuitem { id }`.

A panel of your own is declared with `core.mainmenu.addmenupanel { id, back?, preset?, limit?, rows?, controller? }` (`back`
the panel "Back" returns to, `PanelMain` by default; `preset` the lobby camera's preset, −1 none: the exe's 0 to 2 or one of
yours, `ctx.Register(LobbyCameraPresets.Registry, "3", new LobbyCameraPreset(target, pitch, yaw))`; `controller` the
panel's behaviour beyond its entries, an `IMenuPanelController` registered on `MenuPanelControllers.Registry`, which the menu
makes at every build and tells when the panel is built, shown, left and drawn, as core.mainmenu's campaign panel is
`core.mainmenu.campaign`); give it a way there and a way back:

```xml
<On id="vikings.menu.panel" event="engine.start" emit="core.mainmenu.addmenupanel">
  <Set name="id" value="vikings.sagas"/>
</On>
<On id="vikings.menu.open" event="engine.start" emit="core.mainmenu.addmenuitem">
  <Set name="id" value="vikings.sagas"/>
  <Set name="text" value="Sagas"/>
  <Set name="emit" value="core.mainmenu.panel"/>
  <Set name="params" value="id=vikings.sagas"/>
</On>
<On id="vikings.menu.back" event="engine.start" emit="core.mainmenu.addmenuitem">
  <Set name="id" value="vikings.sagas.back"/>
  <Set name="panel" value="vikings.sagas"/>
  <Set name="text" value="!BACK"/>
  <Set name="emit" value="core.mainmenu.back"/>
  <Set name="hotkey" value="27"/>
  <Set name="order" value="1000"/>
</On>
```

The menu's own actions are intents your entries may emit too: `core.mainmenu.panel { id }`, `core.mainmenu.back`,
`core.mainmenu.credits`, `core.mainmenu.continue`, `core.mainmenu.exit`. A condition is code: register it in your
`OnLoad` with `ctx.Register(MainMenuConditions.Registry, "vikings.online", () => …)` (it goes with your mod);
core.mainmenu's own is `core.mainmenu.lastsave` ("Continue").

A mission tile's click is the event `core.mainmenu.campaignmap { map, resources, campaign, index }`; core.game's listener
`core.game.campaignmap` starts the match on it. Replace that listener by its id, or listen with a condition
(`when="campaign=Vikings"`), to start your campaign's maps your own way.

The campaign panel shows the campaign `menumain.xml` names (`campaignName="Main"`) from `game/ui/layout/campaigns.xml`
(`Sadk.Presentation.Campaign.CampaignTable`; a mod changes it or adds a campaign of its own through the data stage), and
reads the player's profile, `Sadk.Presentation.Campaign.UserProfile` (a service of the set: `ctx.Services.Get<UserProfile>()`):
the last save, the campaign difficulty and the state of every map ever played (`MapStates`: started, completed, the highest
difficulty won with). A mod's campaign keeps its maps' states there too, so its prerequisites may name maps of any campaign.
Anything else your mod keeps per player goes in a section of its own, `profile.Section("mymod")` (an XML element under the
profile's root, written with `profile.Save()` and kept while your mod is not loaded).

The difficulties are the buttons `DiffButton0` .. `DiffButton3` (their `data` 0 .. 3 is the match's start resources; 3, the
diamond, is hardcore). The base game shows the diamond from the start (`patches/campaign.xml` of `base/core.mainmenu` takes the
layout's `visible="false"` away); the original shows it only once the campaign's last map is won, and so does the remake for a
layout that hides it: patch `<SetAttribute xpath="/*/Banner/PanelCampaign/DiffContainer/DiffButton3" name="visible" value="false"/>`
on `game/ui/layout/menumain.xml` to bring that unlock back. The free game offers the same four levels (`patches/free-game.xml`
of `base/core.game`).

Emitting another mod's intents needs that mod in your `<Dependencies>`.

### Game commands and systems

A player changes a match only through game commands: records with `[GameCommand]` in a simulation assembly (no Godot).
The session carries a command to the tick where it runs on every machine, checks it there again (`Validate`; a refusal
changes nothing) and records it, so a replay runs it again. Its fields are the record's constructor parameters; add new
fields only at the end and with a default, and logs written before stay readable. The id starts with your mod's id.

```csharp
[GameCommand("vikings.raid")]
public sealed record Raid(int TargetPlayer) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.Sender != TargetPlayer ? CommandResult.Ok : CommandResult.Refused("own-player");

    public void Execute(CommandContext ctx) => ctx.World.System<RaidSystem>().Start(ctx.Sender, TargetPlayer);
}
```

The interface never calls the simulation: a button emits an intent, and a handler submits the command to the running
match (`host.Submit(new Raid(2))`); the result comes back as a `CommandResolved` event. The simulation runs on a thread
of its own (below, "Which thread"), so the command does not run inside `Submit`: it is posted, runs between two ticks a
moment later, and what it changed shows with a later frame. `Submit` tells at once only whether the session would drop it
(a hang, a watcher).

**Changing another command.** What a command does is looked up by its id: a class with `[SlotImplementation("<command id>")]`
(`ICommandHandler`) handles the base game's or another mod's command while the record stays as it is (its fields, its
place in logs and replays). As every named piece (see "Named pieces stack"), a handler whose constructor takes
`ICommandHandler` wraps the one before it, the record's own `Validate` and `Execute` at the bottom; `CommandHandler<T>`
does the typing for one command:

```csharp
[SlotImplementation("core.game.placebuilding")]
public sealed class NoBuildingsInWinter(ICommandHandler below) : CommandHandler<PlaceBuilding>(below)
{
    public override CommandResult Validate(PlaceBuilding c, CommandContext ctx) =>
        ctx.World.System<Seasons>().Winter ? CommandResult.Refused("winter") : base.Validate(c, ctx);
}
```

A handler of a command id no loaded mod declares stops the load; a match records which mods' handlers ran.

A system runs once per logic tick in a fixed order. The base game's systems keep their order (the list below); yours is
slotted in beside the one it names: `After = "core.game.military"` runs it right after the military, `Before =
"core.game.navy"` right before the navy. Mods that name the same system go in load order (yours behind the systems of
mods loaded before it); with both `After` and `Before` it runs right after the first, which must run before the second;
without either at the end of the tick. Name a base system or one of a mod you depend on (it loads first). The order is
the same for every player of a match:

```csharp
[SimSystem("vikings.raids", After = "core.game.military")]
public sealed class RaidSystem : SimSystem
{
    [Saved] public Dictionary<int, int> RaidsByPlayer = new();       // saved, loaded and in the desync check
    public override void Update() { /* World.Tick, World.Random — the simulation's own generator */ }
}
```

**Saving your state.** Mark what your system remembers with `[Saved]` and the engine saves it (in the remake's part of the
save, under your system's id), loads it and puts it in the lockstep checksum and the state hash; you write no save code.
A member may hold numbers, `bool`, `string`, enums, `EntityId`, `MapPos`, a `RegistryEntry`, a class of your own with
`[Saved]` members, and lists, arrays, sets and dictionaries of them (sets and dictionaries are written in key order, so
every machine writes the same bytes). Each member is saved under its name (`[Saved(Name = "raids")]` keeps it when you
rename the field), so a save of an older version of your mod still loads: a member it lacks keeps its starting value, one
you removed is skipped with a warning. A component's state does the same by deriving from `SavedComponentState`; state
that belongs to one entity or player is a component, not a dictionary by id in your system ("Components and panel
sections"). Write
your own `ISaveSection` (`Save`, `Load`, `Relink`) and `WriteChecksum` only when you need the bytes in your hand; both
may be combined, the marked members follow your own section.

**A layer of your own in a map.** A system that implements `IMapSectionSource` keeps something in the maps the map editor makes
(places, objects, rules of your mod): it names its section, `ExportSection` gives the content as XML when the editor saves, and
`WorldBuild.Section` hands it back when a world is built from the map. The section goes into the map's package as
`world/sections/<id>.xml`; a player without your mod can open and save the map, and your section stays in it unchanged.
Implement `MoveSection` when it names cells, so Resize map moves them. In the editor your client part registers an `ObjectSection`
(`ObjectParts.Sections`): its entries stand in the object list, and Add, Fill, Brushes, Remove and Undo work them through its
`Place`, `Take` and `At`. Say `RemakeOnly => true`, for the Original format has no place for a mod's layer; what is no object of
the list says so with a `MapSectionPart` (`MapSectionParts.Registry`). A whole mod that does all of it, beacons a map's author places
and a match lights: [tests/TestMods/BeaconMod](https://github.com/S2-modders/sadk-remake/tree/master/tests/TestMods/BeaconMod);
[docs/remake/assets.md](https://github.com/S2-modders/sadk-remake/blob/master/docs/remake/assets.md) §7.2 has the rules.

**Places a map names.** A map's author can give places names in the map editor (Objects, Named points). Your system finds them
with `World.System<MapPoints>().Find("ambush")` (its `Cell`) or `.At(cell)`; `.All` lists them. They are there from the map's
load on and never change in a match, so a mod made for a map names its places instead of their coordinates.

**Turning an object.** A tree, stone, doodad, animal or cave is turned by chance, as in the original. `World.System<MapDirections>().Turn(entity, 180)`
gives it a direction of its own (degrees, clockwise seen from above, 0 towards the map's far side) and null takes it away; the
renderer shows it and no rule reads it; the state hash holds it (the part `core.game.directions`). A map's author gives
directions in the map editor.

**Only simulation state in the state hash.** Every machine sends a check of each net tick: the random generator's state,
the unique id counter and the state hash of one part of the world, the parts in turn (`World.CheckParts`: the world's own
values, then every system by its id, a mod's as any other; `World.ComputeNetTickCheck`). A system's part is what its
`WriteState` writes (by default its `WriteChecksum`) and its `[Saved]` members. So put only what the simulation reads and
changes there. A mod
with a client side keeps that side's state in its client code: nodes, its HUD, `User` settings, presentation documents.
Never keep it in a simulation system or a `[Saved]` member: a camera position, a UI choice or anything a player sets for
themselves differs between machines and would make every match with your mod look desynchronised. The client changes the
simulation only by commands, which every machine runs at the same tick. The engine helps: a mod's simulation assembly
may not reference Godot, and simulation code sees startup and match settings, never `User` ones. A match setting is read
from the match (`World.MatchSettings`, or a `[MatchSetting]` property), never through `ctx.Settings`: `Get` and `Value`
throw for one, since the profile's value differs between machines; `ctx.Settings.GetMatchDefault<T>(name)` is the value
the next match starts with (a setup screen's). Your settings are named `<your mod id>.<name>`; a dotted name in another
mod's namespace is refused.

**Taking a system's slot.** `[SimSystem("mymod.statistics", Replaces = "core.game.statistics")]` runs your system where the
named one ran, and that one's `Update` no longer runs. The replaced system stays with its state, its operations, its save
section and its checksum, so every other system (and yours) calls it as before; only its tick is yours. One mod replaces a
system; a later mod replaces the replacement. A replacement names no `After` or `Before`. To change one decision of a system,
a game rule or a named piece is the smaller tool; replace the tick when the whole schedule is yours.

**Serving a side of the base game (since 0.4).** The sides the base game's systems offer one another are services, each an
interface with a name (`[Service("village.sacrifices")]` on `IVillageSacrifices`; the settlers' `settlers.homes` …
`settlers.soldierJobs`, the village's `village.ai`, `.batchEditing`, `.navy`, `.animalRemover`, the military's
`military.sacrifices`, `.navy`, `.ai`, `navy.ai`, `sacrifice.navy`, `sacrifice.script`, `transport.village`). Every system
asks `World.Service<T>()` once in its `Start` and keeps the answer: the implementer of the mod loaded last, the base game's
first. So your system that implements the interface serves the side for every system that asks, wherever it stands in the
tick; `World.ServiceBelow<T>(this)` gives the one you cover, to pass on what you do not change. `World.ServiceProviders`
lists which system serves each name. Declare your own with `[Service("<your mod id>.side")]`; `World.Service<T>()` throws for
an interface without it.

```csharp
[SimSystem("mymod.boom")]
public sealed class Boom : SimSystem, IVillageSacrifices
{
    IVillageSacrifices? below;
    public override void Start(MatchSetup setup) => below = World.ServiceBelow<IVillageSacrifices>(this);
    public float ProductionSpeedFactor(int player) => 2 * (below?.ProductionSpeedFactor(player) ?? 1f);
    // … the other members pass on to below
}
```

`Sadk.Headless validate-mods` lists every command and the order of the systems. The base game's systems, in their
order:

<!-- base systems: kept by BaseSystemListTests -->

- `core.game.map` (`MapSystem`)
- `core.game.streetplanners` (`StreetPlannerSystem`)
- `core.game.players` (`PlayerTable`)
- `core.game.godmode` (`GodModeSystem`)
- `core.game.mapbatch.begin` (`MapBatchBeginSystem`)
- `core.game.village` (`VillageSystem`)
- `core.game.village.remakestate` (`VillageRemakeStateSystem`)
- `core.game.streetnet` (`StreetNetSystem`)
- `core.game.mapbatch.end` (`MapBatchEndSystem`)
- `core.game.settlers` (`SettlerSystem`)
- `core.game.transport` (`TransportSystem`)
- `core.game.resources` (`ResourceSystem`)
- `core.game.doodads` (`DoodadSystem`)
- `core.game.ambients` (`AmbientSystem`)
- `core.game.points` (`MapPoints`)
- `core.game.military` (`MilitarySystem`)
- `core.game.navy` (`NavySystem`)
- `core.game.statistics` (`StatisticsSystem`)
- `core.game.ai` (`ComputerPlayerSystem`)
- `core.game.ai.remakestate` (`AiRemakeStateSystem`)
- `core.game.sacrifices` (`SacrificeSystem`)
- `core.game.spawns` (`SpawnPointSystem`)
- `core.game.chests` (`ChestSystem`)
- `core.game.directions` (`MapDirections`)
- `core.game.victory` (`VictorySystem`)
- `core.game.mapscript` (`MapScriptSystem`)


A world built from a map goes through the original's phases before tick 0 (`WorldBuildPhase`: the map read, its script,
the post-load that announces every stored object, the new game's players and start buildings, the whole-map refresh, then
`onStarted` and `onLoaded`); a system takes part by overriding `Build`, and moves itself within one phase with
`[BuildOrder]` where the original's order there differs from the tick order. What the build announces (`EntityAdded`,
`MapChanged`, `PlayerAdded`, ...) reaches the presentation with the first frame, the same events a running match sends:

```csharp
public override void Build(WorldBuildPhase phase, WorldBuild build)
{
    if (phase == WorldBuildPhase.PostLoad)
        foreach (var camp in camps) World.Emit(new EntityAdded(camp.Id, new EntityKind("vikings.camp"), camp.Type, camp.Owner,
                                                               camp.Cell, camp.Cell.SampleVertex, AddReason.Loaded));
}
```

The hex grid is the engine's (`HexGrid`: directions 0..5 by number, `Step`, `Distance`, `Spiral`, `Ring`, `DirectionTo`,
`SampleVertex`); new objects take their ids from `World.Ids.NewId()`, inside a tick, a command or the build only.

### Publishing a view (the read model)

The interface reads the world through view interfaces (`IBuildingView`, `IPlayerContactsView`, your own). The simulation
is moving to its own clock, where the main thread no longer touches the live world: it reads a **frame** the simulation
thread publishes at a tick boundary, which implements the same interfaces (docs/remake/sim-boundary.md §4.4). A view of
your simulation part joins the frame by an attribute; the SDK's source generator (`analyzers/Sadk.ReadModel.Generator.dll`,
run for built and source mods alike) writes its snapshot class and its publisher:

```csharp
using Sadk.Engine.Simulation.ReadModel;

[Published]                          // a system view: what World.View<IAlchemyView>() returns
public interface IAlchemyView
{
    int Slots { get; }
    int Brewed { get; }
    ViewList<RegistryEntry> Recipes { get; }                          // lists: walked without garbage
    int StockOf([PublishedOver(nameof(Slots))] int slot);              // a table over 0 .. Slots - 1
}

[Published("alchemy.cauldron")]      // an entity view, published for every entity of that kind
public interface ICauldronView : IEntityView { float Heat { get; } }
```

The generator writes `AlchemyViewSnapshot` (it implements `IAlchemyView` and copies every member in place, without garbage
once it exists) and `AlchemyViewPublisher`, which the game finds in your assembly as it finds your systems. What a snapshot
may hold: values and structs of plain data, strings, types marked `[SharedWithFrames]` (registry entries and definitions
are), lists (`ViewList<T>`, `IReadOnlyList<T>`, `IEnumerable<T>`; prefer `ViewList<T>`: a caller's `foreach` takes no
enumerator object), other `[Published]` interfaces, and methods whose `int` parameters are marked `[PublishedOver]`. Anything
else is a compile error with its reason (`SADKRM001` to `SADKRM005`): a method with other parameters, a setter, an event, a
live object. Two ways out: a question that is no state becomes a query (`IWorldQuery<T>`, a record with a pure
`Answer(IWorldView live)`, asked with `host.Ask` once or `host.Watch` at every frame), or you implement the member yourself in
the snapshot's partial class and copy what it needs:

```csharp
public sealed partial class RouteViewSnapshot
{
    int origin;
    public int CostTo(int x, int y) { CheckFrame(); return origin + x + y; }
    partial void CopyMore(IRouteView live) => origin = live.CostTo(0, 0);
}
```

A snapshot is valid for the frame it was read from: keep the id, not the view, across frames (in debug builds and tests a
snapshot read after its frame moved on throws). Until a view's group is switched over, the game still reads it live.

**Your own grid layer.** Per-cell state of the map is a declared grid layer: one value of an unmanaged type per cell (or per
vertex of the height grid), for the map or per player slot. You declare it by name; the world keeps the values, sized to the
map, saves them, writes them into the state hash and the lockstep's check, sends their changes as grid patches in the tick
records and mirrors them on the main thread, as it does the map's own grids:

```csharp
[SlotImplementation("alchemy.heat")]                       // an int per cell
public sealed class Heat : GridLayerType<int>;

[SlotImplementation("alchemy.scent")]                      // a byte per cell and player
public sealed class Scent : GridLayerType<byte> { public override bool PerPlayer => true; }

[SimSystem("alchemy.fire")]
public sealed class Fire : SimSystem
{
    GridLayer<int>? heat;

    public override void Update()
    {
        heat ??= World.GridLayers.Layer<int>("alchemy.heat");   // fetched once, kept for the match
        heat.Set(cell, heat.At(cell) + 1);                      // a write marks its cell for the patches
        heat.Fill(GridRect.Around(cell, 3), 0);                 // and so does a rectangle
    }
}
```

A plane is made when it is first written and reads as zeros until then, so a per-player layer costs memory only for the
players you write it for. A bulk write takes the plane with the rectangle it changes (`heat.Write(rect)`). The interface reads
the mirror's copy by name, current with the frame shown: `c.World.Map.Layer<int>(new MapLayer("alchemy.heat"))` (a player's
plane with `Layer<byte>(new MapLayer("alchemy.scent"), player)`); the same call on the live map in the simulation reads any grid
of the map by name, the map's own (`MapLayer.Heights`, `MapLayer.ConstructionFlags`) among them. A save of a set without your
mod skips your planes with a warning. Pick an unmanaged element type (no reference inside) and a name of your own: the load
refuses a layer that takes a name of the map's grids.

An entity kind of your own gets an object layer (one entity id per cell, as the map's flags, buildings, streets and deposits
have theirs) by declaring a layer of `EntityId` under the kind's name: `[SlotImplementation("objects.wagons.wagon")]` for the
kind `wagons.wagon` (`MapLayer.ObjectsOf(kind)` gives the name). Your system writes it through
`World.GridLayers.ObjectsOf(kind)` or the map's `SetObject(cell, kind, id)` and `ClearObject(cell, kind)`; anyone reads it
with `map.ObjectAt(cell, kind)` (the live map also gives a row, `ObjectsInRow(y, kind)`), which answers the map's own kinds
from their layers. core.game's systems read the map's objects the same way, by the kind they mean.

**In the map file.** A map the editor saves in the remake's format keeps each of your layers' planes in a section of its own
(`world.grids.<your layer's name>`, owned by your mod; `GridLayerStore.MapSectionOf`), and a world built from that map (the
editor's, a match's) starts with them. The editor's Resize moves them with the map; a map opened without your mod keeps the
section as it is, and an Original-format map has none (Check map lists them). A layer whose name has characters other than
letters, digits, `.`, `-` and `_` is not kept in the map file.

**A grid you keep yourself.** A grid whose values live elsewhere (derived from your own state, recomputed) can still travel
to the interface as patches: derive from `PublishedGrid` (or `MapSpanGrid<T>` for a span of `IMapView`), mark it
`[PublishedGrid]` and give it a constructor without parameters. Its saving and hashing are yours. Its changes
come from a `MapChanged` of its layer, or, when your writers announce nothing, from `TakeChanges`, where you hand over the
rectangles your own dirty tracking collected (`DirtyTiles`; no state of the game: neither saved nor in a checksum):

```csharp
[PublishedGrid]
sealed class RangeGrid() : PublishedGrid(new MapLayer("alchemy.range"), sizeof(int))
{
    public override (int Width, int Height) Size(IWorldView live) => live.View<IAlchemyView>() is { } a ? (a.Width, a.Height) : (0, 0);
    public override void Copy(IWorldView live, GridRect rect, int player, Span<byte> into) => /* rect's values, row by row */;
    public override void TakeChanges(IWorldView live, List<GridChange> into) => live.View<IAlchemyView>()?.TakeDirty(into);
}
```

The interface reads its copy from the grid mirror by name, as a declared layer's: `c.World.Map.Layer<int>(new
MapLayer("alchemy.range"))`; `World.Map` in a match is that mirror, so `ObjectAt`, `IsExplored` and `ConstructionFlagsAt` never
reach the live map.

**Asking a question.** A rule evaluated against the world (may this be placed, why is this action blocked, where is the
nearest X) is a query: a record with a pure `Answer(IWorldView live)` that draws no random number, takes no id and fills no
cache the checksum covers (the fenced test host throws otherwise). The thread that holds the world answers it between two
ticks. An action button asks through its selection, which keeps the question as a standing query while the selection stays
(pass a static lambda: it is the question's key, so asking every frame makes nothing):

```csharp
public sealed record CauldronBlockReason(EntityId Cauldron, int Player) : IWorldQuery<int>
{
    public int Answer(IWorldView live) => live.View<IAlchemyQueries>()?.BlockReason(Cauldron, Player) ?? -1;
}

Availability = s => s.Answer(static s => new CauldronBlockReason(s.Target.Id, s.Local)) switch { 0 => (true, 0), var code => (false, code) },
```

Elsewhere `Sadk.Session` has the same helpers core.game uses: `StandingAnswers` (the questions a part keeps for what it shows),
`WatchedAnswer<TQuery, TResult>` (one standing question whose terms change, a cursor's cell) and `AskedAnswer<TQuery, TResult>`
(a one-shot question asked again when its terms change; until the answer is handed over with a later frame, the last answer
stands). Their records need value equality: a record whose terms include an array overrides `Equals` to compare it by content.

### Reacting to the game

Your systems can react to what happens in the match. A system derived from core.game's `GameSystem` subscribes in its
`Start` to what happens to buildings and gets the building itself: `OnBuildingPlaced`, `OnBuildingCompleted`,
`OnBuildingTypeChanged` (each hands over the `Building`) and `OnBuildingRemoved` (the `BuildingRemoved` event, as the
building is gone by then); for settlers `OnSettlerSpawned` (the `Settler`, made in play, before its first update) and
`OnSettlerRemoved` (the `EntityRemoved` event: it entered a depot, died or was removed):

```csharp
[SimSystem("salzfeld.choose", After = "core.game.village", Before = "core.game.village.remakestate")]
public sealed class ChooseSaltWorks : GameSystem
{
    public override void Start(MatchSetup setup)
    {
        var coastal = World.Registry!.Building("salzfeld.saltworks");
        OnBuildingPlaced(b =>
        {
            if (b.Is("salzfeld.saltworksLandlocked") && coastal.RulesAllowAt(World, b.Cell, b.Owner))
                b.ChangeType(coastal);
        });
    }
}
```

That is the Salzfeld's code (`src/Mods/Salzfeld/Salzfeld.cs`): the build menu offers a Salt Works that takes its water
from its stock, and one placed by the sea becomes the one that fetches it from the shore, in the tick it was placed. It
asks only the coastal type's placement rules (`RulesAllowAt`): the landlocked one already stands on the site, so the
place command's whole test (`CanPlaceAt`) would find the site taken.

A settler can be drawn as another profession while it keeps its own: `SettlerSystem.SetLook(settler, good)` (a good of a
settler type; null or its own profession draws it as itself) sets `Settler.Look` and sends `SettlerLookChanged`, and the
screen shows the look's model with the settler's own animations and tool. The look is saved with the settler and counted
in the state hash, a change of profession drops it, and `EntityRemoved.Look` still holds it when the settler goes. The
`builderprofession` mod (`src/Mods/BuilderProfession`) uses it to send a builder out in the look of the worker he is to
become, and that look is all it remembers of the promise.

Every other event the game sends to the screen (`ConstructionChanged`, `BuildingStockChanged`, `ProductionChanged`,
`HitpointsChanged`, the settlers', fights', ships' and sacrifices' events, `CommandResolved`, ...; your editor lists the
`SimEvent` records) is subscribed to with `On<T>` in any system's `Start`: `On<HitpointsChanged>(e => …)`. The events are
plain records, as the screen reads them; `World.Building(e.Id)` finds the building one is about.

- **When a handler runs:** a command's events right after the command; a system's events right after that system's
  `Update`, before the next system runs. So a handler sees the world as the event left it, may change it (it runs between
  systems, never inside one), and every later system in the tick sees the change. The events a handler emits are
  delivered in the same pass.
- **Which events a handler gets:** those of its type and of every type derived from it. `On<EntityRemoved>` gets every
  removal, a building's `BuildingRemoved` included, and `On<SimEvent>` gets every event; `On<BuildingRemoved>` gets
  buildings only. A handler of a base event that means one kind tests it: `if (e.Kind != EntityKind.Settler) return;`
  (`OnSettlerRemoved` and `OnSettlerSpawned` of a `GameSystem` do that for settlers). The events that have derived types:
  `EntityAdded` (`BuildingAdded`, `StreetAdded`, `RemainsAdded`, `ProjectileAdded`, `ShipRouteAdded`, `DepositShown`) and
  `EntityRemoved` (`BuildingRemoved`).
- **In which order:** the events in the order they were emitted; one event's handlers in the order they subscribed,
  whatever type each asked for, which is the order of their systems (`Start` runs in the system order). That order is
  the same on every machine, so lockstep holds.
- **Stopping:** `On<T>` returns the subscription (`IEventSubscription`); dispose it to stop before the match ends. A
  subscription is not saved: `Start` makes it again after a load, so one that is ended by a rule of your mod must follow
  saved state (the same handlers, in the same order, on every machine and after a load).
- **What it costs:** nothing for a match without handlers, and no allocation per event with them
  (`EventDispatcher`, the one dispatcher of the world and of the match's `c.Events`); the base game subscribes none.
- **What it does not get:** the events of the world's build (a map's or a save's buildings arriving); react to those in
  `Build` instead. A loaded save runs your `Start` again, so the subscription is there in a loaded match too.
- **State:** keep what a handler remembers in its system (and save it, as any system's state), not in variables the
  handler captured.
- **Which thread:** the ticks run on the simulation's own thread, by its own clock, whatever the frames do (a frame
  never waits for a tick, and a tick never for a frame), so a handler (like every system's `Update` and command) runs
  there. It may change the world, but it must not touch a Godot object: no node,
  control, sound or resource (`GD.Print` is fine). To show what happened, emit an event
  of your own (a `SimEvent` record) and react to it on the main thread with the match's `c.Events.On<T>` (the next
  section): that handler runs with the frame that takes the tick's record, where nodes are safe to use; what it needs of
  the world it takes from the event or asks ("What a part reads of the world").

What a handler may do is what core.game's systems offer as their API. The ones marked `[ModApi]` (listed under "The
supported surface") are meant for it, each with a friendly form on the object it acts on (below), for example
`building.ChangeType(type)`: the building's type replaced in place as an upgrade's completion does it (the same id, stocks
and workers; the renderer, the panels and the computer players follow). More of them will be opened up; if your mod needs
one that is not marked yet, ask for it.

### Friendly forms

Every operation the game opens to mods is on the object it acts on, so a mod reads as you would say it. Each form calls
the operation it names (the original's code path, cited in its description) and adds nothing; the operation's own form
(`VillageSystem.ChangeType(b, type)`) stays there too. With `using Core.Game;` and `using Core.Game.Village;`:

| You have | You write | It is |
|---|---|---|
| the registry | `Registry.Get<BuildingDef>("woodcutter")`, `TryGet<T>(key, out def)` | the entry of that key in the kinds of `T`s, any kind, your own too |
| the registry | `Registry.Building("woodcutter")`, `Registry.Good("plank")` | the same for the base game's building types and goods |
| the world | `World.Building(id)`, `World.BuildingAt(cell)` | `VillageSystem.ById`, `BuildingAt` |
| a building type | `type.CanPlaceAt(World, cell, player)` | the place command's whole site test (`CanPlaceBuildingTypeAt`, rules included) |
| a building type | `type.RulesAllowAt(World, cell, player)` | only the type's placement rules, for a site a building already stands on |
| a building | `b.Is("woodcutter")`, `b.Is(type)` | its type is that one |
| a building | `b.ChangeType(type)` | `VillageSystem.ChangeType`: the type replaced in place |
| a `GameSystem` | `OnBuildingPlaced(b => …)`, `OnBuildingCompleted`, `OnBuildingTypeChanged`, `OnBuildingRemoved` | `On<BuildingAdded>` and the others, the building resolved from the event |
| a depot | `depot.SendOut(good)` | `TransportSystem.SendOut`: one unit out to the depot the return-depot choice gives it |
| a depot | `depot.PullsIn(good)` | `VillageSystem.IsGoodFlagEnabled`: its flag for the good is on (`ToggleGoodFlag` switches it) |
| a building | `b.Flag()` | `TransportSystem.EntranceFlagOf`: its entrance flag |
| a ship | `ship.TakeOffRoute()`, `ship.SailTo(harbour)`, `ship.MoveTo(cell)`, `ship.ReturnToOwnHarbour()` | `NavySystem.TakeOffRoute`, `SailToHarbour` (S 005b97f0), `MoveToTile` (S 005b9920), `ReturnToOwnHarbour` (S 005bab60) |
| a ship | `ship.LinkPassenger(s)`, `ship.Board(s)`, `ship.UnlinkPassenger(s)`, `ship.Disembark(s)`, `ship.DisembarkOne(out s)` | `ShipCargo.LinkCargoSettler` (S 0053c280), `EnterShip` (S 00657cd0), `UnlinkCargoSettler` (S 0053c2a0), `DisembarkAt` (S 00657d90), `DisembarkOneSettler` (S 005bcd10) |
| a ship | `ship.IsEmpty()`, `ship.IsFull()`, `ship.LoadAtHarbour()`, `ship.UnloadStep()`, `ship.UnloadOnePackage(throttled)`, `ship.AssignWaitingPassengers()`, `ship.UnassignPendingPassengers()` | the cargo's tests and its harbour steps (`ShipCargo`, `NavyCargo` S 005bd4e0 and the others) |
| a ship | `ship.LinkRoute(route)`, `ship.UnlinkRoute(route)`, `ship.LeaveService()` | `SeaRoutes.LinkMovementRoute` (S 0053c3d0), `UnlinkMovementRoute` (S 0053c3f0), `NavySystem.LeaveService` (S 005bb500) |
| a sacrifice definition | `sacrifice.OfferTo(World, player)` | `SacrificeSystem.AddSacrificeOffer` (`menu.addSacrifice` S 005dac60) |
| the world | `World.SacrificeModifiers(player)` | `SacrificeSystem.Modifiers`: the player's table, the modifiers your effects set |
| the map | `map.ChangeResource(cell, resource)`, `ChangeResources(changes)` | a cell's ground resource written and announced (`MapChanged` with `GroundResources`) |
| a building | `b.ShootAt(settler, damage, type)` | `MilitarySystem.ShootAt`: a projectile from the building; a soldier takes the damage, another settler dies |
| a building | `b.SetTrainingSlot(slot, on)`, `b.SetTrainingUpgrade(on)` | `VillageSystem.SetTrainingSlot` (S 00566db0), `SetTrainingUpgrade` (S 00566dd0): a part of its soldier training switched, the requests following |
| a building's training | `b.Training.SetSlotGood(slot, good)` | `SoldierTraining.SetSlotGood` (`SetGoodIdAndEnable` S 00569c70): the slot trains another soldier good |
| a settler | `s.Kill()` | the dying path (the skeleton doodad, erased as died); false when it is dying already (`s.IsDying`) |
| a building | `b.OutputOf(good)`, `b.InputOf(good)` | the units in its output (a store's stock, a workshop's products) or input stock |
| a building | `b.AddOutput(good, n)`, `b.TakeOutput(good, n)`, `b.AddInput`, `b.TakeInput` | `VillageSystem.AddToStock`, `TakeFromStock` (`Stock::AddEntry` S 00539e10, `RemoveEntry` S 0053a2f0), announced |
| a building | `b.RequestInput(good, n)` | `RequestMissingInput` S 005654f0: ware requests until stock and requests hold `n` |
| a building | `b.SetProduction(on)` | `VillageSystem.SetProductionEnabled` (`Production::SetEnabled` S 00565ff0) |
| a building | `b.Order(settlerGood)`, `b.CancelOrders()` | `VillageSystem.CreateBuildingOrder` (S 00562940), `CancelAllOrders` (S 0055bc10) |
| a building | `b.AddWorker(settler)`, `b.SpawnWorker()` | `VillageSystem.LinkWorker` (S 0053c410), `SpawnWorker` (S 0055b6a0) |
| a building | `b.Complete()`, `b.StartUpgrade()` | `VillageSystem.CompleteConstruction` (S 0055ef00), `StartUpgrade` when nothing blocks it |
| a building | `b.Damage(n)`, `b.Heal(n)` | `VillageSystem.ApplyBuildingDamage` (S 0055b970), `HealBuilding` (up to the type's health), through `Hitpoints::OnChanged` S 0055b8b0 |
| a building | `b.Destroy()`, `b.HandOver(player)` | `VillageSystem.DestroyBuilding` (S 0055a7a0), `TransferBuildingOwnership` (S 0055a210) |
| the world | `World.ComputerPlayer(i)` | `ComputerPlayerSystem.Of`: the computer player of a slot, null without one |
| a computer player | `ai.Want(good)` | `AiPlayer.Want`: a need for the good, as the build order makes one (S 0058d370) |
| the world | `World.Settler(id)` | `SettlerSystem.ById` |
| the world | `World.SpawnSettler(good, player, cell, leaveBuilding)` | `SettlerSystem.CreateSettler` (S 00656500): made by the good's settler class, announced, walking out of the building it stands in |
| a building | `b.SpawnSettler(good)` | the same for the building's owner at its entrance, as the village sends one out (a carrier or soldier stands at the door) |
| a settler | `s.SendHome()`, `s.Remove()` | `Settler.StopAndSetState3` (S 00656740: the job lost, home to the nearest depot), `SettlerSystem.RemoveSettler` (S 00654c20: erased at once) |
| a map figure | `npc.MoveTo(cell)` | `Npc.SetMoveTargetCell` (`se_moveNPCTo` S 0065df90) |
| the world | `World.SpawnAnimal(type, cell, walking)`, `animal.Kill(World)` | `ResourceSystem.SpawnAnimal` (S 00540f40), `SpawnAnimalWalking`, `Kill` (S 00541b00: dead as by a hunter's shot) |
| the players | `players.ChangeTeam(player, team)`, `players.Rename(player, name)`, `players.SetRelation(a, b, relation)` (since 0.4) | `NLogic::System::SetPlayerTeam` (S 00527b30: the team, the shared view, the spotted allies, `PlayerTeamChanged`), `Player::SetName` announced; the relation is the remake's (`PlayerRelationChanged`) |

The world reaches a type's test as an argument (`World` in a system, `c.World` in a component, `site.World` in a placement
rule): a definition belongs to the mod set, not to one match, so it does not know the match it is asked about.

### Game rules

Some decisions of the simulation are **game rules**: small interfaces with `[Slot("name")]` that the engine declares
and core.game implements as the original does (the original's addresses are in their descriptions). A mod changes one with
a class marked `[SlotImplementation]` in its simulation assembly, without Harmony: a constructor that takes the rule's interface
**wraps** the implementation below (call it, or not); a constructor without parameters **replaces** it. Mods stack in load
order (name `core.game` among your dependencies, and any mod whose rule you build on). `Setting` names a bool setting of
your mod that switches the implementation; while it is off, the rule is the one below.

**Write a wrapper on the rule's layer class.** Every rule has one beside its interface, named after it without the `I` and
the `Rule`: `ProductAmountLayer` for `IProductAmountRule`, `StrikeLayer` for `IStrikeRule` (`StackedRule<TRule>` is their
base, `Layer<TContract>` the base of every layer). Each member is virtual and asks the layer below; override the members you
change, and `base.Member(q)` is the answer below. A system that calls a rule fetches it once, in `Start`, as
`World.Rules.Get<T>()` or as the handle `World.Rules.Slot<T>()` (`RuleSlot<T>`: `Top`, `IsBase`), and keeps it in a field:

```csharp
[SlotImplementation(Setting = "richFisheries")]                       // declared in your settings stage, SettingScope.Startup
public sealed class RichFisheries(IProductAmountRule below) : ProductAmountLayer(below)
{
    public override int Amount(in ProductAmountQuery q) =>
        q.Type.Production.WorkingMode == BuildingWorkingMode.Fishing ? base.Amount(q) * 2 : base.Amount(q);
}
```

Why the class and not the interface: a rule grows. When a rule gains a member (a fuller answer to the same question, as a
pick beside a first level), the interface gets it with a default body that answers from the old members, so a replacement
written before keeps compiling and loading. But a wrapper that implements the interface itself gets that default too: it
runs on your layer and never asks below, so a mod beneath yours that answers the new member is silenced, without a word.
The layer class gets the new member as a virtual that asks below, so your wrapper passes it down without a rebuild. A
member you do not override is never your concern: the `ShieldWall` of `IStrikeRule`'s doc comment overrides `Damage`
and leaves `HitThreshold` and `StrikeValue` to the layer class. The game warns of a wrapper that leaves a member to the interface's
default while a layer below answers it (`[mod] Class: leaves rule.Member to the interface's default; …`, in the log, on
the mods screen after Apply and in `validate-mods`). A replacement (no layer below) implements the interface.

**Build on the answer below.** Another mod may sit below yours (or above it), so a wrapper starts from what the rule below
answers and changes only what it is about: double `base.Amount(q)`, not `q.Amount`; add a place to `base.Capacity(q)`;
take the larger of your value and below's where yours is a minimum; turn only the base answer you fix
(`base.HalfType(q) == StreetType.Land`) into yours. A wrapper that answers some queries without asking below silences every
mod beneath it for those queries, and a replacement silences them all, so replace only when your rule is meant to be the
whole decision. Where the rule below must not see a part of the query, ask it with that part changed
(`base.AllowsCell(q with { MaxDepth = int.MaxValue })`: a layer of water streets across any depth that keeps the
cell tests of the layers beneath it).

A rule's parameters are startup settings too: a public property with `[StartupSetting("name")]` gets the setting's value
when the mods load (it must be a declared startup setting of the property's type: `bool`, `int`, `float`, `double`,
`string` or an enum), and the match records the values with the implementation (`fisheries:Fisheries.RichFisheries[fishFactor=3]`):

```csharp
[SlotImplementation(Setting = "richFisheries")]
public sealed class RichFisheries(IProductAmountRule below) : ProductAmountLayer(below)
{
    [StartupSetting("fishFactor")] public int Factor { get; set; } = 2;   // s.Int("fishFactor", 2, 1, 5, SettingScope.Startup)

    public override int Amount(in ProductAmountQuery q) =>
        q.Type.Production.WorkingMode == BuildingWorkingMode.Fishing ? base.Amount(q) * Factor : base.Amount(q);
}
```

A switch or a parameter may be a match setting instead (`SettingScope.Match`; a parameter then carries
`[MatchSetting("name")]`): each match decides with the value it starts with, and keeps it to its end. A match with the switch
off does not have your layer (the implementation below runs, so one must exist); a change in the options applies to the next
match. The match saves, logs and checksums the values (`World.MatchSettings`), so a load and a replay run as the match did
(`tests/TestMods/RuleLayersMod`: a layer switched by a match setting, with a match setting as its parameter). Named pieces and systems take match settings the same way ("Named pieces stack",
"Settings").

A rule is a pure function of its query: read nothing of the match but what the query passes, keep no state, draw no
random number. The rules are resolved once when the mods load (`World.Rules.Get<IProductAmountRule>()`); a match's save
and replay record which implementations ran. `validate-mods` lists every rule with its layers. The engine declares `production.productAmount`
(`IProductAmountRule`, how many units a product slot yields) and `transport.groupMembership` (`IGroupMembershipRule`, which
buildings a goods distribution group serves); core.game implements both, with the original's bugs fixed
(`CoreGameProductAmount`, `CoreGameGroupMembership`). A mod may declare rules of its own
(`[Slot("vikings.raidSize")]` on an interface of its simulation assembly; the SDK's source generator
`analyzers/Sadk.Slots.Generator.dll` writes its layer class, `RaidSizeLayer` for `IRaidSizeRule`, unless the mod writes a
class of that name itself) for other mods to change, as core.game does
for its areas (the interfaces in its namespaces, `Core.Game.AI`, `Core.Game.Entities`, `Core.Game.Military`, `Core.Game.Navy`,
`Core.Game.Net`, `Core.Game.Settlers`, `Core.Game.Transport`, `Core.Game.Victory`, `Core.Game.Village`):

- `military.groupSuperiority` (`IGroupSuperiorityRule`): how much a sword group gains per extra member (0.2 in the
  original, kept in `[0, 1]`); `GroupSuperiorityQuery` passes the striker's owner and the sacrifices' view, so a doctrine
  reads `q.Sacrifices.RunningOf(q.Player)` (the mod `src/Mods/HumanWave`);
- `military.strike` (`IStrikeRule`, core.game's `CoreGameStrike`): a soldier's strike in numbers. `HitThreshold` decides
  whether it hits (below a draw `% 100`; core.game takes the defender's blocking chance, +50 against a moving opponent, a
  bow's hit-chance factor; the query carries both chances, the original took the striker's own, S 007798d0), `StrikeValue` what a sword's hit deals (the base
  value times the group multiplier, rounded), `Damage` what a hit takes (`max(1, value − armour)`, a projectile's too).
  A mod's own shot asks the same rule (`military.StrikeRules.HitThresholdOf(q)`, `DamageOf(q)`), so another mod's change
  holds for it;
- `military.soldierUpgrade` (`ISoldierUpgradeRule`, base `CoreGameSoldierUpgrade`): the lowest level a barracks' promotion
  may make (1 in core.game; 0 in the original, so a weapon and a drink in its output stock became a new soldier and the coin
  stayed there, S 00569970);
- `military.promotionOrder` (`IPromotionOrderRule`, base `OriginalPromotionOrder`): the order in which a try of the
  promotion looks at its levels (ascending in the original); it changes only the order (below, "Barracks");
- `military.attackReach` (`IAttackReachRule`, base `OriginalAttackReach`): the share of a building's available soldiers it
  can send against a target at a distance (1 up to 12 cells, 0 from 24 in the original, S 00574fe0), overland or by sea
  (`AttackReachQuery.BySea`, with the sea link's harbours); every count of attackers and defenders asks it (below,
  "Attacks across the water");
- `military.regeneration` (`IRegenerationRule`, base `CoreGameRegeneration`): how a soldier regains its life points
  (`RegenerationQuery`: its owner, home, whether it is in its building outside every fight, its life points, health and the
  military's rate → `Regeneration(Period, Points)`; the original's one point per 102 ticks in its building, S 0065dbc0);
  asked for every soldier every tick, so keep it free of allocations; without a mod's layer nothing is asked;
- `village.placeBuilding` (`IPlaceBuildingRule`, base `CoreGamePlaceBuilding`): whether a place command may place its type
  for its sender at all, before the site check; the query carries the sender's tribe and whether the map script locked the
  type; core.game allows only what the build menu offers (the original allows every type, S 00781980);
- `village.levelPlot` (`ILevelPlotRule`, base `CoreGameLevelPlot`): whether levelling a building's plot at its placement
  or upgrade also levels the anchor's six neighbour cells to the anchor's height; core.game levels them for every large
  type (the original for the size mask 4 alone, not the fortresses' 0x44, S 00567f70); a layer that answers yes for a mine
  levels the ground its house stands on, the neighbour cells' with it;
- `village.upgradeTarget` (`IUpgradeTargetRule`, base `CoreGameUpgradeTarget`, since 0.4): the building type a building is
  upgraded to, null for none; core.game answers its type's `upgrade` (`UpgradeTargetQuery.Upgrade`). The block reason (1:
  none), the upgrade's start and the read model's `UpgradeTargetOf` ask it, so a layer upgrades one building of a type and
  not another, or skips a step of a chain (`base.Target(q)`'s own `upgrade`); `village.UpgradeTargetOf(b)` answers it;
- `production.mustEat` (`IMustEatRule`, base `CoreGameMustEat`, layer `MustEatLayer`; since 0.4): whether a mine must eat
  for its cycle (`MustEatQuery`: the mine, its type and owner, the owner's `MinesNeedFood` and sacrifice flag 7); core.game's
  is the original's (the flag is not 1 and the mines need food). A mine that must eat starts only with its food in stock
  and takes it at the start (S 00565bd0, S 005657c0); asked only while layered and only for a mine, the answer in
  `village.MineOwnerOf(b)`. Whether a mine asks for food at all is the owner's `MinesNeedFood` (`players.startLevel`);
- `map.cellOwner` (`ICellOwnerRule`, base `CoreGameCellOwner`, layer `CellOwnerLayer`; since 0.4): which player owns a
  cell after a territory source came or went (`CellOwnerQuery`: the cell and the sources in the original's order; the
  original's formula is `MapSystem.ComputeCellOwner`). An area's and the whole map's recomputation resolve it once and ask
  it for every cell they recompute; an answer is −1 or a player slot;
- `map.resourceConsume` (`IResourceConsumeRule`, base `CoreGameResourceConsume`, layer `ResourceConsumeLayer`; since
  0.4): what a cell of ground resources holds after one unit was taken (a mine's or a fisher's product; the original's is
  `GroundResources.OriginalConsume`: an unlimited cell unchanged, else one unit less, empty at 0), so a cell can last
  longer, never run dry or turn into another resource;
- `work.area` (`IWorkAreaRule`, base `CoreGameWorkArea`, layer `WorkAreaLayer`; since 0.4): where a workplace searches for
  its work (`WorkAreaQuery`: the building, the search, the original's centre and working radius; `WorkSearch.Deposit` the
  woodcutters', stone pits' and farmers' deposit, `Prey` the hunter's animal, `MineCell` a mine's resource cell,
  `PlantPlace` the forester's empty place, `FishingSpot` the fisher's shore), answered as a centre and radius
  (`WorkArea`), so buildings can work around a chosen cell or in a wider circle. Asked before the search, only while a mod
  layers it: the forester's and the fisher's one random pick among the cells found stays one; a negative radius is refused;
- `work.restTime` (`IRestTimeRule`, base `CoreGameRestTime`, layer `RestTimeLayer`; since 0.4): how many ticks a worker
  rests between two works (`RestTimeQuery`: the building, its type's rest time, the owner's worker-pause factor of the
  sacrifices; the original's `trunc(restTime × factor)` is `CoreGameRestTime.Original`); a negative answer is refused;
- `map.siteTest` (`ISiteTestRule`, base `CoreGameSiteTest`, layer `SiteTestLayer`; since 0.4): whether a building site that
  fails one of the original's sub-tests (`SiteTests`: territory, the territory buildings' spacing of 4 cells, the entrance,
  the open neighbours, the neighbours' slope, the mine's anchor, the footprint, the clearance and its ring, the levelling
  slope, the shore) is good all the same (`Waives`); the placement test and the construction flags ask it alike, only for a
  sub-test that failed and only while a mod layers the rule. It widens what the original allows; a type's placement rules
  forbid more, and a class's own values (footprint, slope limit, clearance) are its placement class's;
- `map.patternFlush` (`IPatternFlushRule`, base `CoreGamePatternFlush`): the cells whose construction flags are recomputed
  after a map script exchanged patterns: 4 cells on every side in core.game (the original reaches 4 cells towards the
  origin only, S 006730e0);
- `navy.shipCapacity` (`IShipCapacityRule`, base `CoreGameShipCapacity`): how much a ship takes (`ShipCapacityQuery`: the
  ship, its owner and tribe, its type, the type's `StockLimit`, goods or a mission's soldiers; the original's the stock limit
  in packages and no limit for soldiers, S 005bcc30, S 005b9f30); the cargo's `IsFull` and a mission's boarding ask it
  (`navy.CapacityOf(ship, soldiers)`);
- `navy.routeCapacity` (`IRouteCapacityRule`): how many ships of one player a sea route takes (one in the original), the
  query saying whether the ship would be a ferry;
- `net.streetUpgrade` (`IStreetUpgradeRule`, base `CoreGameStreetUpgrade`): when a busy street is upgraded (`Upgrades`) and
  which carrier a street orders (`Order`); the query carries the owner's tribe, its second-carrier good, the street's type
  and its running traffic average;
- `movement.stepSpeed` (`IStepSpeedRule`): a step's slope factor and speed, asked at every step start with the walker's
  owner, tribe, kind and, for a street carrier on his own street, that street's type;
- `resources.depositGrowth` (`IDepositGrowthRule`, base `CoreGameDepositGrowth`, layer `DepositGrowthLayer`; since 0.4): a
  deposit's growth after one update of the resource system (`DepositGrowthQuery`: the deposit, its type, its growth; the
  original's is `CoreGameDepositGrowth.Original`: the type's speed added while below 1 and at least the start size), so
  trees can grow faster in a season or not on a player's land. Asked for every growing deposit at every update while a mod
  layers it, and for the growth the screen extrapolates (`ResourceSystem.PerTickOf`); an answer is finite and keeps the
  growth's sign;
- `settlers.home` (`ISettlerHomeRule`, base `CoreGameSettlerHome`, layer `SettlerHomeLayer`; since 0.4): which building
  a settler goes home to (`SettlerHomeQuery`: the settler, the search's place `HomeSearchSite` (`TowardsHome`, `FromFront`,
  `Far` of the walk home, `Arrived` when it ends, `Entered` for the home that takes the settler's value), the cell, the home
  list, the limit and mode; `q.Original()` is the original's nearest home). Asked only while a mod layers it; an answer is
  `HomeBuilding.None` (no home: the settler strays, `settlers.noHome`) or a building the homes resolve; code asks it through
  `SettlerSystem.FindHome`;
- `terrain.walk` (`ITerrainWalkRule`, base `CoreGameTerrainWalk`, layer `TerrainWalkLayer`; since 0.4): the speed factor of
  a step of each slope class (`SpeedFactor`: 0.8, 0.6, 0.4 uphill in the original) and the free walkers' path search cost of
  one (`StepCost`: 3, 4, 5, 7 for the walker going up, 2 more onto a deposit cell), asked once when a world is built into its
  table (`MapSystem.Walk`, a `TerrainWalk`). One table for everything that walks: the settlers' steps (their
  `movement.stepSpeed` gets the table's factor), a street's length (so its route cost follows), and every path search on the
  free walkers' cost (settlers, soldiers, animals, the street search, the computer players' estimates). The slope classes
  stay the original's thresholds;
- `net.streetSplit` (`IStreetSplitRule`, base `CoreGameStreetSplit`): the type both halves get when a flag placed on a
  street splits it; core.game keeps the kind of a street that takes flags, so a paved street's halves are paved (land in the
  original, S 00666900);
- `net.waterStreet` (`IWaterStreetRule`, base `OriginalWaterStreet`): which water cells a water street crosses
  (`AllowsCell`, the original's shallow-water test) and how long its crossing may be (`AllowsLength`, any in the original);
- `net.routing` (`IRoutingRule`, base `CoreGameRouting`, layer `RoutingLayer`; since 0.4): which streets the flag graph
  search may step over (`Usable`) and what a step costs (`LinkCost`) for every search of the street net: a package's next
  hop, the path costs the dispatcher ranks suppliers by, a settler's street walk, the computer players' route estimates.
  The query names the street (`IStreetView`) and the step's two flags in its direction, so a layer can make a street
  one-way, a toll street dearer or a busy street dearer still; `Busy` is the original's carrier penalty (the goods net,
  every carrier with a package in hand: three times the length), `Preferred` the walker's own street (cost 1). A cost is
  never negative and must not change while nothing it reads changes (the route is walked back by asking again). While no mod
  layers it, the searches ask the original's answers directly (`NetLinkCosts`, `StreetNetSystem.LinkCosts`);
- `victory.condition` (`IVictoryConditionRule`): which victory condition a match runs (below, "Victory conditions");
- `ai.goodPriority`, `ai.producer`, `ai.attack`, `ai.strength`, `ai.siteScore`, `ai.streetKind`, `ai.buildingRole`,
  `ai.profile`, `ai.constructionScore`, `ai.militaryRanking`, `ai.siteRank`, `ai.soldierKind`: the computer players' (below,
  "Computer players");
- `transport.flagOverflow` (`IFlagOverflowRule`): how many packages a flag holds beyond its six stacks (0 in the original):
  a package no stack takes goes there, the default chooser and the flag's view see it, a carrier lets go of it there; a
  package registered there on its carrier's way counts as on the flag, as one on a stack does (admitted, let go).

```csharp
[SlotImplementation]                                                  // the Scots' streets are upgraded too (src/Mods/ScotsRoads)
public sealed class ScotsCarriersRun(IStepSpeedRule below) : StepSpeedLayer(below)
{
    public override StepSpeed Step(in StepSpeedQuery q)
    {
        var step = base.Step(q);                        // what the rules below make of the step
        if (q.OwnStreet != StreetType.Upgraded || q.Tribe?.Entry?.Key != "scots") return step;
        return new StepSpeed(step.SlopeFactor / q.SlopeFactor, step.Speed * 1.2f);   // the slope's part taken out, a fifth faster
    }
}
```

**Presentation rules** (since 0.4) are the same mechanism for a decision of the presentation: the contract carries
`[Slot("area.decision", Presentation = true)]`, your class `[SlotImplementation]` with the same two constructors and the
generated `…Layer` base, but the class lives in your **client** assembly. They are resolved once per mod set
(`ModSet.PresentationRules`, also `ctx.Services.Get<PresentationRules>()`) with the startup settings, never by a match
setting, and they are part of no match identity, save or checksum: two players of one network match may hear different
things. A presentation rule in a simulation assembly is a load error. The audio's are listed under "Sounds and music".

### Named pieces stack

Many decisions of core.game are **named pieces**: a class registered by name in a named contract's registry
(`[SlotImplementation("name")]` on a class that implements an interface with `[Slot("registry", Pieces = true)]`: the
registries `shipFerry`, `militaryMission`, `shipExpedition`, `carrierBehaviour`, `flagAdmission`, `nextHop`,
`packageChooser`, `returnDepot`, `sacrificeEffect`, `garrisonPolicy`, `placement`, `workBehaviour`, `productionCycle`,
`settlerOrders`, `victoryCondition`, `settlerClass`, `homelessSettler`, `seaLink`, `fight`, `attack`, `catapult`,
`soldierJobs`, `seaStreet`). Your class under a name core.game or another mod registers decides by its public
constructor how it stands to the one before it, as a rule does:

- a constructor that takes the contract **wraps** it: your class gets that object and builds on it. Mods stack in load
  order, so name the mod whose piece you build on among your dependencies (core.game for the base game's);
- a constructor without parameters **replaces** it (and every piece below it).

The simplest wrapper implements the contract and asks the piece below:

```csharp
[SlotImplementation(TransportNames.NextHop)]                       // src/Mods/AntiStall
public sealed class CountingRouter(INextHop below) : INextHop
{
    public MapPos NextHop(in NextHopContext hop)
    {
        if (hop.Purpose == NextHopPurpose.Route) hop.Transport.World.System<Routes>().Routed++;
        return below.NextHop(hop);
    }
}
```

core.game's overridable base classes (`ShipFerry`, `MilitaryMission`, `ShipExpedition`, `StreetCarrier`, `FlagAdmission`,
`NetNextHop`, `PackageChooser`, `ReturnDepotChooser`, `NamedSacrificeEffect` and `DestroyShipsEffect`, `GarrisonPolicy`,
`ProductionCycle`, `SettlerOrderService`, `VictoryCondition`, `HomelessSettler`, `SeaLink`) derive from
`StackedPiece<TSelf, TContract>`: derive from one, take the contract in your constructor and pass it to the base, and
override the steps you change. Every step you do not override runs the piece below; `base.Step(...)` in your override
goes one piece down; and the base game's code at the bottom calls each step on the uppermost piece, so the steps every mod
overrides all take part, as hooks where each calls the next:

```csharp
[SlotImplementation(TransportNames.ReturnDepot)]               // src/Mods/WarehouseBan
public sealed class RefusingDepots(IReturnDepot below) : ReturnDepotChooser(below)
{
    protected override bool Accepts(in ReturnDepotContext c, Building depot) =>
        !c.Transport.World.System<Bans>().Forbids(depot, c.Package.Good) && base.Accepts(c, depot);   // and the mods below
}
```

A match records each name's stack bottom first (`core.game:Core.Game.Transport.ReturnDepotChooser>warehouseban:…`), as
it records a rule's layers. A step a subclass of a base class adds (`DestroyShipsEffect.Sinks`) reaches the nearest piece
of that subclass (`TopmostOf<T>()`, `NextBelowOf<T>()`), so a plain wrapper above it does not cut it off.

**Switches and parameters, per match or per mod set.** As a rule's layer, a piece takes `Setting` (a bool setting that puts
it in its name's stack or leaves it out) and setting properties (`[StartupSetting("name")]`, `[MatchSetting("name")]`). A
startup setting decides once, when the mods load. A match setting decides for each match, with the value the match starts
with (the options' for a new match, the host's for every peer of a network match, the recorded one for a load or a
replay): the world makes the stacks of every name such a piece is under anew, with your piece in or out and its properties
set, and runs by them to its end (`World.Named`; a change in the options applies to the next match). A match with your
switch off has the piece below in your place, so something must be registered under the name before yours; with every such
piece off, the match checksums as one without them. The match records each stack with its values
(`core.game:Core.Game.Transport.NetNextHop>matchpiece:MatchPieceMod.TollRouter[tollCoins=4]`) in its saves and its command
log. Ask for a piece through `World.Named`, never through the catalog (`World.Catalog.Named` holds the stacks of the
options' current values, for the load's checks).

```csharp
[SlotImplementation(TransportNames.NextHop, Setting = "toll")]    // tests/TestMods/MatchPieceMod; s.Bool("toll", false, SettingScope.Match)
public sealed class TollRouter(INextHop below) : NetNextHop(below)
{
    [MatchSetting("tollCoins")] public int Coins { get; set; } = 1;     // s.Int("tollCoins", 2, 1, 9, SettingScope.Match)

    public override MapPos NextHop(in NextHopContext hop)
    {
        if (hop.Purpose == NextHopPurpose.Route) hop.Transport.World.System<Treasury>().Collected += Coins;   // the state is the system's
        return base.NextHop(hop);
    }
}
```

A piece keeps no state of a match: one object may serve several matches (every match of the mod set, when no match setting
decides it), and a match may make a new one at any load. What a piece changes lives on the entity it acts on, behind
operations, or in a system or component of your mod with `[Saved]` members, as `Treasury` above.

### Sacrifice effects

What a sacrifice does is its **effects**, each code registered by name. The original's effect table
(`SacrificeDef.Effects`, `sf_addEffect`) names its effects by type, and core.game registers every type under a name
(`sacrifice.soldierDamage`, `sacrifice.expandTerritory`, `sacrifice.functionDestroyShips`, ...: `SacrificeEffectNames.Of`);
a definition names more in `NamedEffects`, with the parameters the effect reads. The mod
`src/Mods/Alchemy` is a whole sacrifice in data and one class:

```xml
<Sacrifice key="alchemy.mineralBav" Name="mineralAlchemy" IconTexture="ui_buffs" IconRegion="92 224 40 40"
           Duration="3000" RegenerationDelay="18000">
  <Costs><Item Good="gemstonesBav" Amount="10"/><Item Good="goldBav" Amount="10"/> … </Costs>
  <NamedEffects><Effect use="alchemy.restoreDeposits"/></NamedEffects>
</Sacrifice>
<Update kind="tribe" key="bavarians"><OfferedSacrifices><Add>alchemy.mineralBav</Add></OfferedSacrifices></Update>
```

Its texts are the `Name` (`mineralAlchemy`) and `Name_desc` keys of the mod's text tables. Its icon in the sacrifice boxes
and the sacrifice bar is `IconTexture` (a texture as the layouts name one, or a file of `game/gfx/`
with its extension) at `IconRegion` (`x y width height`); without them the original's `iconconfig.xml <Sacrifices>` entry
of its name, else the icon of its first cost good.

```csharp
[SlotImplementation("alchemy.restoreDeposits")]
public sealed class RestoreDeposits : NamedSacrificeEffect
{
    public override void Fire(in SacrificeEffectContext c) => c.World.System<MapCapacity>().RestoreTerritoryOf(c.Owner);
}
```

An effect (`ISacrificeEffect`, derive from `NamedSacrificeEffect`) is asked at four moments, the places the original runs
its own:

- `Fire`: once, on the first tick the sacrifice's progress reaches the effect's `threshold` (a fraction of the duration,
  0 by default: its first tick), while `FiresOnce` (true by default); the original's one-shots (goods, heal, reveal, sink);
- `Modify`: whenever the modifier tables are rebuilt (the sacrifice's start and end, every other sacrifice's), for the
  table of the sacrifice's target, as long as it runs (`c.Own`: the table is the owner's). The table's values are
  **modifiers**, a kind (docs/remake/mods.md §14.6): the original's fifteen types and yours. Declare one with an id of 15
  or more and a combiner (`[SlotImplementation("humanWave.superiority")] class Superiority : RaisedPercentModifier
  { public override int Id => 15; }`: the stronger of two running ones, divided by an enemy's), set it from your effect
  (`class SuperiorityEffect() : ModifierEffect("humanWave.superiority")`, or `c.Table.Apply(modifier, c)` in your own
  `Modify`), and read it in your rule or system through its handle, found once:
  `var m = world.System<SacrificeSystem>().ModifierKinds.Named("humanWave.superiority")` and
  `World.SacrificeModifiers(player).Effective(m)` (1.0 while no sacrifice sets it);
- `Started` and `Ended`: when the sacrifice starts (its costs delivered) and when it ends (`c.Expired`: it ran out; else
  it was aborted or its building lost), after the tables were rebuilt; the original's territory toggle.

`c.Owner`, `c.Target`, `c.Building`, `c.Sacrifice` and the effect's values (`c.Arg1`, `c.Arg2`, `c.Threshold`, and
`c.Use` for your own parameters) come with the context. One object serves every match, so an effect keeps no state; what
it remembers lives in a system of your mod. An effect under a name another mod or the base game registers wraps it or
replaces it (see "Named pieces stack"): `SpareDockedShips(ISacrificeEffect below) : DestroyShipsEffect(below)` overrides
`Sinks(c, ship)` to spare docked ships and asks `base.Sinks` for those the mods below spare. A definition
that names an effect no loaded mod registers, or parameters it refuses (`CheckParameters`), stops the load. A mod's
sacrifice is offered at the temples of the tribes whose `OfferedSacrifices` name it (the original offers the map file's
list only), or in code with `sacrifice.OfferTo(World, player)`.

What core.game's effects do is the sacrifice system's, open for your effect to call (since 0.4): `GiveGoods(s, good, n)`
(S 0065ffc0: into the building's output stock, counted in the statistics), `HealOwnUnits(s)` (S 00660270), `RevealTargetBuildings(s)`
(S 00660190), `RevealHarbours(s, radius)` (S 00660100), `RevealMap(s)` (S 00660020), `RunScript(s)` (the map script's
`sacrifice_execute`) and `RecalcTerritoryForPlayer(player, enable)` (S 00538d10, the territory toggle's). A running
sacrifice ends through `RemoveSacrifice(s)` (S 006620a0, as its expiry ends it: the building's sacrifice spent, the cool-down
started, the tables rebuilt, every effect's `Ended`), found by `FindRunning(id)` or `ActiveOf(building)`.

Whether a temple may order, start, abort or research a sacrifice are four rules (since 0.4), each over the facts the
original's test reads, read before the rule is asked: `sacrifice.order` (`SacrificeOrderQuery`: `Ready`, `ResearchHere`,
`Researched`, `CoolingDown`, `HasEnemy`, `Locked`; S 00561240), `sacrifice.start` (`SacrificeStartQuery`: `Running`, `Spent`,
`Paid`, `CoolingDown`, `RunsOne`, `HasEnemy`, `Locked`; S 00560f20), `sacrifice.abort` (`SacrificeAbortQuery`: `Running`,
`Ordered`, `Abortable`, `Spent`, `Automatic`; S 00560ed0) and `sacrifice.research` (`SacrificeResearchQuery`:
`ResearchRunning`, `Researched`; S 005610c0). Each answers 0 for yes or the original's first reason (the codes in the
interface's doc comment); a layer refuses with a code of its own above 100 (the commands refuse it as `sacrifice-refused`)
or asks the base game's rule with a fact changed: `FreeSacrifices(ISacrificeStartRule below) : SacrificeStartLayer(below)`
with `base.CanStart(q with { Paid = true })` starts an order without its cost. Every caller asks through the sacrifice
system (`CheckCanOrder`, `CheckCanStart`, `AbortOrCancelBlockReason`, `ResearchState`): the commands, the automatic start
of an ordered olympic flame, the computer players, the map scripts and the interface's buttons.

Who a sacrifice may be aimed at is the rule `sacrifice.targets` (since 0.4; `ISacrificeTargetRule.MayTarget` over
`SacrificeTargetQuery`: `Entry`, `Def`, `Owner`, `Candidate`, `IsEnemy`). The base game's (`CoreGameSacrificeTargets`) is
the original's: a sacrifice aimed at enemies (`Target="Enemies"`) at any enemy of the owner, one aimed at the owner at the owner.
A definition may name a group of its own in `TargetGroup` (`<Sacrifice TargetGroup="allies" …>`), which only your layer
reads; `Target` still says whether the sacrifice is aimed at others (whose owner chooses a target and who is told). While a
mod layers the rule, the order and start checks' `HasEnemy` is "has a player the rule allows", an automatic temple waits for
an allowed target, the start command refuses another (`target-refused`) and the target chooser offers the players the rule
allows; `SacrificeSystem.MayTarget(owner, entry, candidate)` asks it. The computer players still choose their targets
among their enemies.

### Ships

A ship has a type (`ship.Type`, `ShipType`; docs/remake/mods.md §14.6): its speed per tribe, its cargo (`StockLimit`), its wait
at a harbour, its sinking and construction times and its expedition's building, which every rule reads where the original
read the one ship configuration. The base game's one type is that configuration (`navy.BaseType`, `navy.Config`, the
`config` entry `ship`); a type of your own is a `config` entry of the type `ShipTypeDef`, written from the base type's values
and the shipyards that build it:

```xml
<Defs>
  <Config key="fleet.cog" type="ShipTypeDef" parent="ship" StockLimit="20" SinkingTime="60">
    <Shipyards><Item>myShipyard</Item></Shipyards>
  </Config>
</Defs>
```

A shipyard its type names builds its ships (`navy.TypeBuiltBy(building type)`; any other the base type), and
`navy.CreateShip(player, cell, navy.TypeNamed("fleet.cog"))` makes one in code. A ship keeps its type through an owner's
change and a save (the navy's section names a mod's types only, so a base game's save does not change); the base game's
interface and computer players draw and use every ship as the base game's.

The ships' state machine is the named piece `navy.ferry` (`ShipFerry`, `[SlotImplementation]`): the original's `NNavy::Ship::Update`
with one virtual handler per state (`OnSearchShipRoute`, `OnWaitForPassengers`, `OnLoading`, `OnUnloading`,
`OnExpedition`, `OnMilitaryMission`), `NeedsRoute` (whether a ship without a route in a state leaves its service),
`UpdateCondition` (a still ship's condition: one point lost a tick without an anchorage and a route, one regained up to
100 otherwise, below 1 it sinks) and `FindDock` (which docking position of a harbour exit a ship reserves; the original
gives a second ship of the same player none). `ship.Damage(n, source)` and `ship.Repair(n, source)` change a ship's
condition from a mod, and `ShipConditionChanged` announces every change to whoever wants it. A state of your own is a `ModState` (below): enter one with `FerryContext.Enter`, handle it in an override
of `UpdateState` and pass every other state to the base. A handler of your own moves the ship with the navy's operations
(since 0.4): `ShipNavigation.StartMoveTo`, `MoveToHarbour`, `MoveToWaypoint`, `MarkTile`/`UnmarkTile` (the anchorage),
`SailToOppositeRouteEnd`, `Speed`; the route links `SeaRoutes.AddRouteShip`, `RemoveRouteShip`, `UnlinkExpeditionRoute` and
the harbour queries `HarbourLinks.FindDockingPositionForShip`, `NavySystem.HasRouteToEnemyHarbour`. The mod `src/Mods/Fleet` docks
ships off the routes and lets several ferries of a player serve one route (its startup setting `fleet.ferriesPerRoute`):

```csharp
[SlotImplementation] public sealed class FerriesPerRoute(IRouteCapacityRule below) : RouteCapacityLayer(below)
{
    [StartupSetting(FleetSettings.Ferries)] public int Ferries { get; set; } = 2;

    public override int Capacity(in RouteCapacityQuery q) => q.Ferry ? Math.Max(Ferries, base.Capacity(q)) : base.Capacity(q);
}

[SlotImplementation(NavyNames.Ferry)]
public sealed class FleetFerry(IShipFerry below) : ShipFerry(below)   // over the ferry before it
{
    public static readonly ModState Docked = new("fleet.docked");
    protected override bool NeedsRoute(in FerryContext c, int state) => state != Docked && base.NeedsRoute(c, state);
    protected override void UpdateState(in FerryContext c, int state) { if (state != Docked) base.UpdateState(c, state); }
}
```

Its command docks a ship with `ship.TakeOffRoute()`, `ship.MoveTo(ship.Movement.Cell)` (an anchorage keeps a ship's
condition without a route) and `new FerryContext(navy, ship).Enter(FleetFerry.Docked)`.

A ferry or mission of your own moves its passengers and its route with the ship's operations (see "Friendly forms"):
`ship.LinkPassenger(s)` makes a settler its passenger and `ship.Board(s)` takes it aboard; `ship.UnlinkPassenger(s)` and
`ship.Disembark(s)` put it ashore at the ship's harbour; `ship.LinkRoute(route)` and `ship.UnlinkRoute(route)` put the
ship on a route or take it off, its state unchanged; `ship.LeaveService()` ends what it was doing (passengers let go, an
expedition or mission ended) and sends it back to state 0. The navy's parts hold the same operations (`navy.Cargo`,
`navy.SeaRoutes`: `UpdateSeaStreet(route)` builds or removes a route's sea street as its ends' owners allow;
`navy.HarbourLinks`: `PlaceFlagAndRevealExitsForCellOwner(harbour)` hands a harbour to the owner of its land at once).
No event announces a passenger boarding or a route change; the settler's and the ship's state show them.

**Settlers without a home** are the named piece `settlers.noHome` (`HomelessSettler`, `[SlotImplementation]`). A settler going home
that finds none (`MoveToHome` cannot start: no building in front of it, no home within reach) asks `OnNoHome(c)`;
core.game's answers false and the settler strays a cell. Answer true and the settler stays where it is, in the move-home
step, and is asked again on each of its updates until a home turns up or your piece puts it in another state (a soldier
sent to a ship). After each stray walk `AfterStray(c)` decides whether it tries again: core.game's takes a soldier's
life point (the soldier tries while it has one) and gives any other settler 27 tries (`c.Movie.StrayRetries`). The
context gives the settler, its owner, cell, landmass and the harbours on its landmass nearest first
(`c.NearestHarbours()`):

```csharp
[SlotImplementation(SettlerNames.NoHome)]                         // tests/SimTestTypes/HomelessTestTypes.cs
public sealed class WaitingSoldiers(IHomelessSettler below) : HomelessSettler(below)
{
    public override bool OnNoHome(in NoHomeContext c) => c.Soldier is not null || base.OnNoHome(c);
}
```

Who a sea route serves is the named piece `navy.seaStreet` (`Core.Game.Navy.SeaStreet`, contract `ISeaStreet`, registry
`seaStreet`, `navy.SeaStreet`): `IsValidFor` (whether a route's sea street stays a player's: the original's a street, both
ends the player's, one of its ships on the route) and `CanServe` (whether a player may assign a ship at all: the original's
owns an end; how many is `navy.routeCapacity`). `navy.SeaRoutes.IsStreetValidForPlayer` and `CanPlayerAssignShip` ask it.

### Sea missions and expeditions

A ship in state 5 runs its **military mission**, the named piece `navy.militaryMission` (`MilitaryMission`,
`[SlotImplementation]`, `navy.Mission`): the original's `NNavy::Military::Update` with one handler per mission state
(`MissionStates`: `OnSailToOwnEnd`, `OnUnload`, `OnBoardAttackers`, `OnSailToDefender`, `OnLandAttackers`,
`OnBoardReturning`, `OnSailBack`, `OnLandReturning`) and the two route ends it sails to, `LoadingEnd` (where the attackers
board: the end the ship's player owns) and `LandingEnd` (where they land: the end the fight's defender owns). A handler
answers true when the mission is over: the ferry then sends the ship home. A ship in state 4 runs its **expedition**, the
named piece `navy.expedition` (`ShipExpedition`, `[SlotImplementation]`, `navy.Expedition`): `NNavy::Expedition::Update` with one
handler per state (`ExpeditionStates`), `ArrivalAt` (state 4: wait for orders, captured, or no room, `ExpeditionArrival`),
`ReturnsOnOwnRoute` (whether a state turns back when both route ends are the player's), `FoundColony(c, pos)` with
`PlaceColonyBuilding`, `BuildingType` and `FindBuildingPosition(navy, harbour, type, player)`. Without a ship,
`navy.Expeditions.FindBuildingPosition(harbour, type, player)` asks the same piece, so "is there room for a colony here"
answers as the expedition does.

**A state of your own is a `ModState`**, declared once by its name, your mod's id first:
`public static readonly ModState Pickup = new("mymod.pickup");`. Its number is a function of the name alone
(`ModStates.IdOf`, at or above `ModStates.First`, 0x100; the original's states are below), so it is the same in every load
order and every mod set, and two mods extending one piece never collide; the load refuses two mods that declare the same
name (and, should it ever happen, two names with one number). It converts to its number: compare it with a state, enter it
with `MissionContext.Enter` or `ExpeditionContext.Enter` (from a step, or from your command with `new MissionContext(navy,
ship)`), handle it in an override of `UpdateState` and pass every other state to the base. As it is no constant, a
`switch` tests it with `when` or you test with `if`. The state is the ship's own number and is saved with it (four bytes,
as the original's), so a ship in your state loads in it under any load order; what the state needs to remember (a wait's
start, a lent ship's street) is a component of the ship ("Components and panel sections").

```csharp
[SlotImplementation(NavyNames.MilitaryMission)]
public sealed class PickupMission(IMilitaryMission below) : MilitaryMission(below)
{
    public static readonly ModState Pickup = new("mymod.pickup");

    protected override bool UpdateState(in MissionContext c, int state)
    {
        if (state != Pickup) return base.UpdateState(c, state);
        if (c.Ship.BoardMissionSoldiers(true)) { c.Ship.SailToOppositeRouteEnd(); c.Enter(MissionStates.LandReturning); }
        return false;
    }
}
```

The operations the states use are open too: `ship.StartMission(route, fight)` (the route and fight links, which activate the
mission in state 0), `ship.FinishMission()`, `ship.BoardMissionSoldiers(returning)`, `ship.AllMissionSoldiersLeftFight()`,
`ship.SailToOppositeRouteEnd()`, `ship.SailTo(harbour)` and `soldier.BoardMission(ship)` (the soldier walks to the ship's
harbour and waits to board); `navy.LinkMilitaryRoute`, `LinkMilitaryFight`, `ActivateMilitary`, `EndHarbourOwnedBy`. The
expedition's are `navy.Expeditions`: `AssignNearestIdleShip`, `ChooseStartHarbour`, `GatherCargo`, `ReleaseUnitsAndOrders`,
`ReleaseAndDeactivate`, `Finish`, `ExpeditionBuilding(player)`, `ExpeditionMessage`, and the route commands
`AssignShipToRoute`, `AbortExpedition` and `FoundColony`.

A piece or a system of yours starts a mission from outside the mission's steps in the original's order: a homeless
soldier's piece (`settlers.noHome`, above) that sends it home by sea puts an idle ship on the route of a harbour on the
soldier's landmass (`navy.LinkMilitaryRoute(route, ship)`, which activates the mission in state 0), sends it there
(`ship.SailTo(landing)`, which makes that harbour the ship's), enters its own waiting state
(`new MissionContext(navy, ship).Enter(Pickup)`) and sends the soldier (`soldier.BoardMission(ship)`); its mission
boards whoever comes, sails home (`ship.SailToOppositeRouteEnd()`, `c.Enter(MissionStates.LandReturning)`) and lands them
there. A ship in state 0 takes an active mission up on its next still tick; `new FerryContext(navy, ship).Enter(...)` moves
a busy ship there first.

### Attacks across the water

Every question of an attack or a defence about the water goes to the named piece `military.seaLink` (`Core.Game.Navy.SeaLink`,
`[SlotImplementation]`, contract `ISeaLink`, `military.SeaLink`): the original's sea branches of the attack connector, one virtual
step each. The overland reach, the walks and the soldiers' choice stay the dispatch's (`military.AttackDispatch`):

- `NearestLanding` and `FindLanding`: the target owner's harbour on the target's landmass the player can land at (a route
  from it ends at a harbour of the player with a ship ready, `CountsAsReady` for one on a route), and that one within the
  target's territory range + 1; `LandingFailure` says why there is none (`SeaLink.Failures`: no ship, a busy ship, no
  landing), which the attack button names;
- `IsInReach`: whether the player can attack the target at all (its territory reaches the target's ring, or a landing);
- `FindSeaLink`: one building's way across (`SeaLinkPair`: its own harbour, the landing, the exit and route, and the
  distance the reach falls off over); `Reach` asks `military.attackReach` with it, `IsReachableBySea` decides whether the
  building's soldiers count when no short walk leads there;
- `GoesBySea` (the attackers of a building) and `DefendsBySea` (the defenders; never in the original): whether the dispatch
  sends them through the sea slot;
- `ShipFor` and `PrepareShip`: the ship that carries a building's soldiers, found, and taken for the fight being dispatched
  (`ship.StartMission(route, fight)` for an idle one); null sends nobody;
- `SeaDistanceToEnemy`: the harbours' term of a cell's distance to the enemy.

Each step gets a `SeaLinkContext`: `Dispatching` is the fight whose soldiers are being sent (the attack's while
`StartAttack` sends the attackers, the fight's while its defenders are sent) and null for every count outside a dispatch
(the attack button, its slider, the computer players' estimates); `MissionShipsReady` is the original's switch that counts a
ship already on a mission as ready (on only for the attackers' dispatch). A step asked outside a dispatch must not change
the world, since the button and the estimates ask the same steps; only `PrepareShip` takes a ship. A step that walks
(`AttackDispatch.CachedPathLength`) fills the path cache and may draw from the match's random numbers: call it where the
original does, or the match leaves the original's step.

`FindSeaLink` may return a pair of your own type (`SeaLinkPair` is a record to derive from) that carries what your
`PrepareShip` needs: the ship you chose and how to take it; override `ShipFor` to answer with that ship, since core.game's
`FindSeaLink` keeps a link only when `ShipFor` finds a ship that can carry the attack (and `CountsAsReady` counts a ship on
a mission only for the fight it carries, the original's bug S 005b48c0 fixed). A defence by sea overrides `DefendsBySea`, `FindSeaLink` (each
building its own best pair of harbours, a landing on the target's landmass and a home on its own) and `PrepareShip`, and,
since both ends of a defender's route are its own, a mission layer whose `LoadingEnd` and `LandingEnd` pick them by the
target's landmass; the dispatch asks each building once, so nobody is sent twice:

```csharp
[SlotImplementation(MilitaryNames.SeaLink)]                       // abridged from tests/SimTestTypes/SeaLinkTestTypes.cs
public sealed class DefendersBySea(ISeaLink below) : SeaLink(below)
{
    public override bool DefendsBySea(in SeaLinkContext c, Building b, Building target) =>
        b.Owner == target.Owner && Continent(c, b.Cell) != Continent(c, target.Cell) || base.DefendsBySea(c, b, target);

    public override SeaLinkPair? FindSeaLink(in SeaLinkContext c, Building b, Building target) =>
        b.Owner == target.Owner ? BestDefencePair(c, b, target) : base.FindSeaLink(c, b, target);   // a DefencePair with its ship

    public override Ship? PrepareShip(in SeaLinkContext c, Building b, Building target, SeaLinkPair? link)
    {
        if (link is not DefencePair p || c.Dispatching is not { } fight) return base.PrepareShip(c, b, target, link);
        if (p.Kind == DefenceShip.StreetShip) { p.Ship.TakeOffRoute(); p.Ship.LeaveService(); }   // borrowed from its street
        if (p.Kind != DefenceShip.OnRoute) p.Ship.StartMission(p.Route, fight);
        p.Ship.SailTo(p.Home);                          // where its soldiers board
        return p.Ship;
    }
}
```

`AttackDispatch.DispatchDefenders(target, fraction, overland, bySea)` counts or sends a defence with both slots
(`SeaContext(persistent)` is the context it asks with), and `Reach`, `OverlandReach` and `CachedPathLength` are the
dispatch's own measures. The navy's finders take the readiness as a predicate
(`navy.FindNearestWithPlayerShipRoute(cell, player, owner, ship => …, ref status)`, `EvaluateRouteToPlayer`).

### Garrisons and combat

How a military building keeps its garrison is a **garrison policy** (`Core.Game.Military.IGarrisonPolicy`), registered by
name with `[SlotImplementation("…")]` and named by the building type: `<Military><Garrison use="mymod.slots"/></Military>`
(empty: `garrison.original`). Derive from `GarrisonPolicy`, the original's (each member names the original's address),
and override what changes: `Capacity`, `WantedSize`, `NextOrder` (what the allocation orders), `Surplus` (whom it
dismisses), `Accepts` (which soldier a supplier sends: the original sends the highest level in stock), `Fits` and
`Replacement` (the exchange of a misfit, `GarrisonOrder.Exact` for exactly that soldier), `Promotion`, `CanEnter` and
`Captured`/`TakeIn` (the conquest), `Threat` (the computer players' estimate). The military keeps the mechanics around
them (the orders, the exchanges, the links, the cooldowns). A policy keeps no state: what it remembers of a building is a
component on it (`b.Component<T>(name)`), set by the `ComponentAction` command. `Garrisons.PolicyOf(b)` gives a building's
policy and its context; `Garrisons.CapacityOf(b)` and `WantedGarrison(b)` ask it. The links a mod's exchange of its own
sets are open on `Garrisons` (since 0.4): `LinkPair`/`UnlinkPair` (the old and the new soldier, S 0053d270, S 0053d290),
`LinkToOrderSlot`/`UnlinkFromOrderSlot`, `CreateSoldierOrder`, `ClearSlot`, `UnlinkOrderAndPairing` and
`StoredSoldiers(b)`. A policy under a name another mod
registers (`garrison.original` for every building that names none) wraps it when its constructor takes `IGarrisonPolicy`
(see "Named pieces stack"). The mod `src/Mods/GarrisonSlots` keeps slots by soldier level.

A building shoots with `b.ShootAt(settler, damage, type)` (`MilitarySystem.ShootAt`): a projectile with the bow's flight
time from the building; it lands as every projectile does, a soldier takes the damage (`StrikeRules.TakeDamage`, its
armour and the kill credit), any other settler, which has no life points, dies (`StrikeRules.HitSettler`, `Settler.Kill`).
`StrikeRules.HitDamageOf(good, player)` is what a soldier of that good would deal with the player's bonus.

How a soldier fights is its good's data: `<Soldier Reach="Ranged"/>` shoots from afar over its `BowRange`, `Reach="Melee"`
strikes at its opponent's side; without it the soldier fights as its kind does (the bow from afar, the sword at close
quarters). Every rule of a soldier's own fighting asks it (`soldier.IsRanged`: a strike's duration and hit chance, the
sword group's superiority, the gathering cell, the first contact that opens fire, the melee approach), so a javelin thrower
of the sword's kind (`Kind="0" Reach="Ranged"`) serves in the sword garrisons and levels and shoots. The mod
`src/Mods/Archery` is a watchtower upgrade that shoots at enemy carriers.

The soldier kinds are a kind (docs/remake/mods.md §14.6), `military.soldierKind` (`SoldierKindBase`,
`[SlotImplementation]`): the base game's sword (`military.soldier.sword`, number 0) and bow (`military.soldier.bow`, 1)
are the original's. A soldier good names its kind by number (`<Soldier Kind="2"/>`, `gp_setSoldierType`), the military
table holds the kind's soldiers per tribe and level at that number (`MilitaryConfigDef.SoldierKinds`, `SetSoldier`), and a
building wants one kind (`b.SoldierKind`, `b.ChangeSoldierKind(kind)`). A kind of your own takes the next number (2; the
numbers of a mod set have no gap) and chooses the base game's fight rules by its flags: `Ranged` (its groups as the bow's,
else as the sword's: fought first, holding their cell), `GroupCap` (the most on one enemy; the sword's 6), and
`DepotSpawnsPerRound`; it may bring its own group strike (`StrikeMultiplier`, S 005735b0) and gathering place
(`GatheringSlot`, S 00576b80). Its soldiers then garrison a building of its kind, are counted and sent by the attack
(`military.AttackDispatch.CountAttackersByKind(player, target, scale, check, persistent, counts)` counts every kind; the
attack slider's pair shows the base game's two) and fight in the fight's groups; a match saves its counts. The base game's
interface, barracks and computer players know the base game's two kinds, so a kind of your own brings its own training
(`military.Garrisons.SpawnSoldier(b, kind, level)`, or a production of your own) and its own way to choose it:

```csharp
[SlotImplementation("pikes.pikemen")]
public sealed class Pikemen : SoldierKindBase
{
    public override int Id => 2;            // after the sword and the bow
    public override int GroupCap => 3;      // at most three on one enemy
    public override float StrikeMultiplier(in GroupStrikeQuery q) => base.StrikeMultiplier(q) * 1.5f;
}
// the data stage: goods with <Soldier Kind="2"/>, their table in the military config (SoldierKinds.Add, SetSoldier)
```

A fight's end is the event `FightEnded(Fight, Attacker, Defender, Target, TargetCell, Outcome)`, sent right before the
fight's `EntityRemoved`, for every fight: `Won` (the target is the attacker's: after a capture the attacker's building
that replaced it), `Lost` (the target stands and the attackers fell or left), `Cancelled` (the fight was called off: a
retreat, peace time) or `NoTarget` (the target was gone, a destroyed one or a castle the attackers took down). A running
fight's outcome so far is `military.FightController.OutcomeOf(fight)`, and the fight itself (`Fight`: its sides and
soldiers, its groups, its ships, its phase and target) can be read.

The decisions of a fight once its soldiers are bound are the named piece `military.fight` (`Core.Game.Military.FightTactics`,
`[SlotImplementation]`, contract `IFightTactics`, registry `fight`, `military.Tactics`), one step each: `TargetKind` (the
enemy's kind a side fights: the swords, else the bows), `Score` (how a soldier rates an enemy as its target, lower is better:
life, distance, inside a building), `GroupPlan` (the group sizes for so many soldiers against so many targets,
`FightGroupSizePlan`), the cells (`GatheringCell`, `GroupCell`, `FightCell` and the fine `FightSlot` beside it),
`ShouldLeave` (whether a soldier walks home) and `Conquer` (what an attacker at the target's flag does with it: the castle
falls, any other building changes owner). The links, the side lists and the groups stay the military's
(`military.FightController`: `LinkToFight(soldier, fight)` binds a soldier, `Retreat(soldier)` sends one home,
`RequestCancel(fight)` the whole attack). A step is asked in the assignment pass's inner loops: keep it free of allocations.

```csharp
[SlotImplementation(MilitaryNames.Fight)]
public sealed class WoundedFirst(IFightTactics below) : FightTactics(below)
{
    public override int Score(in FightContext c, Soldier candidate, MapPos from) =>
        base.Score(c, candidate, from) - (candidate.HitPoints < candidate.MaxHealth / 2 ? 1000 : 0);
}
```

Who goes to an attack and whether one can start is the named piece `military.attack` (`Core.Game.Military.AttackPolicy`,
contract `IAttackPolicy`, registry `attack`, `military.Attack`): `TargetState` (whether a building can be attacked at all:
`AttackDispatch.AttackTargetStates`), `Availability` (the attack menu's code; 0 lets the attack start, and the base game's asks
your `TargetState`), `ProvidesAttackers` (whether a building sends soldiers) and `PickAttacker` (the next soldier of a level a
building sends, to an attack or a defence; the dispatch asks the levels from the highest down). The reach stays the rule
`military.attackReach` and the water's questions the piece `military.seaLink`; `military.AttackDispatch.AvailableAttackers`,
`CountAttackersByKind` and `Availability` ask your piece, so the menu, the computer players and the attack itself see it.

What a catapult shoots at and what its stone does is the named piece `military.catapult` (`Core.Game.Military.CatapultPolicy`,
contract `ICatapultPolicy`, registry `catapult`, `military.Catapult`): `IsValidTarget` (an enemy's finished, explored, active
military building), `Candidates` (the targets around the catapult in the original's order, asking your `IsValidTarget`),
`Select` (the one it takes: the original's turns through the candidates with each shot) and `OnHit` (the stone lands: the
messages, the damage after the armour). Every hit of the base game's emits `BuildingHit(Building, Owner, Catapult, Attacker,
Damage, Destroyed)` before the damage is applied; an `OnHit` of yours that does not ask the one below emits it itself. The aim,
the rotation and the shot stay the catapults' (`military.Catapults`).

What a soldier does each tick in its state is the named piece `military.soldierJobs` (`Core.Game.Military.SoldierStateMachine`,
contract `ISoldierStateMachine`, registry `soldierJobs`): one protected handler per state of the original's switch
(`OnInBuilding`, `OnDecide`, `OnFighting`, …, each calling the base game's code in `military.SoldierJobs`). States of your own
are `ModState`s: declare their handlers in `Declare` (the base's first), enter one with `c.Enter(state)` from a handler you
override, and leave it for a base state; the soldier's state saves it. The match builds the table of every state's handler
once (`military.SoldierJobs.StateTable`), so a soldier's tick is one lookup and one call; without a mod's piece the base
game's switch runs directly.

```csharp
[SlotImplementation(MilitaryNames.SoldierJobs)]
public sealed class Sentries(ISoldierStateMachine below) : SoldierStateMachine(below)
{
    static readonly ModState OnWatch = new("sentries.onWatch");

    public override void Declare(SoldierStateTable table)
    {
        base.Declare(table);
        table.Set(OnWatch, Watch);
    }

    protected override void OnInBuilding(in SoldierContext c)
    {
        if (!c.Soldier.FightState.IsInFight && IsNight(c)) c.Enter(OnWatch);   // your own test
        else base.OnInBuilding(c);
    }

    void Watch(in SoldierContext c)
    {
        if (c.Soldier.FightState.IsInFight || !IsNight(c)) c.Enter(MilitarySystem.States.InBuilding);
    }
}
```

### Barracks

Every building has a soldier training (`b.Training`, `Core.Game.Military.Barracks.SoldierTraining`); a `casern` type's
worker runs it. Its two slots train the tribe's level-0 sword and bow from their goods' costs (a weapon and a drink), and
its promotion raises a soldier in the output stock by one level for a coin.

- **Switch the parts** with `b.SetTrainingSlot(slot, on)` (0 the sword, 1 the bow) and `b.SetTrainingUpgrade(on)`, as the
  barracks panel's buttons do: the requests and the stocks follow, and `TrainingChanged` and `BuildingStockChanged`
  announce it.
- **Train another good** with `b.Training.SetSlotGood(slot, good)`: the slot trains that soldier good from its costs, is
  switched on, orders the new costs and stops ordering the old ones no part needs. The original gives a slot its good only
  when the building is placed; `TrainingChanged` announces the change.
- **React** with `On<SoldierTrained>` (a slot put a soldier into the output stock, S 00569d10) and `On<SoldierPromoted>`
  (the promotion made one; `From` is the soldier that rose, none for a level-0 soldier made from a weapon and a drink,
  S 00569970). Both are sent for every soldier, whether anyone listens or not.
- **Change the promotion** with two rules. `military.soldierUpgrade` gives the lowest level a try may make;
  `military.promotionOrder` gives the order in which the try looks at the levels `FirstLevel .. TopLevel` of its kind,
  and the first level the output stock can pay for is made (the original looks from the lowest up, so the lowest
  soldier that can rise rises). The order rule changes only the order: levels outside the range and repeats are passed
  over, and the levels the answer leaves out are tried after it, ascending (`SoldierUpgrade.LevelsTried`). So the
  promotion's start and finish always agree on whether there is a soldier to raise. To keep a level out, raise the first
  level.

The mod `src/Mods/HighestFirst` raises the highest soldier that can rise first, chosen per match:

```csharp
[SlotImplementation(Setting = "highestFirst")]                        // s.Bool("highestFirst", true, SettingScope.Match, "…")
public sealed class HighestFirst(IPromotionOrderRule below) : PromotionOrderLayer(below)
{
    public override IReadOnlyList<int> Levels(in PromotionOrderQuery query)
    {
        var levels = base.Levels(query).ToArray();      // the order of the rules below
        Array.Reverse(levels);
        return levels;
    }
}
```

### Players and the match (since 0.4)

The player table (`Core.Game.PlayerTable`, the system `core.game.players`) holds eight slots and the neutral player. Who is
whose enemy is the rule `players.hostility` (`IHostilityRule`, core.game's `CoreGameHostility`): `IsEnemy` answers
`Player.IsEnemyOf` (the victory rules, attack and catapult targets, sea attacks, sacrifice targets, the computer players),
`SharesSight` answers `Player.SharesSightWith` (the shared exploration of `MapSystem.ExploreArea`, the spotting of
`RevealAllies` and `ChangeTeam`). The original has one formula for both, `Player::IsEnemyOf` S 005be280: another team, or no
team, and the base game keeps it.

Beside the teams the table keeps a **relation** per pair of slots (`PlayerRelation`: `ByTeam`, the original's and every
pair's at the start; `Hostile`, `Allied`, `Truce`; or one of your own by name, `PlayerRelation.Named("mymod.vassal")`), set
for both players with `players.SetRelation(a, b, relation)` and read with `RelationOf(a, b)`, `IsEnemy(a, b)`,
`SharesSight(a, b)`. A relation is saved with the players (their record tails) and hashed, only while one is set; a change
is the event `PlayerRelationChanged`, a team change `PlayerTeamChanged`. Setting a relation changes who is an enemy at once;
what the players have seen stays, the sight is shared from their next exploration on, and `RevealAllies()` marks the
players that share it now as spotted. The interface reads the answer per slot from the players' rows
(`PlayerRow.Enemies`, `IsEnemyOf`).

A relation of your own means what your layer of the rule says; the base game reads it as `ByTeam`:

```csharp
[SlotImplementation]
public sealed class Vassals(IHostilityRule below) : HostilityLayer(below)
{
    public static PlayerRelation Vassal => PlayerRelation.Named("mymod.vassal");

    public override bool IsEnemy(in HostilityQuery q) => q.Relation != Vassal && base.IsEnemy(q);
    public override bool SharesSight(in HostilityQuery q) => q.Relation != Vassal && base.SharesSight(q);
}
```

The table asks the rule only while a mod layers it or a relation is set; a match of the base game computes the formula and
records nothing new. The base game's `SharesSight` answers from its own `IsEnemy`: a layer that changes who is an enemy and
wants the sight to follow overrides both.

**A player's start.** What the start resources of the set-up mean beyond the level is the rule `players.startLevel`
(`IStartLevelRule`, core.game's `CoreGameStartLevel`): `GetsStartBonus` (the tribe's bonus list in the start stock,
`Player::IsStateDefault` S 005be350: a computer at level 3, anyone else at 0 or 1) and `MinesNeedFood`
(`Player::IsStateNotDefault` S 005be330), asked by `Player.GetsStartBonus` and `Player.MinesNeedFood` with the slot, its kind
as every machine sees it and its level (`StartLevelQuery`). The village's mines still decide their food from the owner's kind
and level, not from `MinesNeedFood` (docs/known-bugs.md). Where and with what each player of a new game starts is the rule
`match.playerStart` (`IPlayerStartRule.Plan`, core.game's `CoreGamePlayerStart`): the query carries the slot, kind, tribe,
level and the original's plan (`StartPlan`: the position, the start building type, the map's goods for the tribe, the bonus
list; `Game_CreatePlayersFromDescriptor` S 005abb60 step 7, `Depot::AddInitialStock` S 0055b020); the answer is where the
computer player starts and what the start building's depot holds. A plan outside the map, or a start building that is no
building type, is refused. Each start is the event `PlayerStarted`.

**Running short.** What a player is warned of running short of is the rule `players.lowStock` (`ILowStockRule`, core.game's
`CoreGameLowStock`; `Player::Update` S 005bf8a0 phase 10): `Goods` lists the goods with their thresholds (`!low resources`
for each whose building and mobile stocks together hold fewer; the original's: the costs of the tribe's construction good from
20 down by 10, then the worker tool at 5, `PlayerTable.LowResourceThresholds`) and `Soldiers` the stocked soldiers below
which `!low soldiers` is posted (the original's 5). The table asks it once per player and tribe and keeps the answer
(`players.LowStockOf(player)`); the warnings' timing stays the original's.

**Handing a realm over.** `players.TransferAssets(from, to)` gives everything of one active player to another, as the map
scripts' `logic.pl_changePlayer` does (`NLogic::System::TransferPlayerAssets` S 00529040): the buildings change hands, the
settlers of `from` are removed, its flags and land streets are laid again for `to` (each street with a new carrier,
`StreetNetSystem.SpawnCarrier`, `NNet::Street::SpawnCarrier` S 00668be0), its ships change hands; then the event
`PlayerAssetsTransferred`.

**Cinematics.** While a campaign map's cinematic screen is open, the systems with the capability `ICinematicPause`
(`Core.Game.MapScript`, `[Capability]`) stand still: `GameCinematic.Begin(world)` and `End(world)` call each one's
`BeginCinematic` and `EndCinematic` in tick order (`nGame::System::BeginCinematic` S 00782b60, `EndCinematic` S 00782bb0:
core.game's computer players, sacrifices and chests). A system of yours that should wait too implements it:

```csharp
[SimSystem("mymod.raids", After = "core.game.military")]
public sealed class Raids : SimSystem, ICinematicPause
{
    [Saved] public bool Paused;

    public void BeginCinematic() => Paused = true;
    public void EndCinematic() => Paused = false;
    public override void Update() { if (!Paused) { /* … */ } }
}
```

```csharp
[SlotImplementation]
public sealed class ExtraPlanks(IPlayerStartRule below) : PlayerStartLayer(below)
{
    public override StartPlan Plan(in PlayerStartQuery q)
    {
        var plan = base.Plan(q);
        return q.Kind == SlotKind.Computer ? plan : plan with { InitialGoods = [.. plan.InitialGoods, (PlankId, 10)] };
    }
}
```

### Victory conditions

How a match is won is a **victory condition** (`Core.Game.Victory.IVictoryCondition`), registered by name with
`[SlotImplementation("…")]`; the rule `victory.condition` (`IVictoryConditionRule`) names the one a match runs from its win
condition number (`OriginalVictoryCondition`: 1 `victory.destroyAllEnemies`, 2 `victory.conquer`, 3 `victory.coin`,
5 `victory.scenario`, every other number `victory.endless`). The victory system keeps the original's order around the
condition's steps (S 00535d70): at tick 0 `Begin` (the victory quest), the eliminations (`IsEliminated`: a slot
without a headquarters),
every playing slot's `UpdateProgress`, the first playing slot that `IsReached` declared the winner (`DeclareWinner`, which
a condition may call itself, as the scenario does), the progress events (`ShowsProgress`, `Progress`), then the local
player's quest (`UpdateLocalQuest`). Derive from `VictoryCondition` (the steps every mode shares) or one of core.game's
(`DestroyAllEnemiesVictory`, `ConquerVictory`, `CoinVictory`, `ScenarioVictory`, `EndlessVictory`); a condition under
one of their names that takes `IVictoryCondition` in its constructor wraps it (see "Named pieces stack"). A condition
keeps no state: what it counts goes into a system of your mod with `[Saved]` members. `UpdateLocalQuest` runs for the
machine's own player, so in a network match each peer writes a different player's outcome: a condition whose
`UpdateLocalQuest` writes anything says what in `LocalOutcome` (`LocalOutcomeWrites`: quest 0, the quests' visibility, the
conditions), and the state hash leaves those values out, as the original's checksum does. `VictoryContext` gives the world,
the player table, the victory state and the quest slots (`QuestSlots.SetQuest`, `SetText`, `Set`):

```csharp
[SlotImplementation(Setting = "holdTheHill")]                         // src/Mods/Hill
public sealed class HillMatches(IVictoryConditionRule below) : VictoryConditionLayer(below)
{
    public override string Condition(in VictoryConditionQuery q) => q.Mode == WinConditions.Scenario ? base.Condition(q) : "hill.hold";
}

[SlotImplementation("hill.hold")]
public sealed class HoldTheHill : VictoryCondition
{
    [StartupSetting("hillTicks")] public int Ticks { get; set; } = 3000;
    public override void UpdateProgress(in VictoryContext c, int player)
    {
        var held = c.World.Components.Ensure<Held>(ComponentHolder.Player(player), "hill.held")!;   // the player's component
        held.Ticks = HoldsTheHill(c, player) ? held.Ticks + 1 : 0;
    }
    public override bool IsReached(in VictoryContext c, int player) => Held.Of(c.World, player) >= Ticks;
    public override (int Current, int Goal) Progress(in VictoryContext c, int player) => (Held.Of(c.World, player), Ticks);
    public override bool ShowsProgress(in VictoryContext c) => true;
}
```

`VictorySystem.Condition` and `ConditionName` say which condition a match runs. The victory system is marked whole (since
0.4): its state is `Conditions` (`VictoryConditions`: per slot `Won`, `State` with the codes `Playing`, `Eliminated`, `Lost`,
`QuestFailed`, and `StateTime`; `Entries`, one `VictoryEntry` per slot with the progress values core.game's conditions
write), its operations `CheckPlayerEliminated(player)` (the condition's `IsEliminated` asked now, S 00535b90, with
`PlayerDefeated`: for a slot a mod's system took the last castle of), `DeclareWinner(player)` (S 00535990, `MatchDecided`) and
`DeclareLoser(player)` (`PlayerDefeated`), its reads `FindHeadquarters(player)` (S 005579a0), `IsVictoryReached(player)` and
`ProgressOf(player)`.

A condition the base game does not have is **offered in the free game's lobby** after the original's four, under the
title its attribute gives (`[SlotImplementation("hill.hold"), VictoryConditionTitle("!HOLD_THE_HILL")]`, a text key or a text; the name
when none). Choosing it names it in the set-up (`MatchSetup.Victory`, the intent `core.game.match?victory=hill.hold`,
headless `world --victory=hill.hold`), and core.game's rule runs the named condition (`VictoryConditionQuery.Chosen`)
unless a map script makes the match a scenario; no rule of your own is needed. A rule like `HillMatches` above is for a
condition that should run whatever the lobby chose.

### Computer players

The computer players' decisions a mod changes are game rules of `Core.Game.AI` (see "Game rules"): `ai.goodPriority`
(`IAiGoodPriorityRule`, how much a good is worth building: the good's `gp_setAiPriority` weight for the tribe, a good with 0
is never built), `ai.producer` (`IAiProducerRule`, which building type builds a good: the first of the tribe that produces
it), `ai.attack` (`IAiAttackRule`: `TooWeak`, then after the mode's draw `Attacks`, with the strength ratio, the mode
factor and both players' strengths), `ai.strength` (`IAiStrengthRule`: one soldier's worth and the ratio of two tallied
sides), `ai.siteScore` (`Core.Game.AI.Construction.IAiSiteScoreRule`, since 0.4: how good a site is for a building type,
the score the place search ranks its candidates by and the demolition tests; the query carries the original's score,
`ComputerPlayerSystem.ScoreSite`) and `ai.streetKind` (`Core.Game.AI.Streets.IAiStreetKindRule`, since 0.4: the kind of
street a computer player lays, the plan's land or water street in the base game; a mod's `net.streetKind` laid by the
computer players) and `ai.buildingRole` (`Core.Game.AI.Economy.IAiBuildingRoleRule`, since 0.4: whether a building type
has a role of the computer players' economy by name, `AiRoleNames`: `mine`, `shipyard`, `plainDepot`, `hunter`,
`gatherer`, `fisher`, `planter`, `sacrifice`; the base game answers the original's tests, so a mod's building of its own
placement class is the computer players' mine where its layer says so) and `ai.profile` (`Core.Game.AI.IAiProfileRule`, since
0.4: which AI profile a computer slot of a new match plays, by its key; the query carries the slot, its level, the tribe, the
map type and the level's profile, which the base game plays; a per-slot choice is a slot setting of the layer, the set-up's
value for each slot; a key no profile has plays the level's, with a warning). Four pure rules carry the original's formulas
(since 0.4, each asked only while a mod layers it, the base class's `Original` the formula the base game runs):
`ai.constructionScore` (`Core.Game.AI.Needs.IAiConstructionScoreRule`: how much a computer player wants another producer of
a good, S 00593190), `ai.militaryRanking` (`Core.Game.AI.Expansion.IAiMilitaryRankingRule`: which building types are its
military buildings and in which order, S 005a8310), `ai.siteRank` (`IAiSiteRankRule`: the rank of military building it
wants at a site, from the facts the original weighs, S 005a8040; `CoreGameAiSiteRank`'s limits are properties a derived
class changes) and `ai.soldierKind` (`Core.Game.AI.Military.IAiSoldierKindRule`: the soldier kind a military building should
hold, the draw passed in, S 0059f370). Three of the computer players' decisions are pieces by name (since 0.4; derive from the base class
and register it under the base name, or wrap the one below): the build order (`Core.Game.AI.Needs.IAiBuildOrder`,
`AiBuildOrder` under `ai.buildOrder`: when a stage goes on, its needs, the growth's period and quota, S 0058d370), the attack
targeting (`Core.Game.AI.Military.IAiAttackTargeting`, `AiAttackTargeting` under `ai.attackTargeting`: the target players, an
area's worth, its radius, the candidates' key, S 005a8750 and S 005a0dd0) and the sacrifice policy
(`Core.Game.AI.Sacrifices.IAiSacrificePolicy`, `AiSacrificePolicy` under `ai.sacrificePolicy`: whether a sacrifice is usable,
its category's condition and the players it may be aimed at, the draw staying the game's, S 0059ce50, S 0059cb10, S 0059d120).
A sacrifice effect names the good it gives (`ISacrificeEffect.GivenGood`), which the computer players score it by.
A good's roles go by name as well
(`AiGoodRolesDef.Has`: the original's `timber`, `stone`, `fish`, `ship` by their flags, a mod's own in `Names`), and the
tribe finders take both names (`EconomyTribe.FindBuildingWithRole`, `FindProducerOfResource`, `FindPlanterOf`,
`FirstGoodWithRole`) over the registry view `AiData` (`AiPlayer.Data`). A computer player builds a mod's building when its tribe lists the type and the good, the good has a priority and
the player wants it: `World.ComputerPlayer(i)` (null without a computer player in the slot) and `ai.Want(good)`, a need as
the build order makes one; its producer's inputs become needs in turn. `ai.Deactivate()` stops a computer player, as the map
scripts' `logic.ai_disable`. The mod `src/Mods/Hill` makes the computer players build its banner weaver.

Where a computer player expands is the oldest request of its **expansion producers** (`ai.expansionProducer`,
`Core.Game.AI.Expansion.IExpansionProducer`, a kind: docs/remake/mods.md §14.6): core.game's four are the original's sources
1 resources, 2 cells, 3 need arrangement, 4 the attack's fallback (`ExpansionProducerNames`). A producer of your own takes an
id of 5 or more, is asked after them every 29 ticks (`TargetOf(player)`: its request for the player, kind 0 none, 1 towards,
2 at, 3 anywhere, with its position and time; strictly older wins) and is told the result of its request
(`Finish(player, succeeded)`, where it drops the request); it keeps its requests per player where it likes (a component, a
mod state). The match's producers are `ComputerPlayerSystem.ExpansionProducers`.

What a computer player builds next is the best request of its **order owners** (`aiOrderOwner`,
`Core.Game.AI.Construction.IAiOrderOwner`, since 0.4, a kind): every 50 ticks without an active order its construction
system polls them in their order, scores each valid request `(now − timestamp) · priority` and builds the strictly best one.
core.game's nine are the original's modules in its order, `ai.order.forester` 4, `.ships` 7, `.hunter` 8, `.needs` 2,
`.depots` 1, `.clearing` 6, `.militaryBuildings` 3, `.catapults` 5, `.casern` 9 (`AiOrderOwnerNames`), each polled by every
computer player; a class under one of the names wraps it (derive from `AiOrderOwner`, its constructor takes
`IAiOrderOwner`, and call `base.RequestOf`). An owner of your own takes an id above 9, gives the player's request
(`RequestOf(player)`: a `ConstructionOrder` by cell or by position and radius, `IsValid` false for none), is told where its
building stands (`Placed`) or why the order ended (`Finished(player, couldNotAfford)`), and keeps its request per player in
saved state of its own (a component, a `[Saved]` member). It is polled after the nine by the computer players whose profile
lists it (`<AiProfile key="ai_strong"><OrderOwners><frontier.towers/></OrderOwners></AiProfile>`, `AiProfileDef.OrderOwners`);
a save keeps the active owner by its id. `ConstructionSystem.Owners` is a player's list, `ComputerPlayerSystem.BaseOrderOwners`
the match's nine.

What a computer player does each AI tick is a list of **tasks** (`Core.Game.AI.IAiTask`), the original's steps as
core.game registers them, in this order: `ai.arrangement`, `ai.selection`, `ai.cells` (a player without cells stops here),
`ai.expansion`, `ai.military`, `ai.construction`, `ai.destruction`, `ai.needCreation`, `ai.economy`, `ai.conquered`,
`ai.sacrifices` (`AiTaskNames`). Five of them run several of the original's functions, each as a **step** of its own
(`AiTaskNames.StepsOf`), in the original's order and with its period from the profile (`AiProfileDef.Periods`):
`ai.cells` runs `ai.cells.fullMarks`, `.expansion`, `.depotCreation`, `.validator`, `.clearing`; `ai.expansion` runs
`ai.expansion.resourceTarget`, `.requests`; `ai.military` runs `ai.military.creation`, `.allocation`, `.attack`, `.soldiers`,
`.catapults`, `.catapultProduction`, `.weapons`, `.coins`, `.upgrade`, `.casern`, `.attackWatches`, `.limiter`;
`ai.construction` runs `ai.construction.streets`, `.streetOptimizer`, `.routeOptimizer`, `.forester`, `.ships`,
`.sacrificeSite`, `.orders`; `ai.economy` runs `ai.economy.lockSmith`, `.foodArrangement`, `.goodsArrangement`,
`.productionControl`. A class with `[SlotImplementation("name")]` under a task or a step wraps it (its constructor takes
`IAiTask`; derive from `AiTask` and call `base.Run`) or replaces it: a mod leaves out the free tool by replacing
`ai.economy.lockSmith` alone, and the other economy steps go on. A task that replaces a whole bundled task runs its steps
only when it calls `c.Player.RunSteps(task, c)`. A task of your own runs for the computer players whose **profile** names
it, right after the base task or step its attribute names (`AiTaskAfter(AiTaskNames.Military)`, or
`AiTaskAfter(AiTaskNames.MilitaryAttack)` to run inside the military right after its attack; after the last base task
without one), with the element's attributes as that profile's preferences, so each AI personality decides in data what it
does and how eagerly:

```xml
<Update kind="aiProfile" key="…">
  <Tasks><Add use="towers.upgrade" every="31"/></Tasks>
</Update>
```

```csharp
[SlotImplementation("towers.upgrade"), AiTaskAfter(AiTaskNames.Military)]
public sealed class UpgradeTowers : AiTask
{
    public override IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
        use.Int("every", 31) < 1 ? new[] { "every must be 1 or more" } : Array.Empty<string>();

    public override void Run(in AiTaskContext c)
    {
        if (!c.Every(c.Use.Int("every", 31))) return;               // the player's own count, as the original's steps
        foreach (var b in c.Player.Village.TerritoryBuildings)
            if (c.Player.TryUpgrade(b)) return;                       // the original's test: own, upgradable, cost in stock
    }
}
```

A task runs inside the tick like the base ones: it reads and changes the world through its systems and draws only the
world's random generator, so every machine of a match runs it the same. One object serves every player and match; what it
remembers goes into a system of your mod with `[Saved]` members. The load checks each profile's tasks (a name some mod
registers, its parameters by `CheckParameters`). The base game's computer players upgrade on their own too, as the
original's do: every 37 ticks one territory building whose type ranks below what its site calls for, when the stock holds
the upgrade twice (`MilitaryUpgrade`).

They sacrifice as the original's do (`ai.sacrifices`, every 647 ticks while `logic.ai_enableSacrifices` leaves it on): at
their first idle sacrifice building they order the best scored good exchange, then a favourite of their profile
(`<Favorites>` with its weight) or a random sacrifice of the map's list, researching first what needs research, and start
what is delivered, a sacrifice aimed at enemies against a random one. A sacrifice a mod offers to a tribe
(`TribeDef.OfferedSacrifices`) is in their choice too. A task of your own reuses the steps of
`ai.SacrificeManager` (`TryOrder(id, building)` orders as they do, `State.CanUse`, `State.Score`, `StartReady()`).

**Computer levels** (since 0.3.1) are AI profiles too. A profile whose `LevelText` names it is offered as level `Level`
wherever a computer player is chosen (the free game's rows, a multiplayer room, the map editor's start positions), in the
order of the levels; a player slot stores the level's number and plays its profile (`Sadk.Engine.Content.AiLevels`).
core.game's data gives the original's three their levels (`ai_weak` 0 `!CPU Easy`, `ai_normal` 1 `!CPU Medium`,
`ai_strong` 2 `!CPU Hard`), so a new level is data alone: a profile with the next free level, its text, and its players'
names and avatars as the original's levels have them (the text keys `<tribe>_AI_<level>_<slot>` for slots 0 to 7, the
avatar `game/npc/<tribe><level + 1>.xml`, `Bavarian4` for level 3).

```xml
<Defs>
  <!-- a copy of ai_strong (defined before any mod's updates, so without the levels core.game gives in its updates) -->
  <AiProfile key="master.master" parent="ai_strong" Name="Master" Level="3" LevelText="!CPU Master" MilitaryMode="Aggressive">
    <AttackLimiter Delay="600" DelayRandom="600" AttackCount="5" AttackCountRandom="3"/>
    <Tasks><Add use="towers.upgrade" every="31"/></Tasks>
  </AiProfile>
</Defs>
```

Of two profiles with one level the one defined later is offered; an `<Update>` with `LevelText=""` withdraws a level. A level
that a save or a map names and no loaded mod offers plays the lowest level's profile, as the original plays its weakest for
any level it does not know. Code that gives something to every level from Hard up asks `AiLevels.Of(ctx.Registry)` in its data
stage's `Updates`, where every mod's profiles are defined, rather than a profile's name:

```csharp
public void Updates(DataStageContext ctx)
{
    foreach (var level in AiLevels.Of(ctx.Registry))
        if (level.Level >= 2) level.Definition.Tasks.Add(new SlotUse("aiimprovements.noBackoff"));
}
```

### Map-script functions and statistics series

A mod adds functions the map scripts call to a table of core.game with `ctx.ExtendLuaTable(LuaContext.Match, library)` in
its `OnLoad`: a class derived from `Core.Game.MapScript.MapScriptLibrary` with `[LuaLibrary("logic")]` and `[LuaFunction]`
methods (`LuaResult Name(LuaArgs a)`, a `BindingClass` that says what it does). The table keeps every function of the
original's; one of the same name replaces only that function. `ctx.AddLuaLibrary` installs a table of the mod's own (and
replaces a library of the same name whole).

```csharp
[LuaLibrary("logic")]
public sealed class HillFunctions : MapScriptLibrary
{
    [LuaFunction("hill_getHeldTicks", Class = BindingClass.Query)]
    public LuaResult HeldTicks(LuaArgs a) =>
        IsSlot(a.Int(0)) ? LuaResult.Of(Held.Of(World, a.Int(0))) : LuaResult.None;
}
```

A statistics series is a kind of the statistics (registry `statistics.series`, `Core.Game.Statistics.IStatisticSeries`):
a class derived from `StatisticSeriesKind` under a name of your own, with an id of 8 or more (the base game's eight are the
original's 0..7, `StatisticSeriesNames`). Once per 600-tick period at its `Phase` the statistics sample it for every player
with active statistics, keep the samples beside the original's series (saved in the records' tail, so the base game's saves
do not change) and announce each one (`StatisticsSampled` with the series' id). `StatisticsSystem.Series` lists a match's
series, `IStatisticsView.Series(player, id)` reads one. The system, a player's statistics (`statistics[player]`:
`KillCount`, `CoinCount`, `RegionSize`, the goods' `History`) and the buildings' productivity table
(`StatisticsSystem.Productivity`: `Get`, `RegisterEvent`, `Reset`) are marked since 0.4; a mod feeds the counters through
`AddGoodAmount` and `AddKill`.

```csharp
[SlotImplementation("hill.held")]
public sealed class HeldTicksStatistic : StatisticSeriesKind
{
    public override int Id => 8;
    public override int Phase => 4;                       // with the productivity
    protected override int Sample(World world, int player) => Held.Of(world, player);
}
```

The statistics screen draws the original's eight; a mod's series is in the simulation and its view, not yet on the screen.

### Projectile ends

What a projectile does where it lands is a kind (registry `military.projectileEnd`, `Core.Game.Military.IProjectileEnd`):
the base game's three are the original's target kinds, a settler 0, a building 1 and a position 2 (`ProjectileEndNames`). A
class derived from `ProjectileEndKind` under a name of your own, with an id of 3 or more, lands the projectiles shot with it
(`military.ProjectileList.ShootAt(building, cell, damage, ProjectileType.Arrow, "firestorm.burn")`); it may reuse the base
landings (`ProjectileList.LandOnSettler`, `LandOnBuilding`). The projectile is saved with its end's id.

```csharp
[SlotImplementation("firestorm.burn")]
public sealed class Burn : ProjectileEndKind
{
    public override int Id => 3;
    public override bool Land(MilitarySystem military, Projectile p) => Fires.Start(military.World, p.Target.Cell);
}
```

### Chest contents

What a chest gives when it opens is a kind (registry `chests.content`, `Core.Game.Chests.IChestContent`): the base game's two
are the original's content kinds, the referee's 0 and goods 1 (`ChestContentNames`). A class derived from `ChestContentKind`
under a name of your own, with an id of 2 or more, pays its chest (`Open`) on the tick its owner opens it; place a chest
with it by name (`chests.AddChest("treasure.map", cell)`). The chest's record holds the chest number (`HoldsGoods` false) or
the good and its count; anything more per chest goes into your mod's own state.

```csharp
[SlotImplementation("treasure.map")]
public sealed class TreasureMap : ChestContentKind
{
    public override int Id => 2;
    public override void Open(in ChestOpenedQuery query) => Explore.Reveal(query.Chests.World, query.Chest.Owner);
}
```

### Placement rules

Where a building may stand beyond the original's site check is data: `BuildingDef.Placement.Rules` lists rules by name
with parameters (`<Rule use="placement.nearWater" distance="6"/>` in XML, `new SlotUse("placement.nearWater", ("distance",
"6"))` in C#), and every rule must allow a site. The place command, upgrades and build mode (the cursor's mark, the
build menu at a cell) all ask the same check, and so does the computer player when it picks a site. core.game registers `placement.nearWater(distance)`: a shore cell within
`distance` cells of the building's entrance over walkable ground. A rule of your own is a class in your simulation
assembly:

```csharp
[SlotImplementation("vikings.onContinent")]             // <Rule use="vikings.onContinent" continent="2"/>
public sealed class OnContinent : IPlacementRule
{
    public IEnumerable<string> CheckParameters(SlotUse use) =>
        use.Get("continent") is null ? new[] { "the parameter continent is missing" } : Array.Empty<string>();

    public bool Allows(in PlacementSite site) =>
        site.World.Map is { } map && map.ContinentAt(site.Cell) == site.Use.Int("continent", 0);
}
```

A rule reads the world and changes nothing, draws no random number and keeps no state. A building that names a rule no
loaded mod registers, or parameters its rule refuses, stops the load naming the building. A rule under a name another
mod registers wraps it or replaces it (see "Named pieces stack"); a match records which mods' rules ran.

### Placement classes (since 0.4)

The shape of a plot and the ground it needs are its **placement class**, a kind (`placement.class`, `IPlacementClass`). A
building type fits the classes whose bits its size mask (`BuildingDef.Size`, `bp_setSize`) carries; the base game's five are
the original's: `placement.class.small` (bit 0x1), `medium` (0x2), `large` (0x4, four cells), `mine` (0x8) and `ship` (0x10,
a ship site), so the original's `SizeSmall` 7 fits every land plot and `SizeLarge` 4 the large one; the military bit 0x40 keeps
a type four cells from a territory building. A class of your own takes an id of 7 to 30, and your building carries its bit:

```csharp
[SlotImplementation("terraces.class.terrace")]                // <Building key="terraceHouse" size="128" .../>
public sealed class Terrace : PlacementClassKind
{
    public override int Id => 7;                                // bit 0x80
    public override IReadOnlyList<int> FootprintSteps => [3];   // the anchor and its west neighbour
    public override int NeighbourAverageRadius => 1;            // the six neighbours' slopes against the average of radius 1
    public override int SlopeLimit => 4;                        // any slope class
}
```

A class says its footprint (a walk of directions from the anchor), the ground bits its cells and its entrance flag cell need
or must not carry, its slope tests (the neighbours', a ring's, a levelled spiral's, each with its radius, and the limit), a
clearance radius kept free of other cleared classes' anchors, the shore test, and whether its sites build ships. The
construction flags of a cell carry its plot (its own bit) wherever it fits, the computer players and the build menu test a
type against them (`PlacementClassSet.FitsFlags`), and the footprints come from the class (`map.PlacementClasses.Footprint(
anchor, size)`). What a type needs beyond its class's ground is a placement rule. The build menu shows a class of your own on
none of its five tabs yet.

### Street kinds (since 0.4)

What a street is comes from its **street kind**, a kind (`net.streetKind`, `IStreetKind`, `StreetKindPiece`). A street
stores its kind's number as its `StreetType` (saved as that int); the base game's four are the original's:
`net.streetKind.land` (0), `upgraded` (1, paved, a second carrier), `water` (2, rowed) and `sea` (3, a ship route). The net,
the transport and the settlers read a street's kind (`street.StreetKind`, `net.StreetKinds`), never its number. A kind of your
own takes an id of 4 to 255:

```csharp
[SlotImplementation("causeways.streetKind.causeway")]
public sealed class Causeway : StreetKindPiece                  // a carried land street by default
{
    public override int Id => 4;                                // (StreetType)4
    public override float SpeedFactor => 1.25f;                 // its carriers walk a quarter faster on it
    public override string? UpgradesTo => StreetKindNames.Upgraded;
}
```

A kind says whether it orders carriers and a second one, runs over water, is a ship route (off the map), levels the ground
along it, takes flags (a flag on it splits it; `net.streetSplit` keeps the kind of a street that takes flags), what it becomes
when it is busy (`net.streetUpgrade` asks only for a kind that has an upgrade), the factor on its carriers' speed, and the
search it is built with: one of `net.streetSearch` (`IStreetSearchRule`, the base game's land, water and sea searches, or
your own over `StreetSearch`'s parameters). Build one with `net.BuildStreet(player, path, (StreetType)4)` or the planner's
`BuildStreet(cell, (StreetType)4)`; the player's street command builds land and water streets only, and the presentation
draws a street of your kind as a land street.

### Work behaviours

What a building's worker does is its **work behaviour**, named by the definition (`Production.Behaviour`); a building
that names none runs the base behaviour of its working mode (`work.producing`, `work.fishing`, ...). A job that runs the
same steps every time needs no code: the base game's **step list** `work.steps` takes the steps as the behaviour's
children. The shipped `salzfeld` mod's whole worker, in its `defs\salzfeld.xml`:

```xml
<Behaviour use="work.steps">
  <Find shore="radius"/>              <!-- the nearest shore cell within the working radius -->
  <WalkTo target="found"/>            <!-- there, leaving the building first -->
  <Act kind="handlingFirstHalf" ticks="4"/>  <!-- bending down at the water -->
  <Carry good="water"/>               <!-- a bucket of water in hand -->
  <Act kind="handling" ticks="4"/>    <!-- straightening up with it -->
  <WalkTo target="door"/>             <!-- home with the bucket, inside -->
  <Consume/>                          <!-- the water used up -->
  <Act kind="work" ticks="3500"/>     <!-- the long work -->
  <Produce/>                          <!-- one unit of the building's product -->
  <Otherwise/>                        <!-- when a step cannot be done (no shore in reach): -->
  <Rest ticks="rest"/>                <!-- a rest of the building's rest time -->
</Behaviour>
```

The steps, in order (names and attributes in any case):

- `<Find shore="n"/>`: a target cell by one of the step list's queries, named by the attribute, its value the query's
  argument: `shore`, the nearest shore cell within `n` cells (`radius`: the building's `WorkingRadius`). Nothing found:
  the step cannot be done;
- `<WalkTo target="found"/>`: to the last `Find`'s target, leaving the building first; `target="door"`: home, inside.
  A walk that cannot start (no path there) cannot be done;
- `<Act kind="work" ticks="n"/>`: the worker's action timer where it stands, `n` ticks; the kind picks the clip:
  `handlingFirstHalf`, `handling` (a pick-up's second half), `work` (the work loop), `alternativeWork`;
- `<Carry good="key"/>`, `<Deliver/>`, `<Consume/>`: a unit of the good in the worker's hands (it walks with the good's
  carrying clip, as a carrier does), then into the building's input stock, or used up;
- `<Take good="key"/>`: a unit from the building's input stock, asked for again at once; none there: the step cannot be
  done. The carriers bring what the building's recipe names: its product's costs, or its own
  `<Production><Recipe><Item Good="water" Amount="1"/></Recipe></Production>` (with `IgnoreGoodCosts="false"` and a
  `StockLimit`), which the panel's input slots show too;
- `<Produce/>`: the building's product into its output stock, where carriers fetch it; `good="key"` and `amount="n"`
  produce another good or amount;
- `<Rest ticks="n"/>`: a wait (`rest`: the building's `RestTime`);
- `<Otherwise/>`: starts a branch: when a step cannot be done, the next branch's steps run in place of the rest of the job;
  several are tried in the order written, and when the last branch's step fails the job ends (the branch is saved with the
  job). A Salt Works can try the shore first, then a bucket from its input stock, then rest:
  `<Find shore="radius"/>…<Produce/><Otherwise/><Take good="water"/><Act kind="work" ticks="3500"/><Produce/><Otherwise/><Rest ticks="rest"/>`.

The sacrifices' production speed shortens every `Act` (not the walks and rests), as it shortens a producing building's
production. The productivity a building shows (and the computer players read: below 50% counts as "no resources") is
the original's counter: +25% per product, -5% every 600 ticks. A `Produce` counts once for every 600 ticks of `Act`
before it in its branch (at least once), so a long job reads as full while it works as the original's short ones do.
When the steps are done the worker rests for the building's rest time and starts the next job. A mistake in the list
stops the load naming your mod, the building, the file, the line and the step:
`[salzfeld] building 'salzfeld.saltworks': work behaviour work.steps: defs/salzfeld.xml:16: step 3 <Act kind="wrok"
ticks="30"/>: kind="wrok" is no action kind (handlingFirstHalf, handling, work, alternativeWork)`.

A job that decides (another query, a choice between targets, a count) is C#: a class with `[SlotImplementation("name")]` in
your simulation assembly (name `core.game` among your dependencies), named by the definition with the parameters it
reads (`<Behaviour use="salzfeld.saltWork" workTicks="3500"/>`). One object serves every match, so it keeps no state of
its own. A class under a name another mod or the base game registers wraps it or replaces it (see "Named pieces
stack"). The step list is built on the
**step library**: derive from `StepBehaviour` and plan the worker's job with the same steps, which the library walks,
times and saves for you:

- `Find(query, out target)`: a target cell (`TargetQueries.NearestShore(radius)`, a registered query by name with
  `TargetQueries.Named(name, argument)`; your own `ITargetQuery`); nothing found: the job runs its next branch
  (`Otherwise()`, several tried in order; none left: it ends);
- `WalkTo(target)`: there, leaving the building first; `WalkTo(JobTarget.Door)`: home, inside;
- `Act(kind, ticks)`: the worker's action timer where it stands; the kind picks the clip (`ActionKinds.Work` the work
  loop, `ActionKinds.HandlingFirstHalf` and `HandlingSecondHalf` a pick-up's two halves); a behaviour with `ScalesWithProductionSpeed` has the sacrifices'
  production speed applied;
- `Carry(good)`, `Deliver()`, `Consume()`: a unit in the worker's hands, then into the building's input stock, or used up;
- `Take(good)`: a unit from the building's input stock; none there: the job runs its next branch;
- `Produce(product)`, `Produce(good, amount)`: units into the building's output stock;
- `Rest(ticks)`: a wait.

The same job as C# (the shipped `salzfeld` mod's worker needs none, its steps are data; this form, with its ticks as
parameters `handlingTicks` and `workTicks`, is where a job that decides would start):

```csharp
[SlotImplementation("salzfeld.saltWork")]
public sealed class SaltWork : StepBehaviour
{
    protected override Job Plan(in WorkContext job)
    {
        var p = job.Building.Definition.Production;
        int handling = p.Behaviour.Int("handlingTicks", 4);
        return new Job()
            .Find(TargetQueries.NearestShore(p.WorkingRadius), out var shore)
            .WalkTo(shore).Act(ActionKinds.HandlingFirstHalf, handling)
            .Carry(job.Village.World.Registry!.Get("good", "water")).Act(ActionKinds.HandlingSecondHalf, handling)
            .WalkTo(JobTarget.Door).Consume().Act(ActionKinds.Work, p.Behaviour.Int("workTicks", 3500))
            .Produce(p.Product)
            .Otherwise().Rest(p.RestTime);
    }

    // a malformed parameter stops the load instead of failing in a match
    public override IEnumerable<string> CheckParameters(SlotUse use, Registry registry)
    {
        foreach (var name in new[] { "handlingTicks", "workTicks" })
            if (use.Get(name) is { } v && !int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                yield return $"{name}=\"{v}\" is not a number";
    }

    public override bool ScalesWithProductionSpeed => true;
}
```

`Plan` reads only the definition: a saved game rebuilds the job from it and puts back where the worker was.
`CheckParameters` runs once for every building that names the behaviour when the mods load.

A step the library lacks is a **step kind** of your own: a class with `[SlotImplementation("name")]` implementing
`IJobStepKind`. A step list writes it as an element by its name, its attributes the step's parameters
(`<guild.pray ticks="40"/>`, beside the base game's steps and in their branches), and a `StepBehaviour` appends it with
`Do(kind, parameters)`. `Begin` runs when the job reaches the step and answers `StepOutcome.Done`, `Failed` (the next
branch runs) or `Running`; a running step sets the job's `Phase` (not 0) and gets `Continue` every tick until it is done
or fails. Keep its progress in the job's `Phase`, `Timer` and `Cost` (the save keeps them; the building's progress counts
`Cost` less `Timer` as done), and give `Cost` ahead so the progress bar knows the step's length before it starts.
`CheckParameters` checks each use when the mods load, so a malformed step stops the load like the base game's.
The library's own steps are step kinds too (since 0.4): core.game's pieces under `work.step.find`, `work.step.walkTo`,
`work.step.act`, `work.step.carry`, `work.step.deliver`, `work.step.consume`, `work.step.take`, `work.step.produce` and
`work.step.rest` (`JobStepKinds`, classes `CoreGame…Step` in `LibrarySteps`). A class under one of those names with a
constructor that takes `IJobStepKind` wraps the step for every job, step lists and coded behaviours alike; a step list still
writes it as `<Act …/>`, and the step's values are the same `JobStep` fields:

```csharp
[SlotImplementation(JobStepKinds.Act)]                 // every Act of every job takes half its ticks
public sealed class HalfActs(IJobStepKind below) : IJobStepKind
{
    static JobStep Halved(JobStep step) => step with { Ticks = step.Ticks / 2 };
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => below.CheckParameters(use, registry);
    public StepOutcome Begin(in WorkContext job, JobState state, JobStep step) => below.Begin(job, state, Halved(step));
    public StepOutcome Continue(in WorkContext job, JobState state, JobStep step) => below.Continue(job, state, step);
    public int Cost(in WorkContext job, JobStep step) => below.Cost(job, Halved(step));
}
```

A `<Find/>` names a **target query** by its parameter: `shore` is core.game's `work.query.shore`, and a query of your own
is a class with `[SlotImplementation("mymod.well")]` implementing `ITargetQueryKind` (`Find(job, argument)`: a cell, or
`MapPos.None`), written `<Find mymod.well="radius"/>` (`radius` the building's `WorkingRadius`, else a number). A query reads
the world and may draw `World.Random`, nothing else.

A step kind of your own:

```csharp
[SlotImplementation("guild.pray")]
public sealed class Pray : IJobStepKind
{
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
        use.Int("ticks", 0) < 1 ? new[] { "ticks must be 1 or more" } : Array.Empty<string>();

    public StepOutcome Begin(in WorkContext job, JobState state, JobStep step)
    {
        state.Cost = state.Timer = step.Parameters!.Int("ticks", 0);
        state.Phase = 1;
        return StepOutcome.Running;
    }

    public StepOutcome Continue(in WorkContext job, JobState state, JobStep step) =>
        --state.Timer > 0 ? StepOutcome.Running : StepOutcome.Done;

    public int Cost(in WorkContext job, JobStep step) => step.Parameters!.Int("ticks", 0);
}
``` The building's panel is the
original's production box, chosen from its data (a product, `StockLimit` -1 for the plain one without input slots). The
Salzfeld's other files in `mods\salzfeld`: `defs\salzfeld.xml` (the building, a copy of the Oxen Breeding),
`patches\salzfeld.xml` (its model descriptor in `buildings.xml` and its build-menu icon) and its texts in
`assets\game\language\<language>\salzfeld.txt` (a building's name is its text key). A behaviour that is no job of steps
overrides `WorkBehaviour`'s members directly (`IWorkBehaviour` describes each with the original's decision point).
A base game's behaviour is changed in two ways (since 0.4). To **wrap** one for every building that runs it, derive from
`WorkBehaviourLayer` and register under its name with a constructor that takes `IWorkBehaviour`: every member asks the
behaviour below (core.game's, or another mod's layer), so you override only what you change and call `base` for the rest:

```csharp
[SlotImplementation(WorkBehaviourNames.Mining)]             // every woodcutter and stone pit
public sealed class TiredMiners(IWorkBehaviour below) : WorkBehaviourLayer(below)
{
    public override bool Start(in WorkContext job) => job.Village.World.Tick % 2 == 0 && base.Start(job);
}
```

To **replace** one, or make a variant of your own, derive from its base class: `ForestingWork`, `MiningWork`,
`FarmingWork`, `FishingWork`, `HuntingWork` (their template steps `Start(job, movies)`, `UpdateJob(job, movies)`,
`JobMovie`, `WayBackProgress` protected over `GatheringWork`), `ProducingWork`, `SettlerBreedingWork`, `AnimalBreedingWork`
(`Produced` over `ProductionWork`), `CatapultWork`, `ScholarWork`, `IdlingWork`, `SacrificeWork`.

### Production and orders

The village's two big decisions are named pieces of core.game (`Core.Game.Village`, `VillageNames`), each the original's
code in a base class with virtual steps; derive from it and register your class under the same name, with a constructor
that takes the contract to wrap the piece before it (see "Named pieces stack"):

- `village.production` (`ProductionCycle`, `[SlotImplementation]`): the production cycle of every building whose worker
  produces: `CanStart` (S 00565bd0), `Start` (S 005657c0: the recipe leaves the input stock and is requested again),
  `Duration` (S 00565ed0), `Finish` (S 00565f80) with `Products` (what a finished cycle delivers, S 00565990: product slots 0
  and 1), `RequestInputs` (S 00565a70) and `RebalanceInputs` (S 00565f00). The context carries the building and the recipe
  the cycle works with (the type's): ask the steps below with another recipe (`base.CanStart(c with { Recipe = other })`)
  to run the base game's rules over an alternative input;
- `village.training` (`TrainingCycle`, since 0.4): the cycle of a building that trains soldiers (the barracks, the castle:
  the casern branches of the same calls, handed to the building's soldier training); its duration and its input rebalance
  are `village.production`'s, as the original asks the one function of every type. A building type names its cycle
  (`<Production><Cycle use="mymod.brewery"/></Production>`, `ProductionSection.Cycle`); a type that names none runs
  `village.training` when it is a `Casern` and `village.production` otherwise, and `village.CycleOf(b)` is the cycle a
  building runs. A cycle of your own is a piece of the `productionCycle` registry, usually derived from `ProductionCycle`
  with a parameterless constructor (the bottom of its own name's stack);
- `village.orders` (`SettlerOrderService`, `[SlotImplementation]`): how the village serves its settler orders (a worker for a
  workplace, a builder for a site, a soldier for a garrison, a carrier for a street): `FindSupplier` (S 00562280, the
  military and the expeditions ask it too), `CanSupply` (S 00562440), `Select` (which waiting order the supplier serves
  first, S 00569430 and for the promotions S 00569290), `Spawn` (S 005624f0) and `Deliver` (where the settler goes,
  S 00561e20: a settler of a kind of your own goes nowhere until your `Deliver` links him). The order system's loop around
  them stays the village's: per player, category, good and goods network one order a tick, the supplier's `SpawnCooldown`
  between two. The categories are a kind (docs/remake/mods.md §14.6): `OrderContext.Category` is the match's
  `OrderCategory`, whose flags (`Restock`, `PromotionZone`, …) and name say what the original's number said. A piece of
  your own that keeps the original's steps for some orders calls them on `VillageSystem` (since 0.4):
  `FindSupplierOriginal`, `CanBuildingSupplyOriginal`, `SelectOrderOriginal`, `SelectPromotionOrderOriginal`,
  `SpawnSettlerForOrderOriginal`, `LinkSettlerToDestinationOriginal` and the order's `TargetFlag`;
- `transport.goodsOrders` (`GoodsOrderService`, `[SlotImplementation]`; since 0.4): how the transport serves the goods its
  buildings and ships need, beside `village.orders`: `SelectNeed` (which open need of a good is served first at a goods
  network, S 00652e00: a store's by age less its stock, a ship's the oldest, a building's by the goods distribution),
  `HasFreePackage` and `FindFreePackage` (a free package in the network, the nearest to the need's flag, S 006501d0,
  S 006502d0), `FindSupplier` (the depot that sends the good, S 00557da0) and `PreferPackage` (the free package or a new
  carrier from the depot, S 00652170's path cost comparison). The dispatcher's loop stays the transport's (every 20th tick,
  per player, category, good by rank and goods network), and so do the stamp of the chosen need and the marking of the
  distribution group around `SelectNeed`; `NeedGood` and `NeedBucket` are views. The originals are
  `transport.SelectNeedOriginal`, `HasFreePackageInNetwork`, `FindNearestFreePackage`, `NearestConnectedSupplier` and
  `PrefersPackageOriginal`;
- `village.orderCategory` (`OrderCategoryKind`, `[SlotImplementation]`): a category of orders of your own, a bucket of the
  order index served after the base game's seven (`Id` 7 or more), its flags choosing the base game's rules; order a settler
  under it with `village.CreateBuildingOrder(b, good, village.CategoryNamed("mymod.urgent"))`. A save keeps its orders.

The mod `src/Mods/Guild` changes two production chains and the order rules, its counters in `[Saved]` members of
its system and each sawmill's planks in a component of the sawmill ("Components and panel sections"):

```csharp
[SlotImplementation(VillageNames.Production)]
public sealed class GuildWorkshops(IProductionCycle below) : ProductionCycle(below)
{
    public override bool CanStart(in ProductionContext c) =>                 // a pretzel bakery without flour bakes with corn
        base.CanStart(c) || (OnCorn(c) is { } corn && base.CanStart(c with { Recipe = corn }));

    protected override IReadOnlyList<(RegistryEntry Good, int Amount)> Products(in ProductionContext c)
    {
        var products = base.Products(c);                                    // and every third plank of a sawmill brings a wood
        if (!c.Building.Is("sawMillBav") || !c.World.System<GuildLedger>().CountPlank(c.Building)) return products;
        return [.. products, (c.World.Registry!.Get("good", "wood"), 1)];
    }
    // Start bakes on corn the same way, RequestInputs keeps two corn requested (b.RequestInput(corn, 2))
}

[SlotImplementation(VillageNames.Orders)]
public sealed class GuildWorkshopsFirst(ISettlerOrders below) : SettlerOrderService(below)
{
    public override SettlerOrder? Select(in OrderContext c, IReadOnlyList<SettlerOrder> orders, Flag node)
    {
        if (c.Category.Name == OrderCategoryNames.Common)                   // a workshop's builder or worker first
        {
            var workshops = orders.Where(o => o.Building is { } b && Guilds.IsWorkshop(b)).ToList();
            if (workshops.Count > 0 && base.Select(c, workshops, node) is { } first) return first;
        }
        return base.Select(c, orders, node);
    }
}
```

What the village does is announced: `ProductsDelivered` (a cycle's goods, after `ProductionChanged`), `SettlerOrderCreated`,
`SettlerOrderServed` (the order's building, the supplier and the settler) and `SettlerOrderRemoved`, besides the building
events above. The operations the other systems call are the village's marked surface: `PlaceBuilding`, `RemoveBuilding`,
`DestroyBuilding`, `TransferBuildingOwnership`, `ConquerBuilding`, `ChangeType`, `StartUpgrade`, `CompleteConstruction`,
`ActivateTerritory`, `RefreshTerritory`, `ApplyBuildingDamage`, `HealBuilding`, `AddToStock`, `TakeFromStock`, `CollectGoods`,
`KeepStock`, `ToggleGoodFlag`, `CreateBuildingOrder`, `CreateSlotOrder`, `RemoveOrder`, `CancelAllOrders`,
`CancelOrdersForGood`, `FindSupplierBuilding`, `GetSupplyStatus`, `SpawnSettlerOfGood`, `SpawnStockedSoldier`,
`LinkWorker`, `UnlinkWorker`, `LinkBuilder`, `SpawnWorker`, `SetProductionEnabled`, `PostMessage`, `PostMilitaryMessage`;
a command about a building checks it with `VillageCommandChecks.Exists`. `PlaceBuilding(owner, type, cell, options)` (since
0.4) chooses the original's branches by its `PlaceOptions`: `BatchEditing` (the editor's and the scripts' placement:
complete at once, its worker inside, a depot's initial stock or a territory building's first soldier), `QuietTerritory`
(its land taken without telling anybody, as the map's own buildings take theirs), `KeepGround` (neither the plot nor the
flag's cell levelled) and `SetUp` (the map editor's world); `PlaceOptions.MapStart` is how a map's own buildings are
placed. The three-argument form places as a match does, and neither tests the site (`type.CanPlaceAt` does).

### Animals

What an animal does each tick is a named piece of core.game (`Core.Game.Entities`, since 0.4): `animal.wild` (`WildAnimal`,
registry `animalBehaviour`, `AnimalBehaviourNames`), the original's state machine (`NResources::Animal::Update` S 005420c0)
with one virtual handler per state: `OnIdle`, `OnWantsToRoam` (the roam scheduler, then `Roam`, the roam search),
`OnWalking`, `OnDying`, `OnJustSpawned`, `OnDisappearing` (true: the animal is erased). Register a class under
`animal.wild` to change every animal of the original's data (with a constructor taking `IAnimalBehaviour` it wraps the one
before it and keeps that one's steps), or under a name of your own that an animal type names in its definition
(`<Behaviour use="mymod.herd"/>`, `AnimalDef.Behaviour`). A state of your own is a `ModState`: enter it from an overridden
handler (`ResourceSystem.SetAnimalState` announces it as a state change), handle it in an override of `UpdateState` and pass
every other state to the base; what it needs to count lives on the animal (`Counter`, `TimeStamp`) or in a component of
the animal. What the steps call is the resource system's marked surface: `UpdateMovement`, `StartWalk`, `Roam`,
`AnimalsAt`, `AnimalTime`, `Kill`, `SpawnAnimal`, `EraseAnimal`, the roam scheduler's `RoamTurn` and
`RoamSearchesThisTick`.

```csharp
[SlotImplementation(AnimalBehaviourNames.Wild)]                         // an animal grazes where its walk ended
public sealed class GrazingAnimal(IAnimalBehaviour below) : WildAnimal(below)
{
    public static readonly ModState Grazing = new("mymod.grazing");

    protected override void OnWalking(in AnimalContext c)
    {
        base.OnWalking(c);
        if (c.Animal.State == AnimalStates.Idle) c.Resources.SetAnimalState(c.Animal, Grazing);
    }

    protected override bool UpdateState(in AnimalContext c, int state)
    {
        if (state != Grazing) return base.UpdateState(c, state);
        if (--c.Animal.Counter < 0) (c.Animal.Counter, c.Animal.State) = (0, AnimalStates.Idle);
        return false;
    }
}
```

### Carriers

How carriers decide is five named pieces of core.game (`Core.Game.Transport`, `TransportNames`), each the original's code
in a base class with virtual steps. Derive from the base class and register your class under the same name; with a
constructor that takes the contract it wraps the piece before it, keeping that one's steps (see "Named pieces stack"), and
a match records the stack:

- `transport.flagAdmission` (`FlagAdmission`, `[SlotImplementation]`): may a settler put his package down at a flag; refused,
  he waits before it and the refusals count toward a street carrier giving the package up. Its steps: `CannotTake`,
  `Refuse` (the blocked count and ticket), `AdmitByTicket`; and `CanDrop`, the drop's own test when the carrier's
  put-down is done (he keeps the package in his hands when it says no);
- `transport.nextHop` (`NetNextHop`, `[SlotImplementation]`): a package's next flag toward its target flag; the transport caches the
  answer per package and asks again when the package is put on a flag or its route is checked again. The context's
  `Purpose` says whether the answer becomes the package's waypoint (`Route`) or is only looked at (`Probe`), so a
  router that keeps an account (a load per flag) charges routes only;
- `transport.returnDepot` (`ReturnDepotChooser`, `[SlotImplementation]`): which depot takes a good nobody ordered (a free package,
  the unit a giving-up carrier hands back). Override `Accepts` to let a depot refuse a good: the nearest depot that accepts
  is chosen, and when none does, the nearest of all, so a package never stays without a destination;
- `transport.choosePackage` (`PackageChooser`, `[SlotImplementation]`): which package a waiting carrier takes from his street's
  two flags, and which one he takes in exchange for his own;
- `carrier.street` (`StreetCarrier`, `[SlotImplementation]`): the street carrier's state machine, one virtual handler per
  state (`OnWaitForPackage`, `OnCarry`, `OnPutDown`, ...). A state of your own is a `ModState` (as the navy's pieces'):
  enter one from an overridden handler, handle it in an override of `UpdateState` and pass every other state to the base.
  Waiting before a flag that refused him, `IsRetryDue` says when he asks again (every 10th tick) and `OnRefusedAtFlag`
  what a refusal leads to (the street swap every 200 ticks in the original).

What the pieces call is the transport's marked surface (`TransportSystem`): `SendOut(depot, good)` sends one unit of a
depot's stock out with a carrier (it ends at the depot the return-depot choice gives it), `NearestConnectedDepot(flag,
kind, accepts)`, `ReturnDepotOf`, `TryStreetSwap`, `ComputeNextHop`, `NextHopOf`, `LinkCarried` and the package and flag
operations; the street net's (`StreetNetSystem`): `FindStreet`, `FindFlagAt`, `GetFlagPathCost`, `BuildStreet`,
`LinkCarrier`. The mods `src/Mods/WarehouseBan` (a depot refuses a good) and `src/Mods/AntiStall` (an overflow place, the
sooner swap, a router's account) use them.

```csharp
[SlotImplementation(TransportNames.FlagAdmission)]                       // planks never lie on a street's own flags
public sealed class NoPlanksOnStreetFlags(IFlagAdmission below) : FlagAdmission(below)
{
    protected override bool CannotTake(in FlagAdmissionContext a) =>
        base.CannotTake(a) || (!a.Flag.Building.IsValid && a.Package.Good.Key.Contains("plank"));
}
```

One object serves every match, so it keeps no state. What your piece remembers (a load per flag, a carrier's timer) lives
in a system of your mod, keyed by the flag's or the carrier's id, saved and checksummed by it; the piece finds it through
its context's `Transport.World.System<T>()`.

### Settler classes

What a settler is, its state machine and its saved state, is its **settler class**, named by its profession's good:
`<Good key="heralds.herald" Type="Settler" SettlerType="Npc" SettlerClass="heralds.herald"/>`. A good that names none is
made of the base class of its `SettlerType`, as the original makes them (`settler.worker`, `settler.constructor`,
`settler.carrier`, `settler.soldier`, `settler.specialist`, `settler.npc`, which core.game registers); `SettlerType` stays the
list the settler is in (`Npc` for a figure of its own: the village orders a tribe's workers, builders, carriers and soldiers
as their base classes). The class is registered with `[SlotImplementation("name")]` and makes the settler; the settler derives
from `NamedSettler`, which gives it the whole base of a walking figure (leaving the building it was made in, going home,
dying) and asks your `UpdateState(state)` every tick it is active. The mod `src/Mods/Heralds` is a
herald who walks from flag to flag of his owner's buildings and calls at each:

```csharp
[SlotImplementation("heralds.herald")]
public sealed class HeraldClass : ISettlerClass
{
    public Settler Create(in SettlerInit init) => new Herald(init);
}

public sealed class Herald(SettlerInit init) : NamedSettler(init)
{
    static readonly ModState Walking = new("heralds.walking"), Calling = new("heralds.calling");   // by name

    [Saved] public EntityId Target = EntityId.None;                          // saved with him, loaded, checksummed
    [Saved] public int Calls;

    protected override void UpdateState(int state)
    {
        if (state == SettlerStates.Ready) WalkOn();                          // he has left the building he was hired at
        else if (state == Walking && !IsWalking) Act(ActionKinds.Work, 30, Calling);
        else if (state == Calling && !IsActing) { Calls++; WalkOn(); }
    }

    void WalkOn() { /* the next building's flag: Target = b.Id; if (!WalkTo(b.Flag()!.Cell, Walking)) GoHome(); */ }
}
```

The steps: `WalkTo(cell, state)` (a walk over the map; `IsWalking` while it lasts; false when no path starts), `Act(kind,
ticks, state)` (the action timer and its clip, `IsActing`), `GoHome()` (the job lost: home to the nearest depot, where he
enters and is gone), `Kill()`. The movies of the base game (`Core.Game.Settlers.Kernels`: `MoveToPosition`,
`MoveToStreetPosition`, `EnterBuilding`, `LeaveBuilding`, ...) are there for more; save what a movie of yours keeps in
`SaveOwn`, `LoadOwn` and `WriteOwnChecksum`. A settler of your class is made wherever the game makes one of its profession:
`World.SpawnSettler(good, player, cell)` or `building.SpawnSettler(good)` from your command, a map script's
`se_createSettler`, and a save reads it back by the class its profession names. A good that names a class no loaded mod
registers stops the load naming the good. A class under a base name wraps or replaces it (see "Named pieces stack"). What
the screen shows of a mod's profession (its figure, its animations) is the presentation's data, as for the base game's.

To change one of the base game's own settlers, derive from its class (since 0.4): `Worker`, `Carrier`, `Constructor`,
`Specialist`, `Npc` and `Soldier` are open, each with a constructor that takes the `SettlerInit`. Register your class under
the base name (`settler.worker` replaces every worker of the match) or under a name of your own that a good names; override
`UpdateClass()` and call `base.UpdateClass()` for the base game's job, and the class's slots (`HasNotArrived`,
`IsInWorkCycle`, `OnEnteredBuilding`, ...) as you need. `[Saved]` members and `SaveOwn`/`LoadOwn`/`WriteOwnChecksum` are
saved and checksummed as for a `NamedSettler`, in a block after the base class's record:

```csharp
[SlotImplementation(SettlerClassNames.Worker)]
public sealed class TiredWorkerClass : ISettlerClass
{
    public Settler Create(in SettlerInit init) => new TiredWorker(init);
}

public sealed class TiredWorker(SettlerInit init) : Worker(init)
{
    [Saved] public int Works;                                                // saved, loaded, checksummed

    protected override void UpdateClass()
    {
        if (State == SettlerStates.Work && Timer.RanOut) Works++;
        base.UpdateClass();                                                  // the base game's job
    }
}
```

### Components and panel sections

A building type can carry **components with their own state**: `Components` lists them by name with parameters
(`<Components><Component use="brewery.yeast" limit="6"/></Components>`, here added to the base game's brewery by an
`<Update kind="building" key="brauhaus">`). The name is a component type in your simulation assembly; it checks the
parameters when the mod set loads and makes one state per building:

```csharp
[SlotImplementation("brewery.yeast")]
public sealed class YeastType : IComponentType
{
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
        use.Int("limit", 6) < 1 ? new[] { "limit must be 1 or more" } : Array.Empty<string>();

    public ComponentState Create(in ComponentContext c) => new YeastState(c.Use.Int("limit", 6));

    // the section's button (action 1): the owner empties the stock
    public CommandResult Validate(ComponentState s, int action, in ComponentContext c, CommandContext cmd) =>
        action == 1 && cmd.World.System<VillageSystem>().ById(c.Entity)?.Owner == cmd.Sender ? CommandResult.Ok : CommandResult.Refused("no");

    public void Execute(ComponentState s, int action, in ComponentContext c, CommandContext cmd) => ((YeastState)s).Yeast = 0;
}

public sealed class YeastState(int limit) : SavedComponentState, IInspectable
{
    [Saved] public int Yeast { get; set; }                       // saved, loaded and checksummed

    public override void Tick(in ComponentContext c)
    {
        if (Yeast < limit && c.World.System<VillageSystem>().ById(c.Entity) is { Production.CycleRunning: true }) Yeast++;
    }


    public string Title => "!YEAST";
    public void Describe(in ComponentContext c, List<ComponentRow> rows)
    {
        rows.Add(new ComponentBar("!YEAST_STOCK", Yeast, limit));
        rows.Add(new ComponentButton("!EMPTY", 1));
    }
}
```

The base game makes a building's states when it is finished (`OnConstructionSite => true` makes them on the site
already), ticks them after the village's update building by building, keeps them on an upgrade (by name) and when the
building changes hands, and removes them with the building. A state is simulation state like a system's: integers and the
world's random generator, its `[Saved]` members (or your own `Save`, `Load` and `WriteChecksum` on a plain
`ComponentState`); the base game saves it in its own block of the save, so a load without your mod skips it with a warning. A work behaviour reaches its building's components with
`job.Building.Component<YeastState>("brewery.yeast")`. A state's setting properties (`[StartupSetting]`, `[MatchSetting]`,
`[SlotSetting]`, as on a system) take the match's values on every state your type makes, a load's too; a property that names
a setting no mod declares keeps your mod from loading.

**State on anything that exists.** Components are not for buildings only. The world keeps them in one store,
`World.Components` (`ComponentStore`), for every entity (a settler, a ship, a flag, a street, a package, a deposit, an
animal, a building, an entity kind of your mod), for the players and for the world itself. A component comes to its
holder in one of three ways:

| How | You write | Who gets it |
|---|---|---|
| by definition | `<Components><Component use="…"/></Components>` on any definition | every entity whose type is that definition |
| by kind | `public string? AttachTo => "settler";` on the component type (an entity kind's name, `"player"` or `"world"`) | every holder of the kind, from the map's and a save's on |
| by operation | `World.Components.Attach(id, "mymod.mark")`, `Detach(id, "mymod.mark")` | that one holder, until it is detached or the holder goes |

```csharp
[SlotImplementation("mymod.wounds")]                  // attached when a settler is first hit
public sealed class WoundsType : IComponentType
{
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();
    public ComponentState Create(in ComponentContext c) => new Wounds();
}

public sealed class Wounds : SavedComponentState
{
    [Saved] public int Taken { get; set; }            // saved, loaded and in the lockstep check, with no code of yours
}

// in a system, a rule or a piece of your mod:
if (World.Components.Ensure<Wounds>(settler.Id, "mymod.wounds") is { } wounds) wounds.Taken += damage;   // attached at need
int taken = World.Components.Get<Wounds>(settler.Id, "mymod.wounds")?.Taken ?? 0;
foreach (var c in World.Components.All("mymod.wounds")) …                 // every holder's, in a fixed order
World.Components.Attach(ComponentHolder.Player(2), "mymod.score");        // a player's; ComponentHolder.World: the match's
```

- **You keep no table and no removal handler.** The store drops an entity's components when its `EntityRemoved` has been
  delivered, after the event's handlers, so a handler still reads them (`OnSettlerRemoved(e => … World.Components.Get<…>(e.Id, …))`).
  They are made when the entity's `EntityAdded` is delivered, before its handlers. A change of type that keeps the id (a
  settler's new profession) keeps the components; a component the new type's definition does not list goes. So do the map
  editor's taking off and putting back (`RemoveReason.Detached`) and an announcement again (`RemoveReason.Reannounced`). A
  building that changes hands is a new entity: its components go over to it with their states (detach what was the old
  owner's on its `BuildingAdded` with `AddReason.Transferred`, as WarehouseBan does with a depot's bans).
- **When they tick.** A state ticks only if its class overrides `Tick`: a building's after the village's update, every
  other holder's after the tick's last system, in one order on every machine (the world, the players by index, the
  entities by kind name and id; a holder's listed components in its definition's order, then the others by name).
- **Saving and lockstep.** The store saves each state in its own block by the component's name, loads it into a state your
  type makes, and writes it into the state hash and the lockstep check. A save loaded without your mod skips the blocks
  with a warning; a save made without it gets the states of your kind when it loads. While no holder has a component
  nothing is written, so the base game's saves and checks are unchanged. Use a component for state *on a thing*; keep
  what belongs to the match as a whole in `[Saved]` members of your system (or on `ComponentHolder.World`).
- **What `Attach` needs.** `Attach(EntityId, name)` finds the entity's kind and returns null when the world has no such
  entity; `Detach` takes only a component an operation attached (one from a definition or a kind stays). `ComponentAttached`
  and `ComponentDetached` announce both. A component's button (`ComponentButton`) sends `ComponentAction` for any entity.
- **A kind with a system of its own** may own its components (`ComponentStore.Claim`), as core.game's village owns the
  buildings': it then ticks and saves them itself, and you still reach them through the store.

A mod's victory condition, a per-player score or a per-ship timer is such a component; the shipped mods use them
(`src/Mods/Archery` the settlers' wounds, `Guild` a sawmill's planks, `WarehouseBan` a depot's forbidden goods,
`NavalCombatFix` a ship's waits, `BuilderProfession` a builder's promise, `Hill` the ticks each player held the hill).

A state that implements `IInspectable` shows a **section** in the building's info box, below the original's members:
its title, then rows of text (`ComponentText`), a value with its maximum as a bar (`ComponentBar`), a good with a count
(`ComponentGood`) and buttons (`ComponentButton`), whose action the base game sends as the command `ComponentAction` and
your type validates and executes. The look is the template `componentSection` that core.game patches into
`templates.xml` (`patches/component-sections.xml` of `base/core.game`); patch it to restyle the sections.
`tests/TestMods/ComponentMod` is a complete example.

The section can also be **written as data** instead of `IInspectable`: a `<ComponentSection>` whose key is the component's
name, its rows elements named by their kind, their attributes bound to the state with `{Name}`:

```xml
<ComponentSection key="brewery.yeast" Title="!YEAST">
  <Rows>
    <Bar label="!YEAST_STOCK" value="{Yeast}" max="{limit}"/>
    <Text text="!YEAST_GROWING" unless="{Full}"/>
    <Good good="weissbeer" count="{Yeast}"/>
    <Button text="!EMPTY" action="1" if="{Yeast}"/>
  </Rows>
</ComponentSection>
```

`{Yeast}` is a public property of the state (as written), else a parameter of the component's use (`{limit}` of
`<Component use="brewery.yeast" limit="6"/>`). A number (`value`, `max`, `count`) is one binding or a number, `action` a
number; a text is a text key as it is, or a text with bindings filled in (`"{Yeast} of {limit}"`); `good` a good's key
or a binding to one. `if` and `unless` show a row only while a binding is (not) true: a number other than 0, `true`, a
non-empty text. The rows are `Text` (`text`), `Bar` (`value`, `max`, `label`), `Good` (`good`, `count`) and `Button`
(`text`, `action`); the load names a misspelt row, parameter or binding. A written section takes the place of the rows
the state describes, so another mod changes or restyles your section with `<Update kind="componentSection"
key="brewery.yeast">`, and a component whose section is written needs no `IInspectable`. Sections are presentation: they
stay out of the registry checksum, so mod sets that differ only in sections still play together.

The screen sees a state only through views. When your own presentation code (an info box of your own, a world layer)
needs more than the section's rows, give the state a **snapshot**: a record of values (numbers, text, ids, registry
entries, never the state or another simulation object) that it makes when asked, by implementing
`IComponentStateView<TView>`; the presentation reads it with `world.View<IComponentView>()?.StateOf<TView>(building,
"brewery.yeast")` (or without the name, the first of the building's components that offers one; any entity's id, and
`StateOf<TView>(ComponentHolder.Player(2), …)` for a player's or the world's):

```csharp
public sealed record YeastView(int Yeast, int Limit);

public sealed class YeastState(int limit) : ComponentState, IInspectable, IComponentStateView<YeastView>
{
    public YeastView View(in ComponentContext c) => new(Yeast, limit);
    // ...
}
```

### Settings

A setting is declared once, where it is read: the attribute on the property (or on the class, for a switch or a value no
property takes) carries its default, its bounds and its description, and the mod set declares it in your mod's settings
stage, which runs before the data stage. A name without a dot becomes `<mod id>.<name>`. The default's type is the
setting's (`bool`, `int`, `float`, `double`, `string`, an enum), on a property the property's; `Min` and `Max` show a
slider, `Choices` (a text that is one of a list) and an enum a combo box. `[StartupSetting]` and `[MatchSetting]` give the
property of a game rule, a named piece or a system the setting's value (a system's when its world is made);
`[UserSetting]` declares a setting your client code reads with `ctx.Settings.Get<T>(name)`. An attribute without a
`Default` only names a setting declared elsewhere (a second property that reads the same one). Simulation code reads a
setting through such a property, never by its name: the SDK builds your simulation assembly with the game's analyzers
(`sdk/analyzers/Sadk.Analyzers.dll`), which make a read by name the error `SADK1003`, and the game runs them over a source
mod's simulation part too. Client code may read by name (`ctx.Settings`). A deprecated name of the surface is the
warning its `[Obsolete]` carries (`SADK0005` for the old slot attributes such as `[Named]`).

```csharp
[OptionsSection("vikings", Title = "!vikings.options", Tab = "game")]          // where the options show them
[SlotImplementation(Setting = "richFisheries")]
[StartupSetting("richFisheries", Default = true, Description = "Fisheries catch more")]
public sealed class RichFisheries(IProductAmountRule below) : ProductAmountLayer(below)
{
    [StartupSetting("fishFactor", Default = 2, Min = 1, Max = 5, Description = "How much more")]
    public int Factor { get; set; }
    public override int Amount(in ProductAmountQuery q) => base.Amount(q) * Factor;
}

[UserSetting("raidWarning", Default = "Message", Choices = new[] { "Message", "Sound", "Off" }, Description = "How a raid is announced")]
public static class VikingsSettings { }
```

The settings your code declares stand in the options in the order of the classes' full names, a class's own before its
properties' (in their order in the source), then by `Order`; in the section of your mod's id unless `Section` names
another. A settings stage of your own (a class implementing `ISettingsStage`, added in `OnLoad` with
`ctx.AddSettingsStage(...)`, run before the attributes) declares settings in code (`Bool`, `Int`, `Float`, `String`,
`Choice`, `Enum`) and places them (`Tab`, `Section`, `Unlisted`): for what no attribute can say. The scope says who owns it: `User` (presentation and input only, local, applies at
once), `Startup` (read during the data stage and by game rules, named pieces and systems, part of the mod set, the host's
values win; a change applies the next time the mods load) and `Match` (part of the match: a new match starts with the
options' value, a network match with the host's, the match keeps it to its end and saves, logs and checksums it:
read through a `[MatchSetting]` property; a change in the options applies to the next match) and `Slot` (a value per
player slot of the match, see below). A setting is labelled by the text key `!<full name>` from your text
tables (a choice by `!<full name>.<choice>`), else by its description.

A **slot setting** (`[SlotSetting]`, `SettingScope.Slot`) has a value for each player slot of a match: a handicap, a computer
player's personality, a start rule per player. Its values are the match set-up's, slot by slot (`MatchSlot.Values`, by the
setting's full name, as text; `slot.WithValue(name, value)`), and a slot without a value of its own has the default. The
set-up keeps them in its saves and logs and takes them to every guest of a room; nothing changes them while the match runs.
A property of a game rule, a named piece, a system or a component's state takes every slot's value, by slot index, when the
world is made: it is an `IReadOnlyList<T>` of the setting's type. A slot setting is no switch and stands in no options
section; a match records its values (in the identity and the checksum) only where a slot holds one that is not the default,
so a match without them keeps the bytes it had. The set-up screens do not show a mod's slot setting yet; the slot list of
`core.game.match` carries values (`slots=human:bavarians;vikings.handicap=80,computer:scots`), and a mod or a map's code
that builds a `MatchSetup` sets them on its slots.

```csharp
[SimSystem("vikings.handicap", After = "core.game.village")]
public sealed class Handicap : SimSystem
{
    [SlotSetting("handicap", Default = 100, Min = 25, Max = 200, Description = "Production in percent")]
    public IReadOnlyList<int> Percent { get; set; } = Array.Empty<int>();      // Percent[slot]
}
```

A setting of type bool also switches a piece of your simulation code on and off: `Setting` on a game rule
(`[SlotImplementation(Setting = …)]`), on any named implementation (a placement rule, a work behaviour, a component type, a carrier's
decision: `[SlotImplementation("vikings.onContinent", Setting = "continents")]`) and on a system
(`[SimSystem("vikings.raids", …, Setting = "raids")]`). While it is false the piece is left out as if your mod had none:
a name it replaces keeps the earlier mod's implementation, a switched-off system does not run, holds no state, saves no
section and is not in the match's record. A rule's or a named implementation's numbers come from setting properties
(`[StartupSetting]`, `[MatchSetting]`: "Game rules", "Named pieces stack"), a system's too. The scope of the setting decides when:

| | startup setting | match setting |
|---|---|---|
| decided | once, when the mods load | for each match, when its world is made, and kept to its end |
| a switch off | the class is not in the mod set | the class is not in that match's stack; a system is not made in that match |
| needs | nothing | something below a switched rule layer or piece (the match with it off runs that); a switched system cannot be replaced (`Replaces`), and a system it replaces ticks again in a match with it off |
| other systems | place them relative to systems that are always there | keep their order in a match without it |
| recorded | the startup settings and the layers, pieces and systems that are in | the match's layers, pieces (with their values) and systems, and the match settings, in the save and the log |
| network | part of the mod set, which the join compares | the host's values go to every peer |

A slot setting's property is decided as a match setting's (for each match, when its world is made); its values travel with
the set-up rather than with the match settings.

The join of a network match compares the mod sets, not anyone's match options: two machines whose options hold other
values of your match settings may play together, both with the host's. A match with every match-switched layer, piece and
system of your mod off checksums as the original's (a match setting a system's property reads enters the checksum by its
value), and the base game uses none of these, so a match without your mod runs as the original.

Where the options show them is yours to choose. The tabs are an open registry: the engine's `display` (window and graphics
quality, effects, performance), `graphics` (landscape, objects, shadows, water), `audio`, `keys` (core.game's camera and
cursor, then the key bindings), `game` (the interface, then the game's and the mods' rules), core.game's `multiplayer`, and
every tab a mod adds with `Tab(id, title)` are equal. `Section(id, title, tab)` opens a section of your own; the settings
you declare after it stand in it, in their order, your user and match settings first and your startup settings under a
note. Sections stand in the order they are inserted (the engine's first, then the mods' in load order; on `keys` the key
bindings come last). A section that names no tab, or one no loaded mod adds, goes onto a tab of your own under your mod's
title, and so do settings declared before any `Section`. Every section is always shown; `Unlisted()` keeps the settings
after it stored but out of the options. A match setting's control sets the value
the next match starts with (the match settings stand under a note that says so); a running match keeps its own. By
attribute the same: `[OptionsTab(id, Title = …)]` adds a tab, `[OptionsSection(id, Title = …, Tab = …)]` a section, a
setting's `Section` names its section and `Unlisted = true` keeps it out of the options (the base game declares its own
settings this way: `CoreGameSettings`, `MainMenuSettings`, `EditorSettings`).

```csharp
[OptionsTab("vikings.sagas", Title = "!vikings.sagas")]           // a tab of your own; other mods may add sections to it
[OptionsSection("sagas", Tab = "vikings.sagas")]
[UserSetting("skaldVoices", Default = true, Section = "sagas", Description = "Skalds sing the sagas")]
[UserSetting("lastSaga", Default = "", Unlisted = true)]           // stored, read by your own screens
public static class VikingsSettings;
```

core.game's options panel shows each setting by a **control kind**: a switch, a list (an enum, choices, offered numbers), a
range (a slider with its typed value) or a free text, chosen by what the setting is. A kind of your own
(`OptionsControlKind`: `Shows(item)` says which settings it takes, `Element(item)` makes its layout element from the options
layout's templates, `Bind(control, item, value)` binds the built control) registered on `OptionsControlKinds.Registry` is
tried before them: `ctx.Register(OptionsControlKinds.Registry, "vikings.runes", new RuneControl())`. The engine's sections
an options item names (`RenderSettings.Shadows`) are registered in `EngineOptions.Sections` (`SettingsSections`).

### Your own node types

Mods may define Godot node types: `public partial class RaidPanel : PanelContainer` with `_Ready`, `_Process`,
signals and exported properties, as in a Godot project. A mode or overlay returns its view (a `Control`, or any node
for 3D) from `Enter`/`Open`; the game shows it and frees it when the mode or overlay goes.

### Layouts and widget kinds (since 0.4)

Every screen builds its layout XML with one interpreter, `UiBuilder` (`Sadk.Presentation.Ui`). An element's `controltype`
is a widget kind: the entries of `UiWidgetKinds.Registry` first (core.game's `sacrificebutton`, `chat`, `avatar` in a match;
core.mainmenu's `mainmenubutton`, `scroller`; yours), then the interpreter's own (`UiWidgetKinds.Base`: `label`,
`picture`, `button`, `comboboxnew`, `listbox2`, `editex`, …). A kind of yours reaches every layout, the original's
included:

```csharp
ctx.Register(UiWidgetKinds.Registry, "mymod.dial", () => new DialWidget());

public partial class DialWidget : UiNode   // or UiButton, UiSlider, UiCombo, … : every engine widget's Setup is virtual
{
    public override void Setup(UiBuilder ui, UiElement e)
    {
        base.Setup(ui, e);                  // its shape and text, as the original's frame
        Notches = e.Int("notches", 0);      // an attribute of your own
    }
}
```

An element's `action="mymod.go?by=2"` sends that intent when the control is pressed (the builder's `Intents`, which the
game's screens set), so a layout patch adds a working button without code. Button styles (a button's `type`) and the fonts
the layouts name are theme data: `ctx.Register(UiButtonStyles.Registry, "40", UiButtonStyles.Default with { Font =
"Chapter_Garamond" })` and `ctx.Register(UiLayoutFonts.Registry, "MyMod_Title", new UiLayoutFont("GaramondHead",
GaramondRole.Head))`; an original number or name registered again replaces the original's in every layout.
`tests/TestMods/UiKindsMod` has one of each, with a layout of its own and an entry of the main menu.

### The open registries

Wherever the game takes parts by name (the map's layers, the HUD's widgets, the info boxes and their actions, a
match's parts, the rich tips, the main menu's conditions, every part of the map editor) there is one shape, a
`Registry<T>` behind a `RegistryKey<T>` on the facade you already know (`HudWidgets.Registry`, `MatchParts.Registry`,
`MapEditorParts.Modes`). The base game registers its own parts through the same calls you use:

```csharp
public void OnLoad(ModContext ctx)
{
    ctx.Register(HudWidgets.Registry, "mymod.btHello", () => new HelloButton(), order: 1000);   // add
    ctx.Register(HudWidgets.Registry, "btSpeed", () => new MySpeedButton(), order: 250);          // replace the base game's
    ctx.Wrap(MapLayers.Registry, "core.game.water", below => () => new Tinted(below()));          // wrap what is there
}
```

- An entry has a name (your own start with your mod's id), an order (lower first; without one the registry's default)
  and an owner, your mod. `after: "name"` or `before: "name"` puts it next to another entry.
- An entry under a name already registered covers that entry while yours stands; `ctx.Wrap` gets the value below and
  returns the one in effect, so several mods' wrappers stack.
- Your entries go with your mod: you keep no handle and need no `OnUnload` for them. `Register` returns a handle for
  the rare part that takes its entry away earlier.
- A class that is one entry can say so itself: `[HudWidget("mymod.btHello", Order = 1000)]`, `[MapLayer("mymod.grid",
  Order = 500)]`, `[WorldLayer(world, name)]`. It is registered when the set loads and made with constructor injection.
- A helper that registers several entries takes `ctx.Registrar`: `SelectionActions.Add(ctx.Registrar, action, boxes…)`,
  `EditorOverlays.RegisterKind(ctx.Registrar, …)`, `MapDataLayers.Register(ctx.Registrar, …)`,
  `EditObjectKinds.Register(ctx.Registrar, kind)`. The map editor's entries carry their id and order themselves:
  `ctx.Register(MapEditorParts.Modes, new EditorModeType(…))`.
- For one match or one open editor only, register in its scope and name your mod:
  `c.Registries.Register(PerformanceHud.Sources, "mymod.load", source, owner: "mymod")` (`MatchContext.Registries`,
  `EditorContext.Registries`); it goes when the match or the editor closes.
- A registry of your own is a key: `public static readonly RegistryKey<Func<Thing>> Things = new("mymod.things");`,
  read with `Things.Current.Entries` (or `c.Registries.Get(Things)` in a match). Other mods register into it the same way.
- What the parts of one renderer, HUD frame or match offer each other is a service by interface
  (`c.Renderer.Services.Get<IFogOfWar>()`, `HudFrame.Services`, `MatchContext.Services`). Wrap or replace one for every
  such scope with an entry: `ctx.Register(MapServices.Registry, "mymod.revealAll", MapServices.Of<IFogOfWar>((renderer,
  fog) => new RevealAll(fog)))`; `HudServices.Registry` and `MatchServices.Registry` take
  `ScopeService<HudFrame>.Of<T>(…)` and `ScopeService<MatchContext>.Of<T>(…)`. Return null to leave the one in place.

`docs/remake/mods.md` §14.5 lists every registry with its key. What is not a registry entry (a shader global, an input
action, an event subscription) is still handed to `ctx.Own`.

### The network session (since 0.4)

What changes the game in a network match is a command (above); the session around it opens for mods as well
(`docs/remake/multiplayer.md` §5).

**Session messages.** A room's or a match's talk outside the lockstep (a vote, a pause request, a ready check of your
own) is a session message: a record of yours, registered with who may send it, that reaches the other players at once
and changes no simulation state.

```csharp
public sealed record PauseVote(bool Yes);

public void OnLoad(ModContext ctx) =>
    ctx.Register(SessionMessages.Registry, "mymod.pauseVote", SessionMessageType.Of<PauseVote>(EventSender.SlotOwner));

// a match part of yours: the network match offers the messages as a service (none offline); the part's undo ends the
// subscription
ctx.Register(MatchParts.Registry, "mymod.votes", c =>
    c.Services.Get<ISessionMessages>()?.On<PauseVote>((vote, slot) => Count(vote.Yes, slot)));

// to everyone, yourself included; Send(message, slot) to one player
c.Services.Get<ISessionMessages>()?.Send(new PauseVote(true));
```

- The record is written by its fields as a command's are (numbers, strings, enums, lists, nested records); a field added
  at the end with a default reads from a peer that does not have it yet.
- `EventSender.SlotOwner`: a player who holds a slot sends it, and the handler gets that slot, taken from the
  connection, never from what the peer wrote. `EventSender.Host`: only the host. `EventSender.Connection`: anyone
  connected. A message its sender may not send, or of a name a peer does not know, is dropped with a notice.
- Handlers run on the main thread in the order the messages arrived. The name is the message's identity on the wire
  (its hash), so start it with your mod's id.

**Links and transports.** A session runs on a link (`INetLink`: the host in the middle, every message stamped with the
connection it came on). The engine's are `NetLinks.Udp` and `NetLinks.Tcp`; yours (another platform's relay, a test
network) is a `NetLinkKind` in `NetLinks.Registry`. Registered under `engine.udp`, it carries the LAN's rooms; under a name
of its own, the headless runner opens it with `--transport=<name>`. Implement `IListeningLink` to name your port and
`IRejoinLink` to give your matches the reconnect and the host change.

```csharp
ctx.Register(NetLinks.Registry, NetLinks.Udp, new NetLinkKind(
    l => MyLink.Listen(l.Address, l.Port, l.AcceptRemote),
    c => MyLink.Connect(c.Host)));
```

A match's commands reach the simulation through a transport (`ICommandTransport`: offline, a replay's, the network
session). Every entry of `CommandTransports.Registry` gets the one chosen and returns the one the match runs on: derive from
`CommandTransportWrapper` to record, filter or delay, return `r.Transport` to stay out of a match.

```csharp
ctx.Register(CommandTransports.Registry, "mymod.recorder", new CommandTransportKind(r => new Recorder(r.Transport)));

sealed class Recorder(ICommandTransport inner) : CommandTransportWrapper(inner)
{
    public override SubmitResult Submit(int sender, IGameCommand command) { Write(sender, command); return base.Submit(sender, command); }
}
```


### The map editor's kinds

The map editor's kinds are entries too, core.mapeditor's registered as yours are (`tests/TestMods/EditorKindsMod` has one
of each):

- **A map format** (`MapFormats.Registry`, `MapFormat`): its flags say what it holds of the remake's additions (`Mods`,
  `Scripts`, `OwnContent`, `EnvironmentAdditions`, `Sections`, `ModEntries`) and whether the original loads its maps
  (`OriginalClients`); `Write` is what Save writes beside the package. File, Set map format offers it, greys out what it
  cannot hold and takes that off the map.

  ```csharp
  ctx.Register(MapFormats.Registry, new MapFormat("mymod.dng", "!mymod.format.dng", 300)
      { About = "!mymod.format.dng.about", Write = save => () => MyFiles.Write(save.Name, save.Package) });
  ```
- **An importer** of File, Import (`MapImporters.Registry`, `MapImporter`): a file to a new map (`MapImported`: the
  session, the report's lines), chosen by a menu entry of yours that emits `core.mapeditor.import` with `id=<your
  importer>`. Build the map with `NewMaps.Create` and `NewMaps.Session`.
- **A brush form** (`BrushForms.Registry`, a class over `BrushForm`): a brush file names it in `form="mymod.ring"`; it says
  whether it uses the tools' radius, the scatter distance and the strengths, draws its cursor and paints (`BrushPaint`: the
  places in the circle with their shares, the original's draws, the brush's entries by category).
- **A shortcut of "Make the map fair"** (`MirrorShortcuts.Registry`, `MirrorShortcut`): a symmetry the hex grid offers
  (`MirrorSymmetry`, `IsValid`) as a picture button; **a row of what Mirror applies to** (`MirrorRowKinds.Registry`,
  `MirrorRow`): a check box and what it does once the copies are down (`MirrorRowApply.PointTo` says where a point lands).
- **A tab of Edit, Environment** (`EnvironmentTabs.Registry`, `EnvironmentTab`): its page, and what fills it after the dialog's own
  rows (`EnvironmentTabParts`: the state, the chosen zone or hour, whether the format holds the remake's additions).
- **A kind of parameters** of a generator or of the logical editor (`GeneratorParameterKinds.Registry`, `LogicParamKinds.Registry`):
  its row; register one under core.mapeditor's id (`"toggle"`, `"choice"`, …) and every parameter of that kind gets your row.
- **A mode or a dialog by attribute**: `[EditorMode("mymod.paint", "!mymod.paint", Order = 900, Icon = …)]` on a class over
  `EditorMode`, `[EditorDialog("mymod.noise", "!mymod.noise.title", Order = 900)]` on a class over `EditDialog`, each with a
  public constructor taking the `EditorContext`; registered for your mod when the mod set loads. A mode with a `Keep` (its options
  kept between sessions) is registered in `OnLoad` with `MapEditorParts.Modes`.

A system of yours whose objects come from a section of the map (`MapSections`) shows them in the editor's world with the
capability `IEditorSetUp` (`Core.Game.Editing`, `[Capability]`): when the world is made, after the players are seated,
`PlaceForEditing` places them as the map has them, with ids of the range the map does not count (`UniqueIds.ForSetUp`,
opened around the call); when the map is exported, `TakeOffMarks` takes off what they mark on the exported grid bits.
core.game's buildings, ships and chests do the same, in tick order.

### Assets and the conversion

The player's installation is converted once into open formats (`docs/remake/assets.md` §4, §6.1). What you put into
`assets\` may be in those formats or in the original's: a raw `.tga` or `.bmp` (read as the `.png` the conversion makes
of it), `.kex` (as its `.glb`, textures found by the original's bare-name rule), `.dds` (BC1 with one-bit alpha becomes
BC7, missing mip levels are completed), ADPCM or float `.wav`, a `.fnt` with its `_00.tga` page, a Windows-1252 text table
under `game\language\<lang>\`, a `.pfx`. Each goes through the same importer the conversion runs (`BaseImporters`), once
per content, so a mod made for the original works as the converted game does. A format of your own gets an importer the
same way: `ctx.AddAssetImporter(new MyImporter())` (an `IAssetImporter`: the extensions it takes, `Import` returning the
files it makes, the asset's own first, which the loader of its extension reads).

The conversion's kinds of jobs are a registry too: a kind of your own converts files
of the installation the base game leaves (or ignores on purpose) into your mod's folder of the conversion (reference
`Sadk.Convert.dll`):

```csharp
sealed class PresetJob(string path) : ConversionJob("mymod.presets:" + path, new[] { path })
{
    public override string Kind => "mymod.presets";
    public override void Run(ConversionContext ctx) => ctx.Write(this, "mods/mymod/" + path + ".xml", ToXml(ctx.Read(path)));
}

ctx.Register(ConversionKinds.Registry, "mymod.presets", new ConversionKind("mymod.presets", 1,
    new PerFileFactory(p => PerFileFactory.HasExtension(p, ".lep"), (_, p) => new PresetJob(p))));
ctx.Register(ConversionKinds.Ignored, "mymod.backups", new IgnoreRule("*.bak", "backup copies"));
```

- Your kinds claim after the base game's, from what those left and from what the base game ignores (`*.lep`, `*.psd`, …:
  `ConversionKinds.BaseIgnored`), less what your own ignore rules take; a kind under a base game's name is left out.
- Raise the version when your kind's output changes: the next conversion runs its jobs again and nothing else.
- Your outputs go to `mods/<your id>/` beside the conversion's `data/`; the record (`conversion.json`) names your mod as
  their owner, and a conversion without your mod leaves them alone.
- Not yet: the game itself runs only the base game's kinds at its start; a loaded mod set's kinds run through
  `Converter.RunAsync(…, registry: ConversionRegistry.Of(scope, mods))` (tools, tests) and their folder is not yet laid
  over the installation (`docs/known-bugs.md`).

A kind of asset of your own, an extension to one of the engine's kinds, what Godot gets for your kind through
`ResourceLoader.Load("vfs://…")`, and an element of your own in the settings files are registrations too:

```csharp
var track = new AssetKind("mymod.track", ".trk");
ctx.Register(AssetKinds.Registry, track.Name, track);
ctx.AddAssetLoader(new AssetLoader<Track>(track, ".trk", s => Track.Read(s.ReadAllBytes())));
AssetKinds.AddExtension(ctx.Registrar, AssetKinds.Texture, ".basis");        // after the kind's own extensions
ctx.Register(VfsResourceFactories.Registry, track.Name,
    new VfsResourceFactory("AudioStream", r => ((Track)r.Asset).Stream));
ctx.Register(GameSettingsSections.Registry, "mymod.mist",
    new GameSettingsSection("mymod.mist", "graphics.xml", doc => doc.Root?.Element("MyModMist") is { } e ? new Mist(e) : null));
// in a layer: rc.GameSettings().Section<Mist>("mymod.mist")
```

### Military flags

Which buildings carry a military flag and what it shows is the original's rule (a building with soldiers and a territory,
or the headquarters: `BuildingRules.HasMilitaryFlag`, S 0055fd00) unless a mod's provider says otherwise:
`ctx.Register(BuildingFlags.Providers, "mymod.flag", provider)` (an `IMilitaryFlagProvider`) in your client part's
`OnLoad`, asked before the original and the last registered first. `HasFlag(type)` claims a building type, `FlagOf(type, inputs)` gives its `MilitaryFlagState` from the
building's `BuildingRenderInputs`, asked whenever the tick records change them (`BuildingRenderInputsChanged`), never per
frame; null leaves it to the next provider. The mod `src/Mods/Archery` gives its archery tower, which holds no
soldiers, the bow flag once it is built:

```csharp
public sealed class ArcheryFlag : IMilitaryFlagProvider
{
    public bool HasFlag(BuildingDef type) => type.Entry?.Key.StartsWith("archery.tower", StringComparison.Ordinal) == true;
    public MilitaryFlagState? FlagOf(BuildingDef type, BuildingRenderInputs inputs) =>
        new(Active: !inputs.UnderConstruction, Soldiers: 0, Bow: true, Military: false, Zone: 0);
}
```

### Info boxes and action buttons

What a click on the world shows is an info box by name (`Core.Game.Rendering.Selection`): the base game's are the
original's (`SelectionKind.Flag`, `SelectionKind.Depot`, ...), each built from its `menuingame.xml` element; the four
action buttons hold actions by name (`GameActions.BuildingDestroy`, ...: the original's action names, which also key the
failure texts `<Name>_<code>` of the layout). A mod registers a box of its own, a layer of the presentation rule
`selection.box` that picks it (`ISelectionBoxRule`; the base game's `CoreGameSelectionBox` is the original's rule), and
actions that send their typed command:

```csharp
ctx.Register<IInfoBox>(InfoBoxes.Registry, "mymod.well", new InfoBox("mymod.well", "infoboxBuildingDefault", () => new WellPart())
{
    Members = new BoxMember[] { new("contWorker", "picture", null), new("worker", "goodbutton", "contWorker") },
    ActionsOf = _ => new[] { GameActions.BuildingDestroy, "mymod.refill", null, null },
});
SelectionActions.Add(ctx.Registrar, new SelectionAction("mymod.refill")
{
    Tooltip = "!mymod.refill", Icon = (5, 1), Command = s => new Refill(s.Target.Id.Value),
}, SelectionKind.Depot);    // registered, and on the store box after its own actions

[SlotImplementation]
public sealed class Wells(ISelectionBoxRule below) : SelectionBoxLayer(below)
{
    public override string? Box(in SelectionBoxQuery q) =>
        q.World.TryGet<IBuildingView>(q.Target.Id, out var b) && b.Owner == q.Local && b.Type?.Key == "well" ? "mymod.well" : base.Box(q);
}
```

The actions a base game's box puts on its buttons are the presentation rule `selection.actions`
(`ISelectionActionsRule`, `SelectionActionsQuery(Box, Selection)`; the base `CoreGameSelectionActions` is the original's
table); a layer changes them for any box of the base game. Both rules run on the simulation thread with the live world
(`[ReadsWorld]`), like the box's own functions. The world hover tooltip asks the sources of `HoverTips.Registry` in their
order (the base game's five, `HoverTips.Settler` .. `HoverTips.Sign`, orders 100 to 500); a source gives a `HoverTip`, or
null to leave it to the next:

```csharp
ctx.Register<HoverTipSource>(HoverTips.Registry, "mymod.hover.well", (in HoverTipQuery q) =>
    IsWell(q.World, q.Cell) ? new HoverTip(q.Text("!mymod.well"), false, EntityId.None) : null, before: HoverTips.Flag);
```

A placement class's presentation (the build menu's tab, the construction overlay's icon, the menu's help text, the info
overlay's lift, the demolition's dust, whether a click next to the anchor picks the building) is a `PlotLook` under the
class's name in `PlotLooks.Registry`; a class of a mod without one shows nothing of its own:

```csharp
ctx.Register(PlotLooks.Registry, "terraces.class.terrace", new PlotLook { Tab = 1, Icon = 1, Lift = PlotLift.Medium });
```

An action added to a box (`SelectionActions.Add(ctx.Registrar, action, boxes...)`, or an entry of
`SelectionActions.BoxActions` for one registered already: `ctx.Register(SelectionActions.BoxActions,
SelectionActions.BoxActionName(box, action), new BoxAction(box, action))`) takes the
button after the box's own. The panel has the original's four buttons; with more actions its half circle grows (the
buttons evenly over the layout's arc, its radius as large as their distance needs), so a fifth action is shown, not
dropped; hotkeys 1..4 and 5..0 press the first ten. `src/Mods/Fleet/Client` adds a dock button to the ship and
sea-route boxes and extends the route box (`ShipBoxPart.ShowShip`) with a choice of every ship on the route.

A box's part (`InfoBoxPart`) reads its content from the world's views in `Update` every frame into its own fields and
writes its members in `Refresh` through the view (`Member`, `SetEntries`, `SetWorker`); keep its buffers, so an open box
makes no garbage. `tests/TestMods/SelectionMod` is a complete example.

To change a box that exists (the base game's or another mod's) without copying it, extend it by name: every shown
instance makes your `InfoBoxExtension`, which runs after the box's own steps. Its `Update` may change the part's content
before the part writes it, its `Refresh` draws over the members, and a click reaches the extensions first (the last loaded
first; return true to take it). Several mods' extensions of one box stack. The base game's boxes open for this:

- the store box (`DepotBoxPart`): its wares (`List`, `SetSlot`), the collection flags (`Flags`), and a good's click
  (`GoodClicked`, before the original's flag toggle; `ClickGood` runs the whole click);
- the military box (`MilitaryBoxPart`): its `Content` (the soldier list, `InfoBoxMilitary.SoldierEntry` and
  `OrderEntry` make entries as the original does), and the soldier list's click (`ListClicked`);
- a good button's indicators: `GoodSlot.NotAvailable` is the original's `goodNotAvailable` icon,
  `UiGoodButton.SetIndicator` shows any picture of the button's template.

```csharp
ctx.Register(InfoBoxes.Extensions, "mymod.marks", new BoxExtension(SelectionKind.Depot, part => new Marks()));

sealed class Marks : InfoBoxExtension
{
    public override void Update(IWorldView world, SelectionTarget target, int local)
    {
        var store = (DepotBoxPart)Part;
        for (int i = 0; i < store.List.Count; i++)
            if (IsMarked(world, target, store.List[i].Good)) store.SetSlot(i, store.List[i] with { NotAvailable = true });
    }

    public override bool GoodClicked(string list, RegistryEntry good) => false;   // true: the click is yours
}
```

A choice among a few values opened at a control is a `UiRadialMenu` (`Sadk.Presentation.Ui`): a ring of round
buttons in the theme's look (the variation `RadialMenuButton`; `GroupFrame` and `MarkedGlow` draw a line around
controls that belong together and a glow around a value set by hand). `src/Mods/WarehouseBan/Client` (a third
state of the store's flags) and `src/Mods/GarrisonSlots/Client` (the military box by slot, with a ring of
levels) are complete examples.

### HUD widgets

The game screen's HUD is the original's `game/ui/layout/menuingame.xml`, and each of its widgets is the code of one
layout element, registered by the element's name (`Core.Game.Rendering.Hud.HudWidgets`). To add a button, add its
element with a patch, then register a widget for that element that builds the button and wires its click:

```xml
<Patch file="game/ui/layout/menuingame.xml">
  <Add xpath="/menuingame"><mymod.btHello template="bt_infomap1" pos="196 20"/></Add>
</Patch>
```

```csharp
sealed class HelloButton : IHudWidget
{
    public void Build(HudWidgetContext hud)
    {
        hud.Under("miniMapBorder", "roundingamebutton");   // or hud.Top(...) under the HUD root, anchored to its corner
        hud.Press(() => hud.Intents.Emit("mymod.hello"));
    }
}
// your client entry's OnLoad:
ctx.Register(HudWidgets.Registry, "mymod.btHello", () => new HelloButton(), order: 1000);
// or, on the class: [HudWidget("mymod.btHello", Order = 1000)]
```

Widgets are built in the order of their registrations, lower numbers first, so a later widget is drawn above an
earlier one. The base game's widgets use 100 to 440, in the order the original attaches them; one that needs another
built first names it as its anchor (`after: "miniMapBorder"` for the buttons on the minimap's border), so a widget of
yours that goes between two by order cannot split a button from its border. A widget can also take a hotkey (`Key`),
update each frame (`Process`) and read the match's events (`Note`, `Flush`). If you register under a base element's name
(`btSpeed`), your widget replaces the base game's until your mod unloads.

What the base widgets reach of one another goes through the frame's services by interface (`HudFrame.Services`):
the minimap is `IMinimapHud`, the message list `IMessagesHud`, the in-game menu `IGameMenuHud`, the quest log
`IQuestLogHud`, the chat `IChatHud`, and so on (`hud.Offer<IMinimapHud>(this)` in a widget's `Build`). A widget that
replaces a base one and offers its interface keeps the others working; one that does not is reported once by each widget
that needs it (`frame.Need<T>(who)`), and what that widget shows through it is left out.

The in-game menu (`cbMenu`) lists the entries of `GameMenu.Registry`, each emitting an intent: the base game's five are
the layout's strings (`!Save`, `!Load`, `!Options`, `!Main Menu`, `!Quit`, orders 100 to 500, `GameMenu.Order`). Add an
entry with its text and intent, replace one by name (give its order), or leave one out with a condition:

```csharp
ctx.Register(GameMenu.Registry, "mymod.report",
    new GameMenuEntry("mymod.report") { Text = "!mymod.report", EnabledWhen = s => s.Offline }, order: 350);
ctx.Register(GameMenu.Registry, GameMenu.Quit,
    new GameMenuEntry(GameMenu.Quit) { LayoutString = 4, OfferedWhen = _ => false }, GameMenu.Order.Quit);
```

The chat's typed commands (offline, the whole line, case-sensitive) are `TypedCommands.Registry` by their line: the
original's five cheats, and yours. A command gets the line, the local player's `Submit` and the match's services
(`IMatchOutcome`, `IMatchCamera`, …):

```csharp
ctx.Register(TypedCommands.Registry, "ShowMeTheMoney", c => c.Submit(new MyGrant()));
```

What a cheat does in the simulation is a named piece (`ICheat`, `Core.Game.Debug`, registry `CheatNames.Registry`): the
command `CheatCommand(name)` runs the cheat of the name for its sender, after the checks all cheats share (offline, an
active sender: `Cheats.Allowed`) and the cheat's own `Validate`. core.game's are `CheatNames.Explore` (`WhatCanEyeSee`) and
`CheatNames.Jackpot` (`ItsLikeAJackpot`), which the commands `CheatExplore` and `CheatJackpot` run; a piece of the same name
replaces one, a piece of a new name adds one. The god mode goes through the same two pieces: its sight is the explore cheat,
and its depots are kept topped up with the goods of the jackpot cheat (`IGoodsCheat.Goods`; a jackpot that is no
`IGoodsCheat` tops up nothing), so a replaced cheat applies to it too. A piece keeps no state (one object serves every match
of the mod set):

```csharp
[SlotImplementation("mymod.cheat.peace")]
public sealed class PeaceCheat : ICheat
{
    public void Apply(World world, int player)
    {
        var table = world.System<PlayerTable>();
        foreach (var p in table.ActivePlayers)
            if (p.Index != player) table.SetRelation(player, p.Index, PlayerRelation.Allied);
    }
}

ctx.Register(TypedCommands.Registry, "GivePeaceAChance", c => c.Submit(new CheatCommand("mymod.cheat.peace")));
```

The message list's kinds are `MessageKinds.Registry` (`Core.Game.Rendering.Messages`), one `MessageKind` per message
type: its icon, the sound when a message of it arrives, the minimap symbol it places, and its entry in the filter's drop-down
(the base game's: the original's eight types and the letter). A message of a type without a kind is not shown. A map
script's request to the interface (`ScriptUi`, by its function name) is handled by the entry of that name in
`ScriptUiHandlers.Registry`; a `ScriptUiHandler` gets the presenter (`Post`, `Submit`, `MinimapSymbols`, the cinematic's
state), the request and its tick:

```csharp
ctx.Register(MessageKinds.Registry, "mymod.message.trade", new MessageKind(9) { Icon = MessageKinds.IconAt(360), FilterEntry = 7 });
ctx.Register<ScriptUiHandler>(ScriptUiHandlers.Registry, "mymod.trade", (ui, u, tick) => ui.Post(u.Text(0), 9, MapPos.None));
```

### The match's screen: camera, HUD, mouse pointer and keys

A client part that needs the running match but no element of the layout registers a **match part**
(`Core.Game.Rendering.MatchParts`): every match calls it once, with the match (`MatchContext`: `World`, `Renderer`,
`Geometry`, `Local`, `View`, `Intents`, `Services`), and disposes what it returns when the match closes. The base game's
own parts are entries of the same registry (`BaseMatchParts`, orders 100 to 800: the feeds, the audio, the map script's
screens, the camera, the autosave and quick save, the session, the build mode, the settings panel, the HUD, the network
info, the end of the game, the day and weather); yours takes the order 1000 unless you give one, so it runs after
theirs. Give an order between two of theirs, or `after:`, to run between them; register under one of their names to
replace that part (an entry that returns null leaves it out):

```csharp
ctx.Register(MatchParts.Registry, "mymod.early", c => Early(c), after: BaseMatchParts.Build);   // before the settings panel
ctx.Register(MatchParts.Registry, BaseMatchParts.QuickSave, _ => null);                           // no F5 and F9
```

The parts share what they make through the match's services: `c.Services.Get<MatchSession>()` (the tick driver),
`Get<BuildController>()`, `Get<MatchHud>()`, `Get<IMatchOutcome>()`. The match's screen is shared through handles you
dispose to give back what you took:

| You write | It is |
|---|---|
| `c.View.TakeCamera(this)` | the renderer's camera (`c.Renderer.Camera`) is yours: the match camera steps aside, the camera setting and the HUD's jumps wait; disposing restores its projection and puts the match camera on the point you left the view at (`c.Renderer.Focus`, which you set with `c.Renderer.SetView(feet, eyeDistance)`) |
| `c.View.HideHud("mymod")` | the HUD hidden (its panels, the selection ring and the placement marker, the pause panel's picture, the mouse pointer); the keys that open panels and the clicks on the world do nothing; `HudRevealed` tells you when the end of the game or the settings panel showed it again |
| `CursorMode.Request("mymod", CursorState.Captured)` | the mouse pointer hidden or captured (`Sadk.Presentation.Ui`); the strongest standing request wins, so nobody undoes another's; never set `Input.MouseMode` yourself |
| `UiCursors.Select(3)` | the mouse pointer's picture: an index of `ui/layout/cursors.xml` (`Sadk.Presentation.Ui`; the original's 0 main, 1 busy, 2 over an own object, 3 the house, which its code never selects); bring your own pictures by patching that file in your mod's layer; `UiCursors.BusyWhile()` shows the clock around slow work |
| `InputActions.Declare("mymod.key", events)` | your key on the keys tab under your mod's title (its text `!mymod.key` in your `assets/game/language/<lang>/`) |

The HUD toggle (F10, `core.game.hud.toggle`) is the base game's own `HideHud`. The mod `src/Mods/FirstPerson`
walks the map in first person on these alone: its view node (`ProcessPriority = WorldRenderer.CameraProcessPriority`)
takes the camera, hides the HUD, captures the pointer and moves on the map's heights (`c.Geometry.HeightAt`, `WaterY`,
`CellAt`), kept out of what the fog of war hides (`c.Renderer.Services.Get<IFogOfWar>().ShowsCell`):

```csharp
ctx.Register(MatchParts.Registry, "firstperson", c =>
{
    var view = new FirstPersonView(c);       // a Node: TakeCamera, HideHud and CursorMode.Request on its key
    c.Renderer.AddChild(view);
    return view.Installed;                   // leaves the first person and frees the node
});
```

A part reacts to what the simulation did with the match's **events** (`c.Events`, `MatchEvents`): every event of the
tick records, in their order, on the main thread after the ticks ran (at most a frame later), after the base game's own
consumers. There a handler changes nodes, the HUD and sounds from what the event says; it is the main
thread's twin of the simulation's `On<T>` above, with the same rule (a handler gets its type and the types derived from
it, in subscription order). Dispose what it returns to
stop; a handler that throws is reported and removed.

```csharp
// the simulation (a system of your mod): in the tick, on the simulation thread
On<BuildingCompleted>(e => { if (IsGuildHall(e.Id)) World.Emit(new GuildHallBlessed(e.Id)); });

// the match (a part): on the main thread
ctx.Register(MatchParts.Registry, "guild.blessing", c => c.Events.On<GuildHallBlessed>(e => ShowHalo(c, e.Building)));
```

`c.Events.OnRecord(r => …)` hands over each tick record whole (its events, motion samples, tick), and `c.Events.Tick` is
the tick of the record being handed out. The base game's own consumers of a record are named entries in the same line
(`MatchEvents.Records`, `BaseRecordConsumers`: the map's changes 100, the messages 200, the quests 300, the HUD 400, the
map script's requests 500, the renderer's feeds 600, the outcome 700, the debug commands 800, the build mode 900); yours
come after them unless you name a place. From your part, put a consumer between two of theirs, wrap one, or replace one:

```csharp
c.Events.OnRecord("mymod.tally", r => Tally(r), "mymod", after: BaseRecordConsumers.Messages);
c.Registries.Wrap(MatchEvents.Records, BaseRecordConsumers.Messages, below => r => { if (!muted) below(r); }, "mymod");
```

Some moments happen thousands of times a second late in a match (a good delivered, a need served, a stroke on a site:
their doc comments say "made while wanted"). The simulation makes their events only while something wants them
(`World.Wants<T>`), so a match without a listener pays nothing for them: a handler of `On<T>` on either side wants its
type by itself, and a record consumer that reads such an event from the records says so with `c.Events.Want<T>()`
(dispose it to stop; in the simulation and in a tool `World.Interest.Want<T>()`):

```csharp
var wanted = c.Events.Want<GoodDelivered>();
c.Events.OnRecord("mymod.deliveries", r => { foreach (var e in r.Events.Span) if (e is GoodDelivered d) Count(d); }, "mymod");
```

The moments made while wanted: the economy's `GoodDelivered`, `NeedServed`, `DepositHarvested`, `DepositSown`; the
village's `BuildingOccupied`, `BuildingTerritoryChanged`, `OrderUnserved` and `OrderSupplierFound`, `GoodsSpilled`,
`ConstructionStroke`; the military's `SoldierKilled`, `AttackStarted`, `BuildingConquered`; the navy's
`ShipConditionChanged`; the players' `PlayerLockChanged`. Each doc comment names the original's code path it comes from.
A moment is an edge, never a condition repeated: `OrderUnserved` comes once when an order begins to wait without a
supplier, `OrderSupplierFound` (or the order's `SettlerOrderRemoved`) when it stops, so a view of the waiting orders keeps
itself from the events; `VillageSystem.UnservedOrders` and `SettlerOrder.IsUnserved` hold the same state in the
simulation, saved with the match (read them after a load).

`c.Events.OnFrame(name, f => …, owner)` runs once a frame after the frame's records (`MatchEvents.Frames`: the base
game's answers 100, map changes 200, HUD 300). Everything registered there goes when the match closes. The match's own
panels and widgets read their events the same way (`Note`, `Flush` above).

The settlers are drawn from the records alone, never from a read of the world per frame (docs/remake/sim-boundary.md
§4.4), and a mod that draws or follows settlers can do the same. A settler's `MotionSample` carries, while its step runs,
its rough path's `PathCount`, `PathIndex`, `PathStart` and `PathTarget`; `SettlerPathChanged.Cells` holds the cells of a
walk that follows no street; `SettlerRenderInputsChanged` comes after the tick for every settler whose
`SettlerRenderInputs` changed (the look-at cell, the ship it waits for, a soldier's opponent and presence in its building,
a builder's site, a worker's work target, deposit, behaviour trait and animation speed, a carrier's street, the speed
effect), and in a loaded settler's announcement. These come with the record, not to the simulation's `On<T>`: they state
what the tick left.

The rest of the world is drawn the same way, and each of these comes after the tick, in the build's record of a new or
loaded game, and after a command between two ticks, only where the value changed:

- `PackageHolderChanged(package, holder)`: where a good is (lying, with its carrier, aboard its ship).
- `SiteStockChanged(building, goods)`: the goods a building site holds, for its pile.
- `BuildingRenderInputsChanged(building, inputs)`: a building's `BuildingRenderInputs` (the cell of its entrance flag,
  occupied, the territory active, the flag's soldiers, the wanted soldier kind, the zone, a catapult's running shot, under
  construction, its buff tests).
- `ShipRenderInputsChanged(ship, inputs)`: a ship's state and, on the slipway, its two remaining-work values.
- `ShipRouteServedChanged(route, served)`: whether a sea route has a living ship (its buoys' fire).
- `DepositGrowthChanged(deposit, growth, growthPerTick, depletedTicks, depletedPerTick)`: a deposit's growth and removal
  counter as a course. Step your copy once per tick record (`growth = growthPerTick + growth` as a `float`,
  `depletedTicks += depletedPerTick`) before you apply the record's events; an event comes only where the deposit leaves
  the course, so a field that grows for a thousand ticks sends two. `DepositShown` starts a course that stands.
- An animal's `MotionSample` is in a record once after it appears, while it walks and once when it stops; a ship's and a
  settler's as before.
- `HarbourLinked` names the flag of a harbour, also in a loaded game's build record; `SacrificeState.RemainingTicks` and
  `SacrificeEffectApplied.Definition` say what a running sacrifice's picture needs.

A system of your mod announces what its own drawing needs the same way: implement `IRenderInputSource`, compare with what
you announced last (keep that outside your saved and hashed state, and forget it in the entity's `Added`, so a loaded
or re-announced entity is announced anew) and `World.Emit` an event per difference; `AnnounceRenderInputs` runs after
every tick's systems, so it may only read. A world that is ticked without it ends in the same state.

What the interface shows all the time is asked as a standing question instead of read per frame: `PlayerGoodBalance`
(a player's stock of a good and its trend, the goods bar's figures) is answered with each publication
(`WatchedAnswer<TQuery, TResult>`, `ISimHost.Watch`).

#### What a part reads of the world

The main thread of a match reads no live world (docs/remake/sim-boundary.md §4.4): the simulation runs on its own thread, and
a read beside it would see half a tick. `c.World` (and `ISimHost.World`) on the main thread is what that thread has:

| You need | Take it from |
|---|---|
| the match's fixed values | `c.World.Setup`, `.Registry`, `.Config<T>()`, the rules and match settings |
| a cell's ground, owner, objects, build icons, fog | `c.World.Map` (`c.Grids`): the grid mirror, current with the frame shown |
| the players (tribe, team, name, colour, state) | `c.Players` (`PlayerRoster`, `PlayerRow`) |
| the map's name, type and starts | `c.MapInfo` |
| what happened | `c.Events` (the tick records' events, with what each carries) |
| anything else, once (a click, a panel that opens) | `c.Ask(world => …, answer => …)`, or a query type `c.Ask(new MyQuery(…), answer => …)`; from a selection action `selection.Ask` |
| anything else, while it is shown | a standing question: `WatchedAnswer<TQuery, TResult>` / `ISimHost.Watch` |
| an info box's content | the box's `BoxContent.Read`, which already runs on the simulation's thread |

Any other read of `c.World` there (`View<T>()`, `TryGet`, `Query`) throws and names this table. The function you hand to
`Ask` runs on the simulation's thread between two ticks: it reads what it likes of the world, changes nothing, touches no
Godot object and returns plain data (numbers, keys, records of them), never a view or an entity; `answer` runs on the main
thread with a later frame (at once where no simulation thread runs: `thread=false`, the map editor, a test's host). A
function of yours that reads the world for such a question carries `[ReadsWorld]`, so the reader and the repository's test
see where it may be called:

```csharp
// a match part, on the main thread: the walls near the walker from the grid mirror, a building's owner by a question
if (c.World.Map is { } map && map.ObjectAt(cell, EntityKind.Building) is { IsValid: true } id)
    c.Ask(world => world.TryGet<IBuildingView>(id, out var b) ? b.Owner : -1, owner => label.Text = OwnerName(owner));
```

The shipped mods keep this rule under a test (`ClientBoundaryTests.TheModsInterfaceCodeReadsNoLiveWorld`): outside the
types of the simulation's side (a system, a rule's layer, a piece, a command, a component's state), which run on the
simulation's thread anyway, a mod's code reads the live world only in a question, in a `[ReadsWorld]` function or in a
function that is handed the world. `src/Mods/SadkMcp` shows the pattern for a tool that waits for its answer
(`PlayerTools.Seen`), `src/Mods/Fleet` a box content and a selection action.

### Sounds and music

The run's audio is `AudioService`, a service of the set (`ctx.Services.Get<AudioService>()` from `OnLoad` on, a constructor
parameter of your classes) and of a running match (`c.Services.Get<AudioService>()`, beside the match's `MatchAudio`); the
mod set's `SoundSystem` is under it once the set has loaded (`AudioService.System`). Play by name or record id (`PlayUi`,
`Play3D`, `AddEmitter`, `MenuMusic`, the `Playlist`); the sounds themselves are `sound` records of the data stage (`sn_*` in
Lua) and their files assets. The whole audio system is marked: the players (`EffectChannels`, `SoundEmitterManager`,
`UiSoundPlayer`, `MusicPlayer`, `SoundPlaylist`, `VoiceOverPlayer`, `SoundLoops`), the table (`SoundLibrary`), the buses
(`AudioBuses`), the original's arithmetic (`AudioMath`) and the output (`ISoundOutput`, `GodotSoundOutput`). Its decisions are presentation rules (above, "Game rules") whose base is the
original's, core.game's `CoreGame…` classes:

- `audio.audible` (`IAudibleRule`, base `CoreGameAudible`): whether a positional effect starts at all (`Play3D` S 0056a2f0:
  not above game speed 3 unless it loops, only within the record's cut-off of the listener). Asked once per effect, before
  its variant is drawn.
- `audio.emitterTarget` (`IEmitterTargetRule`, base `CoreGameEmitterTarget`): the volume an ambient emitter's channel fades
  to (S 0056bab0: full within the record's `distance2D`, nothing at twice that, faded over 80 units of height). Which
  emitters play (the four nearest distinct sounds) stays the sound system's.
- `audio.ducking` (`IDuckingRule`, base `CoreGameDucking`): a channel's volume while a cinematic ducks the sound (S 0056a0b0:
  a `Sound` effect and the emitters at a quarter, the music at its volume divided by 4); interface sounds, voice and loops
  are never asked.
- `audio.pickTrack` (`ITrackPickRule`, base `CoreGameTrackPick`): the playlist's next track, a melody (its tribe becomes the
  group) or the group's percussion (S 0056e190: a random tribe's melody, then that tribe's percussion), drawn from
  `TrackPickQuery.Random`, the sound system's presentation stream.
- `audio.battleMusic` (`IBattleMusicRule`, base `CoreGameBattleMusic`): when the battle loop is forced over the playlist
  and when it lets go (S 0078c0e0: forced at the first fight, released 20 real seconds after the last).

```csharp
[SlotImplementation]                                    // in your client assembly
public sealed class NearOnly(IAudibleRule below) : AudibleLayer(below)
{
    public override bool Audible(in AudibleQuery q) => base.Audible(q) && q.Listener.DistanceTo(q.Position) < 120f;
}

[SlotImplementation]                                    // no constructor taking the contract: it replaces the pick
public sealed class OnlyMyTribe : ITrackPickRule
{
    public TrackPick Pick(in TrackPickQuery q) =>
        q.Melody ? (q.Melodies.TryGetValue(4, out var m) ? new TrackPick(m[q.Random.Next(m.Count)], 4) : TrackPick.None)
                 : (q.Percussion.TryGetValue(4, out var p) ? new TrackPick(p[q.Random.Next(p.Count)], 4) : TrackPick.None);
}
```

The interface's sounds are roles (`UiSounds.Click`, `.Dialog`, `.Cancel`, `.Message0`, …; `UiSounds.Play(role)`), whose sounds
core.game's `audio/ui.xml` names (`<Sound role="click" sound="uiClick0"/>`): patch a role there to change what every button
sounds, or add a role of your own; `sound=""` silences one, and a string that is no role plays the sound of that name.

Every sound that starts is a `SoundStarted` (the player, the record, the file, the place) for the consumers of
`SoundEvents.Started`, a registry: one registered in `OnLoad` hears the menus, the matches and the editor, one registered in
a match's scope only that match; both go with their mod.

```csharp
ctx.Register(SoundEvents.Started, "mymod.captions", e => { if (e.Player == SoundPlayerKind.Effect) Caption(e.Name); });
```

### The UI's look

Every screen takes its look from one Godot theme, merged from each layer's `ui/theme.tres`: the engine's first, then
the mods' in load order, each over the ones below. Make yours in Godot's theme editor and keep only what you change
(a colour of `Heading`, `Button`'s styleboxes) or add (a type variation of your own); a relative path in it names a
file next to it in your `assets\ui\`. Your controls take the engine's styles by name, through
`Sadk.Presentation.Ui.ThemeVariations` (`Heading`, `Note`, `Dialog`, `Hud`, `ListColumn`, ...):

```csharp
var title = new Label { Text = "!mymod.title", ThemeTypeVariation = ThemeVariations.Heading };
```

A theme stops at a `CanvasLayer`: a layer of your own (a HUD over your 3D view) starts with
`UiTheme.Root("Ui")` and gets its controls under that root.

Headings and menu entries take the original's three Garamond roles (Head, Chapter, Subline) through
`Sadk.Presentation.Ui.UiFonts`; the player chooses whether they are drawn in the vector font (Instrument Serif, in the
original's embossed look) or in the original's bitmap fonts:

```csharp
var title = UiFonts.Style(new Label { Text = "!mymod.title" }, GaramondRole.Head);
var entry = UiFonts.Button("!mymod.start");             // a menu entry: Chapter role, no box behind the text
```

The roles' fonts, sizes, colours and stroke widths are the theme variations `GaramondHead`, `GaramondChapter` and
`GaramondSubline` in the engine's `ui/theme.tres` (with `garamond_*` items for the emboss, outline and shadow), so your
`ui/theme.tres` can change them; a variation of your own based on one of them restyles only your labels
(`UiFonts.Style(label, GaramondRole.Head, "MyTitle")`).

### Shaders for the world

The world's fog has the map's background colour and the player's choice of curve (Options, Graphics: smooth, Godot's
own, or linear on the view depth as in the original). Every shader of the engine and the base game writes it itself
through Godot's `FOG` output; do the same in a world shader of yours:

```glsl
#include "vfs://shaders/sadk/fog.gdshaderinc"

void fragment() {
	// ... your ALBEDO, ALPHA ...
	FOG = sadk_fog(VERTEX, CAMERA_VISIBLE_LAYERS);
}
```

A material that writes no `FOG` (a `StandardMaterial3D`, or a shader of yours without the line above) still gets fog:
Godot's own, in the same colour and over the same distances. That is exactly the smooth curve; with the linear one
chosen it reads slightly differently at mid distance. Additive effects (glows, sparks)
are not fogged in the original: give them `render_mode fog_disabled;`. The shared includes under `shaders/sadk/`
(light, shadow, gamma, reflection) are the engine's and may be replaced by a mod like any other file.

### Ground looks

A ground look is how a texture is drawn: an entry of `shaders/terrain/types.xml` with the shader of its opaque pass and of
its blend pass. A texture (`terrain_static_data.xml <Pattern>`) names its look in `type`. The base game's seven looks are
numbered 0 to 6 (plain, under water, swamp, specular, lava, flowing lava, ice); yours has a name that begins with your mod's
id, and the game gives it a number when it loads, after every numbered one, so your looks and another mod's or a map's never
meet. Add it with a patch (or with a `types.xml` of your own, which is merged into the base game's):

```xml
<!-- patches/looks.xml -->
<Patches>
  <Patch file="shaders/terrain/types.xml">
    <Add xpath="/TerrainTypes">
      <Type name="mymod.glow" title="Glowing moss"
            solid="shaders/terrain/mymod/glow.gdshader" blend="shaders/terrain/mymod/glow_blend.gdshader"/>
    </Add>
  </Patch>
</Patches>
```

```xml
<!-- assets/game/settings/terrain_static_data.xml: a texture with the look -->
<terrain_static_data><Patterns>
  <Pattern name="mymod.moss" texture="game/map/textures/mymod/moss.dds" texScale="0.1 0.1" type="mymod.glow"/>
</Patterns></terrain_static_data>
```

`mirror="true"` makes the look read the planar mirror (as the ice; add `<Reflection mode="ScreenSpace" solid="…" blend="…"/>`
for the screen-space reflection), `environmentCube="true"` gives it the sky's cube map as `env_cube` with `has_env_cube` (as
the swamp). A `<Type id="2" …>` replaces a base look for every texture that has it.

A look's shader is a wrapper around four parts: the terrain's shared part, your **type part**, a light part and a pass.
Keep `shader_type` on the first line (the terrain on the graphics processor defines `TERRAIN_GPU` after it); the blend wrapper
adds its render mode and `TERRAIN_BLEND_PASS`:

```glsl
// assets/shaders/terrain/mymod/glow.gdshader            (glow_blend.gdshader: the same with the two blend lines)
shader_type spatial;
// render_mode blend_mix, depth_draw_never;               the blend wrapper's two lines
// #define TERRAIN_BLEND_PASS
#include "vfs://shaders/terrain/mymod/glow.gdshaderinc"
#include "vfs://shaders/terrain/light/diffuse.gdshaderinc"   // or light/specular
#include "vfs://shaders/terrain/passes/solid.gdshaderinc"    // passes/blend in the blend wrapper
```

The type part defines two functions; start from a base look's (`shaders/terrain/types/*.gdshaderinc`):

```glsl
// assets/shaders/terrain/mymod/glow.gdshaderinc
#include "vfs://shaders/terrain/common.gdshaderinc"

// the picture's texture coordinate; uv = the world x, z through the texture's texScale, p = the point (the original's axes)
vec2 terrain_uv(vec2 uv, vec3 p) { return uv; }

// the lit colour (returned) and what replaces it after the light (emission); rgb, alpha = the picture's sample,
// nm = the normal map's sample, color = the vertex colour (the under-water tint), cam = the eye
vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	float wave = 0.5 + 0.5 * sin(sadk_time * 1.5 + (p.x + p.z) * 0.35);
	emission = sadk_lin(vec3(0.15, 0.75, 0.55) * (0.25 + 0.35 * wave));
	return sadk_lin(rgb * vec3(0.55, 0.95, 0.85));
}
```

- **Read the layer, not the material.** The terrain is drawn on the graphics processor with one material for many textures:
  a texture's values come in `layer` (its scales, specular and parallax values) and its pictures through
  `terrain_layer_normal_tex(layer, uv)`. The material's own `diffuse_tex`, `normal_tex` and `tex_scale` are there only when a
  single texture is drawn on its own (the map editor's test patch), so a look that reads them looks right there and wrong on
  the map.
- Colours are computed in gamma space and handed over through `sadk_lin`, as the original's shader computed them.
- A mirroring look calls `sadk_reflect(view, sadk_from_d3d(p), vec3(0.0, 1.0, 0.0), offset)` and draws its own colour where the
  result's `a` is 0 (no mirror drawn); its wrappers include `vfs://shaders/sadk/reflection_planar.gdshaderinc` (and
  `reflection_ssr` in the screen-space pair) before the type part.
- **Try it in the map editor**: Edit, Ground looks starts a look from any look of the table, compiles it while you type (for the
  terrain on the graphics processor too), lists the errors by your lines and draws a texture through it on the ground. A look
  made there belongs to the map; for a mod, copy its type part into your files.

### Player colours (since 0.3.1)

A player's colour index picks a colour in the world (flags, borders, clothes) and one in the interface (names, curves). The
original's eight come from the installation; core.game's `visuals/player-colours.xml` adds yellow, pink, light green and
brown after them, so twelve players can each have their own. Your mod's file of the same path changes or adds colours by
index (an index below 8 replaces the original's):

```xml
<PlayerColours>
  <Colour id="12" world="0.1 0.3 0.2" interface="0.3 0.8 0.5"/>
</PlayerColours>
```

Every colour button runs through the whole palette. In code, `Core.Game.Rendering.PlayerPalette.Of(renderContext)` gives
`World`, `Interface`, `Count`, `Of(index)` and `InterfaceOf(index)`. A map saved in the Original format may use only the
first eight (Check map says so).

### Harmony patches

Every patch your mod makes through Harmony is reported: one line per patch in the log, and so in `Sadk.Headless
validate-mods` (which prints the load's log; it loads no client code, so a client assembly's patches show in the game's
log only):

```
harmony promo: prefix Core.Game.Military.Barracks.SoldierTraining.CanStart(Sadk.Engine.Registry.RegistryEntry, Core.Game.MapScript.JobLocks) [unmarked, simulation]
harmony left: transpiler Core.Game.Military.Barracks.SoldierTraining.UpdateInputRequests() [unmarked, simulation]
harmony right: transpiler Core.Game.Military.Barracks.SoldierTraining.UpdateInputRequests() [unmarked, simulation]
harmony warning: 2 transpilers on Core.Game.Military.Barracks.SoldierTraining.UpdateInputRequests() (left, right)
```

The line names the mod (the one whose code holds the patch method), the kind of patch, the patched method and where it
stands. Two transpilers on one method are a warning: each rewrites the code as it finds it. On the mods screen a loaded
mod that patches has a badge (how many patches, how many of them on simulation code) and the list of its patches under
it. A patch made after the load, in a match, is caught when the match's world is made and logged with `(patched later)`;
one taken back, with `(patch removed)`.

**Surface.** `marked`: the method carries `[ModApi]` (directly, through its type, or as the override or implementation
of a marked member): it stays as it is across versions (below, "The supported surface"). `unmarked`: public but not
marked, it may change in any version. `non-public`: internal, private or protected, it may change at any time. A patch on
an unmarked or non-public method is a request for a seam: ask for a rule, a named piece, an event or a mark.

**Simulation or presentation.** A patched method counts as presentation code only when it is in Godot, in an assembly
that references Godot, or in a mod's client assembly. Everything else, the engine, the base game's simulation, .NET and
the libraries included, counts as simulation code: a patch wrongly counted as simulation only costs a line in the match's
identity, one wrongly counted as presentation would let two players' matches part.

**A client-only mod that patches simulation code counts as a simulation mod.** It is marked on the mods screen and in
the report (`harmony <id>: patches simulation code without a simulation assembly, so it counts as a simulation mod`),
not refused. Patches on simulation code enter the match's identity and the join hash, so peers whose simulation patches
differ refuse each other.

**Patch simulation code in `OnLoad`** (or your client entry's `OnLoad`), with `ctx.Harmony` or a Harmony instance of your
own: the load takes your mod into the match set and hashes its code (its client code too when it patches simulation
code), and a headless host, which loads no client code, refuses a peer whose client assembly patches the simulation. A
patch made later still enters the match's identity by its target, kind and owner, but not by your code, and is logged
with a warning; a world made while your patch is being made may or may not see it. Your patches are taken back when your
mod unloads, from your own Harmony instances too.

**When the simulation throws**, the log, the match's report on the screen and the headless runner name the mods whose
patched methods or patch code are on the exception's stack, then every patch of the set on simulation code:

```
patched code on the failure's stack: promo (Core.Game.Military.Barracks.SoldierTraining.CanStart(Sadk.Engine.Registry.RegistryEntry, Core.Game.MapScript.JobLocks))
the mod set's patches on simulation code (1):
  harmony promo: prefix Core.Game.Military.Barracks.SoldierTraining.CanStart(Sadk.Engine.Registry.RegistryEntry, Core.Game.MapScript.JobLocks) [unmarked, simulation]
```

A failure with no patched method on its stack still lists the set's simulation patches; a set without patches adds
nothing. Your own screen gets the same from `ctx.PatchersOf(exception)`.

## Your mod in a map

A map made in the map editor can bring your mod with it. Its author chooses per mod, under Edit, Mods of this map:

- **carried**: the package holds a copy, as a release of the mod has it (no `obj/`, no built parts of a source mod), and every player of
  the map has the mod without installing it;
- **required**: the package names the mod and the versions that do, and a player without it is told which mod to install.

The mod is loaded for the map alone, after the player's own mods, and leaves with it. A player who has it installed in a version the
map accepts uses their own copy.

- `<Transfer>forbidden</Transfer>` in `mod.xml` keeps your mod out of packages: a map can then only require it.
- Give the mod a new version with every change of its content. The versions a map accepts are a range (`^1.2`: from 1.2, before 2.0),
  so a map goes on with your later versions as long as the first number stays.
- **Players are asked before your code runs** from a map, once per content. A mod with only definitions, assets and patches is not asked
  about, so keep a tribe, a building or a texture that needs no code in a mod without assemblies and sources.
- A player who declines plays the map without the mods that have code: what is theirs is left out of the world and named in the match's
  messages. A player whose tribe is missing keeps the match from starting. In a game with other players everyone runs the code, and who declines
  does not join.
- The mod is loaded and unloaded while the game runs, more often than from the mods screen. Keep no object of it where the engine
  outlives it: take handlers off in `OnUnload`, or register through the `ModContext`, which takes everything back. The log names a mod
  that stayed loaded.
- A save records each mod's id, version and content hash, and says so when it is loaded with others.

A mode of your own that shows or plays a map says which one (`IMapMode`), and the map's mods are loaded before it is entered;
`ctx.Maps!.Look(map)` tells what a map brings and needs, for a list of maps. `ctx.EnteredMap` is the map the game is in.

## A map's script

A map can have a script of its own: quests, messages, what happens when, who wins. It is written in C#, part of the map and
not a mod: it comes with the map's file, runs for matches on that map and is gone after them. The map has to be in the Remake
format. Who plays somebody else's map is asked once before its script runs.

**Where to write it.** In the map editor, Edit, Scripts…: **New script** writes a first one that already works; **Edit** opens the
file, **Open the project** the whole folder in an editor for C#, which then completes and explains everything below (the .NET 10
SDK is needed for that, not for playing). Save the file, start a test play in the map editor, see what it does, change it.
Nothing has to be built: the game compiles the files itself, and **Check** lists its errors with file and line.

A script is one class that derives from `MapScript`; further files may hold classes it uses. A mod may offer scripts a base
class of its own, derived from `MapScript`, with the namespaces they see and the methods that take a method by name:
`ctx.MapScripts.AddBaseClass(typeof(RaidScript), "AfterRaid")` and `ctx.MapScripts.AddUsing("Vikings.Scripting")` in its
`OnLoad` (core.game registers `MapScript` and its namespaces the same way).

<!-- map script: run by MapCodeTests -->
```csharp
// Hold the bridge against five waves, while the neighbours help with three huts.
public sealed class Valley : MapScript
{
    // [Saved]: a saved game keeps it
    [Saved] int waves;
    [Saved] List<int> strengths = new();

    protected override void OnStarted()
    {
        AddQuest("Hold the bridge", Place("bridge"));      // a point named in the map editor
        AddQuest("Three woodcutters", main: false);
        ForbidBuilding(0, "mill");

        Every(20, SendWave);                               // seconds
        for (int hut = 0; hut < 3; hut++) After(10 + 10 * hut, Help, hut);
        When(HasThreeWoodcutters, WoodIsSafe);
        On<BuildingCompleted>(SomethingWasBuilt);
    }

    void Help(int hut)
    {
        var castle = Buildings(0, "castle")[0];
        if (FindPlace(0, near: castle.Cell, radius: 20, PlaceSize.Small) is { } place) BuildManned(0, "woodCutter", place);
    }

    void SomethingWasBuilt(BuildingCompleted e)
    {
        if (World.Building(e.Id) is { } built && built.Is("woodCutter")) Tell(built.Owner, "The neighbours have built a hut", built.Cell);
    }

    bool HasThreeWoodcutters() => CountBuildings(0, "woodCutter") >= 3;

    void WoodIsSafe()
    {
        GetQuest("Three woodcutters").Finish();
        GiveGoods(0, "wood", 10);
    }

    void SendWave()
    {
        waves++;
        strengths.Add(RandomNumber(1, 100));
        TellAll("They are coming!", Place("bridge"), $"wave {waves}");
        GetQuest("Hold the bridge").Progress = $"{waves}/5";
        if (waves < 5) return;

        Cancel(SendWave);
        GetQuest("Hold the bridge").Finish();
        Win(0);
    }
}
```

**What the game calls.** `OnStarted` once, when the match begins; `OnLoaded` then and after every load; `OnTick` ten times a
second; `OnCinematicDone`, `OnSacrifice` and `OnInterface` when those things happen. Everything else the script asks for:

| | |
|---|---|
| `After(60, SendHelp)` | once, in 60 seconds of the match's time |
| `Every(60, SendHelp)` | every 60 seconds, until `Cancel(SendHelp)` |
| `When(BridgeIsOurs, OpenTheGate)` | once, as soon as `bool BridgeIsOurs()` is true |
| `On<BuildingCompleted>(SomethingWasBuilt)` | each time it happens, until `Cancel`; every event of the simulation (the types derived from `SimEvent`); a method for a base event (`EntityRemoved`) also gets the events derived from it (`BuildingRemoved`) |
| `After(60, SendHelp, 3)`, `Every(…)` | with a number for the method: `void SendHelp(int player)` |

They take a **method of the script by its name**, not a piece of code in place (`() => …`): a saved game writes the name down and
finds the method again, and `Cancel` and `IsWaiting` know it by the same name.

**What there is to use.** Players are their slots, 0 to 7. Buildings, goods, settlers and sacrifices are named by the keys of the
game's data (`"woodCutter"`, `"wood"`; `definitions.md` lists what they are made of, the asset browser shows them); a wrong name says which one comes close. The base class has

- places: `Place("bridge")`, `Places("wave")`, `Distance`, `OwnerOf`, `FindPlace`, `Explore`, `AreConnected`;
- quests: `AddQuest`, `GetQuest`, and on a quest `Finish`, `Fail`, `Progress`, `Hide`, `Show`, `Remove`; `DecideByQuests` lets the main
  quests decide the match;
- what the players are told: `Tell`, `TellAll`, `SendLetter`, `ShowBook`, `ShowTutorial`, `PlayCinematic`, `MarkOnMinimap`;
- the end: `Win`, `Lose`, `IsPlaying`, `HasWon`;
- buildings and streets: `Buildings`, `BuildingAt`, `Build`, `BuildManned`, `Destroy`, `GiveBuilding`, `SetProduction`, `BuildStreet`,
  `ForbidBuilding`, `ForbidSoldier`;
- goods: `CountGoods`, `GiveGoods`, `TakeGoods`, `CountProduced`; the land: `AddDoodad`, `AddDeposit`, `AddChest`, `ChangeGround`;
- ships and settlers: `Ships`, `AddShip`, `SendShip`, `SinkShip`, `AddSettler`, `SettlerAt`, `SendNpc`;
- the players among each other: `SetTeam`, `GiveEverything`, `IsAttacking`, `HasReached`; `Computer(1)` with `Attacks`, `Expands`,
  `Spare(0)`; sacrifices: `AddSacrifice`, `IsSacrificeRunning`;
- chance: `RandomNumber(1, 6)`, `Chance(30)`; for yourself: `Log("…")`, a line in the game's log.

`World` leads to everything else a mod's simulation code can reach (below, "The supported surface"). Texts may be keys of the
map's own text files (`locale/<language>/map.txt`), so that every player reads them in their language.

**A saved game** keeps the members marked `[Saved]` (numbers, texts, cells, ids, lists and dictionaries of them, and classes of yours
whose members are marked), the waiting `After`, `Every`, `When` and `On`, the quests and what was forbidden. A loaded match
makes a new object, gives it what was saved and calls `OnLoaded`. A member without `[Saved]` has its first value again; keep a building
by its `Id`, not itself.

**Every computer of a match runs the script**, and all must do the same. So no `new Random()`, no clock, no files, no `async` or
threads, no static fields, no walk through a `Dictionary` or `HashSet` in its own order; the compiler warns of each and says what to take instead.
For the same reason nothing says who sits at this computer: `HumanPlayers` are the people of the match.

**When something goes wrong**, the method ends there, the match goes on, and the message list and the log name the file and the line, once. A
script that does not compile starts no match.

**What a script cannot have** are the things that are fixed before a match starts: game commands, systems, rules, new buildings and
goods, Harmony patches. Put them into a mod and let the map carry it (Edit, Mods of this map); the script then uses the mod's
types as well.

## The supported surface

Every type of the game is public, so your mod can reach anything (and change it with Harmony where it must). The part
you can rely on across versions carries `[ModApi]` (`Sadk.Engine.ModApiAttribute`, shown on the declaration in your
editor; declared in `Sadk.Formats`, the bottom of the engine, so format types such as the save sections' readers can be
marked, and forwarded from `Sadk.Engine`, so a mod built against an older engine still finds it): a change to a marked
type or member is a breaking change and is named in the release notes. A mark on a type covers its public members. Anything
unmarked may change in any version without notice; if your mod needs it, ask for it to be marked. A type that a marked
member names in its signature (a parameter, a return or property type, a base type) is marked as well, or it is on the
written list of exceptions that `ModApiSurfaceTests` keeps (`tests/Sadk.Tests/Repository/ModApiClosureExceptions.txt`,
each with its reason): that list only shrinks. The repository keeps the whole marked surface, one line per signature, in
`src/Sdk/api/modapi.txt`, and every break of it, with what to use instead, in `src/Sdk/api/breaking.md`.

**Versions.** The engine, `core.game` and `core.mainmenu` share one version, the game's (`EngineInfo.Version`).
It stays below 1.0 until multiplayer with mods is done, and while it does, a break of the marked surface raises the minor
(0.2 → 0.3) and an addition only the patch (0.2.0 → 0.2.1). So `<Requires id="core.game" version="^0.2"/>` takes every
version that only adds and refuses the first that may break your mod; when it comes, check the release notes, rebuild,
and raise your range. From 1.0 on the major counts for breaks and the minor for additions, as usual.

**Since.** A mark added after 0.2, the first versioned release, names its version, `[ModApi(Since = "0.3")]`, shown in
your editor and in the list below as `(since 0.3)`. A mark without one dates from 0.2.

**Records grow by properties.** A marked query, event or context keeps its positional parameters as they are: none is
added, removed, reordered or retyped, so `new SoldierUpgradeQuery(…)` and `Deconstruct` in your code keep compiling. A
new field comes as a `{ get; init; }` property whose default means "as the original" (an empty list, `false`, the
original's value), which `q with { … }` and an object initializer set. A marked enum gains values only at its end, and
its numbers never change. A rule gains a member only as a fuller answer to the same question, with a default body for
replacements and a virtual on its layer class for wrappers (above, "Game rules"); a new question is a new rule.

**Deprecation.** A marked member on its way out stays one released version with `[Obsolete("use …; removed in …",
DiagnosticId = "SADKnnnn")]`: your build warns with that id and the message names the replacement. Move to the
replacement within that version; suppress the id (`<NoWarn>$(NoWarn);SADK0005</NoWarn>`) only while you do. A later
release removes the member, which is a break, so it raises the minor; `api/breaking.md` names each one with its
replacement. The members 0.3 deprecated (SADK0001 to SADK0004) are gone in 0.4. Deprecated in 0.4, SADK0005: the slots'
old attribute names. `[GameRule]` and `[NamedContract]` are `[Slot]` (a piece registry with `Pieces = true`); `[Rule]`,
`[Named]` and the attributes derived from it (`[WorkBehaviour]`, `[PlacementRule]`, `[SacrificeEffect]`, `[AiTask]`,
`[VictoryCondition]`, `[CommandHandler]`, `[ComponentType]` and the others) are `[SlotImplementation]`; what two of them
carried beside the name stands in an attribute of its own (`[AiTaskAfter("ai.economy")]`, `[VictoryConditionTitle("!KEY")]`).
A mod that still writes the old names loads and runs, and the game names it in a message at its start: it will not work
in a future version.

**Built for another version.** When your mod's built assembly uses a type or a member the running game does not have,
the game refuses the mod as it loads and names the member and the game's version (`bin/YourMod.dll uses … which the game
0.4.0 does not have`): build the mod again for that version, with `api/breaking.md` for what changed. A reference to a
member outside the marked surface is counted in the log and never refused.

The marked types and members (the test `ModApiSurfaceTests` keeps this list equal to the marks):

<!-- ModApi list: kept by ModApiSurfaceTests -->
- `Core.Game`: `CoreGameHostility` (since 0.4), `CoreGameLowStock` (since 0.4), `CoreGamePlayerStart` (since 0.4),
  `CoreGameStartLevel` (since 0.4), `GameSystem`, `HostilityLayer` (since 0.4), `HostilityQuery` (since 0.4),
  `IHostilityRule` (since 0.4), `ILowStockRule` (since 0.4), `INewPlayerHandler`, `IPlayerStartRule` (since 0.4),
  `IStartLevelRule` (since 0.4), `LowStockLayer` (since 0.4), `LowStockQuery` (since 0.4), `Player`,
  `PlayerAssetsTransferred` (since 0.4), `PlayerRelation` (since 0.4), `PlayerRelationChanged` (since 0.4),
  `PlayerStart`, `PlayerStartLayer` (since 0.4), `PlayerStartQuery` (since 0.4), `PlayerStarted` (since 0.4),
  `PlayerTable`, `PlayerTeamChanged` (since 0.4), `StartLevelLayer` (since 0.4), `StartLevelQuery` (since 0.4),
  `StartPlan` (since 0.4)
- `Core.Game.AI`: `AiData` (since 0.4), `AiPlayer.Deactivate`, `AiPlayer.RunSteps` (since 0.4), `AiPlayer.TryUpgrade`,
  `AiPlayer.Want`, `AiProfileLayer` (since 0.4), `AiProfileQuery` (since 0.4), `AiTask`,
  `AiTaskAfterAttribute` (since 0.4), `AiTaskAttribute`, `AiTaskContext`, `AiTaskNames`, `ComputerPlayerExtensions`,
  `ComputerPlayerSystem.BaseOrderOwners` (since 0.4), `ComputerPlayerSystem.ExpansionProducers` (since 0.4),
  `ComputerPlayerSystem.GoodPriorityRule`, `ComputerPlayerSystem.Of`, `ComputerPlayerSystem.ProducerRule`,
  `ComputerPlayerSystem.ProfileFor` (since 0.4), `ComputerPlayerSystem.ScoreSite` (since 0.4),
  `ComputerPlayerSystem.StreetKindFor` (since 0.4), `CoreGameAiProfile` (since 0.4), `GridPos` (since 0.4),
  `IAiProfileRule` (since 0.4), `IAiTask`, `IAiTaskOrder` (since 0.3)
- `Core.Game.AI.Construction`: `AiOrderOwner` (since 0.4), `AiOrderOwnerNames` (since 0.4),
  `AiSiteScoreLayer` (since 0.4), `AiSiteScoreQuery` (since 0.4), `ConstructionOrder` (since 0.4),
  `CoreGameAiSiteScore` (since 0.4), `CoreGameCasernOrders` (since 0.4), `CoreGameCatapultOrders` (since 0.4),
  `CoreGameClearingOrders` (since 0.4), `CoreGameDepotOrders` (since 0.4), `CoreGameForesterOrders` (since 0.4),
  `CoreGameHunterOrders` (since 0.4), `CoreGameMilitaryBuildingOrders` (since 0.4), `CoreGameNeedsOrders` (since 0.4),
  `CoreGameShipOrders` (since 0.4), `IAiOrderOwner` (since 0.4), `IAiSiteScoreRule` (since 0.4)
- `Core.Game.AI.Economy`: `AiBuildingRoleLayer` (since 0.4), `AiBuildingRoleQuery` (since 0.4),
  `AiGoodRolesDef.Has` (since 0.4), `AiGoodRolesDef.Names` (since 0.4), `AiRoleNames` (since 0.4),
  `CoreGameAiBuildingRole` (since 0.4), `EconomyTribe.FindBuildingWithRole` (since 0.4),
  `EconomyTribe.FindPlanterOf` (since 0.4), `EconomyTribe.FindProducerOfResource` (since 0.4),
  `EconomyTribe.FirstGoodWithRole` (since 0.4), `EconomyTribe.HasRole` (since 0.4), `IAiBuildingRoleRule` (since 0.4)
- `Core.Game.AI.Expansion`: `AiMilitaryRankingLayer` (since 0.4), `AiMilitaryRankingQuery` (since 0.4),
  `AiSiteRankLayer` (since 0.4), `AiSiteRankQuery` (since 0.4), `CoreGameAiMilitaryRanking` (since 0.4),
  `CoreGameAiSiteRank` (since 0.4), `CoreGameAttackFallbackProducer` (since 0.4), `CoreGameCellsProducer` (since 0.4),
  `CoreGameNeedsArrangementProducer` (since 0.4), `CoreGameResourcesProducer` (since 0.4),
  `ExpansionProducerNames` (since 0.4), `IAiMilitaryRankingRule` (since 0.4), `IAiSiteRankRule` (since 0.4),
  `IExpansionProducer` (since 0.4)
- `Core.Game.AI.Military`: `AiAttackLayer`, `AiAttackQuery`, `AiAttackTargeting` (since 0.4),
  `AiAttackTargetingNames` (since 0.4), `AiAttackWeights`, `AiMilitarySystem.AttackRule`, `AiMilitarySystem.StrengthOf`,
  `AiMilitarySystem.StrengthRule`, `AiSoldierKindLayer` (since 0.4), `AiSoldierKindQuery` (since 0.4),
  `AiSoldierStrengthQuery`, `AiStrengthLayer`, `AiStrengthRatioQuery`, `AttackTarget` (since 0.4),
  `CoreGameAiSoldierKind` (since 0.4), `IAiAttackRule`, `IAiAttackTargeting` (since 0.4),
  `IAiSoldierKindRule` (since 0.4), `IAiStrengthRule`, `StrengthTally`
- `Core.Game.AI.Needs`: `AiBuildOrder` (since 0.4), `AiBuildOrderNames` (since 0.4),
  `AiConstructionScoreLayer` (since 0.4), `AiConstructionScoreQuery` (since 0.4), `AiGoodPriorityLayer`,
  `AiGoodPriorityQuery`, `AiProducerLayer`, `AiProducerQuery`, `CoreGameAiConstructionScore` (since 0.4),
  `ExpansionTarget` (since 0.4), `IAiBuildOrder` (since 0.4), `IAiConstructionScoreRule` (since 0.4),
  `IAiGoodPriorityRule`, `IAiProducerRule`
- `Core.Game.AI.Sacrifices`: `AiSacrificeManager`, `AiSacrificePolicy` (since 0.4),
  `AiSacrificePolicyNames` (since 0.4), `AiSacrificeState`, `IAiSacrificePolicy` (since 0.4)
- `Core.Game.AI.Streets`: `AiStreetKindLayer` (since 0.4), `AiStreetKindQuery` (since 0.4),
  `CoreGameAiStreetKind` (since 0.4), `IAiStreetKindRule` (since 0.4)
- `Core.Game.Chests`: `Chest`, `ChestContentKind` (since 0.4), `ChestContentNames` (since 0.4), `ChestOpened`,
  `ChestOpenedLayer`, `ChestOpenedQuery`, `ChestSystem`, `CoreGameGoodsContent` (since 0.4),
  `CoreGameRefereeContent` (since 0.4), `IChestContent` (since 0.4), `IChestOpenedRule`, `MapChest` (since 0.3),
  `MapChests` (since 0.3)
- `Core.Game.Debug`: `CheatCommand` (since 0.4), `CheatNames` (since 0.4), `Cheats` (since 0.4),
  `CoreGameExploreCheat` (since 0.4), `CoreGameJackpotCheat` (since 0.4), `ICheat` (since 0.4),
  `IGoodsCheat` (since 0.4)
- `Core.Game.Editing`: `BuildingCheck` (since 0.3), `CliffRule` (since 0.3), `EditObjectKinds` (since 0.3),
  `EditRecord` (since 0.3), `EditorWorlds` (since 0.3), `GridBitPasses` (since 0.3), `HarbourCheck` (since 0.3),
  `IEditChange` (since 0.3), `IEditObjectKind` (since 0.3), `IEditorSetUp` (since 0.4), `MapEditing` (since 0.3),
  `RouteCosts` (since 0.3), `RouteLeg` (since 0.3), `RouteSearch` (since 0.3), `SpawnPointEditKind` (since 0.3)
- `Core.Game.Entities`: `AmbientAdded` (since 0.3), `AmbientRemoved` (since 0.3), `AmbientSystem.Add` (since 0.3),
  `AmbientSystem.FindAt` (since 0.3), `AmbientSystem.Insert` (since 0.3), `AmbientSystem.RemoveAt` (since 0.3),
  `AmbientSystem.RemoveIndex` (since 0.3), `Animal`, `AnimalBehaviourNames` (since 0.4), `AnimalContext` (since 0.4),
  `CoreGameDepositGrowth` (since 0.4), `CoreGamePatternFlush` (since 0.3), `CoreGameResourceConsume` (since 0.4),
  `DepositGrowthLayer` (since 0.4), `DepositGrowthQuery` (since 0.4), `DoodadSystem.Add`, `DoodadSystem.ById`,
  `DoodadSystem.FindAt`, `DoodadSystem.FindAtCell`, `DoodadSystem.Obstructed` (since 0.3),
  `DoodadSystem.Reattach` (since 0.3), `DoodadSystem.Remove`, `GroundResources.AddResourceAt`,
  `GroundResources.CanHoldResourceAt`, `GroundResources.Cap`, `GroundResources.ConsumeAnyResourceAt`,
  `GroundResources.ConsumeResourceAt`, `GroundResources.FindNearestResourceCell`,
  `GroundResources.OriginalConsume` (since 0.4), `GroundResources.Unlimited`, `IAnimalBehaviour` (since 0.4),
  `IDepositGrowthRule` (since 0.4), `IPatternFlushRule`, `IResourceConsumeRule` (since 0.4), `MapEntity`,
  `PatternFlushLayer`, `PatternFlushQuery`, `ResourceConsumeLayer` (since 0.4), `ResourceConsumeQuery` (since 0.4),
  `ResourceSystem.AnimalById`, `ResourceSystem.AnimalTime` (since 0.4), `ResourceSystem.AnimalsAt`,
  `ResourceSystem.BehaviourOf` (since 0.4), `ResourceSystem.CanPlaceDepositAt`,
  `ResourceSystem.CanPlaceDepositWithClearance`, `ResourceSystem.CreateDeposit`, `ResourceSystem.DepositAt`,
  `ResourceSystem.DepositById`, `ResourceSystem.DetachAnimal` (since 0.3), `ResourceSystem.DetachDeposit` (since 0.3),
  `ResourceSystem.EraseAnimal`, `ResourceSystem.FindHuntableAnimalAt`, `ResourceSystem.FindNearestFreeDeposit`,
  `ResourceSystem.FindNearestHuntableAnimal`, `ResourceSystem.HarvestDepositAt` (since 0.4),
  `ResourceSystem.IsDiggable`, `ResourceSystem.Kill`, `ResourceSystem.KillDepositAt`,
  `ResourceSystem.PerTickOf` (since 0.3), `ResourceSystem.ReattachAnimal` (since 0.3),
  `ResourceSystem.ReattachDeposit` (since 0.3), `ResourceSystem.RemoveDeposit` (since 0.4),
  `ResourceSystem.RemoveDepositAt`, `ResourceSystem.Roam` (since 0.4), `ResourceSystem.SetAnimalState` (since 0.4),
  `ResourceSystem.Sow` (since 0.4), `ResourceSystem.SpawnAnimal`, `ResourceSystem.SpawnAnimalWalking`,
  `ResourceSystem.StartWalk` (since 0.4), `ResourceSystem.UpdateAnimal` (since 0.4),
  `ResourceSystem.UpdateMovement` (since 0.4), `SpawnPointSystem.AddSpawn` (since 0.3),
  `SpawnPointSystem.DetachSpawn` (since 0.3), `SpawnPointSystem.FindSpawnAt` (since 0.3),
  `SpawnPointSystem.ReattachSpawn` (since 0.3), `WildAnimal` (since 0.4)
- `Core.Game.Map`: `CellOwnerLayer` (since 0.4), `CellOwnerQuery` (since 0.4), `CoreGameCellOwner` (since 0.4),
  `CoreGameLargePlot` (since 0.4), `CoreGameMediumPlot` (since 0.4), `CoreGameMinePlot` (since 0.4),
  `CoreGameShipPlot` (since 0.4), `CoreGameSiteTest` (since 0.4), `CoreGameSmallPlot` (since 0.4),
  `CoreGameTerrainWalk` (since 0.4), `EntityTurned` (since 0.3), `FixedTribes` (since 0.3), `FootprintWalk` (since 0.4),
  `GameQuery.AllOwnedBy` (since 0.3), `GameQuery.CanPlaceBuildingAt`, `GameQuery.CanPlaceBuildingTypeAt`,
  `GameQuery.HasNoTerritoryBuildingWithinRadius4`, `GivenDirections` (since 0.3), `ICellOwnerRule` (since 0.4),
  `IPlacementClass` (since 0.4), `ISiteTestRule` (since 0.4), `ITerrainWalkRule` (since 0.4),
  `MapDirections` (since 0.3), `MapInfoState.FixedTribeSlots` (since 0.3), `MapPoint` (since 0.3),
  `MapPoints` (since 0.3), `MapPointsChanged` (since 0.3), `MapSystem`, `PlacementClass` (since 0.4),
  `PlacementClassKind` (since 0.4), `PlacementClassNames` (since 0.4), `PlacementClassSet` (since 0.4),
  `SiteTestLayer` (since 0.4), `SiteTestQuery` (since 0.4), `SiteTests` (since 0.4), `TerrainWalkLayer` (since 0.4),
  `TerrainWalkQuery` (since 0.4), `TerrainWalks` (since 0.4)
- `Core.Game.Map.Kernels`: `AStarQuery` (since 0.4), `IAStarStepCost` (since 0.4), `TerrainWalk` (since 0.4)
- `Core.Game.MapScript`: `GameCinematic` (since 0.4), `ICinematicPause` (since 0.4), `MapComputer` (since 0.3),
  `MapQuest` (since 0.3), `MapScript` (since 0.3), `MapScriptLibrary`, `MapScriptSystem.Locks` (since 0.4),
  `PlaceSize` (since 0.3), `PlayerLockChanged` (since 0.4), `PlayerLocks` (since 0.4), `QuestSlot`, `QuestSlots`,
  `Scene` (since 0.3)
- `Core.Game.Military`: `AttackContext` (since 0.4), `AttackDispatch` (since 0.4),
  `AttackDispatch.AssignBestSoldiers` (since 0.4), `AttackDispatch.AttackTargetState` (since 0.4),
  `AttackDispatch.AttackTargetStates` (since 0.4), `AttackDispatch.Availability` (since 0.4),
  `AttackDispatch.AvailableAttackers` (since 0.4), `AttackDispatch.CachedPathLength`,
  `AttackDispatch.CountAttackersByKind` (since 0.4), `AttackDispatch.CountDefendersByKind` (since 0.4),
  `AttackDispatch.DispatchAttackers`, `AttackDispatch.DispatchDefenders`, `AttackDispatch.OverlandReach`,
  `AttackDispatch.Reach`, `AttackDispatch.SeaContext`, `AttackDispatch.StartAttack` (since 0.4),
  `AttackPolicy` (since 0.4), `AttackReachLayer`, `AttackReachQuery`, `CatapultContext` (since 0.4),
  `CatapultPolicy` (since 0.4), `CoreGameBowSoldiers` (since 0.4), `CoreGameBuildingEnd` (since 0.4),
  `CoreGamePositionEnd` (since 0.4), `CoreGameRegeneration` (since 0.4), `CoreGameSettlerEnd` (since 0.4),
  `CoreGameSwordSoldiers` (since 0.4), `DamageQuery`, `EnemyDistances.UpdateBuildingDistances`, `Fight`,
  `FightContext` (since 0.4), `FightController.LinkToFight` (since 0.4), `FightController.OutcomeOf`,
  `FightController.PhaseOf` (since 0.4), `FightController.Rebind`, `FightController.Retreat` (since 0.4),
  `FightController.TryAssignSoldierToBuilding` (since 0.4), `FightController.UnlinkFromFight`, `FightGroup`,
  `FightGroupSizePlan` (since 0.4), `FightSoldierList`, `FightTactics` (since 0.4), `GarrisonContext`, `GarrisonOrder`,
  `GarrisonPolicies`, `GarrisonPolicy`, `GarrisonPolicyAttribute`, `Garrisons`, `GroupStrikeQuery` (since 0.4),
  `GroupSuperiorityLayer`, `GroupSuperiorityQuery`, `HitThresholdQuery`, `IAttackPolicy` (since 0.4),
  `IAttackReachRule`, `ICatapultPolicy` (since 0.4), `IFightTactics` (since 0.4), `IGarrisonPolicy`,
  `IGroupSuperiorityRule`, `IMilitaryAi` (since 0.4), `IMilitaryNavy` (since 0.4), `IMilitarySacrifices`,
  `IProjectileEnd` (since 0.4), `IRegenerationRule` (since 0.4), `ISeaLink`, `ISoldierKind` (since 0.4),
  `ISoldierStateMachine` (since 0.4), `IStrikeRule`, `MilitaryComponent.EnemyDistanceA`, `MilitaryNames`,
  `MilitarySystem`, `OriginalAttackReach`, `Projectile`, `ProjectileEndKind` (since 0.4),
  `ProjectileEndNames` (since 0.4), `ProjectileOwner`, `Regeneration` (since 0.4), `RegenerationLayer` (since 0.4),
  `RegenerationQuery` (since 0.4), `SeaLinkAttribute`, `SeaLinkContext`, `SeaLinkPair`, `SoldierContext` (since 0.4),
  `SoldierKind` (since 0.4), `SoldierKindBase` (since 0.4), `SoldierKindNames` (since 0.4),
  `SoldierStateHandler` (since 0.4), `SoldierStateMachine` (since 0.4), `SoldierStateTable` (since 0.4), `SoldierTable`,
  `StrikeLayer`, `StrikeRules.ArmorOf`, `StrikeRules.DamageOf`, `StrikeRules.HitDamageOf`,
  `StrikeRules.HitSettler` (since 0.4), `StrikeRules.HitThreshold`, `StrikeRules.HitThresholdOf`,
  `StrikeRules.StrikeMultiplier`, `StrikeRules.StrikeValue`, `StrikeRules.StrikeValueOf`, `StrikeRules.SuperiorityOf`,
  `StrikeRules.TakeDamage` (since 0.4), `StrikeValueQuery`
- `Core.Game.Military.Barracks`: `CoreGameSoldierUpgrade` (since 0.3), `IPromotionOrderRule`, `ISoldierUpgradeRule`,
  `OriginalPromotionOrder`, `PromotionOrderLayer`, `PromotionOrderQuery`, `SoldierTraining.SetSlotGood`,
  `SoldierUpgrade.LevelsTried`, `SoldierUpgradeLayer`, `SoldierUpgradeQuery`
- `Core.Game.Navy`: `AbortExpedition`, `AssignShipToRoute`, `CoreGameShipCapacity` (since 0.4), `DockingPosition`,
  `ExpeditionArrival`, `ExpeditionAttribute`, `ExpeditionContext`, `ExpeditionStates`, `Expeditions`, `FerryAttribute`,
  `FerryContext`, `FoundColony`, `Harbour`, `HarbourExit`, `HarbourLinks.PlaceFlagAndRevealExitsForCellOwner`,
  `IMilitaryMission`, `IRouteCapacityRule`, `ISeaStreet` (since 0.4), `IShipCapacityRule` (since 0.4),
  `IShipExpedition`, `IShipFerry`, `IVillageNavy` (since 0.4), `MapShip` (since 0.3), `MapShips` (since 0.3),
  `MilitaryMission`, `MilitaryMissionAttribute`, `MissionContext`, `MissionStates`, `NavyNames`, `NavySystem`,
  `RouteCapacityLayer`, `RouteCapacityQuery`, `SeaLink`, `SeaRoutes.CanPlayerAssignShip`, `SeaRoutes.CountPlayerShips`,
  `SeaRoutes.HasPlayerShip`, `SeaRoutes.IsStreetValidForPlayer` (since 0.4), `SeaRoutes.LinkMovementRoute`,
  `SeaRoutes.OwnsBothEnds`, `SeaRoutes.PlayerShipOn`, `SeaRoutes.UnlinkMovementRoute`, `SeaRoutes.UpdateSeaStreet`,
  `SeaStreet` (since 0.4), `SeaStreetContext` (since 0.4), `Ship`, `ShipCapacityLayer` (since 0.4),
  `ShipCapacityQuery` (since 0.4), `ShipCargo.AssignWaitingSettlers`, `ShipCargo.DisembarkAt`,
  `ShipCargo.DisembarkOneSettler`, `ShipCargo.EnterShip`, `ShipCargo.HasPendingCargoFor`, `ShipCargo.IsAboard`,
  `ShipCargo.IsEmpty`, `ShipCargo.IsFull`, `ShipCargo.LinkCargoSettler`, `ShipCargo.LoadAtHarbour`,
  `ShipCargo.UnassignPendingSettlers`, `ShipCargo.UnlinkCargoSettler`, `ShipCargo.UnloadOnePackage`,
  `ShipCargo.UnloadStep`, `ShipCompleted`, `ShipExpedition`, `ShipFerry`, `ShipMoveStates`, `ShipMovement`,
  `ShipNavigation.MoveToTile`, `ShipRoute`, `ShipStates`, `ShipType` (since 0.4)
- `Core.Game.Net`: `CoreGameLandStreet` (since 0.4), `CoreGameLandStreetSearch` (since 0.4),
  `CoreGameRouting` (since 0.4), `CoreGameSeaStreet` (since 0.4), `CoreGameSeaStreetSearch` (since 0.4),
  `CoreGameStreetSplit` (since 0.3), `CoreGameStreetUpgrade` (since 0.3), `CoreGameUpgradedStreet` (since 0.4),
  `CoreGameWaterStreet` (since 0.4), `CoreGameWaterStreetSearch` (since 0.4), `Flag`, `IRoutingRule` (since 0.4),
  `IStreetKind` (since 0.4), `IStreetSearchRule` (since 0.4), `IStreetSplitRule`, `IStreetUpgradeRule`,
  `IWaterStreetRule`, `LinkCostQuery` (since 0.4), `LinkUsableQuery` (since 0.4), `NetLinkCosts` (since 0.4),
  `OriginalWaterStreet`, `RoutingLayer` (since 0.4), `Street`, `StreetKind` (since 0.4), `StreetKindNames` (since 0.4),
  `StreetKindPiece` (since 0.4), `StreetKindSet` (since 0.4), `StreetNetSystem`, `StreetPlanner.ctor`,
  `StreetSearch` (since 0.4), `StreetSplitLayer`, `StreetSplitQuery`, `StreetUpgradeLayer`, `StreetUpgradeQuery`,
  `WaterStreetCellQuery`, `WaterStreetLayer`, `WaterStreetLengthQuery`
- `Core.Game.Net.Kernels`: `ILinkCosts<TFlag, TStreet>` (since 0.4), `StreetOrder`, `StreetStep` (since 0.4),
  `StreetTraffic`
- `Core.Game.ReadModel.Queries`: `AttackAvailability`, `AttackerCounts`, `AttackerCountsAnswer`,
  `FlagOwnerAt` (since 0.3), `FlagRemoveBlockReason`, `HomeBuildingCell` (since 0.3), `NearestBuilding`,
  `NearestBuildingPlace` (since 0.3), `NearestPlaceableCell` (since 0.3), `PlacementRulesRefuse`, `PlannerState`,
  `PlayerGoodBalance` (since 0.3), `PlayerRow` (since 0.3), `PlayerRows` (since 0.3), `PointsPlanner`,
  `SacrificeActionCodes`, `SacrificeActions`, `SacrificeOrderCheck`, `SeaRouteActionCodes`, `SeaRouteActions`,
  `StreetCursor`, `StreetCursorAnswer`, `StreetPlan`, `StreetPlanAnswer`, `StreetPlanStep`, `StreetPlanning`,
  `ToggleSoldierKindBlockReason`, `UpgradeBlockReason`, `UpgradeTargetOf` (since 0.4)
- `Core.Game.Rendering`: `BaseMatchParts` (since 0.4), `BaseRecordConsumers` (since 0.4), `ExtraValues` (since 0.3),
  `GameSettingsSections` (since 0.4), `IMapEnvironment` (since 0.3), `IMapLayer`, `IMatchCamera` (since 0.4),
  `IMatchOutcome` (since 0.4), `MapFacts` (since 0.3), `MapGeometry.CellAt`, `MapGeometry.CellCenter`,
  `MapGeometry.Extent`, `MapGeometry.HeightAt`, `MapGeometry.WaterY`, `MapLayerAttribute` (since 0.4),
  `MapLayers` (since 0.4), `MapServices` (since 0.4), `MatchContext.Ask` (since 0.3), `MatchContext.Events` (since 0.4),
  `MatchContext.Geometry`, `MatchContext.Grids` (since 0.3), `MatchContext.Intents`, `MatchContext.Local`,
  `MatchContext.MapInfo` (since 0.3), `MatchContext.Players` (since 0.3), `MatchContext.Questions` (since 0.3),
  `MatchContext.Registries` (since 0.4), `MatchContext.Renderer`, `MatchContext.Services` (since 0.4),
  `MatchContext.View`, `MatchContext.World`, `MatchEvents`, `MatchParts`, `MatchServices` (since 0.4),
  `MatchView.CameraOwner`, `MatchView.CutscenePlaying`, `MatchView.HideHud`, `MatchView.HudChanged`,
  `MatchView.HudHiddenBy`, `MatchView.HudRevealed`, `MatchView.HudShown`, `MatchView.PlayCutscene`,
  `MatchView.StopCutscene`, `MatchView.TakeCamera`, `PlayerPalette` (since 0.3), `PlayerRoster` (since 0.3),
  `RendererMod.RegisterEntries` (since 0.4), `ScriptUiHandler` (since 0.4), `ScriptUiHandlers` (since 0.4),
  `ScriptUiPresenter` (since 0.4), `WeatherMix` (since 0.3)
- `Core.Game.Rendering.Audio`: `CoreGameAudible` (since 0.4), `CoreGameBattleMusic` (since 0.4),
  `CoreGameDucking` (since 0.4), `CoreGameEmitterTarget` (since 0.4), `CoreGameTrackPick` (since 0.4)
- `Core.Game.Rendering.Avatars`: `AvatarModels`, `AvatarNames`, `AvatarView`
- `Core.Game.Rendering.BuildMode`: `IBuildOverlay`, `LockedBuildings` (since 0.3),
  `LockedBuildingsQuestion` (since 0.3), `PlotLift` (since 0.4), `PlotLook` (since 0.4), `PlotLookSet` (since 0.4),
  `PlotLooks` (since 0.4)
- `Core.Game.Rendering.Buildings`: `BuildingFlags`, `IBuildingPlaces`, `IMilitaryFlagProvider`, `MilitaryFlagState`
- `Core.Game.Rendering.Characters`: `CharacterFamilies` (since 0.4), `CharacterRecord`, `ICharacterPlaces`
- `Core.Game.Rendering.Cinematics`: `Cinematic`, `CinematicPage`, `CinematicScreen`, `CinematicSpeakerSlot`,
  `CutsceneFiles`, `CutscenePath`
- `Core.Game.Rendering.FogOfWar`: `FogOfWarLayer.Suspend`, `IFogOfWar`
- `Core.Game.Rendering.Hud`: `BookDialog`, `GameMenu` (since 0.4), `GameMenuEntry` (since 0.4),
  `GameMenuItem` (since 0.4), `GameMenuState` (since 0.4), `HudFrame.Need` (since 0.4), `HudFrame.Services` (since 0.4),
  `HudServices` (since 0.4), `HudWidgetAttribute` (since 0.4), `HudWidgetContext.Built`, `HudWidgetContext.Disable`,
  `HudWidgetContext.Element`, `HudWidgetContext.Frame`, `HudWidgetContext.Intents`, `HudWidgetContext.KeyAction`,
  `HudWidgetContext.Match`, `HudWidgetContext.Name`, `HudWidgetContext.Offer` (since 0.4), `HudWidgetContext.Press`,
  `HudWidgetContext.Top`, `HudWidgetContext.Ui`, `HudWidgetContext.Under`, `HudWidgets` (since 0.4),
  `IChatHud` (since 0.4), `IGameMenuHud` (since 0.4), `IGoodsBarHud` (since 0.4), `IHudWidget`,
  `IMessageFilterHud` (since 0.4), `IMessagesHud` (since 0.4), `IMinimapHud` (since 0.4), `IQuestLinesHud` (since 0.4),
  `IQuestLogHud` (since 0.4), `ISacrificeBarHud` (since 0.4), `ISacrificeEffectHud` (since 0.4),
  `ISacrificeTargetsHud` (since 0.4), `ISelectionPictureHud` (since 0.4), `IStatisticsHud` (since 0.4),
  `ITutorialHud` (since 0.4), `StatisticsQuestion` (since 0.3), `StatisticsShown` (since 0.3),
  `StatsBuildingRow` (since 0.3), `TutorialPages`, `TutorialPanel`, `TypedCommandContext` (since 0.4),
  `TypedCommands` (since 0.4)
- `Core.Game.Rendering.Hud.Sacrifices`: `SacrificeBarFrame` (since 0.3), `SacrificeBarLayout` (since 0.3),
  `SacrificeBarQuestion` (since 0.3), `SacrificeGauge` (since 0.3), `SacrificeSlot` (since 0.3),
  `SacrificeSlotState` (since 0.3)
- `Core.Game.Rendering.InfoMaps`: `BuildingOverlayContent` (since 0.3), `BuildingOverlayInput` (since 0.3),
  `FightOverlayContent` (since 0.3), `OverlayContent` (since 0.3), `OverlayQuestion` (since 0.3),
  `OverlaySeed` (since 0.3), `OverlaySeedQuery` (since 0.3), `OverlayWanted` (since 0.3),
  `SoldierOverlayContent` (since 0.3)
- `Core.Game.Rendering.Messages`: `MessageKind` (since 0.4), `MessageKinds` (since 0.4)
- `Core.Game.Rendering.Minimap`: `MapSymbolDef` (since 0.4), `MinimapBuilding` (since 0.3),
  `MinimapObjectsQuery` (since 0.3), `MinimapSymbols` (since 0.4), `MinimapSymbolsQuestion` (since 0.3),
  `MinimapSymbolsShown` (since 0.3), `MinimapWorldSymbol` (since 0.3)
- `Core.Game.Rendering.Objects`: `IObjectPlaces`, `MapObjectRecord`, `ObjectLayer.Hide` (since 0.3),
  `ObjectLayer.NearFade`, `ObjectLayer.Records`, `ObjectVisual.Bounds`
- `Core.Game.Rendering.Options`: `OptionsControlKind` (since 0.4), `OptionsControlKinds` (since 0.4),
  `OptionsItem` (since 0.4), `OptionsValue` (since 0.4)
- `Core.Game.Rendering.Panels`: `ArrangementEntry` (since 0.3), `ArrangementGroup` (since 0.3),
  `PlayerSettingsQuestion` (since 0.3), `PlayerSettingsShown` (since 0.3)
- `Core.Game.Rendering.Particles`: `IEffectHandle`, `IMovieHandle`, `IParticles`
- `Core.Game.Rendering.Selection`: `ActionFact` (since 0.3), `BoxAction` (since 0.4), `BoxContent` (since 0.3),
  `BoxContentQuery` (since 0.3), `BoxContentReader` (since 0.3), `BoxExtension` (since 0.4), `BoxMember`,
  `BuildingDefaultBoxContent` (since 0.3), `CatapultBoxContent` (since 0.3), `CatapultShown` (since 0.3),
  `ConstructionBoxContent` (since 0.3), `CoreGameSelectionActions` (since 0.4), `CoreGameSelectionBox` (since 0.4),
  `DepotBoxContent` (since 0.3), `DepotBoxPart.ClickGood`, `DepotBoxPart.Flags`, `DepotBoxPart.List`,
  `FightBoxContent` (since 0.3), `FightShown` (since 0.3), `FlagBoxContent` (since 0.3), `GameActions`, `GameSelection`,
  `GoodButtonCellQuery` (since 0.3), `HoverAnswer` (since 0.3), `HoverQuestion` (since 0.3), `HoverTip` (since 0.3),
  `HoverTipQuery` (since 0.4), `HoverTipSource` (since 0.4), `HoverTips` (since 0.4), `IInfoBox`,
  `ISelectionActionsRule` (since 0.4), `ISelectionBoxRule` (since 0.4), `InfoBox`, `InfoBoxExtension`,
  `InfoBoxMilitary.OrderEntry`, `InfoBoxMilitary.SoldierEntry`, `InfoBoxPart`, `InfoBoxPart<TContent>` (since 0.3),
  `InfoBoxView.AddMember`, `InfoBoxView.BuildMembers`, `InfoBoxView.Keep`, `InfoBoxView.Look`, `InfoBoxView.Member`,
  `InfoBoxView.Picture`, `InfoBoxView.SetEntries`, `InfoBoxView.SetHeadline`, `InfoBoxView.SetWorker`,
  `InfoBoxes` (since 0.4), `MenuSelection.Actions`, `MenuSelection.Answer`, `MenuSelection.Ask` (since 0.3),
  `MenuSelection.Box`, `MenuSelection.Cell`, `MenuSelection.GameTarget`, `MenuSelection.IsReader` (since 0.3),
  `MenuSelection.Kind`, `MenuSelection.LastStreetClick`, `MenuSelection.Local`, `MenuSelection.Mode`,
  `MenuSelection.Send`, `MenuSelection.StreetClickPending`, `MenuSelection.Target`, `MenuSelection.World`,
  `MilitaryBoxContent`, `MilitaryBoxPart.Content`, `MilitaryShown` (since 0.3), `ProductSlot` (since 0.3),
  `ProductionBoxContent` (since 0.3), `SacrificeBoxContent` (since 0.3), `SacrificeButtonLook` (since 0.3),
  `SacrificeShown` (since 0.3), `SelectionAction`, `SelectionActions` (since 0.4), `SelectionActionsLayer` (since 0.4),
  `SelectionActionsQuery` (since 0.4), `SelectionBoxLayer` (since 0.4), `SelectionBoxQuery` (since 0.4),
  `SelectionChoice` (since 0.3), `SelectionDecisions` (since 0.4), `SelectionFacts` (since 0.3), `SelectionKind`,
  `SelectionMarks` (since 0.3), `SelectionMarksQuery` (since 0.3), `SelectionPick` (since 0.3),
  `SelectionState` (since 0.3), `SelectionTarget`, `ShipBoxContent`, `ShipBoxPart.Content`, `ShipBoxPart.ShownShip`,
  `ShipShown` (since 0.3), `SoldierTipFacts` (since 0.3), `SoldierTipQuery` (since 0.3), `WorldHits` (since 0.3)
- `Core.Game.Rendering.Streets`: `IStreetBuoys`
- `Core.Game.Rendering.Terrain`: `IGroundOcclusion`, `OccluderKey`, `TerrainPatternMaterial` (since 0.3)
- `Core.Game.Sacrifices`: `ArcherAttackSpeedEffect`, `ArcherHitChanceEffect`, `BuildingArmorEffect`,
  `CarrierSpeedEffect`, `CoreGameArcherAttackSpeedModifier` (since 0.4), `CoreGameArcherHitChanceModifier` (since 0.4),
  `CoreGameBuildingArmorModifier` (since 0.4), `CoreGameCarrierSpeedModifier` (since 0.4),
  `CoreGameCornDoubleProductionModifier` (since 0.4), `CoreGameExpandTerritoryModifier` (since 0.4),
  `CoreGameMinerNeedNoFoodModifier` (since 0.4), `CoreGameNoEffectModifier` (since 0.4),
  `CoreGamePeaceTimeModifier` (since 0.4), `CoreGameProductionSpeedModifier` (since 0.4),
  `CoreGameSacrificeAbort` (since 0.4), `CoreGameSacrificeOrder` (since 0.4), `CoreGameSacrificeResearch` (since 0.4),
  `CoreGameSacrificeStart` (since 0.4), `CoreGameSacrificeTargets` (since 0.4), `CoreGameShipSpeedModifier` (since 0.4),
  `CoreGameSoldierArmorModifier` (since 0.4), `CoreGameSoldierDamageModifier` (since 0.4),
  `CoreGameSoldierSpeedModifier` (since 0.4), `CoreGameWorkerPauseModifier` (since 0.4), `CornDoubleProductionEffect`,
  `DestroyShipsEffect`, `ExpandTerritoryEffect`, `ExploreEnemyEffect`, `ExploreHarborsEffect`, `ExploreMapEffect`,
  `FlagValueModifier` (since 0.4), `GoodExchangeEffect`, `ISacrificeAbortRule` (since 0.4), `ISacrificeEffect`,
  `ISacrificeModifier` (since 0.4), `ISacrificeNavy` (since 0.4), `ISacrificeOrderRule` (since 0.4),
  `ISacrificeResearchRule` (since 0.4), `ISacrificeScript` (since 0.4), `ISacrificeStartRule` (since 0.4),
  `ISacrificeTargetRule` (since 0.4), `InversePercentModifier` (since 0.4), `LoweredPercentModifier` (since 0.4),
  `MinerNeedNoFoodEffect`, `ModifierEffect`, `NamedSacrificeEffect`, `NoEffectModifier`, `PeaceTimeEffect`,
  `ProductionSpeedEffect`, `RaisedPercentModifier` (since 0.4), `RaisedValueModifier` (since 0.4), `RunScriptEffect`,
  `RunningSacrifice`, `SacrificeAbortLayer` (since 0.4), `SacrificeAbortQuery` (since 0.4), `SacrificeEffectAttribute`,
  `SacrificeEffectContext`, `SacrificeEffectNames`, `SacrificeExtensions`, `SacrificeModifier` (since 0.4),
  `SacrificeModifierContext`, `SacrificeModifierKind` (since 0.4), `SacrificeModifierNames` (since 0.4),
  `SacrificeModifierSet` (since 0.4), `SacrificeModifierValue` (since 0.4), `SacrificeModifiers`,
  `SacrificeOrderLayer` (since 0.4), `SacrificeOrderQuery` (since 0.4), `SacrificeResearchLayer` (since 0.4),
  `SacrificeResearchQuery` (since 0.4), `SacrificeStartLayer` (since 0.4), `SacrificeStartQuery` (since 0.4),
  `SacrificeSystem`, `SacrificeTargetLayer` (since 0.4), `SacrificeTargetQuery` (since 0.4), `ShipSpeedEffect`,
  `SoldierArmorEffect`, `SoldierDamageEffect`, `SoldierHealEffect`, `SoldierSpeedEffect`, `SpawnSoldierEffect`,
  `SwitchModifier` (since 0.4), `WorkerPauseEffect`
- `Core.Game.Settlers`: `BuilderFinishedLayer`, `BuilderFinishedQuery`, `Carrier` (since 0.4),
  `Constructor` (since 0.4), `CoreGameSettlerHome` (since 0.4), `HomeBuilding`, `HomeList`, `HomeSearch`,
  `HomeSearchSite` (since 0.4), `HomelessSettler`, `IBuilderFinishedRule`, `ICarrierJobs` (since 0.4),
  `IConstructorJobs` (since 0.4), `IHomelessSettler`, `ISettlerBuildings` (since 0.4), `ISettlerClass`,
  `ISettlerHomeRule` (since 0.4), `ISettlerHomes`, `ISettlerShips` (since 0.4), `ISettlerStreets` (since 0.4),
  `ISettlerTransport` (since 0.4), `ISettlerWorkplaces` (since 0.4), `ISoldierJobs` (since 0.4),
  `ISpecialistJobs` (since 0.4), `IStepSpeedRule`, `IWorkerJobs` (since 0.4), `LeaveMap.StrayRetries`, `NamedSettler`,
  `NoHomeAttribute`, `NoHomeContext`, `Npc`, `Settler`, `SettlerClassAttribute`, `SettlerClassNames`,
  `SettlerExtensions`, `SettlerHomeLayer` (since 0.4), `SettlerHomeQuery` (since 0.4), `SettlerInit`, `SettlerNames`,
  `SettlerStates`, `SettlerSystem`, `Soldier`, `Specialist` (since 0.4), `StepSpeed`, `StepSpeedLayer`,
  `StepSpeedQuery`, `VillageGathererJobs.GatherersOf`, `VillageGathererJobs.LinkedDeposit`,
  `VillageGathererJobs.RegisterProductionEvent`, `VillageGathererJobs.Stamp`, `VillageGathererJobs.UnlinkDeposit`,
  `VillageScholarJobs.TryStartDigging`, `VillageScholarJobs.UpdateDigging`, `VillageWorkerJobs.MoviesOf`,
  `VillageWorkerJobs.TryStartCatapultAttack`, `Worker` (since 0.4)
- `Core.Game.Settlers.Kernels`: `ActionKinds`, `ActionTimer`, `IArgMovie<T>`, `MoveToFinePosition`, `MoveToPosition`,
  `Movie`, `MoviePackage`, `MovieSteps`, `ReturnToLogicGrid`, `SettlerCore`
- `Core.Game.Statistics`: `CoreGameBuildingsSeries` (since 0.4), `CoreGameCoinsSeries` (since 0.4),
  `CoreGameKillsSeries` (since 0.4), `CoreGamePopulationSeries` (since 0.4), `CoreGameProductivitySeries` (since 0.4),
  `CoreGameStoredGoodsSeries` (since 0.4), `CoreGameStrengthSeries` (since 0.4), `CoreGameTerritorySeries` (since 0.4),
  `IStatisticSeries` (since 0.4), `PlayerStatistics` (since 0.4), `StatisticSeries` (since 0.4),
  `StatisticSeriesKind` (since 0.4), `StatisticSeriesNames` (since 0.4), `StatisticsSystem` (since 0.4)
- `Core.Game.Transport`: `CarrierBehaviourAttribute`, `CarrierContext`, `ExchangeChoiceContext`, `FlagAdmission`,
  `FlagAdmissionAttribute`, `FlagAdmissionContext`, `FlagOverflowLayer`, `FlagOverflowQuery`,
  `GoodsOrderContext` (since 0.4), `GoodsOrderService` (since 0.4), `ICarrierBehaviour`, `IFlagAdmission`,
  `IFlagOverflowRule`, `IGoodsOrders` (since 0.4), `INextHop`, `IPackageChooser`, `IReturnDepot`,
  `ITransportVillage` (since 0.4), `NeedGood` (since 0.4), `NetNextHop`, `NextHopAttribute`, `NextHopContext`,
  `NextHopPurpose`, `Package`, `PackageChooser`, `PackageChooserAttribute`, `RefusedAtFlagContext`,
  `ReturnDepotAttribute`, `ReturnDepotChooser`, `ReturnDepotContext`, `StreetCarrier`, `StreetChoiceContext`,
  `TransportNames`, `TransportSystem`
- `Core.Game.Transport.Kernels`: `FlagStacks<TPackage>.HasOverflowRoom`, `FlagStacks<TPackage>.Overflow`,
  `FlagStacks<TPackage>.OverflowCapacity`, `NeedBucket<TNeed>` (since 0.4)
- `Core.Game.Victory`: `CoinVictory`, `ConquerVictory`, `DestroyAllEnemiesVictory`, `EndlessVictory`,
  `IVictoryCondition`, `IVictoryConditionRule`, `LocalOutcomeWrites`, `ScenarioVictory`, `SideSumVictory`,
  `VictoryCondition`, `VictoryConditionAttribute`, `VictoryConditionLayer`, `VictoryConditionNames`,
  `VictoryConditionQuery`, `VictoryConditionTitleAttribute` (since 0.4), `VictoryConditions` (since 0.4),
  `VictoryContext`, `VictoryEntry` (since 0.4), `VictorySystem` (since 0.4), `WinConditions`
- `Core.Game.Village`: `Building`, `BuildingExtensions`, `BuildingOccupied` (since 0.4),
  `BuildingTerritoryChanged` (since 0.4), `ComponentAction`, `ConstructionStroke` (since 0.4),
  `CoreGameLevelPlot` (since 0.3), `CoreGameMustEat` (since 0.4), `CoreGamePlaceBuilding` (since 0.3),
  `CoreGameUpgradeTarget` (since 0.4), `GoodsSpilled` (since 0.4), `IAnimalRemover` (since 0.4), `ILevelPlotRule`,
  `IMustEatRule` (since 0.4), `IPlaceBuildingRule`, `IProductionCycle`, `ISettlerOrders`,
  `IUpgradeTargetRule` (since 0.4), `IVillageBatchEditing` (since 0.4), `IVillageSacrifices` (since 0.4),
  `LevelPlotLayer`, `LevelPlotQuery`, `MapBuilding` (since 0.3), `MapBuildings` (since 0.3), `MustEatLayer` (since 0.4),
  `MustEatQuery` (since 0.4), `OrderContext`, `OrderSupplierFound` (since 0.4), `OrderUnserved` (since 0.4),
  `PlaceBuildingLayer`, `PlaceBuildingQuery`, `PlaceOptions` (since 0.4), `ProductionContext`, `ProductionCycle`,
  `ProductionCycleAttribute`, `ProductsDelivered`, `SettlerOrderCreated`, `SettlerOrderRemoved`, `SettlerOrderServed`,
  `SettlerOrderService`, `SettlerOrdersAttribute`, `TrainingCycle` (since 0.4), `UpgradeTargetLayer` (since 0.4),
  `UpgradeTargetQuery` (since 0.4), `VillageCommandChecks`, `VillageNames`, `VillageSystem`, `WareRequests`
- `Core.Game.Village.Kernels`: `BuffInputs` (since 0.4), `BuildingBuffKind` (since 0.4),
  `BuildingBuffNames` (since 0.4), `BuildingBuffSet` (since 0.4), `CoreGameArmorBuff` (since 0.4),
  `CoreGameMinersFedBuff` (since 0.4), `CoreGameProductBuff` (since 0.4), `CoreGameProductionTimeBuff` (since 0.4),
  `CoreGameTerritoryBuff` (since 0.4), `CoreGameWorkerPauseBuff` (since 0.4), `IBuildingBuff` (since 0.4),
  `IWareRequests`, `MineOwner` (since 0.4), `ProductionRules.GroupMembers`, `ProductionRules.HpScaledStockLimit`,
  `ProductionRules.RecipeOf`, `ProductionRules.RequestMissingInput`, `ProductivityTable` (since 0.4)
- `Core.Game.Village.Orders`: `CoreGameCommonOrders` (since 0.4), `CoreGameExpeditionOrders` (since 0.4),
  `CoreGameKindExchangeOrders` (since 0.4), `CoreGamePromotionFarOrders` (since 0.4),
  `CoreGamePromotionNearOrders` (since 0.4), `CoreGameReplacementOrders` (since 0.4),
  `CoreGameRestockOrders` (since 0.4), `IOrderCategory` (since 0.4), `OrderCategory` (since 0.4),
  `OrderCategoryKind` (since 0.4), `OrderCategoryNames` (since 0.4), `SettlerOrder`
- `Core.Game.Work`: `AnimalBreedingWork` (since 0.4), `CatapultWork` (since 0.4), `CoreGameActStep` (since 0.4),
  `CoreGameCarryStep` (since 0.4), `CoreGameConsumeStep` (since 0.4), `CoreGameDeliverStep` (since 0.4),
  `CoreGameFindStep` (since 0.4), `CoreGameProduceStep` (since 0.4), `CoreGameRestStep` (since 0.4),
  `CoreGameRestTime` (since 0.4), `CoreGameShoreQuery` (since 0.4), `CoreGameTakeStep` (since 0.4),
  `CoreGameWalkToStep` (since 0.4), `CoreGameWorkArea` (since 0.4), `FarmingWork` (since 0.4),
  `FishingWork` (since 0.4), `ForestingWork` (since 0.4), `GatheringWork` (since 0.4), `HuntingWork` (since 0.4),
  `IJobStepKind`, `IRestTimeRule` (since 0.4), `ITargetQuery`, `ITargetQueryKind` (since 0.4),
  `IWorkAreaRule` (since 0.4), `IWorkBehaviour`, `IdlingWork` (since 0.4), `Job`, `JobState`, `JobStep`, `JobStepKind`,
  `JobStepKindAttribute`, `JobStepKindSet` (since 0.4), `JobStepKinds`, `JobTarget`, `LibraryStep` (since 0.4),
  `LibrarySteps` (since 0.4), `MiningWork` (since 0.4), `ProducingWork` (since 0.4), `ProductionWork` (since 0.4),
  `RestTimeLayer` (since 0.4), `RestTimeQuery` (since 0.4), `SacrificeWork` (since 0.4), `ScholarWork` (since 0.4),
  `SettlerBreedingWork` (since 0.4), `StepBehaviour`, `StepOutcome`, `TargetQueries`, `TargetQueryNames` (since 0.4),
  `WorkArea` (since 0.4), `WorkAreaLayer` (since 0.4), `WorkAreaQuery` (since 0.4), `WorkAreas` (since 0.4),
  `WorkBehaviour`, `WorkBehaviourAttribute`, `WorkBehaviourLayer` (since 0.4), `WorkBehaviourNames`, `WorkContext`,
  `WorkSearch` (since 0.4)
- `Core.MainMenu`: `CampaignMapChosen`, `IMenuPanelController` (since 0.4), `MainMenuButton` (since 0.4),
  `MainMenuConditions`, `MainMenuMod.RegisterEntries` (since 0.4), `MenuItem`, `MenuPanel`,
  `MenuPanelContext` (since 0.4), `MenuPanelControllers` (since 0.4)
- `Core.MapEditor`: `BlockOverlay` (since 0.3), `CellSelection` (since 0.3), `EditHistory` (since 0.3),
  `EditorContext` (since 0.3), `EditorDialogAttribute` (since 0.4), `EditorDialogType` (since 0.3),
  `EditorEntries` (since 0.4), `EditorHook` (since 0.4), `EditorIcons` (since 0.3), `EditorKeyboard` (since 0.3),
  `EditorLook` (since 0.3), `EditorMaps` (since 0.3), `EditorMode` (since 0.3), `EditorModeAttribute` (since 0.4),
  `EditorModeType` (since 0.3), `EditorOverlay` (since 0.3), `EditorOverlays` (since 0.3), `EditorPick` (since 0.3),
  `EditorPoint` (since 0.3), `EditorRegion` (since 0.3), `EditorScreen` (since 0.3), `EditorSession` (since 0.3),
  `EditorSettings` (since 0.3), `EditorStatus` (since 0.3), `EditorTab` (since 0.3), `EditorVariations` (since 0.3),
  `EnvironmentDialog` (since 0.3), `EnvironmentFormat` (since 0.3), `EnvironmentPresets` (since 0.3),
  `EnvironmentState` (since 0.3), `EnvironmentTab` (since 0.4), `EnvironmentTabParts` (since 0.4),
  `EnvironmentTabs` (since 0.4), `EnvironmentView` (since 0.3), `FormatDialog` (since 0.3), `FormatSave` (since 0.4),
  `GroundMarks` (since 0.3), `HeightScope` (since 0.3), `HeightStatistics` (since 0.3), `HistoryEntry` (since 0.3),
  `IEditorEntry` (since 0.3), `IEditorMode` (since 0.3), `IEditorOverlay` (since 0.3), `IEditorReach` (since 0.3),
  `IHistoryStep` (since 0.3), `MapCheck` (since 0.3), `MapCheckInput` (since 0.3), `MapChecks` (since 0.3),
  `MapContentKind` (since 0.4), `MapContentKinds` (since 0.4), `MapDataLayer` (since 0.4), `MapDataLayers` (since 0.3),
  `MapEditorMod.RegisterEntries` (since 0.4), `MapEditorMod.RegisterMapContent` (since 0.4),
  `MapEditorParts` (since 0.3), `MapFileObject` (since 0.4), `MapFix` (since 0.3), `MapFormat` (since 0.4),
  `MapFormats` (since 0.3), `MapModUse` (since 0.3), `MapMods` (since 0.3), `MapPackages` (since 0.3),
  `MapPlacer` (since 0.4), `MapProblem` (since 0.3), `MapSectionPart` (since 0.3), `MapSectionParts` (since 0.3),
  `MapStatistics` (since 0.3), `MenuCheck` (since 0.4), `MinimapMarks` (since 0.3), `ModChecks` (since 0.3),
  `ModRow` (since 0.3), `ModUses` (since 0.3), `ModsDialog` (since 0.3), `ModsPlan` (since 0.3), `NewMaps` (since 0.3),
  `OptionRows` (since 0.3), `OriginalChecks` (since 0.3), `OriginalFiles` (since 0.3), `OriginalRules` (since 0.3),
  `OverlayLabels` (since 0.3), `OverlayLook` (since 0.3), `OverlayMesh` (since 0.3), `PlaceRule` (since 0.4),
  `PlacedChecks` (since 0.3), `Preview` (since 0.3), `ProblemLevel` (since 0.3), `RemakeOnly` (since 0.3),
  `RemakeOnlyUse` (since 0.3), `SacrificePresets` (since 0.3), `ScriptChecks` (since 0.3), `ScriptFiles` (since 0.3),
  `ScriptsDialog` (since 0.3), `SectionChecks` (since 0.3), `SectionUse` (since 0.3), `SidecarPart` (since 0.3),
  `SnapshotOverlay` (since 0.3), `StatisticsCount` (since 0.4), `StatisticsGroup` (since 0.4),
  `StatisticsRow` (since 0.3), `StatisticsSource` (since 0.4), `StatusField` (since 0.3), `ToolMemory` (since 0.3),
  `ToolOptions` (since 0.3), `TribeSetup` (since 0.3), `TribesDialog` (since 0.3), `WaterDialog` (since 0.3),
  `WholeDisc` (since 0.3), `ZoneSpace` (since 0.3)
- `Core.MapEditor.Brushes`: `BrushEditor` (since 0.3)
- `Core.MapEditor.Content`: `ContentChecks` (since 0.3), `ContentDialog` (since 0.3), `ContentFiles` (since 0.3),
  `GroundLooks` (since 0.3), `GroundLooksDialog` (since 0.3), `LookWrapper` (since 0.3), `OwnContent` (since 0.3),
  `OwnContentEdits` (since 0.3), `OwnEntries` (since 0.3), `OwnLook` (since 0.3), `OwnLookEdits` (since 0.3),
  `OwnSound` (since 0.3), `OwnTexture` (since 0.3), `ReliefSource` (since 0.3), `RemoveContentDialog` (since 0.3),
  `SoundDialog` (since 0.3), `SoundRequest` (since 0.3), `TestShader` (since 0.3), `TextureDialog` (since 0.3),
  `TextureImages` (since 0.3), `TextureMaking` (since 0.3), `TextureRequest` (since 0.3)
- `Core.MapEditor.Dialogs`: `DialogRows` (since 0.3), `EditDialog` (since 0.3), `EditPreview` (since 0.3),
  `EditScope` (since 0.3), `EditorPreset` (since 0.3), `EditorPresets` (since 0.3), `PresetSource` (since 0.3),
  `PreviewMarks` (since 0.3)
- `Core.MapEditor.Generate`: `ArrayHeightField` (since 0.3), `GeneratorImages` (since 0.3),
  `GeneratorParameter` (since 0.3), `GeneratorParameterKind` (since 0.4), `GeneratorParameterKinds` (since 0.4),
  `GeneratorRow` (since 0.4), `GeneratorRun` (since 0.3), `GeneratorValues` (since 0.3), `Heightmap` (since 0.3),
  `IHeightField` (since 0.3), `InfomapGenerator` (since 0.3), `MapGenerator` (since 0.3),
  `MapGeneratorType` (since 0.3), `MapGenerators` (since 0.3), `NoiseGenerator` (since 0.3),
  `NoiseParameters` (since 0.3), `OriginalNoise` (since 0.3), `PngDecoder` (since 0.3), `RasterImage` (since 0.3),
  `TerrainBuffer` (since 0.3), `TerrainGenerator` (since 0.3), `TerrainMode` (since 0.3), `TerrainSettings` (since 0.3),
  `VertexFrame` (since 0.3)
- `Core.MapEditor.Import`: `DngImport` (since 0.3), `DngImportCount` (since 0.3), `DngImportKinds` (since 0.3),
  `DngImportLeftOut` (since 0.3), `DngImportReasons` (since 0.3), `DngImportReport` (since 0.3),
  `DngImportResult` (since 0.3), `DngImportRules` (since 0.3), `DngImportSwap` (since 0.3),
  `MapImportRequest` (since 0.4), `MapImported` (since 0.4), `MapImporter` (since 0.4), `MapImporters` (since 0.4),
  `MapInfoUpgrades` (since 0.3)
- `Core.MapEditor.Logic`: `AnimalLogicKind` (since 0.3), `DepositLogicKind` (since 0.3), `DoodadLogicKind` (since 0.3),
  `GridFlag` (since 0.3), `ILogicCondition` (since 0.3), `ILogicMap` (since 0.3), `ILogicOperation` (since 0.3),
  `LogicBase` (since 0.3), `LogicCatalog` (since 0.3), `LogicCompile` (since 0.3), `LogicConditionType` (since 0.3),
  `LogicDialog` (since 0.3), `LogicEditor` (since 0.3), `LogicEngine` (since 0.3), `LogicGrid` (since 0.3),
  `LogicNoise` (since 0.3), `LogicObject` (since 0.3), `LogicObjectKind` (since 0.3), `LogicOperationType` (since 0.3),
  `LogicOption` (since 0.3), `LogicParam` (since 0.3), `LogicParamKind` (since 0.4), `LogicParamKinds` (since 0.4),
  `LogicParts` (since 0.3), `LogicPlace` (since 0.3), `LogicPresetDialog` (since 0.3), `LogicResult` (since 0.3),
  `LogicRow` (since 0.4), `LogicRule` (since 0.3), `LogicRuleList` (since 0.3), `LogicRun` (since 0.3),
  `LogicStep` (since 0.3), `ObjectFilter` (since 0.3), `SpawnLogicKind` (since 0.3), `StepEditor` (since 0.3),
  `SwapDialog` (since 0.3), `SwapKind` (since 0.4), `SwapLine` (since 0.3), `SwapResult` (since 0.3),
  `Swaps` (since 0.3)
- `Core.MapEditor.Mirror`: `FitKind` (since 0.3), `LatticeMap` (since 0.3), `MirrorApply` (since 0.3),
  `MirrorCopy` (since 0.3), `MirrorFit` (since 0.3), `MirrorFits` (since 0.3), `MirrorPlan` (since 0.3),
  `MirrorPreset` (since 0.3), `MirrorReport` (since 0.3), `MirrorRow` (since 0.4), `MirrorRowApply` (since 0.4),
  `MirrorRowKinds` (since 0.4), `MirrorRows` (since 0.3), `MirrorSeam` (since 0.3), `MirrorShortcut` (since 0.4),
  `MirrorShortcuts` (since 0.4), `MirrorSymmetry` (since 0.3), `MirrorZones` (since 0.3), `PartTurn` (since 0.3)
- `Core.MapEditor.Objects`: `AmbientSection` (since 0.3), `AnimalSection` (since 0.3), `Biome` (since 0.3),
  `Brush` (since 0.3), `BrushEntry` (since 0.3), `BrushForm` (since 0.4), `BrushForms` (since 0.4),
  `BrushGroups` (since 0.3), `BrushListing` (since 0.3), `BrushPaint` (since 0.4), `BrushSource` (since 0.3),
  `BrushStore` (since 0.3), `BrushesTab` (since 0.3), `BuildingSection` (since 0.3), `CellOutline` (since 0.3),
  `ChestSection` (since 0.3), `CopyCapture` (since 0.4), `CopyClear` (since 0.4), `CopyKeys` (since 0.4),
  `CopyObject` (since 0.4), `CopyPaste` (since 0.4), `DepositSection` (since 0.3), `DoodadSection` (since 0.3),
  `NamedPointSection` (since 0.3), `ObjectArea` (since 0.3), `ObjectChoice` (since 0.3), `ObjectData` (since 0.3),
  `ObjectEntry` (since 0.3), `ObjectParts` (since 0.3), `ObjectPictures` (since 0.3), `ObjectPlace` (since 0.3),
  `ObjectSection` (since 0.3), `ObjectTools` (since 0.3), `ObjectTurner` (since 0.3), `ObjectsTab` (since 0.3),
  `PasteOrder` (since 0.4), `PictureKind` (since 0.4), `PictureSubject` (since 0.4), `RegistrySection` (since 0.3),
  `ResourceSection` (since 0.3), `ScatterForm` (since 0.4), `ShipSection` (since 0.3), `SpawnSection` (since 0.3),
  `SpreadForm` (since 0.4), `TextureSection` (since 0.3)
- `Core.MapEditor.Resize`: `MapCarry` (since 0.4), `MapResize` (since 0.3), `ObjectRule` (since 0.3),
  `ResizeNote` (since 0.3), `ResizeOutcome` (since 0.3), `ResizePlace` (since 0.3), `ResizePlan` (since 0.3),
  `ResizeStep` (since 0.3), `ResourceRule` (since 0.3)
- `Core.MapEditor.Shaping`: `CliffChange` (since 0.3), `CliffMarks` (since 0.3), `CliffOverlay` (since 0.3),
  `CliffReach` (since 0.3), `CopyCell` (since 0.3), `CopyContent` (since 0.3), `CopyEdge` (since 0.3),
  `CopyPart` (since 0.4), `CopyVertex` (since 0.3), `DirectionTurn` (since 0.3), `HarbourRouteReport` (since 0.3),
  `HarbourRoutes` (since 0.3), `HeightPaste` (since 0.3), `KeptCopies` (since 0.3), `MapCopy` (since 0.3),
  `MapTurn` (since 0.3), `NavyMarks` (since 0.3), `NavyOverlay` (since 0.3), `PasteOptions` (since 0.3),
  `PasteOptionsPanel` (since 0.3), `PastePresets` (since 0.3), `PlacedPaste` (since 0.3), `ShapingState` (since 0.3),
  `StartMarks` (since 0.3)
- `Sadk.Convert`: `ConversionContext` (since 0.4), `ConversionJob` (since 0.4), `ConversionKind` (since 0.4),
  `ConversionKinds` (since 0.4), `ConversionRegistry` (since 0.4), `ConversionReport` (since 0.4),
  `IJobFactory` (since 0.4), `IgnoreRule` (since 0.4), `InstallIdentity` (since 0.4), `Installation` (since 0.4),
  `OutputRecord` (since 0.4), `PerFileFactory` (since 0.4), `RegisteredConversionKind` (since 0.4),
  `RegisteredIgnoreRule` (since 0.4), `SourceFile` (since 0.4)
- `Sadk.Engine`: `Diagnostic`, `DiagnosticSeverity`, `EngineIds`, `ModApiAttribute`
- `Sadk.Engine.Assets`: `AssetCache.ImportSourceOf` (since 0.4), `AssetCache.Imports` (since 0.4),
  `AssetExtension` (since 0.4), `AssetKind`, `AssetKinds.AddExtension` (since 0.4), `AssetKinds.Extensions` (since 0.4),
  `AssetKinds.Registry` (since 0.4), `AssetLoader<TDecoded>`, `AssetLoaders`, `AssetSource`,
  `BaseImporters` (since 0.4), `EffectImporter` (since 0.4), `FontImporter` (since 0.4), `IAssetImporter` (since 0.4),
  `IAssetLoader`, `ImportCache` (since 0.4), `ImportNote` (since 0.4), `ImportResult` (since 0.4),
  `ImportSource` (since 0.4), `ImportedFile` (since 0.4), `LuaImporter` (since 0.4), `ModelImporter` (since 0.4),
  `NpcImporter` (since 0.4), `PictureImporter` (since 0.4), `SoundImporter` (since 0.4),
  `TextTableImporter` (since 0.4), `TextureImporter` (since 0.4), `TextureRules` (since 0.4),
  `VfsLayer.Imports` (since 0.4)
- `Sadk.Engine.Content`: `AiAttackLimiterSection`, `AiBattleSection`, `AiBuildOrderSection` (since 0.4),
  `AiCatapultSection`, `AiLevel` (since 0.3), `AiLevels` (since 0.3), `AiLimitsSection` (since 0.4), `AiMilitaryMode`,
  `AiOrdersSection` (since 0.4), `AiPeriodsSection` (since 0.4), `AiProfileDef`, `AiSacrificeSection`,
  `AiSpecialSection`, `AnimalDef`, `AnimalLimitsSection` (since 0.4), `AnimalScheduleSection` (since 0.4), `BaseKinds`,
  `BuildingAiSection`, `BuildingDef`, `BuildingTimingsSection` (since 0.4), `BuildingWorkingMode`,
  `ConstructionSection`, `DepositDef`, `DoodadDef`, `DoodadType`, `FavoriteSacrifice`, `GameConfigDef`,
  `GathererLimitsSection` (since 0.4), `GoodAiSection`, `GoodAmount`, `GoodAmountList`, `GoodDef`, `GoodType`,
  `HarbourDef`, `MilitaryConfigDef`, `MilitaryLimitsSection` (since 0.4), `MilitarySection`, `PatternDef`,
  `PlacementSection`, `Position`, `ProductionSection`, `ProjectileType`, `RemainsDef`, `Rgba`, `SacrificeCategory`,
  `SacrificeDef`, `SacrificeEffect`, `SacrificeEffectType`, `SacrificeTarget`, `SettlerLimitsSection` (since 0.4),
  `SettlerType`, `ShipConfigDef`, `ShipTypeDef` (since 0.4), `SignDoodad`, `SignList`, `SignTableDef`,
  `SlotOfAttribute` (since 0.4), `SlotParameter`, `SlotRegistries` (since 0.4), `SlotUse`, `SoldierKindTable`,
  `SoldierLevelTable`, `SoldierReach`, `SoldierSection`, `SoundDef`, `SoundType`, `SpawnPointTypeDef`, `SpawnType`,
  `TribeDef`, `UseList`
- `Sadk.Engine.Data`: `DataStageContext`, `DataSubStage`, `IDataStage`, `ModLog`, `ModdingReference` (since 0.3),
  `XmlDefinitions`
- `Sadk.Engine.Intents`: `EventAttribute`, `HandlerAttribute`, `IIntentHost` (since 0.3), `IMapMode` (since 0.3),
  `Intent`, `IntentBus` (since 0.3), `IntentEmitter`, `IntentView`, `MapUse` (since 0.3), `Mode`, `Mode<TParams>`,
  `ModeAttribute`, `OnAttribute`, `Overlay`, `Overlay<TParams>`, `OverlayAttribute`, `RouteAttribute`
- `Sadk.Engine.Lua`: `BindingClass`, `ILuaTable`, `LuaArgs`, `LuaBindingException`, `LuaContext`,
  `LuaFunctionAttribute`, `LuaLibrary`, `LuaLibraryAttribute`, `LuaResult`
- `Sadk.Engine.Mods`: `DeprecatedMod` (since 0.4), `DeprecatedNames` (since 0.4), `IClientMod`,
  `ILoadCheck` (since 0.4), `IMod`, `ISettingsStage`, `LoadCheckContext` (since 0.4), `MapAdmission` (since 0.3),
  `MapGate` (since 0.3), `MapOutlook` (since 0.3), `MapScriptSurface` (since 0.4), `ModContentKind` (since 0.3),
  `ModContentKinds` (since 0.3), `ModContext`, `ModPack` (since 0.3), `ModReferenceCheck` (since 0.4),
  `ModSetConsumer` (since 0.4), `ModSetConsumers` (since 0.4), `ModSettingAttribute` (since 0.4), `ModSettings.Bool`,
  `ModSettings.Changed`, `ModSettings.Choice`, `ModSettings.Double`, `ModSettings.Enum`, `ModSettings.Float`,
  `ModSettings.Get`, `ModSettings.GetMatchDefault` (since 0.3), `ModSettings.Has`, `ModSettings.Int`,
  `ModSettings.MatchDefault` (since 0.3), `ModSettings.Section`, `ModSettings.Set`, `ModSettings.String`,
  `ModSettings.Tab`, `ModSettings.Unlisted`, `ModSettings.Value`, `NamedRegistry<T>`,
  `OptionsSectionAttribute` (since 0.4), `OptionsTabAttribute` (since 0.4), `Registrar` (since 0.4),
  `Registry<T>` (since 0.4), `RegistryEntry<T>` (since 0.4), `RegistryEntryAttribute` (since 0.4),
  `RegistryKey<T>` (since 0.4), `RegistrySet` (since 0.4), `RegistryTie` (since 0.4),
  `ScopeService<TScope>` (since 0.4), `ServiceContainer` (since 0.4), `SetHandover` (since 0.3), `SettingScope`,
  `UserSettingAttribute` (since 0.4)
- `Sadk.Engine.Registry`: `AttachedSection`, `CanonicalNameAttribute`, `Def`, `DefList<T>`, `DefSection`, `Freezable`,
  `IDefCollection`, `IDefMap`, `OmitWhenDefaultAttribute` (since 0.4), `OmitWhenEmptyAttribute`,
  `PresentationAttribute`, `Ref`, `Ref<T>`, `RefMap<TKey, TValue>`, `Registry`, `RegistryEntry`, `RegistryException`,
  `RegistryIgnoreAttribute`, `RegistryKind`, `ValidationContext`
- `Sadk.Engine.Settings`: `SettingAttribute` (since 0.4), `SettingDescriptor` (since 0.4), `SettingInfo` (since 0.4),
  `SettingsSchema` (since 0.4), `SettingsSection` (since 0.4), `SettingsSectionAttribute` (since 0.4),
  `SettingsSectionEntry` (since 0.4), `SettingsSections` (since 0.4)
- `Sadk.Engine.Simulation`: `ActionTimerStarted`, `AddReason`, `AttackStarted` (since 0.4), `BuildOrderAttribute`,
  `BuildingAdded`, `BuildingBuffState`, `BuildingCompleted`, `BuildingConquered` (since 0.4), `BuildingHit` (since 0.4),
  `BuildingRemoved`, `BuildingRenderInputs` (since 0.3), `BuildingRenderInputsChanged` (since 0.3), `BuildingRequest`,
  `BuildingStockChanged`, `CapabilityAttribute` (since 0.3), `CarriedPackageChanged`, `CatapultChanged`, `CellLayer`,
  `CellResource`, `ChecksumWriter`, `CommandContext`, `CommandHandler<T>`, `CommandHandlerAttribute`, `CommandHandlers`,
  `CommandRecordHandler`, `CommandResolved`, `CommandResult`, `ComponentAttached` (since 0.4), `ComponentBar`,
  `ComponentButton`, `ComponentContext`, `ComponentDetached` (since 0.4), `ComponentGood`,
  `ComponentHolder` (since 0.4), `ComponentInstance` (since 0.4), `ComponentOrigin` (since 0.4), `ComponentRow`,
  `ComponentSection`, `ComponentSectionDef`, `ComponentSections`, `ComponentSet` (since 0.4), `ComponentState`,
  `ComponentStore` (since 0.4), `ComponentText`, `ComponentTypeAttribute`, `ComponentTypes`, `ConstructionBits`,
  `ConstructionChanged`, `DepositDepleted`, `DepositGrowthChanged` (since 0.3), `DepositHarvested` (since 0.4),
  `DepositShown`, `DepositSown` (since 0.4), `EntityAdded`, `EntityId`, `EntityKind`, `EntityRemoved`,
  `EntityStateChanged`, `EventDispatcher` (since 0.4), `EventInterest` (since 0.4), `FightChanged`, `FightEnded`,
  `FightOutcome`, `FightPhase`, `FinePos`, `FlagLinkView`, `FlagStackView`, `GameCommandAttribute`, `GameRuleAttribute`,
  `GarrisonChanged`, `GoodBalance`, `GoodDelivered` (since 0.4), `GoodFlagChanged`, `GridBits`,
  `GridExtent` (since 0.4), `GridLayer` (since 0.4), `GridLayer<T>` (since 0.4), `GridLayerStore` (since 0.4),
  `GridLayerType<T>` (since 0.4), `GridLayerTypes` (since 0.4), `GridRect`, `GroupMembershipLayer`,
  `GroupMembershipQuery`, `HarbourLinked`, `HexGrid`, `HitpointsChanged`, `IActionTimerView`, `IArrangementEntryView`,
  `IArrangementGroupView`, `IAttackQueries`, `IBuildingBuffsView`, `IBuildingPlacementQueries`, `IBuildingView`,
  `ICommandHandler`, `IComponentKindOwner` (since 0.4), `IComponentStateView<TView>`, `IComponentType`,
  `IComponentView`, `IEntityView`, `IEventSubscription` (since 0.4), `IFightListView`, `IFightView`, `IFlagView`,
  `IGameCommand`, `IGridLayerType` (since 0.4), `IGroupMembershipRule`, `IGrowthView`, `IInspectable`, `IMapInfoView`,
  `IMapMove` (since 0.3), `IMapScriptView`, `IMapSectionSource` (since 0.3), `IMapView`, `IMilitaryBuildingView`,
  `IMilitaryQueries`, `IMotionView`, `INamedSlotUseCheck`, `INavyQueries`, `IPackageCargoView`, `IPackageView`,
  `IPlacementRule`, `IPlayerBuildingsView`, `IPlayerContactsView`, `IPlayerSettingsView`, `IPlayerStockView`,
  `IProductAmountRule`, `IRenderInputSource` (since 0.3), `ISacrificesView`, `ISaveSection`, `ISessionView` (since 0.3),
  `ISettlerView`, `ISettlerWorkView`, `IShipRouteView`, `IShipView`, `ISlotUseCheck`, `ISoldierTrainingView`,
  `ISoldierView`, `IStatisticsView`, `IStreetNetQueries`, `IStreetNetView`, `IStreetView`, `IUpgradeQueries`,
  `IVictoryView`, `IWorkBehaviourView`, `IWorldView`, `Layer<TContract>` (since 0.3), `MapChanged`,
  `MapContent` (since 0.3), `MapContentRow` (since 0.3), `MapLayer`, `MapPos`, `MapRef` (since 0.3),
  `MapSectionType` (since 0.3), `MatchDecided`, `MatchSettingAttribute`, `MatchSettings`, `MatchSetup` (since 0.3),
  `MatchSlot` (since 0.3), `MessagePosted`, `MissingTribeException` (since 0.3), `ModState` (since 0.4),
  `ModStates` (since 0.4), `MotionSample.PathCount`, `MotionSample.PathIndex`, `MotionSample.PathStart`,
  `MotionSample.PathTarget`, `NamedAttribute`, `NamedContractAttribute`, `NamedImplementations`,
  `NeedServed` (since 0.4), `NetTickCheck` (since 0.3), `NetTickLengthChanged`, `PackageHolderChanged` (since 0.3),
  `PackagePile`, `PlacementRuleAttribute`, `PlacementRules`, `PlacementSite`, `PlayerAdded`, `PlayerDefeated`,
  `PlayerRemoved`, `PlayerRenamed`, `PresentationRules` (since 0.4), `ProductAmountLayer`, `ProductAmountQuery`,
  `ProductionChanged`, `ProjectileAdded`, `ProjectileEnded`, `QuestChanged`, `RemainsAdded`, `RemoveReason`,
  `RuleAttribute`, `RuleSet`, `RuleSlot<T>` (since 0.3), `RunningSacrificeInfo`, `SacrificeEffectApplied`,
  `SacrificeEffectKind`, `SacrificeState`, `SacrificeStateKind`, `SaveLoad`, `SavePart` (since 0.3), `SaveReader`,
  `SaveSectionAttribute` (since 0.3), `SaveWriter`, `SavedAttribute`, `SavedComponentState`, `SavedFields`,
  `ScriptReport`, `ScriptUi`, `ServiceAttribute` (since 0.4), `SettlerLookChanged`, `SettlerPathChanged`,
  `SettlerProfessionChanged`, `SettlerRenderInputs`, `SettlerRenderInputsChanged`, `SettlerRoute`,
  `ShipConditionChanged` (since 0.4), `ShipRenderInputs` (since 0.3), `ShipRenderInputsChanged` (since 0.3),
  `ShipRouteServedChanged` (since 0.3), `SimBinaryReader` (since 0.3), `SimBinaryWriter` (since 0.3), `SimEvent`,
  `SimRandom`, `SimSystem`, `SimSystemAttribute`, `SiteStockChanged` (since 0.3), `SlotAttribute` (since 0.4),
  `SlotImplementationAttribute` (since 0.4), `SlotKind` (since 0.3), `SlotKinds` (since 0.3),
  `SlotSettingAttribute` (since 0.4), `SlotUseSite` (since 0.4), `SlotUses` (since 0.4), `SoldierFightLinkChanged`,
  `SoldierKilled` (since 0.4), `SoldierLifeChanged`, `SoldierPromoted`, `SoldierTrained`, `SpawnTriggered`,
  `SpeedChanged`, `StackedPiece<TSelf, TContract>`, `StackedRule<TRule>`, `StartupSettingAttribute`,
  `StatisticsSampled`, `StreetAdded`, `StreetPlannerChanged`, `StreetType`, `StreetUpgraded`, `StrikeLanded`,
  `TrainingChanged`, `UniqueIds`, `UpgradeCancelled`, `UpgradeChanged`, `UpgradeStarted`, `VictoryProgress`,
  `WorkBehaviourTraits`, `WorkplaceChanged`, `World`, `WorldBuild`, `WorldBuildBegin`, `WorldBuildEnd`,
  `WorldBuildPhase`
- `Sadk.Engine.Simulation.ReadModel`: `DirtyTiles` (since 0.4), `FramePublication`, `FrameSnapshot`, `GridChange`,
  `GridMirror`, `GridPatch`, `GridPatcher`, `IWorldFrame`, `IWorldQuery<TResult>`, `IWorldRefill` (since 0.3),
  `IWorldRefill<TResult>` (since 0.3), `MapSpanGrid<T>`, `PublishedAttribute`, `PublishedGrid`,
  `PublishedGridAttribute`, `PublishedOverAttribute`, `PublisherSet`, `QueryTicket`, `QueryTicket<TResult>`,
  `ReadsWorldAttribute` (since 0.3), `SharedWithFramesAttribute`, `ShownWorld`, `StandingQuery`,
  `StandingQuery<TResult>`, `ViewList<T>`, `ViewPublisher`, `ViewPublisher<TView, TSnapshot>`, `ViewPublisherAttribute`,
  `WorldFrame`, `WorldQuery` (since 0.3), `WorldRead<TResult>` (since 0.3)
- `Sadk.Formats.Binary`: `LittleEndianReader` (since 0.3), `LittleEndianWriter` (since 0.3), `TaggedReader` (since 0.3),
  `TaggedWriter` (since 0.3)
- `Sadk.Formats.Install`: `BareNameIndex` (since 0.4)
- `Sadk.Formats.Map`: `Cell` (since 0.3)
- `Sadk.Formats.Settings`: `GameSettings.Section` (since 0.4), `GameSettings.Sections` (since 0.4),
  `GameSettingsSection` (since 0.4)
- `Sadk.Presentation`: `PresentationCatalog` (since 0.4), `PresentationScope` (since 0.4)
- `Sadk.Presentation.Assets`: `VfsResourceFactories` (since 0.4), `VfsResourceFactory` (since 0.4),
  `VfsResourceRequest` (since 0.4)
- `Sadk.Presentation.Audio`: `AudibleLayer` (since 0.4), `AudibleQuery` (since 0.4), `AudioBuses` (since 0.4),
  `AudioMath` (since 0.4), `AudioRules` (since 0.4), `AudioService` (since 0.4), `BattleMusicLayer` (since 0.4),
  `BattleMusicQuery` (since 0.4), `BattleMusicStep` (since 0.4), `BusRecorder` (since 0.4), `DuckingLayer` (since 0.4),
  `DuckingQuery` (since 0.4), `EffectChannels` (since 0.4), `EmitterTargetLayer` (since 0.4),
  `EmitterTargetQuery` (since 0.4), `GameMusicState` (since 0.4), `GodotSoundOutput` (since 0.4),
  `IAudibleRule` (since 0.4), `IBattleMusicRule` (since 0.4), `IDuckingRule` (since 0.4), `IEffectSounds` (since 0.4),
  `IEmitterTargetRule` (since 0.4), `ISoundOutput` (since 0.4), `ISoundSource` (since 0.4),
  `ITrackPickRule` (since 0.4), `MatchAudio` (since 0.4), `MenuMusic` (since 0.4), `MixerChannels<T>` (since 0.4),
  `MusicFacts` (since 0.3), `MusicPlayer` (since 0.4), `MusicQuestion` (since 0.3), `SoundEmitterManager` (since 0.4),
  `SoundEntry` (since 0.4), `SoundEvents` (since 0.4), `SoundLibrary` (since 0.4), `SoundLoops` (since 0.4),
  `SoundPlayerKind` (since 0.4), `SoundPlaylist` (since 0.4), `SoundRecord` (since 0.4), `SoundStarted` (since 0.4),
  `SoundSystem` (since 0.4), `TrackPick` (since 0.4), `TrackPickLayer` (since 0.4), `TrackPickQuery` (since 0.4),
  `UiSoundPlayer` (since 0.4), `UiSounds` (since 0.4), `VoiceOverPlayer` (since 0.4)
- `Sadk.Presentation.Campaign`: `CampaignData`, `CampaignMap`, `CampaignRules`, `CampaignTable`, `CampaignTile`,
  `MapStateKind`, `UserMapState`, `UserMapStates`, `UserProfile`
- `Sadk.Presentation.Diagnostics`: `IPerformanceSource` (since 0.4), `MemorySweep`,
  `PerformanceHud.Sources` (since 0.4), `PerformanceRow` (since 0.4)
- `Sadk.Presentation.Lobby`: `ILobbyMaterials`, `LobbyCameraPreset` (since 0.4), `LobbyCameraPresets` (since 0.4),
  `LobbyFadePart`, `LobbyGfxClass` (since 0.4), `LobbyGfxClasses` (since 0.4), `LobbyGraphics`, `LobbyLightMapBox`,
  `LobbyLodClasses` (since 0.4), `LobbyMaterialPassSlot`, `LobbyMaterialPlan`, `LobbyMaterialProviders`,
  `LobbyMaterialVariants`, `LobbyPassMask`, `LobbyPassSlot`, `LobbyPlannedPass`, `LobbyRenderCategory` (since 0.4),
  `LobbyRenderOptions`, `LobbyTechnique`, `LobbyZoneLight`, `OriginalLobbyMaterials`
- `Sadk.Presentation.Rendering`: `IWorldLayer`, `MeshSurfaces`, `PipelineWarmup` (since 0.3), `RenderGlobals.Declare`,
  `RenderServices`, `WorldLayerAttribute` (since 0.4), `WorldLayers` (since 0.4), `WorldRenderer.Camera`,
  `WorldRenderer.CameraProcessPriority`, `WorldRenderer.Focus`, `WorldRenderer.Preparing`,
  `WorldRenderer.ReferenceEyeDistance`, `WorldRenderer.Services`, `WorldRenderer.SetView`,
  `WorldRenderer.Warmup` (since 0.3), `WorldServices` (since 0.4)
- `Sadk.Presentation.Settings`: `EngineOptions.Sections` (since 0.4), `InputActions.Declare`, `InputActions.Remove`
- `Sadk.Presentation.Simulation`: `SimDriver.Hold` (since 0.3)
- `Sadk.Presentation.Ui`: `CountColour` (since 0.4), `CursorMode`, `CursorState`, `GaramondRole` (since 0.4),
  `GoodSlot`, `IPreparingView` (since 0.3), `IUiTipOwner` (since 0.4), `IUiWidget` (since 0.4), `UiBuilder` (since 0.4),
  `UiButton` (since 0.4), `UiButtonStyle` (since 0.4), `UiButtonStyles` (since 0.4), `UiCursor`, `UiCursorDef`,
  `UiCursors`, `UiElement` (since 0.4), `UiGoodButton` (since 0.4), `UiGoodList` (since 0.4),
  `UiLayoutFont` (since 0.4), `UiLayoutFonts` (since 0.4), `UiNode` (since 0.4), `UiPicture` (since 0.4),
  `UiRadialMenu`, `UiTemplates` (since 0.4), `UiText` (since 0.4), `UiTextBlock`, `UiTipLayout` (since 0.4),
  `UiTips.Providers` (since 0.4), `UiWidgetKinds` (since 0.4)
- `Sadk.Session`: `AskedAnswer<TQuery, TResult>`, `CommandTransportKind` (since 0.4),
  `CommandTransportRequest` (since 0.4), `CommandTransportWrapper` (since 0.4), `CommandTransports` (since 0.4),
  `ICommandTransport` (since 0.4), `NetTickState` (since 0.4), `Questions` (since 0.3), `ScheduledCommand` (since 0.4),
  `StandingAnswers`, `SubmitResult` (since 0.4), `WatchedAnswer<TQuery, TResult>`
- `Sadk.Session.Net`: `EventSender` (since 0.4), `IListeningLink` (since 0.4), `INetLink` (since 0.4),
  `IRejoinLink` (since 0.4), `ISessionMessages` (since 0.4), `LinkPath` (since 0.4), `NetChannel` (since 0.4),
  `NetIds` (since 0.4), `NetLinkConnect` (since 0.4), `NetLinkEvent` (since 0.4), `NetLinkEventKind` (since 0.4),
  `NetLinkKind` (since 0.4), `NetLinkListen` (since 0.4), `NetLinks` (since 0.4), `SessionMessageReceived` (since 0.4),
  `SessionMessageType` (since 0.4), `SessionMessages` (since 0.4)

## Rules that keep the game stable

- Never ship the game's or another mod's dlls in your `bin\`; reference them (the SDK does).
- Simulation code (your systems, component states, `On<T>` handlers, commands, work behaviours) must not use Godot and
  must give the same result on every machine, after every load and in every replay. A game rule is a pure function and
  safe; the rest needs care. What breaks a match, usually only in multiplayer or after a load:
  - `foreach` over a `Dictionary` or `HashSet` (or LINQ over one): the order follows the history of adds and removals,
    and a dictionary loaded from a save iterates in key order. Use `SortedDictionary`/`SortedSet`, a list in id order,
    or sort the keys first. Looking a key up is fine.
  - `MathF.Sin`, `Cos`, `Atan2`, `Pow`, `Exp`, `Log` (and `Math`'s): the last bit can differ between Windows and Linux.
    `Sqrt`, `Floor`, `Ceiling` and `Abs` are exact and fine.
  - `new Random()`, `Random.Shared`, `Guid.NewGuid()`: use `World.Random`. No clocks (`DateTime.Now`, `Stopwatch`):
    use `World.Tick`. No `Parallel`, `Task` or threads inside a tick.
  - `GetHashCode()` of a string or an object as a key or an order (it differs per process); an unstable `Sort` with
    ties (break them by id); the order of reflection results (sort by name).
  - State outside `[Saved]` members: a field the engine does not save, a value captured in a handler's lambda, a static
    field. It is lost on a load, and the match parts from the others.

  Before you ship, run your mod through a save and load (`Sadk.Headless world --map=<map> --roundtrip=<tick>,<tick>
  --ticks=<end> --enable=<your id>`) and through two processes (`Sadk.Headless host`/`join` with `--enable`): both
  name the system that differs. The game's guards catch Godot in a simulation assembly and the wrong thread, not these.
- What your mod changes in the simulation is part of every match it plays in. The match identity, which saves and replays
  record and the join compares, names your mod with its version and the hash of its files that reach the simulation
  (`mod.xml`, `data/`, `defs/`, `scripts/`, your simulation code), and every Harmony patch on simulation code (the patched
  method, your mod's id, the kind of patch); a patch made later, while a match is set up, is taken when the match's world
  is made, and enters its checksum too. Two players whose mods have the same id and version but other files, or patch
  other simulation code, cannot join each other, and a save or replay continued with other patches warns. A mod whose client
  code patches simulation code (anything outside Godot, the assemblies that use it and the mods' client assemblies) is a
  simulation mod: every player needs it, its client code counts in its hash, and its saves are `.aavx`. Patch presentation
  code only, or nothing, if your client mod should stay optional for the others.
- Mods are unloaded while the game runs ("Apply" in the mods screen). The game undoes by itself what it found by
  attribute (systems, commands, rules, named pieces, intents), your Harmony patches made through `ctx.Harmony`, your
  `On<T>` subscriptions (they end with the match), your entries of the open registries (`ctx.Register`, `ctx.Wrap`:
  "The open registries" below) and everything you handed to `ctx.Own`. The rest is yours:
  - hand what is not a registry entry to `ctx.Own` where you make it (a shader global: `ctx.Own(RenderGlobals.Declare(…))`).
    A handle you drop stays in the game for good;
  - undo every `+=` on the engine's or another mod's events in `OnUnload`;
  - keep nothing of yours in static fields of other code, connect no signal to a node you do not own, leave no thread
    or timer running, and leave node lifetimes to the game.

  If something keeps your code alive, the mods screen says so and the game needs a restart.

## Testing

- `"SAdK Remake.exe" -- --trace-intents` logs every intent: who emitted it and where it went.
- `-- --emit=vikings.overview` emits an intent once the start has settled; `--press=Vikings` presses a button;
  `--enable=vikings` switches a mod on for one run (what `dotnet run` does).
- The log is in `%APPDATA%\sadk-remake\logs`. A mod that fails to load is named there and on the mods screen; the
  game then starts without mods, so "Mods" can switch it off.

## Troubleshooting

| Message | Cause |
|---|---|
| `no game in … (no data_Sadk.Game_*/Sadk.Engine.dll)` | the import does not point at a game folder's `sdk\Mod.props`, or `GameFolder` is wrong |
| `mod.xml names X, which is not in …\mods` | install the mod you depend on; without it its types are missing |
| `X declares Y, which is outside its own namespace` | intent, command and system ids must start with your mod's id |
| `the system X runs after A and before B, but those run … the other way round` | `A` runs after `B` in the tick: name anchors in their order |
| `the system X names Y, a system of a mod loaded after it` | depend on Y's mod (`<Requires>`), so it loads first, or anchor on a base system |
| `references GodotSharp: simulation assemblies must not reference Godot` | set `ModUsesGodot` to `false`, or move the Godot code into a client assembly |
| `a simulation part is compiled without Godot` | a source mod's `<SimulationSources>` uses Godot: move that code into a `<ClientSources>` folder |
| `X derives from Godot.GodotObject, which needs Godot's source generators` | the game has no `sdk\analyzers\Godot.SourceGenerators.dll`: ship that mod built with the SDK |
| `could not be unloaded, restart to remove: <your mod>` | something holds an object of your mod after unloading (a static field, an event subscription) |
