# Moving a mod from 0.3 to 0.4

0.4.0 is the reworked mod API. A mod written for 0.3 is built again against the 0.4 SDK, its ranges raised to `^0.4`,
and changed where the build or the game names a change below. Look up your symptom; each answer names the entry of
[breaking.md](breaking.md) that has every removed line and its replacement. The guide ([README.md](../README.md)) shows
the 0.4 way of each mechanism, [surface.md](../surface.md) every rule, piece, service, event and registry by name.

## The game refuses the mod

The game leaves out a mod it cannot use, with every mod that requires it, and loads the others. A message in the main menu
and the mod's row under "Mods & Tools" say so in the player's language; the log has the line quoted here.

**`requires core.game ^0.3, but core.game 0.4.… is enabled`** (or `works with …` for an `<Optional>`). A `^0.3` range
ends before 0.4.0, which may break a mod built for 0.3: the refusal is the range doing its job. Build the mod against the
0.4 SDK, fix what the build names (below), then write `version="^0.4"` for `core.game`, `core.mainmenu` and every
other mod you depend on in `mod.xml`.

**`<Mod>.dll uses <member>, which the game 0.4.… does not have: the mod was built for another version`**. The mod's
assembly was built against 0.3 and calls a member 0.4 removed or changed (the game checks every reference before the mod's
code runs). Build it again against the 0.4 SDK; the compiler then names each place.

**A source mod does not load, and the log names its files: `src/…(line,col): error CS…`**. The game compiles a source
mod's files as the SDK builds a project, so the errors below show up at the load. Fix them in the files; in the source
repository `Sadk.Headless validate-mods` lists them without starting the game.

## The build warns, the game's start names the mod

**Warning `SADK0005` on `[GameRule]`, `[Rule]`, `[NamedContract]`, `[Named]`, `[WorkBehaviour]`, `[AiTask]`, …, and a
message at the game's start that names the mod: "uses deprecated attribute names"**. Slots have one spelling now: `[Slot]`
on the contract, `[SlotImplementation]` on the class. The old names still work in 0.4 and will not in a later version.

| 0.3 | 0.4 |
|---|---|
| `[GameRule("area.decision")]` on the contract | `[Slot("area.decision")]` |
| `[Rule]` on a layer or replacement | `[SlotImplementation]` |
| `[NamedContract("registry")]` on the contract | `[Slot("registry", Pieces = true)]` |
| `[Named("name")]`, `[WorkBehaviour("name")]`, `[SettlerClass("name")]`, `[PlacementRule("name")]`, `[ComponentType("name")]`, … | `[SlotImplementation("name")]` |
| `[AiTask("n", After = "x")]` | `[SlotImplementation("n"), AiTaskAfter("x")]` |
| `[VictoryCondition("n", Title = "t")]` | `[SlotImplementation("n"), VictoryConditionTitle("t")]` |

(breaking.md, "Slots in one spelling".)

**Warning `SADK0006` on `IBuilderFinishedRule`, `BuilderFinishedQuery` or `BuilderFinishedLayer`.** What becomes of a finished
builder is the piece `construction.builder`: derive from `CoreGameConstructionBuilder` and override `Finished(in
ConstructionBuilderContext c)` (the same `Village`, `Site` and `Builder`; `base.Finished(c)` sends him home). Your layer of the
old rule keeps working in 0.4: the base piece asks it in its place.

```csharp
[SlotImplementation(ConstructionNames.Builder)]                              // was [SlotImplementation] over BuilderFinishedLayer
public sealed class Stays(IConstructionBuilder below) : CoreGameConstructionBuilder(below)
{
    public override void Finished(in ConstructionBuilderContext c) { /* … */ base.Finished(c); }
}
```

**Warning `SADK0007` on `AiAttackQuery.Target` or its four-argument constructor.** The query names the enemy building by its
id and its view: `q.TargetId`, `q.TargetView` (`IBuildingView`: its cell, owner, type, military values) in place of
`q.Target`; a query made by hand takes `(player, building.Id, building, profile, ratio)`.

(breaking.md, "The builder's finish is a piece; the attack query by id and view".)

**Warning `SADK0008` on `[Published]`, `[PublishedOver]`, `FrameSnapshot`, `ViewPublisher` or `ShownWorld.RoutedViews`.** No view
is published to the main thread's frames any more, and these do nothing. Take the attributes off your view interfaces and
delete a hand-written publisher or a snapshot's partial class; what your drawing shows comes with the records (your events, or
a `[Stream]` value struct), what your interface shows is asked (`IWorldQuery<T>`, `MatchContext.Ask` or `Watch`).

(breaking.md, "The view publication is retired".)

## The build fails

**`'WorldLayers' does not contain a definition for 'Register'`** (and `MapLayers.Register`, `HudWidgets.Register`,
`MatchParts.Register`, `InfoBoxes.Register`, `SelectionActions.Register`, `CharacterFamilies.Register`, `UiTips.RegisterProvider`,
`MainMenuConditions.Register`, `EditorRegistry<T>.Register`, …). Every registry is a `Registry<T>` behind a
`RegistryKey<T>` field; there are no static `Register` methods and no handles to dispose. Register in `OnLoad` with
`ctx.Register(HudWidgets.Registry, "myWidget", () => new MyWidget(), order)` or by the attribute on the class
(`[HudWidget("myWidget")]`, `[MapLayer(…)]`, `[WorldLayer(…)]`); wrap with `ctx.Wrap(key, name, …)`. Your entries go when your
mod unloads, so drop their `ctx.Own(…)` and their `OnUnload` code. (breaking.md, "The open registries"; the map editor's
registries: "The map editor's content by kind and by section".)

**`The type or namespace name 'WorkBehaviourNames' does not exist in the namespace 'Sadk.Engine.Content'`** (and
`SettlerClassNames`, `AiTaskNames`, `IAiTaskOrder`, `SacrificeEffectNames`). The base game's piece names are core.game's:
`using Core.Game.Work;`, `Core.Game.Settlers`, `Core.Game.AI`, `Core.Game.Sacrifices`. A mod without core.game writes the
registry names from `Sadk.Engine.Content.SlotRegistries`. (breaking.md, "The base game's piece names are core.game's".)

**`OriginalPatternFlush`, `OriginalPlaceBuilding`, `OriginalStreetSplit`, `OriginalStreetUpgrade` or
`OriginalSoldierUpgrade` not found** (warned as `SADK0002` in 0.3). The base game's implementations are named
`CoreGame…`: derive from `CoreGamePatternFlush`, `CoreGamePlaceBuilding`, `CoreGameStreetSplit`, `CoreGameStreetUpgrade`,
`CoreGameSoldierUpgrade`. Also gone: `ModContext.OriginalBuildChecksum` (`SADK0001`), `MapEditing.AiLevels` (`SADK0003`:
`MapEditing.ComputerLevels`), `StartMarks.Colours` (`SADK0004`: `PlayerPalette.Of(…).Count`). (breaking.md, "The members
deprecated in 0.3".)

**`FirstModState` not found** (`MilitaryMission`, `ShipExpedition`, `ShipFerry`, `NamedSettler`, `StreetCarrier`). A mod's
own state is named: `public static readonly ModState Docked = new("mymod.docked");`. It converts to its number, so
`Enter(Docked)` and a comparison compile; a `case Docked:` becomes an `if` or a `when`. (breaking.md, "Mod states by name".)

**`'IMatchHost' does not contain a definition for 'RequestSave'`** (and `SetLocalTimeScale`, `FinishLog`, `SaveDue`,
`Owed`, `Options`, or `World` used as the concrete `World`). `MatchContext.Host` is the match's host as a part sees it
(`IMatchHost`: the clock, the shown world, the commands, the questions); the context has `c.Clock`, `c.Submit(command)` and
`c.Watch(query)` beside `c.Ask`. A save, the local time scale and the command log are the match's service
`c.Services.Get<IMatchDriver>()` (`Save`, `SaveExtension`, `SetLocalTimeScale`, `WriteLog`). A mod that found the driver's
node and took `SimDriver.Host` builds still, but that host is the driver's: take the context in a match part of your own
(`ctx.Register(MatchParts.Registry, "mymod.part", c => …)`). (breaking.md, "The match's host a part sees, the match's driver
service".)

**`'ShownWorld.Seal(…)' is inaccessible due to its protection level`** (and `Show`, `ShowGrids`, `ShowTick`,
`new ShownWorld(…)`, `new GridMirror(…)`, `GridMirror.Apply`), **`'ShownWorld' does not contain a definition for 'SwitchOver'`**
(and `SwitchBack`, `PublisherSet`); `FramePublication` and `GridPatcher` are gone from the guide's list. The read model's
wiring is the tick driver's, and no view is switched over to a frame: ask a question (`c.Ask`, `c.Watch`) and read the grids
from `c.Grids`. (breaking.md, "The read model's wiring leaves the marked surface", "The view publication is retired".)

**`'ChecksumOrder': no suitable method found to override`**; **`World.ComputeChecksum` not found**. The lockstep checks
every system's state hash in turn: drop the override; a tool reads `World.ComputeStateHash()` or
`ComputeNetTickCheck(netTick)`. (breaking.md, "The lockstep checks one part of the world a net tick".)

**A closed kind became an open one.** A number or an enum of the base game is a kind a mod adds to; read it by its handle or
its name:

| 0.3 | 0.4 | breaking.md |
|---|---|---|
| `OrderContext.Category == 0` (an `int`) | `c.Category.Name == OrderCategoryNames.Common`, the category's flags (`Restock`, …) | "Order categories are a kind" |
| `SacrificeModifiers.OwnBonus(type)`, `SetValue(name, …)` | the modifier's handle (`sacrifices.ModifierKinds.CarrierSpeed`), a modifier of your own (`ISacrificeModifier`) | "Sacrifice modifiers are a kind" |
| `BuildingBuff.Armor`, `BuildingBuffState.Count` | the buff kinds (`VillageSystem.BuffKinds`, `IBuildingBuff`) | "Building buffs are a kind" |
| a size mask compared with 8 or 0x10, a footprint walked by hand | `map.PlacementClasses` (`Footprint`, `ClassOf(type).ShipSite`) | "Placement classes are a kind" |
| `SoldierType.Sword`, `SoldierType="Bow"` in XML | `SoldierSection.Kind` (an `int`), `<Soldier Kind="1"/>`, `soldier.IsRanged` | "Soldier kinds are a kind" |
| a statistics category (`StatisticCategory`, a system) | a series (`StatisticSeriesKind`, `[SlotImplementation("name")]`, an id of 8 or more) | "Statistics series are a kind" |

**`Garrisons.UpkeepPeriod` (and the other constants of the executable) is no constant.** The values are data: read them from
the match's configuration (`military.Config.Limits.UpkeepPeriod`), change them in XML
(`<Update kind="config" key="military"><Limits UpkeepPeriod="10"/></Update>`). (breaking.md, "The executable's constants as
data".)

**`SettingDeclaration` not found**: it is `SettingDescriptor` (`ModId` is `Owner`). **The load stops: a setting declared
twice**: a setting declared by its attribute (`[StartupSetting("x", Default = …)]`) is not declared again in a settings
stage. (breaking.md, "Settings declared on the code that reads them", "One descriptor for every setting".)

**`BuildingComponent` not found**: a component is the engine's `ComponentInstance` (same `Use`, `Type`, `State`, `Name`);
`building.Component(name)` returns one. (breaking.md, "Components on everything".)

The following changed in 0.3.3 already; a mod built for 0.3.0 to 0.3.2 meets them now:

- **`InfoBoxPart.Update` has no suitable method to override**: a box's content is read on the simulation's thread. Move the
  override into a content class (`BoxContent.Read`) and read its values from `Shown` in the part (`InfoBoxPart<TContent>`);
  an extension's `Update` becomes a content reader, registered with the extension in 0.4
  (`ctx.Register(InfoBoxes.Extensions, name, new BoxExtension(box, make, read))`). ("The info boxes read on the simulation's
  thread", "The open registries".)
- **`IMilitaryFlagProvider.FlagOf(world, building)`** is `FlagOf(BuildingDef type, BuildingRenderInputs inputs)`. ("The
  military flag from the tick records".)

**`'BuildingLayer' does not contain a definition for 'Source'`** (and `StreetLayer.Source`). A layer takes a list of
sources: `var added = layer.AddSource(mySource)`, and `added.Dispose()` takes yours away. In a match the base game's own
source is the match's `IBuildingSource` (`IStreetSource`): to change what the layer draws of the base game's buildings, wrap
that service (`ScopeService<MatchContext>.Of<IBuildingSource>((c, below) => …)` in `MatchServices.Registry`) instead of
replacing the layer's one source. (breaking.md, "The renderer's feeds as record consumers of their own".)

**`cannot convert lambda expression to type 'CharacterClass'`** at `ctx.Register(CharacterFamilies.Registry, …)`. A family's
entry is its render class: derive from `CharacterClass` (or a base game's class, `CoreGameAnimalClass`, …) and override
`Resolve(library, type)` with the lambda's body; the flags the renderer read from the family's name are the class's
(`FollowsGround`, `Pick`, …). (breaking.md, "Render classes and clip event kinds by registration".)

**`'MapObjectVisuals' does not contain a definition for 'BorderLand'`** (or `BorderLayer.OriginalLand`): the border
posts' looks are `visuals/borders.xml` (`BorderLooks.Of(rc).Of(BorderLooks.Land).Model`); a mod that patched
`<Border land water>` in `visuals/map-objects.xml` sets the `model` of `<Post kind="land">` in `visuals/borders.xml`
instead. (breaking.md, "Looks as documents keyed by kind".)

**`'MilitaryFlagState' does not contain a definition for 'Bow'`** (or the constructor's `Bow:` argument): the flag names
the soldier kind, `SoldierKind: 1` for `Bow: true` and `0` for `false`; the flag's meshes come from the kind through
`visuals/buildings.xml` (`<MilitaryFlags><Kind number>`). (breaking.md, "The minimap's parts, the exploration source and
the flag by soldier kind".)

**`'RenderGlobals' does not contain a definition for 'Declare'`**: a shader global is a registry entry. Write
`ctx.Register(RenderGlobals.Registry, "mymod_tint", new ShaderGlobal(GlobalShaderParameterType.Color, Colors.White))` where
you wrote `ctx.Own(RenderGlobals.Declare("mymod_tint", GlobalShaderParameterType.Color, Colors.White))`; it goes with the
mod as before, and `RenderGlobals.Set` is unchanged. **`'IMapEnvironment.ShowAll' … no setter`** in a class of yours that
serves the map's environment: add the setter (the map editor sets it). **`'EnvironmentView' does not contain a definition
for 'EnvironmentLayer'`**: it is `Environment`, the map's `IMapEnvironment`. (breaking.md, "Shader globals, the map layers'
order and the map's environment through the registries".)

## It builds, but behaves differently

**`InvalidOperationException` from `MatchContext.World.View<T>()` (or `TryGet`, `Query`) in a match part, a HUD widget or
a tool.** The main thread reads no live world while the simulation runs on its own thread; the message names what to use:
`MatchContext.Events` for what happened, `MatchContext.Ask(world => …, answer => …)` for a question,
`MatchContext.Players` for the roster, `World.Map` for the grids. Code that runs in the simulation (systems, rules, pieces,
commands, components, `BoxContent.Read`) is not affected. (0.3.3; "The main thread of a match reads no live world"; the
guide's "What a part reads of the world".)

**A command's effect is not there right after `Submit`.** It runs between two ticks a moment later; wait for its
`CommandResolved` event. (0.3.3; "The simulation runs on its own clock".)

**A handler of `EntityAdded` or `EntityRemoved` sees buildings too.** A handler gets the events of its type and of every
type derived from it (`BuildingRemoved` reaches `On<EntityRemoved>`): test `e.Kind` where you meant one kind. ("One event
dispatcher, delivery to base types".)

**Your system that implements a base game's service interface takes the service over.** A side
(`IVillageSacrifices`, `ISettlerHomes`, …) is the implementer of the mod loaded last, wherever it stands in the tick; pass
on what you do not change to `World.ServiceBelow<T>(this)`. ("Services between systems by name".)

**A save made under 0.3 loads**, with a box that names the mods that changed since (the log: that its mod set differs, the
registry checksum changed with the base names). The shipped mods read what they had saved. Where your mod turned a system's
table into components or its numbered states into `ModState`s, an old save's section and numbers are read only by an
`ISaveUpgrade` of yours: a public class whose `Upgrade(SaveLoad load)` takes the old section from `load.Former("mymod.system")`
and puts it where it is kept now (the SDK's README, "Saving your state", has one). Without it the section is dropped, the
player's box names your mod as having lost its state, and a ship or settler in a numbered state stands in a state nothing
drives. Command logs and replays of 0.3 replay without their checks. ("Components on everything", "Mod states by name",
"The lockstep checks one part of the world a net tick".)

**A save, a command log and the join check record only the rules and pieces that go beyond the base game.**
`RuleSet.Record`, `NamedImplementations.Record` and the identity's `Rules` and `Named` leave out a rule or a named piece whose
layers are all the engine's and the built-in mods' (`SimulationCatalog.BaseOwners`) with none decided by a match setting; your
layer is recorded with the base game's layer it wraps, a rule or a piece of your own with its layers, a layer switched or
parametrised by a match setting with its values. A save or a log of 0.3, or of an earlier 0.4 build, which listed the base
game's rules and pieces too, loads with the warnings it had and no new one (a load reads those entries as the base game's,
`MatchIdentity.Compare` with the catalog's base owners), plays on, and saves again in the new form: the base game's save is
3580 bytes smaller, a modded one by the base game's rules and pieces. The checksum is as it was (`RuleSet.Fingerprint` still
lists every rule while a mod layers one), so a command log of before replays with its checks. Code that read
`RuleSet.Fingerprint` as the recorded rules reads `RuleSet.FingerprintOf(rules.Record)`. ("The base game records nothing",
docs/remake/mod-api.md U4.)

**`settings.xml` and the profile keep only the settings the player chose.** An untouched setting has no value in the file, so
your next version's other default reaches it; a choice equal to today's default stays. A file of 0.3 wrote every value: all of
them count as chosen. Code of yours that sets a setting's property on a player's choice and wants the default kept as a choice
calls `section.Choose(property)`; `SettingsSchema.Write` writes the chosen settings and takes the others' attributes out
(breaking.md, "Settings: the chosen ones stored, a mod's own sections"). A section of your own goes through
`ctx.AddSettingsSection` now, which keeps it in `settings.xml` and places it in the options; its items are
`<mod id>/<element>.<property>`, not `<type>.<property>`.

**A map layer of yours with an order and `after:` (or `before:`) stays at its order** when that keeps the constraint; it
was moved right beside the layer it names. Leave the order out to stand right beside it, which is what a layer placed by a
name usually wants: `ctx.Register(MapLayers.Registry, "mymod.grid", () => new GridLayer(), after: MapLayers.Terrain)`. A
name nobody registers is reported in the log instead of passed over. ("Shader globals, the map layers' order and the map's
environment through the registries".)

**A match part with an order below 1000 runs among the base game's parts**, which are named entries of `MatchParts.Registry`
with the orders 100 to 800; without an order it still comes after them. ("The match's parts and record consumers through
the open registries".)

**A building type of yours without a `<Building>` in `buildings.xml` shows as a depot**, a texture whose look is
missing as the plain ground; before, both were left out. Give your type its descriptor (`<tribe>_<gfx name>`) or your
texture its look; the debug panel's report names each stand-in. ("Looks as documents keyed by kind".)

**A clip's child elements of other names are events now, if a kind is registered for them.** An `<Animation>`'s or a
building clip's children are made into events by the clip event kind of their element's name (`ClipEventKinds`); an
element without a kind is left out and reported once (the base game knows `Sound` and `Particle`). A building's children
with a `file` are its clips by name, not only `DoorOpen`, `DoorClose` and `Working`. ("Render classes and clip event kinds
by registration".)

**A component's section shows on a flag, a street or a ship too, and a player's or the world's in a panel of its own.** An
info box shows the sections of the selected entity whatever its kind (it showed a building's alone); a player's components
show in the panel of the top bar's button, the world's beside the quest log. A component that should not show there
describes no section (its state is no `IInspectable` and no `ComponentSection` is written for it). A button's
`ComponentAction` now names the holder's kind; its three-field form still means an entity's component. ("Components on
screen: a component's command names its holder".)
