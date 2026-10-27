# Writing mods for SAdK Remake

The base game is built into the engine as two built-in mods that always load first: `core.game` (the game's content,
rules and how it looks) and `core.mainmenu` (the main menu). They keep everything a mod has: your mod names them as
dependencies by id, listens to and replaces their intents, overrides their game rules by name, patches their layouts
and assets (their files lie directly above the installation, below every mod), and changes their registry entries in
the data stage. Your mod sits in the game's `mods` folder and can use, extend or replace what they do. The full design is in
[docs/remake/mods.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/remake/mods.md).

This folder is the SDK: `Mod.props` (the build rules your project imports), `analyzers/` (Godot's source generator)
and `example/` (a mod that adds a tribe). The game's own `salzfeld` mod (`mods\salzfeld`) is the example of a content mod:
a building in XML, a presentation patch, its texts and one work behaviour, without Harmony and without client code
([Work behaviours](#work-behaviours) shows its code).

## What you need

- the .NET 8 SDK or newer (`dotnet --version`). Nothing else is downloaded: the game's assemblies, Godot's and the
  source generator come from the game folder. With an SDK newer than 8, the first build fetches .NET 8's reference
  packs from nuget.org once;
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

Properties you may set before the import:

| Property | Default | |
|---|---|---|
| `ModId` | (required) | your mod's id, as in `mod.xml` |
| `GameFolder` | the folder above `sdk` | the game this project builds against |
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
    <Requires id="core.game" version="^0.1"/>   <!-- only to read or change the base game's entries -->
    <Optional id="other.mod"/>                   <!-- loaded before yours when present -->
    <Incompatible id="old.vikings"/>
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
existing entry in the same form, in the updates sub-stage. Attributes and child elements are the definition's C# members
by name (case does not matter); a mod's own subclass of a definition (`type="MyBuildingDef"`) has its own members too.

```xml
<Defs>
  <Building key="salzfeld.saltworks" parent="oxenBreeding" Name="Salzfeld">
    <Production ProducedSettler="">                   <!-- empty: no reference -->
      <Product Good="saltBav"/>                       <!-- a record: what it leaves out stays (Amount) -->
      <Behaviour use="salzfeld.saltWork" fetchTicks="30" workTicks="3500"/>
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
  parameters, which that code reads.

Every reference must name an entry that exists by the end of your XML of that sub-stage. A mistake stops the load with
your mod, the file, the line and the member: `[salzfeld] defs/salzfeld.xml:3: building 'salzfeld.saltworks':
Production.Prodcut: no such member of ProductionSection`.

### Content in Lua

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
match (`host.Submit(new Raid(2))`); the result comes back as a `CommandResolved` event.

A system runs once per logic tick in a fixed order. Place yours between two neighbours by naming both, so the order is
never left open (the game refuses a set whose order is open):

```csharp
[SimSystem("vikings.raids", After = "core.game.military", Before = "core.game.navy")]
public sealed class RaidSystem : SimSystem
{
    public override void Update() { /* World.Tick, World.Random — the simulation's own generator */ }
    public override void WriteChecksum(ChecksumWriter w) { /* your state, for the desync check */ }
}
```

`Sadk.Headless validate-mods` lists every command and the order of the systems.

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

### Game rules

Some decisions of the simulation are **game rules**: small interfaces with `[GameRule("name")]` that the engine declares
and core.game implements as the original does (the original's addresses are in their descriptions). A mod changes one with
a class marked `[Rule]` in its simulation assembly, without Harmony: a constructor that takes the rule's interface
**wraps** the implementation below (call it, or not); a constructor without parameters **replaces** it. Mods stack in load
order (name `core.game` among your dependencies, and any mod whose rule you build on). `Setting` names a bool startup
setting of your mod that switches the implementation; while it is off, the rule is the one below.

```csharp
[Rule(Setting = "richFisheries")]                       // declared in your settings stage, SettingScope.Startup
public sealed class RichFisheries(IProductAmountRule below) : IProductAmountRule
{
    public int Amount(in ProductAmountQuery q) =>
        q.Type.Production.WorkingMode == BuildingWorkingMode.Fishing ? q.Amount * 2 : below.Amount(q);
}
```

A rule is a pure function of its query: read nothing of the match but what the query passes, keep no state, draw no
random number. The rules are resolved once when the mods load (`World.Rules.Get<IProductAmountRule>()`); a match's save
and replay record which implementations ran, and a match whose rules differ from the base game's no longer runs in step
with the original. `validate-mods` lists every rule with its layers. The rules so far: `production.productAmount`
(`IProductAmountRule`, how many units a product slot yields) and `transport.groupMembership` (`IGroupMembershipRule`, which
buildings a goods distribution group serves). The shipped `refined` mod is an example of both. A mod may declare rules of
its own (`[GameRule("vikings.raidSize")]` on an interface of its simulation assembly) for other mods to change.

### Placement rules

Where a building may stand beyond the original's site check is data: `BuildingDef.Placement.Rules` lists rules by name
with parameters (`<Rule use="placement.nearWater" distance="6"/>` in XML, `new SlotUse("placement.nearWater", ("distance",
"6"))` in C#), and every rule must allow a site. The place command, upgrades and build mode (the cursor's mark, the
build menu at a cell) all ask the same check, and so does the computer player when it picks a site. core.game registers `placement.nearWater(distance)`: a shore cell within
`distance` cells of the building's entrance over walkable ground. A rule of your own is a class in your simulation
assembly:

```csharp
[PlacementRule("vikings.onContinent")]             // <Rule use="vikings.onContinent" continent="2"/>
public sealed class OnContinent : IPlacementRule
{
    public IEnumerable<string> CheckParameters(SlotUse use) =>
        use.Get("continent") is null ? new[] { "the parameter continent is missing" } : Array.Empty<string>();

    public bool Allows(in PlacementSite site) =>
        site.World.Map is { } map && map.ContinentAt(site.Cell) == site.Use.Int("continent", 0);
}
```

A rule reads the world and changes nothing, draws no random number and keeps no state. A building that names a rule no
loaded mod registers, or parameters its rule refuses, stops the load naming the building. A later mod's rule of the same
name replaces the earlier one; a match records which mod's rule ran.

### Work behaviours

What a building's worker does is its **work behaviour**, named by the definition (`Production.Behaviour`, with
parameters: `<Behaviour use="salzfeld.saltWork" workTicks="3500"/>`); a building that names none runs the base behaviour
of its working mode (`work.producing`, `work.fishing`, ...). A behaviour is a class with `[WorkBehaviour("name")]` in
your simulation assembly (name `core.game` among your dependencies): one object serves every match, so it keeps no state
of its own. A later mod's class under a name replaces the earlier one, the base game's too.

The easy way is the **step library**: derive from `StepBehaviour` and plan the worker's job as steps. The library walks,
times and saves the job for you:

- `Find(query, out target)`: a target cell (`TargetQueries.NearestShore(radius)`; your own `ITargetQuery`); nothing
  found: the job runs its `Otherwise()` steps instead (none: it ends);
- `WalkTo(target)`: there, leaving the building first; `WalkTo(JobTarget.Door)`: home, inside;
- `Act(kind, ticks)`: the worker's action timer where it stands; the kind picks the clip (`ActionKinds.Work` the work
  loop, `ActionKinds.HandlingSecondHalf` the pick-up); a behaviour with `ScalesWithProductionSpeed` has the sacrifices'
  production speed applied;
- `Carry(good)`, `Deliver()`: a unit in the worker's hands, then into the building's input stock;
- `Produce(product)`: units into the building's output stock, where carriers fetch them;
- `Rest(ticks)`: a wait.

When the steps are done the worker rests for the building's rest time and starts the next job. The shipped `salzfeld`
mod's whole behaviour:

```csharp
[WorkBehaviour("salzfeld.saltWork")]
public sealed class SaltWork : StepBehaviour
{
    protected override Job Plan(in WorkContext job)
    {
        var p = job.Building.Definition.Production;
        return new Job()
            .Find(TargetQueries.NearestShore(p.WorkingRadius), out var water)
            .WalkTo(water).Act(ActionKinds.HandlingSecondHalf, p.Behaviour.Int("fetchTicks", 30))
            .WalkTo(JobTarget.Door).Act(ActionKinds.Work, p.Behaviour.Int("workTicks", 3500))
            .Produce(p.Product)
            .Otherwise().Rest(p.RestTime);
    }

    public override bool ScalesWithProductionSpeed => true;
}
```

`Plan` reads only the definition: a saved game rebuilds the job from it and puts back where the worker was. The
building's panel is the original's production box, chosen from its data (a product, `StockLimit` -1 for the plain one
without input slots). Its other files in `mods\salzfeld`: `defs\salzfeld.xml` (the building, a copy of the Oxen
Breeding), `patches\salzfeld.xml` (its model descriptor in `buildings.xml` and its build-menu icon) and its texts in
`assets\game\language\<language>\salzfeld.txt` (a building's name is its text key). A behaviour that decides
between targets or counts its own state overrides `WorkBehaviour`'s members directly (`IWorkBehaviour` describes each
with the original's decision point).

### Settings

A mod declares its settings in a settings stage, which runs before the data stage: a class implementing `ISettingsStage`,
added in `OnLoad` with `ctx.AddSettingsStage(...)`. A name without a dot becomes `<mod id>.<name>`. `Bool`, `Int`, `Float`
and `String` declare a value; `Int` and `Float` with a minimum and a maximum are shown as a slider, `Choice` (a text that
is one of a list) as a combo box. The scope says who owns it: `User` (presentation and input only, local, applies at
once), `Startup` (read during the data stage and by game rules, part of the mod set, the host's values win; a change
applies the next time the mods load) and `Match`. A setting is labelled by the text key `!<full name>` from your text
tables (a choice by `!<full name>.<choice>`), else by its description.

Where the options show them is yours to choose. The tabs are an open registry: the engine's `graphics`, `shadows`,
`quality`, `audio`, `keys` (key bindings, and core.game's camera and cursor), `interface`, core.game's `game`, and every tab
a mod adds with `Tab(id, title)` are equal. `Section(id, title, tab)` opens a section of your own; the settings you declare
after it stand in it, in their order, your user settings first and your startup settings under a note. Sections stand in
the order they are inserted (the engine's first, then the mods' in load order). A section that names no tab, or one no
loaded mod adds, goes onto a tab of your own under your mod's title, and so do settings declared before any `Section`.
`Section(..., advanced: true)` shows only while the player has the advanced graphics on (for graphics settings beside the
engine's); `Unlisted()` keeps the settings after it stored but out of the options. Match settings are not listed (the host
sets them in the pre-game room).

```csharp
public sealed class VikingsSettings : ISettingsStage               // ctx.AddSettingsStage(new VikingsSettings()) in OnLoad
{
    public void Declare(ModSettings s)
    {
        s.Section("vikings", "!vikings.options", tab: "game");    // beside the base game's options
        s.Bool("richFisheries", true, SettingScope.Startup, "Fisheries catch twice as much");
        s.Choice("raidWarning", "Message", new[] { "Message", "Sound", "Off" }, SettingScope.User, "How a raid is announced");
        s.Tab("vikings.sagas", "!vikings.sagas");                  // a tab of your own; other mods may add sections to it
        s.Section("sagas", tab: "vikings.sagas");
        s.Bool("skaldVoices", true, SettingScope.User, "Skalds sing the sagas");
    }
}
```

### Your own node types

Mods may define Godot node types: `public partial class RaidPanel : PanelContainer` with `_Ready`, `_Process`,
signals and exported properties, as in a Godot project. A mode or overlay returns its view (a `Control`, or any node
for 3D) from `Enter`/`Open`; the game shows it and frees it when the mode or overlay goes.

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

## The supported surface

Every type of the game is public, so your mod can reach anything (and change it with Harmony where it must). The part
you can rely on across versions carries `[ModApi]` (`Sadk.Engine.ModApiAttribute`, shown on the declaration in your
editor): a change to a marked type or member is a breaking change and is named in the release notes. A mark on a type
covers its public members. Anything unmarked may change in any version without notice; if your mod needs it, ask for it
to be marked. The marked types and members (the test `ModApiSurfaceTests` keeps this list equal to the marks):

<!-- ModApi list: kept by ModApiSurfaceTests -->
- `Core.Game.Rendering`: `IMapLayer`, `MapLayers.Register`
- `Core.Game.Rendering.Characters`: `CharacterFamilies.Register`
- `Core.Game.Rendering.Panels`: `UiTips.RegisterProvider`
- `Core.Game.Work`: `ITargetQuery`, `IWorkBehaviour`, `Job`, `JobState`, `JobStep`, `JobStepKind`, `JobTarget`,
  `StepBehaviour`, `TargetQueries`, `WorkBehaviour`, `WorkBehaviourAttribute`, `WorkContext`
- `Sadk.Engine`: `EngineIds`, `ModApiAttribute`
- `Sadk.Engine.Assets`: `AssetKind`, `AssetLoader<TDecoded>`, `AssetLoaders`, `AssetSource`, `IAssetLoader`
- `Sadk.Engine.Content`: `AiAttackLimiterSection`, `AiBattleSection`, `AiCatapultSection`, `AiMilitaryMode`,
  `AiProfileDef`, `AiSacrificeSection`, `AiSpecialSection`, `AnimalDef`, `BaseKinds`, `BuildingAiSection`,
  `BuildingDef`, `BuildingWorkingMode`, `ConstructionSection`, `DepositDef`, `DoodadDef`, `DoodadType`,
  `FavoriteSacrifice`, `GameConfigDef`, `GoodAiSection`, `GoodAmount`, `GoodAmountList`, `GoodDef`, `GoodType`,
  `HarbourDef`, `MilitaryConfigDef`, `MilitarySection`, `PatternDef`, `PlacementSection`, `Position`,
  `ProductionSection`, `ProjectileType`, `RemainsDef`, `Rgba`, `SacrificeCategory`, `SacrificeDef`, `SacrificeEffect`,
  `SacrificeEffectType`, `SacrificeTarget`, `SettlerType`, `ShipConfigDef`, `SignDoodad`, `SignList`, `SignTableDef`,
  `SlotParameter`, `SlotUse`, `SoldierKindTable`, `SoldierLevelTable`, `SoldierSection`, `SoldierType`, `SoundDef`,
  `SoundType`, `SpawnPointTypeDef`, `SpawnType`, `TribeDef`, `WorkBehaviourNames`
- `Sadk.Engine.Data`: `DataStageContext`, `DataSubStage`, `IDataStage`, `ModLog`, `XmlDefinitions`
- `Sadk.Engine.Intents`: `EventAttribute`, `HandlerAttribute`, `Intent`, `IntentEmitter`, `IntentView`, `Mode`,
  `Mode<TParams>`, `ModeAttribute`, `OnAttribute`, `Overlay`, `Overlay<TParams>`, `OverlayAttribute`, `RouteAttribute`
- `Sadk.Engine.Mods`: `IClientMod`, `IMod`, `ISettingsStage`, `ModContext`, `ModSettings.Bool`, `ModSettings.Changed`,
  `ModSettings.Choice`, `ModSettings.Double`, `ModSettings.Enum`, `ModSettings.Float`, `ModSettings.Get`,
  `ModSettings.Has`, `ModSettings.Int`, `ModSettings.Section`, `ModSettings.Set`, `ModSettings.String`,
  `ModSettings.Tab`, `ModSettings.Unlisted`, `ModSettings.Value`, `NamedRegistry<T>`, `SettingScope`
- `Sadk.Engine.Registry`: `ComponentDef`, `Def`, `DefList<T>`, `DefSection`, `Freezable`, `IDefCollection`, `IDefMap`,
  `OmitWhenEmptyAttribute`, `PresentationAttribute`, `Ref`, `Ref<T>`, `RefMap<TKey, TValue>`, `Registry`,
  `RegistryEntry`, `RegistryException`, `RegistryIgnoreAttribute`, `RegistryKind`, `ValidationContext`
- `Sadk.Engine.Simulation`: `ActionTimerStarted`, `AddReason`, `BuildOrderAttribute`, `BuildingAdded`, `BuildingBuff`,
  `BuildingBuffState`, `BuildingCompleted`, `BuildingRemoved`, `BuildingRequest`, `BuildingStockChanged`,
  `CarriedPackageChanged`, `CatapultChanged`, `CellLayer`, `CellResource`, `ChecksumWriter`, `CommandContext`,
  `CommandResolved`, `CommandResult`, `ConstructionBits`, `ConstructionChanged`, `DepositDepleted`, `DepositShown`,
  `EntityAdded`, `EntityId`, `EntityKind`, `EntityRemoved`, `EntityStateChanged`, `FightChanged`, `FightPhase`,
  `FinePos`, `FlagLinkView`, `FlagStackView`, `GameCommandAttribute`, `GameRuleAttribute`, `GarrisonChanged`,
  `GoodBalance`, `GoodFlagChanged`, `GridBits`, `GridRect`, `GroupMembershipQuery`, `HarbourLinked`, `HexGrid`,
  `HitpointsChanged`, `IActionTimerView`, `IArrangementEntryView`, `IArrangementGroupView`, `IAttackQueries`,
  `IBuildingBuffsView`, `IBuildingPlacementQueries`, `IBuildingView`, `IEntityView`, `IFightListView`, `IFightView`,
  `IFlagView`, `IGameCommand`, `IGroupMembershipRule`, `IGrowthView`, `IMapInfoView`, `IMapScriptView`, `IMapView`,
  `IMilitaryBuildingView`, `IMilitaryQueries`, `IMotionView`, `INavyQueries`, `IPackageCargoView`, `IPackageView`,
  `IPlacementRule`, `IPlayerBuildingsView`, `IPlayerContactsView`, `IPlayerSettingsView`, `IPlayerStockView`,
  `IProductAmountRule`, `ISacrificesView`, `ISettlerView`, `ISettlerWorkView`, `IShipRouteView`, `IShipView`,
  `ISoldierTrainingView`, `ISoldierView`, `IStatisticsView`, `IStreetNetQueries`, `IStreetNetView`, `IStreetView`,
  `IUpgradeQueries`, `IVictoryView`, `IWorkBehaviourView`, `IWorldView`, `MapChanged`, `MapLayer`, `MapPos`,
  `MatchDecided`, `MessagePosted`, `NamedAttribute`, `NamedContractAttribute`, `NamedImplementations`,
  `NetTickLengthChanged`, `PackagePile`, `PlacementRuleAttribute`, `PlacementRules`, `PlacementSite`, `PlayerAdded`,
  `PlayerDefeated`, `PlayerRemoved`, `PlayerRenamed`, `ProductAmountQuery`, `ProductionChanged`, `ProjectileAdded`,
  `ProjectileEnded`, `QuestChanged`, `RemainsAdded`, `RemoveReason`, `RuleAttribute`, `RuleSet`, `RunningSacrificeInfo`,
  `SacrificeEffectApplied`, `SacrificeEffectKind`, `SacrificeState`, `SacrificeStateKind`, `ScriptReport`, `ScriptUi`,
  `SettlerPathChanged`, `SettlerRoute`, `SimEvent`, `SimRandom`, `SimSystem`, `SimSystemAttribute`,
  `SoldierFightLinkChanged`, `SoldierLifeChanged`, `SpawnTriggered`, `SpeedChanged`, `StatisticsSampled`, `StreetAdded`,
  `StreetPlannerChanged`, `StreetType`, `StreetUpgraded`, `StrikeLanded`, `TrainingChanged`, `UniqueIds`,
  `UpgradeCancelled`, `UpgradeChanged`, `UpgradeStarted`, `VictoryProgress`, `WorkBehaviourTraits`, `WorkplaceChanged`,
  `World`, `WorldBuild`, `WorldBuildBegin`, `WorldBuildEnd`, `WorldBuildPhase`
- `Sadk.Presentation.Rendering`: `IWorldLayer`, `RenderGlobals.Declare`, `WorldLayers.Register`

## Rules that keep the game stable

- Never ship the game's or another mod's dlls in your `bin\`; reference them (the SDK does).
- Simulation code must not use Godot and must be deterministic: no `Random`, no clocks, no unordered iteration over
  hash sets or dictionaries.
- Mods are unloaded while the game runs ("Apply" in the mods screen). Keep nothing of yours in static fields of other
  code, unsubscribe from other mods' and the engine's events in `OnUnload`, and leave node lifetimes to the game.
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
| `the order of the systems X and Y is open` | give your system both `After` and `Before`, naming two neighbours |
| `references GodotSharp: simulation assemblies must not reference Godot` | set `ModUsesGodot` to `false`, or move the Godot code into a client assembly |
| `could not be unloaded, restart to remove: <your mod>` | something holds an object of your mod after unloading (a static field, an event subscription) |
