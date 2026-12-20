# Moving a mod from 0.3 to 0.4

0.4.0 is the reworked mod API. A mod written for 0.3 is built again against the 0.4 SDK, its ranges raised to `^0.4`,
and changed where the build or the game names a change below. Look up your symptom; each answer names the entry of
[breaking.md](breaking.md) that has every removed line and its replacement. The guide ([README.md](../README.md)) shows
the 0.4 way of each mechanism, [surface.md](../surface.md) every rule, piece, service, event and registry by name.

## The game refuses the mod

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
| `[Named("name")]`, `[WorkBehaviour("name")]`, `[SettlerClass("name")]`, `[PlacementRule("name")]`, … | `[SlotImplementation("name")]` |
| `[AiTask("n", After = "x")]` | `[SlotImplementation("n"), AiTaskAfter("x")]` |
| `[VictoryCondition("n", Title = "t")]` | `[SlotImplementation("n"), VictoryConditionTitle("t")]` |

(breaking.md, "Slots in one spelling".)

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

**A save made under 0.3 loads with a warning** that its mod set differs (the registry checksum changed with the base
names). A save made with Archery, Guild, WarehouseBan, NavalCombatFix, BuilderProfession or Hill loads without those mods'
per-entity and per-player state; a ship or settler in a mod's state of 0.3 (Fleet's docked ship, a herald) stands in a
state nothing drives. Command logs and replays of 0.3 replay without their checks. ("Components on everything", "Mod states
by name", "The lockstep checks one part of the world a net tick".)

**A match part with an order below 1000 runs among the base game's parts**, which are named entries of `MatchParts.Registry`
with the orders 100 to 800; without an order it still comes after them. ("The match's parts and record consumers through
the open registries".)
