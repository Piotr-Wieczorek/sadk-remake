# Remake: the mod API, one mechanism per need

Part of the remake design set ([README.md](README.md)). It fixes the mechanisms a mod uses to change the game, the rules
for using them, and the plan that moves the code onto them: the design of the code review of 2026-12-17, as master builds
it. Where the build took another shape than the design, this document states what was built. Each mechanism names what
is still `[TODO]`; §6 is the migration plan, gap by gap (api-1 to api-43), with its state.

Where the details live, so that this document does not repeat them: the mechanisms' reference for authors is
[mods.md](mods.md) §14 (slots, components, mod states, the open registries) and §6 (settings); the openings area by area
(military, navy, economy, computer players) are [mod-surface.md](mod-surface.md); the read model is
[sim-boundary.md](sim-boundary.md) §4.3 and §4.4; the guide for authors is `src/Sdk/README.md`, the breaks of each version
`src/Sdk/api/breaking.md`. This document says which mechanism serves which need, how far each is built and what comes
next.

Tags as in every document (`../design-principles.md` §9): **[implemented]** with the commit that built it, **[TODO]**,
**[in work]** for a gap a lane is building now (its code is not on master and not described here), **[inferred]** for
what was not checked in the code.

The version: the refactor's result is **0.4.0** (master since 39f92e88). A break of the marked surface raises the minor
in 0.x; a mod that requires `^0.3` is outside 0.4's range and is refused at load until its author raises the range
(`LoadOrder`). 0.3.3 (f36844b2) already shipped pattern 3's breaks (§5.1).

---

## 1. Principles

**U1. One mechanism per kind of need.** For every need there is one mechanism (§3.1), with one spelling, one stacking
rule, one lifetime and one record in the match identity. Two mechanisms for the same job are merged; a third is a defect.

**U2. Every extension has a scope and an owner; nothing is static.** A registration lives in a scope (the mod set, the
world, the match, the editor session, a screen) and belongs to the mod that made it, by construction: found by attribute
when the scope is built, or registered through the scope's own `Register`, which records the calling mod. Scopes drop
their registrations when they end. No mod has to call `ctx.Own` to avoid a leak, and no registry is a mutable static.

**U3. core.game uses only the front door.** The base game registers its rules, pieces, systems, kinds, components,
parts, widgets, boxes, layers and services through the mechanisms a mod uses, at the same grain. A test fails when
core.game constructs a registered part directly, calls a non-public member of another system, or the engine names a
base-game thing.

**U4. The base game records nothing.** A slot whose every layer is the base game's, a component nobody declares, a kind
whose entries are all core.game's, a setting at its default: each writes nothing into the match identity, the save, the
checksum or the state hash (`../design-principles.md` §4.3), so the base game's bytes do not change while the surface
grows. For the slots' record in the match identity this is per slot [implemented, 0.4.0]: a rule or a named piece is
recorded (`RuleSet.Record`, `NamedImplementations.Record`) while its chain holds a layer of an owner beyond the base game or a
layer a match setting decides (`ResolvedRule.Recorded`); the base game's owners are the engine's and the built-in mods'
(`SimulationCatalog.BaseOwners`). A load reads the base game's entries of a record written before this, which listed them,
as the base game's (`MatchIdentity.Compare`). [TODO] The checksum's part of the slots (`RuleSet.Fingerprint`,
`NamedImplementations.Fingerprint`) still lists every slot once a mod layers one, the base game's included: a modded
match's checks change when core.game opens a rule or a piece (`docs/known-bugs.md` "The base game's rules in a modded
match's checksum").

**U5. Open by default, closed by reason.** Everything is public. A ported function is reachable unless it carries
`[decision: closed — <reason>]` (an invariant, a format, a measured hot path). An analyzer enforces it (M14).

**U6. Marked where stable, generated where regular.** The stable surface carries `[ModApi]` at class level and is kept by a
signature baseline. Regular surfaces are written by source generators shipped in the SDK (the read model's change streams,
the rules' layer classes; port pieces and the surface reference to come). Hand-written code
remains only where a generator cannot know the meaning.

**U7. Hot paths pay nothing unless stacked.** A slot in a hot path is resolved once per world into a field; an unstacked
slot is a direct call; a question asked per item in an inner loop is answered once per recompute into a table. An
extension that costs garbage or a lookup per item in hot code is not accepted.

**U8. The main thread reads records and asks questions.** The simulation runs on its own thread and clock (pattern 3,
the maintainer, 2026-12-17; sim-boundary.md §4.3, §4.4), and nothing on the main thread reads the live world. What the
presentation and a mod's match parts know of the game comes as tick records (events, motion samples, render inputs, grid
patches into the grid mirror) or as answers to questions (`IWorldQuery<T>`, standing or one-shot); what they change goes
as a command. Rules and pieces run on the simulation thread only. Every stream is proven complete by a differential
test, and no handover costs more as the world grows.

---

## 2. The mechanisms

| | Mechanism | A mod uses it to … | State on master |
|---|---|---|---|
| M1 | **Registry kinds and definitions** | define a thing or a kind of thing; set a number that belongs to content | built; closed kinds opened area by area (api-16 to api-19) |
| M2 | **Named slots** (rules and pieces, one resolver, one layer base) | replace or wrap a decision or a behaviour by name | built (api-5 to api-7); presentation rules built (api-12, first user the audio, api-37) |
| M3 | **Port pieces** | reach a ported function of the original that no finer slot reaches | the analyzer built (api-3); the generator [TODO] |
| M4 | **Systems and capabilities** | run per tick; offer or find a capability | built |
| M5 | **Events** (one dispatcher) | react to a moment, in the tick and on the main thread | built (api-4); the missing moments built, made while wanted (api-27) |
| M6 | **Operations** | act: every transition the base game makes, with its event | opened area by area; the sweep [TODO] (api-27 to api-33) |
| M7 | **Attached state** (components, mod states, grid layers) | keep state on anything that exists | built: components and mod states (api-13, api-14), declared grid layers (api-15) |
| M8 | **Records, questions and the grid mirror** (the read model) | read the game from the main thread; stream its own state | built by pattern 3; the doors for mods [TODO] (§5) |
| M9 | **Commands** | add a player action, or wrap one | built; one wire form [implemented, api-42]; ownership as a declaration [TODO] |
| M10 | **Settings** (one declaration, one descriptor) | make a value a startup, match, slot or user choice | built (api-10 in part: the engine screen's rows) |
| M11 | **Presentation registries and services** (scoped, owned) | add, replace or wrap a presentation part | built (api-11, api-12; the order's constraints, refused registrations and the shader globals, api-35) |
| M12 | **Layouts, widgets, intents and looks** | change or add UI elements and how kinds of things look | layouts, intents, widget kinds and theme data built (api-26); clip events, figures, the minimap's parts and symbols, the exploration source and the looks of streets, borders, buildings, flags and the ground built (api-35); buff looks [TODO] |
| M13 | **Lifecycle and packaging** | load, get ready, unload; ship code, data and assets | built (api-9, api-43) |
| M14 | **Surface stability and tooling** | know what is stable; be told when it breaks | built (api-1 to api-3; the generated reference and the guide by mechanism, api-43) |

Harmony stays the last resort, visible in the match identity (mod-surface.md P7 to P10).

### M1. Registry kinds and definitions

**Built.** The registry with its kinds and three data sub-stages in C#, XML and Lua (mods.md §6.3, §14.1): `defs/*.xml`
with `parent` and `<Update>`, and `<FinalFixes>` [implemented, 0.4.0, 2529c606]; typed attached sections on a definition
(`Def.Attached`); the registry frozen and checksummed. A definition names the pieces it uses by `SlotUse` fields, each
marked with the piece registry it names (`[SlotOf]`: a building's work behaviour and placement rules, a sacrifice's
effect, a computer player's tasks, a good's settler class, every definition's components; `Sadk.Engine/Registry/Def.cs`,
`Sadk.Engine/Content/*Def.cs`). One check, `SlotUses.Check`, reports an unknown name, a duplicate or a contract's
parameter problem for every definition of every kind, a mod's own kind included [implemented, e7a44760]. The base names
(`work.*`, `settler.*`, the computer players' base tasks, the sacrifice effects) are core.game's: its final fixes write
them into the definitions (`CoreGameMod.FinalFixes`, `Sadk.Simulation/CoreGameMod.cs`), so the engine names no base-game
piece; the registry checksum changed with it (the maintainer, 2026-12-19), and a save of 0.3 loads with the match
identity's warning.

**Kinds of behaviour, as built.** The design proposed a kind entry per kind of thing (`StreetKindDef`, `SoldierKindDef`)
carrying flags and slot names. Where the members of a kind differ by what they do, the build makes the kind a **piece
registry**: the base game's members are core.game's pieces under their names, a mod's member is a piece of its own after
them, and what a member needs as data are fields of the definitions that name it by `SlotUse`. Master has 23 piece
registries beside 25 rules (`[Slot(…, Pieces = true)]`): the settler classes, work behaviours, job step kinds, sacrifice
effects, victory conditions, garrison policies, placement rules, component types, command handlers, the computer
players' tasks, the village's orders and production, the animals' behaviours, and the transport's and the navy's pieces. A kind that is only
data (no behaviour of its own) stays a registry kind with its definitions. The rules for a kind are mods.md §14.6; api-16 applied them to the
order categories, the sacrifice modifiers, the building buffs and the expansion producers (6b8e9edb), api-18 to the soldier kinds
(`military.soldierKind`: the fight's per-kind counts sized by the match's kinds, a mod's kind trained, garrisoned, sent and
fought with; decision 5) and, as data, to the ship types (`ShipTypeDef` entries beside the base type's configuration,
`Ship.Type`).

**Rules.**
- A new `enum` over content is a review finding; so is a literal id compared in code. Enums stay only for contracts
  nobody extends (the original's state codes below `ModStates.First`, file formats, wire tags), and say so in their doc
  comment (`[decision: closed — format]`).
- Data on a type: a subclass (`type=`) when the kind is a different thing; an attached section when code adds facets to
  existing kinds; a component (M7) when it is state per instance.
- A tunable value is never `const` (`../design-principles.md` §4.7): an exe constant that belongs to content is a
  definition or config field with the exe's value as its default and its address in the doc comment, written so that
  the base checksum does not change; a policy number per match is a slot parameter or a setting (M10).
- **Defaults as data** [implemented, api-19]: the executable's constants are sections of the definitions they belong to,
  each field's initial value the original's with its address: `MilitaryConfigDef.Limits` (the zone limits, the release
  cooldown, the upkeep, message, distance and allocation periods, the flag's soldier cap, the replacement's health divisor,
  the path cache's lifetime, the fight's target weights, the sea reach, the strike pause), `GameConfigDef.Gatherers`,
  `.Settlers`, `.Buildings`, `.Animals`, `AnimalDef.Limits`, and per computer-player profile `AiProfileDef.Periods` (the
  period of every piece of the player's work; 0 turns it off), `AiProfileDef.BuildOrder` (the needs' stage times),
  `AiProfileDef.Orders` (the priorities and radii of the modules' construction requests) and `AiProfileDef.Limits` (the
  stock limits, distances, counts and search bounds inside the tasks). `[OmitWhenDefault]` (`Sadk.Engine/Registry/Def.cs`) leaves
  a field or section out of the registry checksum while it equals a new instance's, so the base checksum stays; a mod's
  change enters it. A constant that is part of a rule's formula stays in the rule's base implementation (the strike's
  moving penalty and superiority, `military.hitThreshold`, `military.groupSuperiority`; the attack reach's falloff,
  `military.attackReach`; the computer players' scoring weights, `ai.siteScore`, `ai.attack`, `ai.attackTargeting` and the
  named task steps, while their thresholds are `AiProfileDef.Limits`); roundings, sentinels and the fine grid's geometry stay
  code (`[decision: closed — algorithm]`).

**[TODO].**
- The kinds still closed as enums or integer codes: api-16's remainder (a full abstract order target); the statistics
  screen's view of a mod's series (the client's).
- Defaults as data (api-19): the computer players' scoring formulas' constants (the site score, the expansion's and the
  military allocation's scores, the military ranking, the construction score, the attack's mode factors) are code in the
  formulas, to go to the rules of api-32 (A8) with them; the shared resource maps' sweep (S 00588aa0) and the radii of the
  site scores' own searches are code too (`docs/known-bugs.md` "The executable's constants still in code").
- core.game's literal-id tables are C# (`GoodRulesDef.AttachOriginalRules`, `AiGoodRolesDef.AttachOriginalRoles`, called
  from `CoreGameMod`): they become data-stage records keyed by key.

### M2. Named slots: rules and pieces

**Built** [implemented, 2cbe54e0, e7a44760; mods.md §14 item 7].
- **One concept.** A slot is a name bound to a contract interface. `[Slot("area.decision")]` on the interface declares a
  **rule**: one name, a pure contract, stacked in layers. `[Slot("registry", Pieces = true)]` declares a **piece
  registry**: many names, chosen by data (a `SlotUse`) or used by name. `[SlotImplementation("name")]` on a class
  registers an implementation (`Sadk.Engine/Simulation/Rules/SlotAttributes.cs`).
- **One resolver**, `SlotSet` (`Rules/SlotSet.cs`), behind `RuleSet` and `NamedImplementations`: one discovery, one
  `Setting=` switch, one per-match rebuild, one record in the match identity, one set of diagnostics. A class with both
  constructors wraps when something is below and replaces otherwise (decision 2). The record holds the slots beyond the
  base game alone (U4, `SlotSet.Recorded`): a rule or a piece of the engine's and the built-in mods' layers only, none decided
  by a match setting, is not in the identity, so a rule or a piece core.game opens changes no save or log (decision 12); the
  checksum's fingerprints still list every slot while a mod layers one (U4's [TODO]).
- **One layer base**, `Layer<TContract>` (`Rules/Layer.cs`, `Below`); `StackedRule<T>`, `StackedPiece<…>` and
  `CommandHandler<T>` derive from it.
- **Generated layers.** `Sadk.Slots.Generator` writes every rule interface's layer class beside it (`FooLayer` for
  `IFooRule`: one public virtual per member, each asking `Below`); a member a rule gains reaches below without an edit of
  any layer. The SDK ships the generator (`src/Sdk/Mod.props`, `analyzers/`).
- **Handles.** `world.Rules.Slot<T>()` gives a `RuleSlot<T>` (`Top`, `IsBase`), fetched once in a system's `Start`. A
  piece is found by its name (`NamedImplementations.TryGet`) or by the `SlotUse` of the definition that names it.
- **One spelling.** The old names (`[GameRule]`, `[Rule]`, `[NamedContract]`, `[Named]` and the attributes derived from
  it) are deprecated: a mod using them loads and runs in 0.4, the load logs it, the game's start names it, and the
  compiler warns (SADK0005; `Sadk.Engine/Mods/DeprecatedNames.cs`; the test mod `OldNamesMod`) [implemented, e7a44760].
- **Base implementations** carry the prefix `CoreGame…` (decision 4).
- **Presentation rules** [implemented, 0.4.0]: `[Slot("area.decision", Presentation = true)]` on a contract of a presentation
  assembly declares a decision of the presentation; its implementations are `[SlotImplementation]` classes of the mods'
  client assemblies, the base game's `CoreGame…` in core.game's client code. The set resolves them once, after its
  simulation code, through `SlotSet` with a presentation flavour of the rules' discovery (`RuleSet.RuleKind.Presentation`):
  one spelling, the two constructors, the generated layer classes, the startup switches and parameters, the same
  diagnostics. The result is `PresentationRules` (`ModSet.PresentationRules`, a service of the set), which no match's identity,
  save or checksum holds: the simulation's catalog never sees a presentation contract, the
  presentation's resolve never sees a simulation rule, a presentation rule in simulation code is a load error and a match
  setting cannot switch one. The first user is the audio (api-37: `audio.audible`, `audio.emitterTarget`, `audio.ducking`,
  `audio.pickTrack`, `audio.battleMusic` in `Sadk.Presentation/Audio/AudioRules.cs`, their bases core.game's `CoreGame…`
  classes in `Sadk.Client/Audio/CoreGameAudioRules.cs`).
- **Services between systems** [implemented, 0.4.0]: a side one system offers the others is an interface marked
  `[Service("area.side")]` (`Sadk.Engine/Simulation/SimSystem.cs`); a system asks `World.Service<T>()` once, in its `Start`
  (which a loaded world runs too), and keeps the answer, so no tick looks a service up. The service is the implementing
  system of the mod loaded last (the base game's first, within a mod the last in tick order): a mod's system that implements
  the interface replaces core.game's for every system that asks, and `World.ServiceBelow<T>(self)` gives the one it covers,
  to wrap (the test mod `FastProduction`). `World.ServiceProviders` lists each service's name and system. core.game's
  services: the settlers' twelve sides (`settlers.homes`, `.buildings`, `.streets`, `.transport`, `.ships`, `.workplaces`,
  `.workerJobs`, `.carrierJobs`, `.constructorJobs`, `.specialistJobs`, `.soldierJobs`), the village's (`village.sacrifices`,
  `.ai`, `.batchEditing`, `.navy`, `.animalRemover`), the sacrifices' (`sacrifice.navy`, `.script`), the military's
  (`military.sacrifices`, `.navy`, `.ai`), the navy's `navy.ai` and the transport's `transport.village`. A side that is
  core.game's own system (the transport, the settlers, the military, the navy, the village beside one another) is that
  system, found with `World.TryGetSystem<T>` once at the start; a mod takes its place with `[SimSystem(Replaces = …)]`. The
  hooks many systems answer (`INewPlayerHandler`, `IStreetNetHooks`) stay a list of every implementer, in tick order.

**Rules.** A rule over a piece when the input is computable before the choice without side effects; a piece when the
choice reads the world, has steps or keeps an order of effects (mod-surface.md §2). A rule's query is a
`readonly record struct` of ids, values and view interfaces; it holds no state and draws no number. A slot grows by a
member only when it answers the same question more fully. Names: `area.decision` for the engine's and core.game's,
`<mod id>.…` for a mod's.

**Built** (0.4.0, §5.3): the two rules whose queries carried concrete simulation classes. What becomes of a finished builder
acts on the builder, so it is the piece `construction.builder` (`CoreGameConstructionBuilder`), and the rule
`construction.builderFinished` with its `BuilderFinishedQuery(Building, Constructor, VillageSystem)` is deprecated (SADK0006);
`AiAttackQuery` carries the target's id and its `IBuildingView` (`TargetId`, `TargetView`), its building as the class
deprecated (SADK0007).

### M3. Port pieces: the generated floor

**Purpose.** Make every ported function of the original reachable at its own grain, so that no mod waits for someone to
open it (mods.md §15).

**Built.** The rule half [implemented, 527f81c8]: the analyzer `src/Sadk.Analyzers` reports, as the error SADK1001, a
method of core.game's simulation that cites an `S` address and is neither visible to a mod nor marked
`[decision: closed — <reason>]` (decision 3: open by default, the analyzer an error). The closed ports of the day it
came are listed in `src/Sadk.Analyzers/OpenByDefault.suppressions.txt` (864 lines), a list that only shrinks; a line
that names no closed port any more is the warning SADK1002.

**[TODO].**
- The generator: `[Port("ai.lockSmith", "S 0058d130")]` on a method of a system makes it a stackable piece; the
  generator writes the contract, its layer, the registration and the call site's dispatch; unstacked, the call is
  direct behind one test of a static field (U7). No `PortAttribute` exists on master.
- Bundled systems split along the original's calls, keeping the order (proven on the regression capture). The computer
  players' tick is split by hand [implemented, api-32]: its bundled base tasks run the original's functions as named steps
  (`AiTaskNames.StepsOf`, `AiPlayer.RunSteps`).
- A coverage report per area of sadk-resurrected `docs/sim/`: cited functions, reachable, closed with a reason,
  unreachable.

**Rules.** One ported function, one piece, named by what it does, the original's name and address in the doc comment.
Port pieces are reachable but unmarked by default; the ones mods use get `[ModApi]` and a baseline line. A finer slot is
still built where a choice inside the function matters: the port piece is the floor, not the ceiling.

### M4. Systems and capabilities

**Built** [implemented, 2cbe54e0].
- `[SimSystem(id, After, Before, Replaces, Setting)]` places a system in the tick; `Replaces` takes another's slot
  (mods.md §14.4).
- `Every = N` runs the update on the ticks whose number is a multiple of N (the phase from `World.Tick`, which a save
  keeps; N below 1 is a load error).
- A system's `[MatchSetting]` and `[StartupSetting]` properties take their values per match, as a slot's do (2529c606).
- An interface marked `[Capability]` is served by `World.Capabilities<T>()`: every system that implements it, in tick
  order, one cached list per world (`Sadk.Engine/Simulation/World.Capabilities.cs`; the engine's `IEntityProvider` is
  one).
- core.game's systems keep no period of their own beside `World.Tick` [known: read in every system's update, 0.4.0] but the
  computer players' AI tick (`ComputerPlayerSystem.AiTick`, the original's `NAI::System +0x80`, saved in its record,
  `NAI::System::Store` S 00581ad0): it is raised only while the computer players are enabled, so after a cinematic its phase
  is not the world tick's and `Every` would fire on other ticks; it stays the original's counter. The other counters are
  fields of the original's records, per entity (a building's tick and resource-search counters, an animal's counter, a
  soldier's regeneration, a remains' burn ticks, a deposit's depleted ticks), not periods of a system.
- **A world's drop** [implemented, api-8]: `SimSystem.OnWorldDropped` runs once per world for each system it made, in the
  reverse of the tick order, on the thread that drops it; then `World.Dropped` is set and no tick runs (`World.BeginTick`
  throws). `World.Drop` calls every system even when one throws, and throws after them (the one failure, or an
  `AggregateException`). The owner drops a world once:
  - the tick driver once its constructor returned: `SimHost.Dispose` stops the simulation thread, then drops the world (the
    transport is not the host's). The match's view (`MatchView`) disposes its host when it closes, and owns the world it
    built until a host takes it (installed as `world` before `host`, undone in reverse); a world built after the load was
    left is dropped by the close. A resync or a load into the running match closes the view and opens another on the new
    world, so the replaced world is dropped and the new one kept; the headless network run disposes the old host the same
    way. The debug world (`SimDebugOverlay`), replays (`Replay.Run`) and the headless commands dispose theirs.
  - a world whose build fails (a system's constructor, `Start`, or the map's load throws) drops the systems it made and
    throws the build's exception.
  - the map editor (no tick driver): its worlds are kept by lines, a session a view shows or the one put aside for the next
    view (File, New; test play; a resize) with the worlds its history's steps hold (a resize's world before and after); a world
    is dropped when its view closes and no line keeps it, when the session put aside is forgotten (another map opened, the
    editor's mod unloaded), and when a step that held it leaves the history (`Core.MapEditor.EditorWorldDrops`); Collect's copy
    of the edited world is dropped when an edit overtakes it and when the editor closes.
  - a world kept is never told: a thread started and stopped, a save, a host still alive.
  `WorldDropTests` keeps it (once, the order, the thread, a failed build, a failing drop, a replaced world), `EditorWorldDropTests`
  the editor's (a resize undone and given up, a session put aside and forgotten).

**Rules.** A system's own decisions are slots (M2) or port pieces (M3), not virtual members of the system. A mod's own
match state on its system is `[Saved]`. What a system holds outside its world (a native buffer, a subscription to
something that outlives the match) it lets go of in `OnWorldDropped`.

### M5. Events

**Built** [implemented, 72621dd0; mods.md §14].
- **One dispatcher**, `EventDispatcher` (`Sadk.Engine/Simulation/EventDispatcher.cs`), used by the world (`World.On`) and
  the match (`MatchContext.Events`, `Sadk.Client/MatchEvents.cs`): a handler of a type also gets the events of its
  derived types (a handler of `EntityRemoved` gets a `BuildingRemoved`), in subscription order; `On<T>` returns an
  `IEventSubscription`; after the first delivery of a type a delivery allocates nothing (`EventDispatcherTests`).
- **Three channels, three purposes.** `SimEvent`s are moments of the simulation, handled in the tick on the simulation
  thread (`World.On`; a handler may change the world, never a Godot object). The same records reach the main thread
  after their tick through `MatchContext.Events` (in record order, after the base game's consumers; a handler that
  throws is reported and removed). Intents (`[On]` listeners) are the flow of screens and never carry a moment of the
  game.
- Events enter neither checksum nor save; what a listener receives never depends on other listeners.
- **Moments made while wanted** [implemented, 0.4.0, api-27]. A moment that happens often makes its event only while it is
  wanted (`World.Wants<T>`): a handler of the world for its type or a base type of it, or an interest declared in
  `World.Interest` (`EventInterest`, any thread; the main thread's `MatchEvents.On<T>` declares its handler's type, a record
  consumer `MatchEvents.Want<T>`, a tool or a test `World.Interest.Want<T>`). The answer is kept per type until a
  subscription or an interest changes (`EventDispatcher.Version`, `EventInterest.Version`) and allocates nothing
  (`EventInterestTests`); a base match makes none of these events, so its tick records, its garbage and its tick time are
  what they were. Every moment of api-27 is one (its doc comment says "made while wanted"); wanting one changes no state of
  the world.
- The render-input change events (`SettlerRenderInputsChanged`, `BuildingRenderInputsChanged`, …) reach only the tick
  record's consumers, not the in-tick handlers: they state what the tick left, they are no moment of the game (M8).
- **What a consumer may keep** [implemented; the maintainer's choice of 2026-12-21: these lifetimes hold through 0.4.0, events
  are not pooled]. An event is an immutable record made for its moment and never reused; what it carries are values (ids,
  registry entries, numbers, text) and lists made for it (`SiteStockChanged.Stock`, `ProductsDelivered.Goods`, …), never a
  live object of the simulation. A handler in the tick (`World.On`, the simulation thread) and one of the match
  (`MatchContext.Events`, the main thread) get the same object, and either may keep it as long as it likes. A tick record
  (`TickRecord`) and its event list (`Events`, the world's array of that tick, `World.TakeEvents`) are never reused either, nor
  a frame's list of records (`FrameTicks.Records`, owned by its handover). A record's motion samples (`TickRecord.Motion`) and
  grid patches (`TickRecord.Grids`) are the host's arrays: valid through the frame that receives the record and the next one
  (headless: the `Step` or `Flush` that returns it and the next one), then reused for a later tick (`SimHost.Motion.cs`): a
  consumer that keeps them longer copies them. A standing question's refilled answer (`IWorldRefill`) is valid for the frame
  it was read in. What an event refers to (an entity by its id) is read from the world as it is now, by a question or a view:
  the event does not keep it alive. `EventLifetimeTests` pins both rules: the same event object on both threads and kept
  records unchanged over 120 frames of a threaded host; a record's motion equal through the next frame and its array reused
  after it.

**Rules.** Every operation emits its event (mod-surface.md P16). Names: subject first, past tense (`BuildingCompleted`).
A moment is vetoed by a rule's `Allows` or a piece step's `Accepts`, never by an event.

**The moments of api-27** [implemented, 0.4.0], each made while wanted and emitted where the original's code path makes the
transition, after its changes:
- the economy: `GoodDelivered` (`TransportSystem.DeliverPackage`, S 0064cc60: a need's good collected by its building, or a
  free package brought back, `Returned`), `NeedServed` (`TransportSystem.AssignToNeed`: the dispatcher's choice, S 00652170,
  S 00651770, or a mod's), `DepositHarvested` (`ResourceSystem.HarvestDepositAt(cell, by)`, S 00540c40, with the next stage),
  `DepositSown` (`ResourceSystem.Sow(deposit, by)`, the sowing of S 0077ebf0); the gatherers' work names its building as `by`.
- the village: `BuildingOccupied` (`TerritoryUpdater::ActivateIfOccupied` S 005653d0, before the land is taken; a building
  placed whole, at the map's start or by batch editing, raises none: `Building::ctor_Place` S 0055d980 calls
  `TerritoryUpdater::Activate` S 00565350 there without the occupancy test, so its first sign is `BuildingTerritoryChanged`
  with `Active`, for a type with a territory range), `BuildingTerritoryChanged` (the list's `TerritoryChanged`: a
  building's territory source added, S 00565350, or removed, S 00565270; the map's change of owners stays `MapChanged` of
  `MapLayer.Territory`; an upgrade adds its new type's source again), `OrderUnserved` and `OrderSupplierFound`
  (`OrderSystem::Update` S 005626c0: an order's node without a supplier, then with one again; the original visits every node
  every tick and changes nothing there, so the remake keeps a mark per order and category, `SettlerOrder.IsUnserved` and
  `VillageSystem.UnservedOrders`, saved in `core.game.village.remakestate` and hashed: the events mark the edges, once per
  spell, and a spell ends with `OrderSupplierFound` or the order's `SettlerOrderRemoved`), `GoodsSpilled` (S 005594e0 at a
  removal, S 00567320 at an upgrade's cancel, through S 0064d9d0: the goods placed and the goods lost), `ConstructionStroke`
  (`VillageSystem.UpdateConstructWork(…, builder)`, S 0077fb50 with S 0055eff0, the final stroke included). The map editor's
  set-up gives land back without them (its world is no match).
- the military: `SoldierKilled` (`StrikeRules.TakeDamage(…, attacker)` at the credit, S 00659260, with the striking soldier or
  the projectile's source; once per fall: a hit on a soldier down already credits nothing, the original's double count fixed), `AttackStarted`
  (`AttackDispatch.StartAttack`, S 00576500, now marked), `BuildingConquered` (the base step of `military.fight`'s conquest,
  S 00571af0: the capturer's building in place of the enemy's, or a destroyed headquarters).
- the navy: `ShipConditionChanged` (the ferry's step `UpdateCondition`, `NavyCondition::Update` S 005bdc30, and the sinking's
  drop to −100, S 005bb010; the remake's operations `NavySystem.ChangeCondition`, `Damage` and `Repair`, mod-surface.md N7).
- the players: `PlayerLockChanged` (`PlayerLocks.Lock` S 005bfeb0, `Unlock` S 005bf040, `Clear` S 005be9e0, now marked with
  `MapScriptSystem.Locks`): a lock or unlock that changes a map; a loaded world's restored locks raise none.

`PlayerRelationChanged` and `PlayerTeamChanged` came with api-33 [implemented, 0.4.0].

The player locks are saved [implemented, 0.4.0]: the lock maps are the player table's (`PlayerTable.Locks`, the same object as
`MapScriptSystem.Locks`), written in each player's record tail only while the player has a lock, loaded without an
announcement, and in the state hash (not in the original's checksum). The original's `Player::Store` (S 005be240) writes none
of them, so its locks were gone after a load until a script set them again in `onLoaded`; a mod's lock, or a script's set only
in `onStarted`, was lost. The shipped scripts set theirs again in `onLoaded`, which finds them set and announces nothing.

### M6. Operations

**Built** where rounds opened them: `ChangeType`, `SendOut`, `ShootAt`, `TakeDamage`, the navy's mission and cargo
operations, `ChangeProfession` (mod-surface.md §2, §4).

**Rules** (`../design-principles.md` §4.7, mod-surface.md P14). Everything is public, with the state roles of P14: a
**transition** is an operation that emits its event; a **link** is a pair of operations that set both sides; **free
state** has a public setter; a **cache** is `[Derived]` and private; a **cursor** is readable, its order opened as a
slot. An operation lives on the system that owns the state, with a friendly form on the object; static bags of
operations (`MapOperations`) move onto their owners. Ambient modes become parameters (`PlaceOptions` for placing).

**[TODO].** The sweep, area by area, removing lines from the analyzer's suppression file (api-27 to api-33): the
editor's set-up operations and `MapOperations` (`Sadk.Simulation/MapScript/MapOperations.cs`) are still internal
statics (the asset transfer moved onto its owner, `PlayerTable.TransferAssets`, with api-33); placing keeps its ambient
fields.

### M7. Attached state

**Built.**
- **Components on every entity, player and the world** [implemented, 72621dd0; mods.md §14.2]. The world's component
  store (`ComponentStore`, `World.Components`, `Sadk.Engine/Simulation/ComponentStore.cs`) keys a component's state by
  its holder (`ComponentHolder.Entity(kind, id)`, `.Player(index)`, `.World`). A component type
  (`[ComponentType("name")]`, `IComponentType`) is declared on a definition (`Def.Components`), attached to every entity
  of a kind (`AttachTo`) or attached by operation (`Attach`, `Ensure`, `Detach`). States are ticked in a fixed order,
  saved, checksummed and state-hashed by name in one block written only while one exists, removed with their entity.
  The shipped mods keep their state on it (Archery, Guild, WarehouseBan, NavalCombatFix, BuilderProfession, Hill).
- **Mod states by name** [implemented, 72621dd0; the soldiers api-30]. A state machine a mod's piece extends (the ship's
  ferry, mission and expedition, the street carrier, the soldier `military.soldierJobs`, an animal's behaviour, a mod's own
  settler class) takes states of the mod's own as `ModState`s
  (`new ModState("fleet.docked")`), numbered by the name alone: `ModStates.First` (0x100) plus the low 30 bits of the
  name's FNV-1a hash (`ModStates.IdOf`). A number is the same in every load order and mod set; the catalog's load reports
  two names of one number as an error (`SimulationCatalog`, `ModStates.Check`). The design wanted numbers given at load
  from the sorted names and saved by name; the hash needs no record in the save and keeps the original's four bytes.
- **`[Saved]`** keeps a mod's own match state on its system.
- **Declared grid layers** [implemented, 0.4.0, api-15; mods.md §14.2]. A mod's per-cell state of the map is a piece of
  `map.gridLayer` (`IGridLayerType`, `GridLayerType<T>`: an unmanaged element type, per player or for the map, on the cells
  or the vertices; `Sadk.Engine/Simulation/GridLayers.cs`). The world's store (`World.GridLayers`, `GridLayerStore`) keeps the
  values, sized to the map, each plane made at its first write (a player's plane only for the players a mod writes for: the
  slices are the match's in use, not eight by default), behind a typed handle a system fetches once (`GridLayer<T>`: `Set`,
  `Fill`, `Write` mark their tiles, `DirtyTiles`). A map of the remake's format keeps each layer's held planes in a map section
  of its own (`world.grids.<layer>`, owned by the declaring mod; the editor's Resize moves them, `IMapMove.SourceCell`)
  [implemented, 0.4.0]. It saves the held planes in its section `world.grids`, writes every declared
  layer into the state hash and into check parts of its own (`world.grids/k`, by the map's area as the map's grids), and lists
  every grid of the map by name in one place (`GridLayerStore.Published`: the original's grids first, each a
  `[PublishedGrid]` whose values stay the map system's and the map part's, then the declared layers): the tick driver's
  patcher takes that list, so a declared layer's changes travel as grid patches and the main thread's mirror holds it;
  `IMapView.Layer<T>(layer, player)` reads any grid by name, on the live map and on the mirror. An entity kind's object layer
  is named by the kind (`MapLayer.ObjectsOf(kind)`: `objects.<kind>`; the map's flag, building, street and deposit layers
  for their kinds, a mod's kind's a layer of `EntityId` it declares under that name) and read by the kind
  (`IMapView.ObjectAt(cell, kind)`, `GridLayerStore.ObjectsOf`) and written by it (`MapSystem.SetObject(cell, kind, id)`,
  `ClearObject`, `ObjectsInRow(y, kind)`); core.game's readers ask by the kind they mean [implemented, 0.4.0], each the base
  kind its original code path reads (the dig reservation, a layer without a kind, stays a `CellLayer`), so the regression
  capture is identical; so do the client's (the selection's pick, the hover tip, the minimap's buildings, the street walks'
  lookup) and the shipped client mods' [implemented, 0.4.0]. Without a declared layer nothing of this is written: no
  section, no part, no patch (`GridLayerTests`).

**[TODO].**
- What api-15 leaves (`docs/known-bugs.md` "Declared grid layers: what api-15 leaves"): the editor's Copy and Mirror of a
  declared layer, the client's drawing of a mod's layer.

### M8. Records, questions and the grid mirror: the read model

**Built** by pattern 3 (sim-boundary.md §4.3, §4.4) and its review rounds; §5.1 lists the parts. The main thread reads
the tick records, keeps its own copies of what it draws, reads the grids from the grid mirror and asks questions; the
facade `ShownWorld` refuses a live read while the simulation thread runs. A mod has two doors today: `MatchContext.Events`
for the records' events and `MatchContext.Ask` for a one-shot question; a mod's system that implements
`IRenderInputSource` streams its own entities' state as change events by hand.

**Rules.** A question is a record of plain data whose `Answer` is pure (no draw, no id, no cache the checksum covers);
code that runs on the simulation thread for the interface is marked `[ReadsWorld]`; a stream has a differential test;
nothing on the main thread names `SimHost`, `World` or a simulation entity class (`ClientBoundaryTests`).

**[TODO].** The doors for mods and the generator for streams: §5.

### M9. Commands

**Built.** `[GameCommand]` records with `Validate` and `Execute`, the sender in the envelope, the sender taken from the
connection and checked per event (R1); handler stacks by command id (`CommandHandler<T>` on the layer base, mods.md §14.4);
`MatchContext.Submit` (`IMatchHost.Submit`) is a match part's send and a request: with the simulation thread on it posts
the command, which that thread submits between two ticks (`Sadk.Session/SimHost.cs`, `Submit`); a selection's code sends
with `MenuSelection.Send`.

**[TODO].**
- **Ownership as a declaration**: an `[Owned]` id field on the record, checked by the engine before `Validate`. Today each
  command checks by hand (`VillageCommands.Owned`, `Sadk.Simulation/Village/VillageCommands.cs`); R1 added the checks the
  base commands lacked.
- **One wire form** (decision 7) [implemented, api-42]: every command travels in the remake's form, a base command under
  its original id as its wire id (multiplayer.md §2 "One wire form"); the original's per-command layout (`OriginalLayout`,
  `CommandRegistry.WriteOriginal`) is gone, the lockstep tests carry a mod's command between peers.

### M10. Settings

**Built** [implemented, 2529c606; mods.md §6.2]. A setting is declared once, by its attribute on the property that reads
it: `ModSettingAttribute` and its kinds `[StartupSetting]`, `[MatchSetting]`, `[SlotSetting]`, `[UserSetting]`, with
`[OptionsSection]` for its place in the options. One descriptor (`SettingDescriptor`, `Sadk.Engine/Settings/SettingDescriptor.cs`)
and one codec (`SettingValue`) stand behind the engine's sections and the mods' settings. Rules, pieces and systems take their
setting properties' values per match. The analyzer SADK1003 forbids reading a setting by its name in simulation code (the
SDK's `analyzers/` carries it to mods built outside the repository and the game runs it over source parts, 0.4.0)
(`src/Sadk.Analyzers/SettingReadAnalyzer.cs`). A component state's setting properties take the match's values when its
type makes it (`SimulationCatalog.StateParameters`) [implemented, 0.4.0]. The **slot scope** (mod-surface.md P18) [implemented, 0.4.0]: a value per
player slot, the set-up's (`MatchSlot.Values`, set-up form 8 only when a slot holds one), taken by a property as an
`IReadOnlyList<T>` by slot, carried with the room's set-up to its guests, in the identity and the checksum only where a slot
holds a value that is not the default (`MatchSettings.SlotRecord`). The settings sections are a registry
(`SettingsSections`, the engine's in `EngineOptions.Sections`) and core.game's options panel shows typed items by registrable
control kinds (`OptionsItem`, `OptionsControlKinds.Registry`); core.game, core.mainmenu and core.mapeditor declare their user
settings by attribute (`[OptionsTab]`, `Unlisted`), their options plan byte-equal (`SettingsDumpTests`) [implemented, 0.4.0].

A simulation catalog declares the attribute settings of the code it is built from by the mod set's path
(`SimulationCatalog.Build` through `ModSettings.DeclareMod`, each class once per mod): a catalog built without a mod set's
settings (the tests, the headless tools) takes them at their defaults, one built with them finds them declared, and a setting
declared twice is an error of its source [implemented, 0.4.0].

The slot column of the free game's and a room's rows (`SlotColumn`, control kinds by `core.game.slotControls`), the room's
set-up from the session's slots with their values and the host's check of a sent value [implemented, 0.4.0; mods.md §6.2]. A
slot setting names the entries of a registry kind (`SlotSettingAttribute.Entries`, `SettingDescriptor.Entries`): its choices
are the entries the data offers (`ISetupChoice`, `SetupChoices`), a value no entry has is warned and the slot keeps the default;
a setting for computers only (`ComputerOnly`, `SettingDescriptor.AppliesTo`) stands in a computer's row alone, is never taken
from a player, and is dropped from a slot that stops being a computer's (`MatchSlot.Applicable`: the free game's rows, a
room's description and set-ups, a world's set-up). The column
holds as many controls as its template has places; a row that shows more holds in its last place the opener of the rest, a
panel of the row's frame over the rows below [implemented, 0.4.0]. core.game's own slot setting `core.game.aiProfile` chooses
a computer slot's AI profile from the data's (`ComputerPlayerSystem.ChosenProfiles`, `AiProfileQuery.Chosen`; mod-surface.md
A3) [implemented, 0.4.0]; it is unlisted, a computer row's difficulty list sets it with the seat's level (`AiDifficulties`:
the levels, then every offered profile that is no level; the campaign's three withdrawn in core.game's data; the room's host
checks both, `NetSessionOptions.AcceptAiLevel`, `AcceptComputerValue`; mods.md §6.2 "A computer seat's difficulty")
[implemented, 0.4.0].

A mod's own settings section (`ModContext.AddSettingsSection`) has a key of its owner's (`<owner>/<element>`), stands in the
options where its attribute declares (`SettingsSectionAttribute.Tab`, `OptionsRegistry.AddSections`) and is kept in
`settings.xml` under `<Mod id>` (`GameFolderSettings.Follow`), read when its mod loads, kept while the mod is not loaded; the
file keeps the settings the player chose and no untouched one, the key bindings included (the maintainer's decision of
2026-12-21: an explicit choice equal to today's default is kept, an untouched setting follows a changed default, a file of
before keeps every value as chosen; `SettingsSection.IsChosen`, mods.md §6.2 "What is stored") [implemented, 0.4.0].

The engine's own options screen (`Sadk.Game`'s `OptionsScreen`) builds a mod's rows by the setting's type (a switch, a
number, else a text field over the setting's parse and format) [known, reviewed 0.4.0]: it is the fallback core.game's panel
replaces, so a player meets a mod's setting type in the panel, whose control kinds a mod registers.

### M11. Presentation registries and services

**Built** [implemented, 39f92e88; mods.md §14.5, which lists every registry with its key].
- **One registry type**, `Registry<T>` (`Sadk.Engine/Mods/Registry.cs`), named by a `RegistryKey<T>`: entries by name,
  each with its owner (the mod id), an order and optional `after:`/`before:` names; `Register` replaces while it stands,
  `Wrap` puts a function over the value below; reads are immutable snapshots without locks; `Changed`.
- **Scopes.** A loaded mod set's registries are one `RegistrySet` (scope `set`, `PresentationCatalog`); a match, an open
  map editor and a screen open scopes inside it (`PresentationCatalog.OpenScope`: `match`, `editor`, `screen`), which go
  when they close. Unloading a mod set takes every entry of a mod away by its owner (`RegistrySet.RemoveOwner`): a mod
  keeps no handle and cannot leak a registration.
- **By attribute**: `RegistryEntryAttribute` and its kinds (`[HudWidget]`, `[MapLayer]`, `[WorldLayer]`), registered when
  the set loads, the class made through the mod's `ModObjects`.
- **The order's constraints and refused registrations** [implemented, 0.4.0, api-35]. A key that keeps `after:` and
  `before:` as constraints (`RegistryAnchors.Constraints`, the world layers') sorts stably by order and constraints; a key's
  `Conflict` refuses a registration beside the one below it. A missing name, a cycle and a refused registration are the
  registry's problems, named with the owners (`Registry.Problems`, `RegistrySet.Problems()`, the game's log, the renderer's
  report). core.game's fifteen map layers carry the constraints their orders keep (`RendererMod.RegisterLayers`,
  `MapLayers.Fog` … `.BuildOverlay`; `WorldRendererTests` pins the order).
- **Shader globals by declaration** [implemented, 0.4.0, api-35]: `engine.shaderGlobals` (`RenderGlobals.Registry`, a
  `ShaderGlobal` of type and default by name), the engine's in the process's scope, core.game's
  (`RendererMod.RegisterGlobals`) and a mod's in the set's; `ShaderGlobalServer` adds a global to Godot's rendering server
  with its first declaration and removes it with its last, held between two sets; one type per name, a second type
  refused with both owners named (`ShaderGlobalServerTests`, the render test mod).
- **The map's environment as a service** [implemented, 0.4.0, api-35]: `IMapEnvironment` carries what the layers, the
  match and the map editor read and steer (`Current`, `Hour`, `Probe`, `NoFog`, `Preview`, `HourShown`, `Refresh`), so the
  editor names no core.game class; a mod wraps it in `MapServices.Registry` (the render test mod's `FastDay`).
- **Services per scope**: `ServiceContainer` (`Get`, `Provide`, `Wrap`) for a world renderer, a HUD frame and a match
  (`WorldRenderer.Services`, `HudFrame.Services`, `MatchContext.Services`), each wrapped or replaced by an entry of the
  scope kind's registry (`ScopeService<TScope>`) [implemented, 39f92e88 (api-12)].
- The static `Register` methods went at 0.4.0 without shims (decision 6).
- **The profile, the main menu's panels and the lobby as data** [implemented, 0.4.0, api-38]. The player's profile is a
  service of the set with sections for mods (`UserProfile.Section`: an element of the mod's own, kept while the mod is not
  loaded). A main menu panel names its controller (`MenuPanel.Controller`, `core.mainmenu.panelControllers`,
  `IMenuPanelController`: build, enter, leave, update, hover help, hotkey buttons); the campaign panel is core.mainmenu's
  `core.mainmenu.campaign` (`CampaignPanelController`). The lobby village's camera presets (`engine.lobbyCameraPresets`,
  the exe's three as the base, S 004ff420), `lod_class` categories (`engine.lobbyLodClasses`, S 0051d410) and drawn
  `gfx_class`es (`engine.lobbyGfxClasses`, S 00502a90) are registries over the exe's values.
- **A presentation decision is a presentation rule (M2), not a service** [implemented, 0.4.0]. A scope's service is an
  object the parts of one scope offer each other (the fog, the build mode, `IMatchOutcome`); a mod wraps it with a function
  (`ScopeService.Of`, `ServiceContainer.Wrap`) and the scope keeps no names, no load order of layers, no switches and no
  diagnostics. A decision (a query in, an answer out, asked per call) needs exactly what M2 already gives the simulation's
  decisions: a name, layers stacked in load order, the two constructors (decision 2), a generated layer class, a setting
  switch and the resolver's errors. So the presentation's decisions reuse M2's resolver (`SlotSet`) over client code
  instead of a second mechanism of wrap-and-replace: one spelling for every decision, simulation or presentation, and no
  resolver that depends on the simulation's catalog.

**Rules.** No mutable static registry, list, singleton or tunable. A helper that registers several entries takes a
`Registrar` (`ctx.Registrar`). `ctx.Own` remains only for a mod's own disposables and for what is no registry (an input
action, a C# event subscription).

**[TODO].**
- The statics that still stand beside the registries, each with its reason (`docs/known-bugs.md` "Statics beside the open
  registries"): `InputActions.Declare`, `AudioBuses.ByType`, the built-in
  registries"): `RenderGlobals.Declare`, `InputActions.Declare`, the built-in
  kinds under `EditObjectKinds`, `LogicBase`'s grid flags and `AssetKinds`, `CoreGameSettings.Current`,
  `UserProfile.Current` (the host's profile, which core.game's match code reads where it has no mod context).
- The lobby's object details (`LobbyObjectRules.CategoriesAtDetails`, the exe's switch over the option's three values,
  S 005006e0) stay code: a level of a mod's own would need the option too.
- The match view's own wiring after the parts.

### M12. Layouts, widgets, intents and looks

**Built.** Layouts are presentation documents a mod patches or ships (mods.md §6.6); intents are the request bus of
screen flow, declared once (`intents.xml`). One layout interpreter (`UiBuilder`, `Sadk.Presentation/Ui/UiWidgets.cs`,
api-26) builds every layout of every screen:
- Every widget kind is global: an entry of `engine.widgetKinds` (`UiWidgetKinds.Registry`) in the current scope, then the
  kinds the interpreter builds itself (`UiWidgetKinds.Base`: the original's `controltype`s from `label` to `listbox2`,
  `editex` and `flash`), then a plain control. core.game registers its own (`sacrificebutton`, `clocksymbol`,
  `keybinding`, `chat`; `avatar` in a match's scope), core.mainmenu its (`mainmenubutton`, `scroller`); no screen fills a
  builder of its own.
- Every widget is open: `IUiWidget.Setup(UiBuilder, UiElement)` is public and virtual on the engine's widgets (`UiNode`,
  `UiButton`, `UiSlider`, `UiTabs`, `UiProgress`, `UiCombo`, `UiList`, `UiEdit`, …), which a mod's kind derives from.
- An element's `action="intent"` emits the intent when the control is pressed (`UiBuilder.Intents`, the screen's
  emitter): a layout patch adds a button that sends an intent without C#.
- A layout element is merged with its templates once: `UiTemplates.Element` gives the same `UiElement` again for the same
  XML element, and that element its same members (`Child`), created children (`Created`) and elements laid over it
  (`Then`), while the documents it was read from are unchanged (an info box built at every selection reads its layout
  without merging it again). What makes them anew: any change to the element's document or to `templates.xml`
  (`XObject.Changed`: code that edits a loaded layout in place sees its edit at the next read), and other documents (a mod
  set's merged and patched documents are its own, so a new mod set's elements are other keys). The memo holds the XML
  elements weakly and keeps no document alive, an unloaded mod's neither; an element in no document (one code made) is
  read anew each time (`LayoutMemoTests`).
- Kept info boxes [implemented, 0.4.0]: the info box view (`InfoBoxView`) keeps the box it built for a box type (an
  `IInfoBox`, by reference: one per registered type, no fixed number), with its instance (`InfoBoxPart`), frame and
  members, when the box closes, and shows it again for the next object of the type: the frame placed (its shapes fitted
  again to the whole pixels of where it stands), the headline and the help tip written, the view's records of what it wrote into lists, workers and products forgotten (the next refresh
  writes them all), every tab control on its default page, and the instance's memory of its members reset
  (`InfoBoxPart.Reopened`: the construction box's picture, the military box's zone picture, the ship-route box's ship
  picture, the catapult's target, the running sacrifice's bar, the fight box's pulses and flashes). `Refresh` then writes
  the members for the new object, as it does when the selection moves to another object of the shown box. A box whose
  content leaves a member as the last object wrote it (`InfoBoxPart.ShowsAgain`: no object, a production box without a
  product, a barracks without one of its costs), another variant or another shape of its component sections is built
  anew. Kept are only core.game's own instances that no mod extends (`InfoBoxView.Keeps`): a mod's box and a box with a
  mod's extension (`InfoBoxes.Extensions`) are opened, built and dropped per opening, so their code sees the same calls; a
  mod's component rows in a kept box are written by their writers (`ComponentRowKind.Build`'s action) with the new
  object's rows, as for the shown box's next object. All kept boxes are dropped when what they were built from changes
  (`InfoBoxSources`): the world shown (a new match, a load, a resync), the language, the interface size
  (`UiScale.Factor`), the entries of the boxes, their extensions, the component rows' kinds, the widget kinds, the layout
  fonts or the button styles (a registration that comes or goes), or the box's layout element (`UiTemplates.Element`
  gives another once its documents changed). A kept box waits hidden under the view with its processing stopped; one
  going out in the closing copy comes back when the copy ends; the view's end frees them all (`KeptInfoBoxTests`; in the
  game `core.game.infobox.check` compares the shown box with one built anew for the same object, node by node, and
  `core.game.infobox.walk` runs it over a village, docs/development.md "Game").
- The kinds of a clip's events and of a figure are entries by name [implemented, 0.4.0, api-35]: a clip's child element
  is made into an event by the kind of its element's name (`ClipEventKinds`, `core.game.clipEventKinds`: the base game's
  `Sound` and `Particle`; a kind reads the element's own attributes, `AnimationEvent.Attributes`, and its event asks the layer's `IClipPlaces` for
  its model's slot, so a clip's play makes no function per event; an element without a kind
  is left out and reported once), a building type's clips are its descriptor's children with a `file` by their name
  (`BuildingClip`: the door's `DoorOpen` and `DoorClose`, the work slot's `Working`, a mod's own, `slot="door"`), played by
  name (`IBuildingPlaces.PlayClip`), and a character family is its render class (`CharacterFamilies`, `CharacterClass`:
  the visual of a type and the flags the renderer and the interface read, `FollowsGround`, `Pick`, `RadiusShare`,
  `ProfessionOf`, `Prepared`), so no code branches on a family's or an element's name. Test mod `tests/TestMods/RenderMod`
  (`RenderModTests`).
- Looks as documents keyed by kind [implemented, 0.4.0, api-35]: a street draws by its kind's look by name
  (`visuals/streets.xml`, `StreetLooks`; the street layer, the walking figures and the carriers' boats find it by the
  street's number through the match's kinds, `StreetLookTable`), a border post by its kind's look (`visuals/borders.xml`,
  `BorderLooks`), a map object by its type's kind (`visuals/map-objects.xml`). A kind without a look is drawn with the
  document's default and reported once, never dropped: a street kind by `<Default>`, a building or remains type without a
  descriptor as the same tribe's `visuals/buildings.xml <Default building ruin>`, a ground pattern without its type by
  `shaders/terrain/types.xml <Default>`. The base game's documents say the original's rule (`StreetLooks.Original`,
  `BorderLooks.Original`, which a world without the documents draws with). The render mod's `patches/looks.xml` adds an
  entry to each and changes one (`RenderModTests`).
- Fonts and button styles are theme data: `engine.layoutFonts` (`UiLayoutFonts`: a font name the layouts give → the UI
  theme's variation and Garamond role, the original's six as the base) and `engine.buttonStyles` (`UiButtonStyles`: a
  button's `type` → its caption's font, colours, alignment and place, the original's twelve as the base, from
  `Button::LayoutCaption` S 004afa10 and `Button::Draw` S 004afd10).

**[TODO].**
- The theme data as a document: fonts and button styles are registered in C#; a mod without code changes a style only
  through the UI theme (`ui/theme.tres`).
- `textblock`, `shapedobject` and `inventorybutton` build a plain control (`UiNode`). The ported `UiTextBlock` is built
  by name where a screen asks for it (the cinematic's mission text), not for the kind, and the tips lay their text blocks
  out in Godot's rich text (`docs/ui-coverage.md` `tipGood/*`); `nUi::ShapedObject` and `nUi::InventoryButton` are not
  read.
- Looks as documents keyed by kind (api-35, api-36), left: buffs. A kind the simulation adds (M1) gets
  its look from an entry of the same name; an unknown kind falls back to a default look, never dropped. A border post's
  kind is the original's rule (land or water); a kind of a mod's needs a rule that chooses it.

### M13. Lifecycle and packaging

**Built** [implemented, 2529c606; mods.md §7].
- `OnLoad(ctx)` (code: Harmony, registrations), `OnReady(ctx)` once the whole set is loaded (after the freeze, the
  settings' values and the catalogs), `OnUnload(ctx)`, the last two default no-ops (`Sadk.Engine/Mods/IMod.cs`; the same
  on `IClientMod`).
- `ctx.Services`: the set's `ServiceContainer`, filled by the engine, the host (`ModHost.ProvideServices`: the game's audio
  and the player's profile, `UserProfile`) and by mods; the classes the engine makes for a mod take its services as
  constructor parameters.
- The host's consumers of a loaded set as an ordered registry (`ModSetConsumers.Registry`, `engine.modSetConsumers`,
  api-38): the game's host registers its own in the set's scope before the set loads (documents, text, theme, audio,
  cursors, intents, settings at 100 to 700, `ModSetConsumers.Host`), walks them in order once the set is loaded, in the
  reverse order before it unloads, and the ones still standing after it unloaded (`Released`: the text and the theme
  built again). A mod adds one (order 1000 by default) or wraps the host's.
- `<LoadBefore id="…"/>` orders without depending (mods.md §3).
- `ctx.MapScripts` (`MapScriptSurface`): a map script's usings, base classes and forbidden members registered through
  the context, core.game registering its own.
- `<FinalFixes>` in XML (M1).

**One `Mod.props`** [implemented, 0.4.0, api-43]: `src/Sdk/Mod.props` (the game's `sdk/Mod.props`) is the one set of
build rules of every mod: a mod outside the game, the SDK's example, the mods that ship with the game (`src/Mods`) and a
project kept in the game's `mods/<id>/` beside a source mod import it. It tells the source repository by
`../Sadk.Engine/Sadk.Engine.csproj` beside it (the repository's projects, the analyzers and generators as project
references) from a game folder (the exported assemblies, `sdk/analyzers/`). A project in a folder of the game's `mods/`
copies nothing; every other one copies `mod.xml`, `intents.xml`, `assets/`, `patches/`, `defs/`, `data/`, `scripts/` and
its build into `mods/<id>/`, a mod of data alone (`ModHasCode` false) without a `bin/`. Kept by `SdkCopyTests` (the
example, a shipped mod, a mod of data alone, a project in the game's `mods/`) and `tools/check-sdk.sh` (the exported
`sdk/` and its example).

### M14. Surface stability and tooling

**Built** [implemented, 527f81c8, e7a44760].
- `[ModApi]` lives in the lowest assembly (`Sadk.Formats/ModApiAttribute.cs`), at class level, with `Since`.
- **The signature closure** (`ModApiSurfaceTests`): every type a marked member names in its signature is marked or a
  written exception (`tests/Sadk.Tests/Repository/ModApiClosureExceptions.txt`, 238 entries).
- **The baseline** (mod-surface.md P4): `src/Sdk/api/modapi.txt` with `breaking.md` (`ModApiBaselineTests`); a change of a
  marked signature fails until the baseline and the note are written.
- **The shipped mods stay on the surface** (`ModReferenceTests`): a Cecil pass over the built mods fails on an unmarked
  reference outside `ModReferences.allowed.txt` (5 entries, a list that only shrinks, none of a gameplay mod: the asset
  browser's single steps of the loading pipeline and the mounting of a layer, a tool's and the host's).
- **The reference check at a mod's load** (P6, `Sadk.Engine/Mods/ModReferenceCheck.cs`): a reference the running game does
  not have is a load error naming the member and the version; one off the surface is counted for the log.
- **The analyzers** (`src/Sadk.Analyzers`): SADK1001 and SADK1002 (M3), SADK1003 (M10).

**Rules** (stability). Marks at class level; a marked type's public members are stable. Marked records grow by init-only
properties (P3); marked enums append only. A generated surface is reachable and unmarked unless its source is marked. A
break goes through `breaking.md`; in 0.x a break raises the minor.

**The generated reference** [implemented, 0.4.0, api-43]: `src/Sdk/surface.md` (the game's `sdk/surface.md`, beside
`definitions.md`), made by `SurfaceReferenceTests` from the assemblies as the tests load them: every rule and presentation
rule with its contract, generated layer, base implementation, `Since` and the original's addresses its doc comments cite;
every piece registry with its contract and the base game's pieces by name; the services and capabilities with the systems
that offer them; the base systems in tick order; the events by namespace (base type, made while wanted); the commands with
their original numbers; the base systems' operations and the friendly forms; the definition classes; the base game's
settings by attribute; every open registry with its key, entry type and the base game's entries; every mark by namespace
(the list `ModApiSurfaceTests` keeps). `SADK_API_WRITE=1` writes it, as it writes `modapi.txt`.

**The guide by mechanism** [implemented, 0.4.0, api-43]: `src/Sdk/README.md` goes in thirteen parts by mechanism (§3.1):
start a mod; data (definitions and overlays); rules and layers; pieces and kinds; services and systems; events, operations
and commands; state and saving; settings; the interface; the editor and maps; the session and the network; testing a mod;
compatibility (the supported surface, versions, `api/breaking.md`, `api/migrating-0.4.md`), Harmony last. Every part
starts with an example that is the text of a mod the solution builds and a test loads (`src/Mods`, `tests/TestMods`,
`tests/SimTestTypes`, the SDK's `example`), marked `<!-- excerpt: <path> -->`; `GuideExcerptTests` keeps each block equal
to its file and each part's lead with an example. The names each mechanism has are in `surface.md`, not in the guide.

---

## 3. Rules for using them

### 3.1 Which mechanism for which need

| A mod wants to … | Mechanism |
|---|---|
| add a thing (building, good, sacrifice, tribe) | M1 entry |
| add a kind of thing | M1: a piece of the kind's registry with its data on definitions, or a kind entry; its look (M12) |
| change a number that belongs to content | M1 definition field (the exe's default) |
| change a policy number per match | M2 slot parameter or M10 setting |
| change a pure decision (a threshold, an order, a pick among listed candidates, a filter) | M2 rule |
| change a decision that reads the world, has steps or keeps an order of effects | M2 piece step |
| change a ported function nothing finer reaches | M3 port piece (until built: Harmony) |
| run something every tick or every N ticks | M4 system |
| keep state on something that exists | M7 component |
| keep its own state for the match | M7 `[Saved]` on its system |
| add states to a state machine | M7 mod states by name, handled in a piece step |
| react to a moment | M5 event (`World.On` in the tick, `MatchContext.Events` on the main thread) |
| veto a moment | M2 rule `Allows` or piece step `Accepts`, never an event |
| make the game do something | M6 operation, from the tick; from the interface a command (M9) |
| add a player action | M9 command, M12 intent and widget |
| show something from the simulation | M8: an event or a change stream, or a question |
| add or replace a presentation part | M11 registry entry |
| change a presentation decision | M2 presentation rule (`[Slot(…, Presentation = true)]`); what a scope's parts offer each other: M11 service |
| change a UI element | M12 layout patch, widget kind, intent |
| change how a kind looks | M12 look document |
| change anything else | Harmony, visible in the identity (P7, P8, P10) |

### 3.2 Naming

- Slots: `area.decision` (engine, core.game), `<mod id>.…` (a mod's). Port pieces: what the function does
  (`ai.lockSmith`), the original's name and address in the doc comment.
- Kind entries and pieces: keys as today, `<mod id>.…` for a mod's.
- Events: subject first, past tense. Operations: a verb on the owning object.
- Base implementations: the prefix `CoreGame…` (decision 4), because the base is the original's rule with its bugs fixed.

### 3.3 Scope and ownership

- No mutable static registry, list, singleton or tunable. A value that varies is a setting, a definition field or a
  scope's member.
- Every registration has a scope (mod set, world, match, editor session, screen) and an owner; the scope ends it.
- A mod's object is never kept by another type's static field; a C# event subscription to engine code is replaced by a
  registry entry or an `IDisposable` subscription.

### 3.4 Lockstep

- Simulation mechanisms (M1's simulation kinds, M2's slots, M3, M4, M7, M9, M10's startup and match scopes) enter the
  match identity only when something beyond the base game is in play (U4), M2's slots one by one: a slot of the base
  game's layers alone is not recorded beside a mod's; presentation mechanisms (M11, M12, presentation slots) never do.
- A piece holds no match state (P15); state is on the entity (M6, M7) or `[Saved]`.
- Building a question's answer, a candidate list or a change record draws no number and takes no id (the fences).
- Lockstep means equal results, not equal operations: states, checksums and saves per tick.

### 3.5 Hot paths

- A slot used per item in a hot loop is asked once per recompute into a table or called through a struct provider the
  JIT specialises, with the base as the default.
- An unstacked slot or port piece is a direct call behind one test.
- A component store, event dispatcher or registry read in hot code allocates nothing in steady state, proven by
  `GC.GetAllocatedBytesForCurrentThread` tests (`ComponentStoreTests`, `EventDispatcherTests`).
- A change stream costs per change, not per entity: a system marks an entity where a source of its inputs is written and
  compares only the marked ones (`IRenderInputSource.AnnounceMarkedRenderInputs`, `World.CheckRenderInputMarks`).

### 3.6 Stability

As M14's rules. The marked surface is the promise; the rest is reachable and may change between versions without a note.

### 3.7 Docs and proof per opening

Every opened slot, kind, event or operation has its doc comment (the original's address or "remake addition"), its line
in the generated reference once it exists, a test, and, where it is a new mechanism or area, a technique example mod in
`tests/TestMods` that builds without Harmony.

---

## 4. The maintainer's decisions

Of 2026-12-17, with the additions of 2026-12-19.

1. **Spellings.** One new spelling: `[Slot]` on the contract interface, `[SlotImplementation]` on the class, the registry
   telling a rule from a piece (2026-12-19). The old spellings keep working in this version with a warning: at the start
   the game names the installed mods that use deprecated attribute names and says that they will not work in a future
   version. [implemented, e7a44760]
2. **A class with both constructors** wraps when something is below, else replaces. [implemented, 2cbe54e0]
3. **Port pieces are open by default**, the analyzer an error. [the analyzer implemented, 527f81c8; the generator TODO]
4. **The base implementations' prefix is `CoreGame…`.**
5. **Soldier kinds are opened** (api-18): the mechanism is built, the base data keeps two. The base game's interface,
   barracks, buildings and guard posts know two kinds; what a mod's third kind needs there is the mod's work.
6. **Static registrations: a clean break at 0.4.0**, no obsolete shims. [implemented, 39f92e88]
7. **The command wire form: the original's per-command layout goes.** A mod's command already travels in the remake's
   form, which becomes the one form; only the base commands change theirs. A network match with a mod's command keeps
   the proof.
8. **Order of work**: phase A and api-4 to api-6 first, beside the read model.
9. (2026-12-19) **The base names of api-7 move into core.game's data stage**, and the registry checksum changes with
   0.4.0. [implemented, e7a44760]
10. (2026-12-19) **Phase D is surveyed again for pattern 3 before any of it is built**: its published frames no longer
    exist. The survey is §5; its open decisions are §5.8.
11. (2026-12-21) **The match's host** (§5.8 q1): a match part gets the narrow marked `IMatchHost`; tick advancement, the
    pause and the hold stay on the driver. **The host's wiring** (§5.8 q2) leaves the marked surface, removed outright as
    0.4.0's clean break. [implemented, api-20, §5.2]
12. (2026-12-21) **The rule record follows U4**: a rule whose layers are the base game's alone leaves the record; every
    layer of another owner and every layer a match setting decides stays in. The same holds for the named pieces. The
    identity's bytes change once with it (every base save and log shrinks by its rules, every modded one by the base game's
    rules and pieces); a load of an older file reads its base entries as the base game's and warns of nothing more than
    before. [implemented, 0.4.0; `src/Sdk/api/migrating-0.4.md` "Saves"] The checksum's fingerprints are not part of it:
    changed the same way, they would change a modded match's checks once, and a modded command log of before would replay
    with its world part differing (measured: 17 of 601 net tick checks, the world part alone); left for the maintainer
    (`docs/known-bugs.md` "The base game's rules in a modded match's checksum").

The version is 0.4.0; 0.3.3 already shipped pattern 3's breaks (`src/Sdk/api/breaking.md`).

---

## 5. Phase D under pattern 3

The design's phase D (api-20 to api-23) was planned on published frames: every view published by the read model, rules
evaluated on a frame, standing questions answered at each publication, feeds diffing snapshots. Pattern 3 took the other
road, and this section surveys the four gaps again on it: what the code does today, what a mod on the main thread can and
cannot do, and a target built on tick records, questions and the grid mirror.

### 5.1 What is built

- **The facade.** `ShownWorld` (`Sadk.Engine/Simulation/ReadModel/ShownWorld.cs`) is the `IWorldView` the main thread
  holds. While the simulation thread runs, `View`, `TryGet` and `Query` throw, and `Map` reads the grid mirror.
- **Frames carry answers, not views.** A `WorldFrame` (`FramePublication`, three rotating frames) carries the standing
  questions' answers and the session values of its tick, and nothing else: no view of the world is published to the main
  thread (§5.3, "The view publication retired").
- **Grid patches.** The grids marked `[PublishedGrid]` (three of the engine's in `ReadModel/PublishedGrid.cs`, ten of
  core.game's in `Sadk.Simulation/Map/MapSystem.Publish.cs`) and the mod set's declared grid layers (M7,
  `GridLayerStore.Published`) travel as `GridPatch`es with the tick records into the `GridMirror` the driver sets up
  (`SimHost.MirrorGrids`), read by name with `IMapView.Layer<T>`.
- **Change streams.** What the world's drawing needs beyond motion comes as change events: render inputs per settler,
  building and ship, announced by every system that implements `IRenderInputSource`
  (`Sadk.Engine/Simulation/Motion.cs`) after each tick, in tick order, comparing only marked entities; and
  `PackageHolderChanged`, `SiteStockChanged`, `ShipRouteServedChanged`, `DepositGrowthChanged`. Each stream has its
  differential test (`SettlerStreamTests`, `WorldStreamTests`, `RenderInputMarkTests`).
- **Questions.** Standing questions (`MatchContext.Watch`, `IMatchHost.Watch`, `WatchedAnswer`, `StandingAnswers`),
  answered at every handover, serve the base game's interface: the player roster, the selection's ring and facts, the
  street cursor, the hover, the minimap's symbols, the info overlays, the goods bar, statistics and sacrifices. One-shot
  questions (`MatchContext.Ask`, `IMatchHost.Ask`, `Questions`) serve a click's check or a panel's opening. Code that runs on the simulation thread for
  the interface is marked `[ReadsWorld]`: an info box's content (`BoxContent.Read`) and the selection's functions
  (`SelectionAction.Availability`, `Shown`, a box's `Actions` and `Keeps`, run by `MenuSelection.Reader`).
- **The fences.** `ClientBoundaryTests` keeps it: the presentation reads no concrete simulation class, the settlers' and
  the world's drawing read only records, the interface and the mods' interface code read no live world and hold no
  concrete `World`, and no presentation or mod code names the tick driver (§5.2).

So phase D is about four doors for a mod: the host a match part talks to (api-20), the form in which a mod's state
reaches the main thread (api-21), questions (api-22), and the consumers of the records (api-23).

### 5.2 api-20: the match's host

**Built** [implemented, 0.4.0; the maintainer's decisions of 2026-12-21, §5.8 q1 and q2].

- **The host a part sees.** `MatchContext.Host` is `IMatchHost` (`Sadk.Session/SimHost.cs`, marked): `Clock` (`SimClock`:
  the tick, the interval, the time scale, the hang state), `World` (the shown world, §5.1), `Local`, `Net` (read only),
  `Commands` (`CommandRegistry`), `Named`, `Threaded`, `Submit(command)`, `Watch`, `TryAnswer`, `Ask`. `ISimHost`
  (unmarked) extends it with what only the driver calls: `Advance`, `SetPaused`, `SetHeld`, the forced
  `Submit(command, force)`, the timings. `MatchContext` has `Clock`, `Submit` and `Watch` beside `Ask`, so a part needs no
  host of its own. The question helpers (`WatchedAnswer`, `StandingAnswers`, `Questions`, `AskedAnswer`), the pause rule
  (`LocalPause`), the roster (`PlayerRoster.Take`), the match audio and the interface's parts take the `IMatchHost`.
- **The driver's service.** `IMatchDriver` (`Sadk.Client/MatchSession.cs`, marked) is the match's service
  (`c.Services.Get<IMatchDriver>()`), offered by the session part through `SessionDriver`: `Save` (now, or with a network
  autosave's gate), `SaveDue`, `SaveExtension`, `WriteLog` (the command log with its end), the local time scale
  (`LocalTimeScale`, `SetLocalTimeScale`, `ClearLocalTimeScale`), `Owed`, `TickTotalMs`. The save handler
  (`CurrentMatch.SaveNow`), the autosave, the quick save, the cinematic's speed and the performance rows use it, resolved
  through the services so a mod's wrap applies; a mod's autosave or cinematic uses it as the base game's do.
  `MatchDriverTests` keeps a save through it equal byte for byte to the host's own, with and without the simulation thread.
- **The driver's code alone holds the driver.** The concrete `SimHost` reaches the context only as the internal
  `MatchContext.Driver`, which the session part (`BaseMatchParts.InstallSession`) takes; the match's view, the session,
  `SimDriver` and the debug world are the driver's code. `ClientBoundaryTests.NoPresentationOrModCodeNamesTheDriver` fails
  on any other code of the presentation's projects or a shipped mod that names `SimDriver.Host` or has an expression of
  `SimHost` or `ISimHost`; `TheModsInterfaceCodeHoldsNoConcreteWorld` and the presentation's rule fail on an expression of
  the concrete `World`.
- **The wiring off the stable surface.** `ShownWorld`'s constructor and wiring (`Seal`, `Show`, `ShowGrids`, `ShowTick`,
  `SwitchOver`, `SwitchBack`) are internal; the driver reaches them through the `ShownWorldControl` made with the facade
  (unmarked, `SimHost.ShownControl`), so a reader given the facade cannot unseal it. `FramePublication`, `PublisherSet` and
  `GridPatcher` are unmarked (reachable, not stable). `GridMirror`'s constructor and `Apply` are internal, reached through
  `GridMirrorControl` (unmarked, the driver's `MirrorGrids`); the type and its reading members stay marked, and the mirror
  stays readable as `MatchContext.Grids` (an `IMapView`). The breaks are in `breaking.md` ("The match's host a part
  sees", "The read model's wiring leaves the marked surface"), removed without a deprecation as the decision's clean
  break.

**`MatchContext` stays marked by member** (reviewed 0.4.0): a mod reaches the match through its marked members (`Render`,
`Intents`, `View`, `Host`, `Clock`, `Submit`, `Watch`, `Registries`, `Services`, `Events`, `World`, `Players`, `MapInfo`,
`Questions`, `Ask`, `Grids`, `Renderer`, `Local`, `Geometry`), which the shipped mods use and no other. Its other public
members (`Params`, `Match`, `Handlers`, `Ui`, `Feeds`, `Network`, `PanelUi`, `Frame`, …) are core.game's wiring of its own
parts and name concrete client types; a mark of the whole record would freeze them as stable, against this section's
choice of keeping wiring off the surface. The record is a reviewed closure exception (`ModApiClosureExceptions.txt`);
its unmarked members may change without a deprecation, and a member a mod needs is marked or offered as a service.

### 5.3 api-21: what a mod's state streams with

The design asked that every marked view be published and that rules be evaluable on frames. Under pattern 3 neither
holds: nothing publishes views to the main thread, and no rule is evaluated there (the presentation reads only
`world.Rules.Layered` and `Fingerprint` for the match's summary in the log, `MatchMode.cs`, and a placement rule's count,
`BuildPlacement.cs`). What remains is the coverage the design wanted, restated, and the means for a mod to stream its own
state.

**Built: a route per marked view.** Every marked view and query interface of the simulation's assemblies (an interface
of `Sadk.Engine.Simulation*`, `Sadk.Simulation` or `Sadk.Session` named `I…View` or `I…Queries`: 43 in 0.4.0) says how the
main thread reads it, by attribute (`Sadk.Engine/Simulation/ReadModel/ViewRoutes.cs`):
- `[Streamed(typeof(…), …)]`: its values come with the tick records, by the events, motion samples (`MotionSample`) or
  grid patches (`GridPatch`) it names; the drawing keeps its own copy from them.
- `[Asked]`: a question (`IWorldQuery<T>`, a `[ReadsWorld]` function) reads it on the simulation's thread.
- Both, where the drawing takes some values from the records and a box or panel asks for the rest (`IBuildingView`,
  `ISettlerView`, `IShipView`, …).
- `[SimulationOnly]`, alone: only the simulation's own code reads it. None of the 43 is: the values of every one are
  read on the main thread (by the feeds, the selection's questions, the HUD's standing questions).

`Repository/ViewRouteTests` fails on a marked view without a route, on a simulation-only view that is also streamed or
asked, and on a carrier that is no event, motion sample or grid patch; its exception list is empty and may only shrink
(each entry with its reason, a stale entry fails). `ClientBoundaryTests.NoInterfaceCodeReadsASimulationOnlyView` fails
when the interface's projects, core.game's questions (`Sadk.Simulation/ReadModel/`) or a mod's interface code name a view
marked simulation-only. The counts in 0.4.0: 21 asked, 8 streamed, 14 both, 0 simulation-only, 0 exceptions. Outside
the rule: `Sadk.Presentation.Ui.IPreparingView` (a screen's preparation, no view of the simulation) and
`ReadModel.IWorldFrame` (the frame the answers come in, not a view of its own).

**Built: change streams from the generator** (the maintainer's decision of 2026-12-21 on §5.8 q3). A
`readonly partial record struct` marked `[Stream("name", Kind = …)]` gets from `Sadk.ReadModel.Generator` its stream members
(`IStreamValues<T>`, static) and its change event (`<Struct>Changed(EntityId Entity, <Struct> Values)`, the names
overridable); the announcer over the marks (`StreamAnnouncer<T>`: the last values per id outside save and hash, `Mark`, the
compare-all path for the build and a gap, the direct path `Announce(id, ref StreamSlot<T>, values)` for a source with a walk
of its own), the main thread's store (`StreamStore<T>`, with `Changed`, `Removed`, `Cleared`) and the differential helper
(`StreamDifferential.Differences`) are engine types generic over the struct, which the JIT compiles for each value type: the
generator writes only what differs per stream. The source is a system implementing `IStreamSource<T>`
(`TryValuesOf(id, out values)`, `ListStreamed`; `MarksChanges`, `AnnouncesItself` by default false): `TryValuesOf` rather than
the sketch's `ValuesOf`, so a source says when it no longer follows an entity (a component detached), whose start values are
then announced. The world binds each source when it is built and drives it after the systems' own announcements
(sim-boundary.md §4.4, "Change streams from the generator"). Proof: `StreamGeneratorTests`, `StreamTests` (the test types'
probe sources), `Mods/StreamModTests` (the test mod `tests/TestMods/StreamMod`, a component's values on buildings).

**Built: core.game's render inputs on the stream.** `SettlerRenderInputs` (`settler.renderInputs`), `BuildingRenderInputs`
(`building.renderInputs`, both starting from their `None`) and `ShipRenderInputs` (`ship.renderInputs`, a new ship announces
its own) are `[Stream]` values; their events `SettlerRenderInputsChanged`, `BuildingRenderInputsChanged` and
`ShipRenderInputsChanged` are the generated ones, with the names, parameters and marks the hand-written records had, so the
feeds (`SettlerFeed`, `SimulationBuildings`, `ShipFeed`, a mod's `MatchContext.Events` handler) read them unchanged. The
settlers, the village and the navy are their sources on the direct path: their own walks over the marks and watched lists
decide whom to compare (as before), and `StreamAnnouncer.Announce` on the entity's `StreamSlot` compares and emits; the
hand-written last-values fields (`Settler.LastInputs`, `Building.AnnouncedInputs`, `Ship.AnnouncedInputs`) are gone. The
direct path subscribes no handler (a world without `World.On` handlers dispatches no event in the tick) and adds no
allocation. Each stream was first announced beside the hand-written one under a second event name and compared entity by
entity after every tick of `SettlerStreamTests`, `WorldStreamTests` and `RenderInputMarkTests` (the long matches C01, Ship
Ahoi with its sea attack and Steinfjord, the ferry, the free game, the sacrifices), then the hand-written path went; the
probes keep the stream's store and compare it with the events and with the source (`StreamDifferential`) after every tick.

**Built: the work views as members.** What the figure's render logic reads of a settler's class is a member every class
answers (`Sadk.Simulation/Settlers/Settler.WorkViews.cs`): `Settler.WorkTarget`, `WorkDeposit`, `WorksAtDeposit`,
`WorkAnimSpeed`, `SiteTarget`, `CarrierStreet`, `OpponentPosition`, `PresentInBuilding` (the base answers none), with the
worker's, constructor's, carrier's and soldier's overrides computed by the settler system as before, and
`RenderInputsFollowMovement` for the answers that follow something moving on its own (the ship, the worker's cycle and moving
target, the ship a constructor builds, the soldier's opponent). `ISettlerWorkView` and `SettlerSystem.RenderInputsOf` read the
members, so the class tests went: a mod's `NamedSettler` or a class derived from a base class answers what it overrides and
calls `MarkRenderInputs` where a source of an answer is written. Proof: `SettlerWorkViewTests` (a `NamedSettler` and a class
derived from the NPC: through the view, in the announced render inputs, across a save, and a write without its mark found by
the check), `SettlerClassTests` (a class derived from the worker answers the worker's), and every render-input event of the
three long matches equal before and after.

**Built: the builder's finish as a piece, the attack query by id and view** (the maintainer's decision of 2026-12-21 on
§5.8 q5). The end of a builder's `ConstructBuilding` (state 0x1b of `Constructor::UpdateBuildingConstruction` S 0065e1d0)
asks the piece `construction.builder` (`IConstructionBuilder.Finished`, `ConstructionBuilderContext`); core.game's
`CoreGameConstructionBuilder` unlinks the builder and sends him home (`SendHome`), and builderprofession's
`BuilderBecomesWorker` derives from it. No choice remains that a pure rule would answer. The rule
`construction.builderFinished` is deprecated (SADK0006, `BuilderFinishedDeprecation`): a mod's layer of it is asked at the
bottom of the piece's stack in its place, so a mod written for 0.3 keeps working through this version (its layer class
`BuilderFinishedLayer` carries the deprecation, which `Sadk.Slots.Generator` copies from the contract). `AiAttackQuery` is
`(Player, TargetId, TargetView, Profile, Ratio)`; the 0.3 constructor, `Target` and the four-part deconstruction are
deprecated (SADK0007). Proof: `ConstructionBuilderTests` (the piece asked once per finished building, a layer of the
deprecated rule still asked), `BuilderProfessionTests`, `RuleLayerTests`, `HillModTests`.

**Built: the view publication retired** (the maintainer's decision of 2026-12-21 on §5.8 q4). A frame carries the standing
answers and the session values of its tick (`WorldFrame`, its own copy of `ISessionView`), and the facade reads nothing else
of it: what the drawing needs comes with the records (events, change streams, motion samples, grid patches), what a box or
panel reads is asked. The snapshot publication had no reader in the game: `IPlayerContactsView` (the match's music asks it)
and `ISessionView` were its two published views. It is gone: the snapshot half of `Sadk.ReadModel.Generator` (snapshots,
publishers, SADKRM001 to SADKRM005, SADKRM101, SADKRM102), `PublisherSet`, `SimulationCatalog.Publishers`, the frame's view
and entity tables, the facade's switch-over (`SwitchOver`, `SwitchBack`). A frame is published while a standing question is
watched and the world or the set of questions changed. What a mod's code could name stays for this version, deprecated
(SADK0008, `PublicationDeprecation`) and without effect, so a mod written for 0.3 still compiles: `[Published]`,
`[PublishedOver]`, `FrameSnapshot`, `ViewPublisher`, `ViewPublisher<TView, TSnapshot>`, `[ViewPublisher]`,
`IWorldFrame.Publishes`, `WorldFrame.Publishes` and `PublishesKind` (false), `ShownWorld.Routes`, `RoutesAny` (false),
`RoutedViews` and `RoutedKinds` (empty). `[SharedWithFrames]` stays, read by the stream generator. Proof: `ReadModelTests` (the session values of a frame's
tick, kept when the live ones change; a frame holds no view; the rotation; no garbage once the frames exist; a frame published
only while a question is watched), `ReadModelDifferentialTests` (a standing question over the players' contacts and the session
values equal the live world's at every frame, on the synchronous driver and on the simulation thread of a free game, the grid
patches keeping a copy of the heights and the territory), `QueryTests`, `GridPatchTests`, `SimThreadTests`,
`StreamGeneratorTests.APublishedViewIsDeprecatedAndGetsNothing`, `SourceModTests.ASourceModsStreamGetsItsMembersAndItsEvent`.

**The order it was built in.** The route per marked view; the stream generator and its engine types with a test mod;
core.game's three render inputs on it, the generated against the hand-written per entity before the hand-written went; the
work views as members; the builder's finish and the attack query; the view publication retired last, after the streams had
taken its place. The regression capture is equal over all of it. A generated stream's store is installed in a match as the
feeds' are (`MatchStreams.Install`, §5.5).

### 5.4 api-22: questions for availability, placement, the planner and the box choice

**Built** [implemented, 395c3631, 2c766e60]. The selection's availability and shown state, the box's actions and kept
choice, the box choice (the presentation rule `selection.box`, api-34), placement (`PlacementRulesRefuse`), the street planner (`StreetPlan`,
`StreetCursor`), the attack slider (`AttackerCounts`), the hover (`HoverQuestion`), the box contents (`BoxContentQuery`)
and navalcombatfix's invasion button (`InvasionBlockReason`) are questions or `[ReadsWorld]` functions on the simulation
thread. The design wanted availability as a query record; the build kept it a delegate, marked `[ReadsWorld]` and run by
`MenuSelection.Reader` on the simulation thread, so a mod's action works as the base game's: no record type per action.

A match part outside the selection watches a standing question with `MatchContext.Watch` (§5.2) and asks a one-shot one
with `MatchContext.Ask`; the marked helpers (`WatchedAnswer`, `StandingAnswers`, `Questions`) take the part's `IMatchHost`.

### 5.5 api-23: the record consumers as a registry

Built (0.4.0). The feeds are entries of api-24's registry of record consumers, not a registry of their own (§5.8
question 6, decided 2026-12-21).

- **The feeds as consumers.** `WorldFeeds` (`Sadk.Client/WorldFeeds.cs`) is a list of entries (`WorldFeeds.Entries`,
  `FeedEntry`: name, order, `Apply(TickRecord)`) under `core.game.feeds.<name>` (`BaseFeeds`, marked): the map objects 600,
  the buoys' routes 605, the buildings 610, the streets 615, the building layer's logic tick 620, the deposits 625, the
  animals 630, the doors 635, the settlers 640, the ships 645, the goods 650, the scene's effects 655 (registered by the part
  `core.game.effects`, which makes them), and with a frame's last record the deposits' objects 660 and the buoys' fires 665.
  The order is the original's (`Scene`'s event handlers, then `Scene::SyncLogicTick` S 00680550 → `CMapRenderer::SyncLogicTick`
  S 006882c0: the buildings, then the map objects with the trees, then the characters). The part `core.game.feeds` registers
  them in the match's `MatchEvents.Records` (`WorldFeeds.Offer`) beside the map's changes (`core.game.mapChanges` 100 and its
  frame consumer, as before); `MatchEvents.Publish` times each under its name (the frame profile's `core.game.feeds.<name>`).
  Outside a match (the map editor) `WorldFeeds.Apply` runs the same entries in their order. A mod's part puts a consumer
  between two (`after: BaseFeeds.Buildings`), wraps one (`c.Registries.Wrap(MatchEvents.Records, BaseFeeds.Goods, …)`: in the
  match's scope, where the feeds are registered), replaces or leaves one out.
- **What changed against the one consumer of before.** A record's events reach the feeds feed by feed (all of them to the map
  objects, then all to the buildings, …) where one consumer handed each event to every feed in turn: each layer's calls keep
  their order, the calls of different layers interleave otherwise. The deposits' step comes after the buildings' logic tick
  and before the deposits' events (it came before the record's events), the animals' events after the trees' tick (they came
  with the other events); neither touches state another feed reads. `FeedRegistryTests` proves it over a match's records:
  every layer's calls bit for bit as from the one consumer (its code transcribed as the reference), the deposits' state the
  same.
- **The feeds' state as services.** The part offers in `MatchContext.Services` what the feeds keep (`WorldFeeds.Offer`):
  `IBuildingInputs` (`SimulationBuildings`: every building it draws, the stream's start values before its first change),
  `ISettlerInputs` (`SettlerFeed`), `IShipInputs` (`ShipFeed`), each an `IStreamStore<T>` of its render inputs (engine,
  `ReadModel/Streams.cs`, which `StreamStore<T>` implements too). A mod's stream is installed the same way:
  `MatchStreams.Install<T>(c, owner)` registers a `StreamStore<T>` as the consumer named as the stream and offers it as
  `IStreamStore<T>`. `FeedRegistryTests` checks the feeds' inputs against the stream stores over the same records.
- **Composable sources.** The building and street layers take a list of sources (`BuildingLayer.AddSource`,
  `StreetLayer.AddSource`, marked, each returning its removal) where they took one property. In a match the part offers the
  feeds' own as the match's `IBuildingSource` and `IStreetSource`; once the mods' match services are put over the match's
  (`MatchServices.ApplyAll`, after the parts below 1000), the layers take the sources as they then stand
  (`WorldFeeds.TakeSources`), so a mod's service wraps what the building layer draws. The source and sink types are marked
  (`IBuildingSource`, `IBuildingSink`, `BuildingSpawn`, `RemainsSpawn`, `BuildingState`, `BuildingUpgrade`, `BuildingExit`,
  `IStreetSource`, `IStreetSink`, `StreetSpawn`, `DoorPathSpawn`).
- **Proof.** `FeedRegistryTests`: the layer call log against the one consumer's; the feeds' dump in the match's registry; the
  services and their removal; the test mod `tests/TestMods/FeedMod` (a consumer between the buildings' and the streets'
  feeds, a match service over the building source) in two matches one after the other, with the same consumers, calls and
  nothing left of the first. The feeds read only the records (`ClientBoundaryTests.TheWorldsDrawingReadsOnlyTheRecords`).

### 5.6 Components on screen

Built (0.4.0). A player's components show in a panel of the top bar, the world's beside the quest log, both entries a mod
replaces by name, and a mod's own part is always possible (§5.8 question 7, decided 2026-12-21); a component is asked while
a box or a panel reads it, and only values the world's drawing needs are streamed (question 8). These panels are the
remake's own: the original has no components and no such element (docs/ui-coverage.md, "Remake-own elements").

- **Row kinds.** `ComponentRows.Registry` (`core.game.componentRows`, `Sadk.Client/Selection/ComponentRows.cs`, marked) maps
  a row record's type to its kind (`ComponentRowKind`: `Row`, `Height(slot, row)`, `Build(place, row)` returning what writes
  the frame's row into the nodes it built); core.game's four (`core.game.text`, `.bar`, `.good`, `.button`, orders 100 to 400)
  draw the base records. A mod's component describes a row of its own (a record deriving from `ComponentRow`) and its client
  part registers the kind; a type without an entry is drawn by its nearest base type's, else stands as an empty line of the
  slot's `rowHeight`; the latest registration of a type wins. `ComponentRowPlace` gives a kind the layout's builder, the slot
  (merged with the `componentSection` template, whose elements a mod may extend), the row's rectangle, the section, the holder
  shown and `Send(action)`. `ComponentSectionsView` (unmarked) lays the sections out through the kinds of the scope in place.
- **Every holder.** `BoxContent.Read` reads the sections of the selected entity whatever its kind
  (`IComponentView.SectionsOf(ComponentHolder)`) and keeps its holder (`BoxContent.Holder`, `InfoBoxPart.Holder`); core.game's
  patch puts the slot into the ship's, the flag's and the street's boxes besides the eight building boxes
  (`patches/component-sections.xml`). A box without components is the original's.
- **The command names its holder.** `ComponentAction(Entity, Component, Action, Kind)` (`core.game.componentaction` version 2,
  `Sadk.Simulation/Village/VillageSystem.Components.cs`): `ComponentAction.Of(holder, component, action)` carries the holder's
  kind and id, `Holder` reads it back; `Kind` `""` (the three-field form, a log of version 1) is an entity's component found by
  its id. An entity's holder is checked against the entity's kind (another kind is `no-such-component`); a player's and the
  world's are found by the store. The record shape keeps the trailing field readable from old logs (game-commands' rules).
- **The panels.** `ComponentPanelModel` (Godot-free, marked): while open its sections are a standing question
  (`ComponentSectionsQuery`, one per holder shown, kept from frame to frame); while closed it asks only whether there is
  anything to show (`ComponentPresenceQuery`), once after a world's build (`WorldBuildEnd`: a match, a load, a resync) and once
  after each `ComponentAttached` or `ComponentDetached` of its holder; `Show(holder)` changes the holder (a spectator's choice).
  The HUD's widgets (`Sadk.Client/Hud/Widgets/ComponentWidgets.cs`, entries of `core.game.hudWidgets`): `playerComponents`
  500 (the local player's panel under the top bar, offered as `IComponentPanelHud`; the intent `core.game.components` toggles
  it), `btComponents` 510 (in the top bar left of `cbMessages`, shown while the player has a section), `worldComponents` 520 (a panel at the quest log's right edge, asked
  while the log is open). Their elements are core.game's `patches/component-panels.xml` (the info boxes' frame, the bar's
  combo box button look, the `componentSection` template); the texts `!core.game.components*` (en, de).
- **What stays a question.** A component's typed view (`IComponentStateView<TView>`) is made when a box or panel asks for it, on
  the simulation thread (GarrisonSlots' `SlotsBox`); a component whose state the world's drawing needs streams it through the
  generator of §5.3 (none of the base game's does).
- **Proof.** `ComponentPanelTests` (a closed panel asks once after the build and once per change of its holder's components and
  describes nothing over many frames; an open one watches one question; filled, emptied while open, closed; another player
  shown; the world's; a loaded match asked again with its saved component; the row kinds with a mod's own; an info box's
  sections of a flag with its holder), `ComponentActionHolderTests` (the holder in the command, a version 1 log read as an
  entity's command, the player's and the world's actions and the refusals, an entity's under its own and another kind, a
  session with both replayed to its checksums), `PanelModTests` (the test mod `tests/TestMods/PanelMod`: a treasury on every
  player with its own row kind and a button for its player only, a season on the world, core.game's patches in the layout),
  `HudWidgetTests` (the remake's own elements from core.game's patch), the registry dump. On Forward+ (2026-12-21) a watched
  match of two computer players with PanelMod shows the treasury in the player's panel with the mod's own row and the season
  beside the quest log.

### 5.7 Order and dependencies

| Gap | Size | Depends on | Files it owns |
|---|---|---|---|
| api-20 | — | done | (`IMatchHost`, `IMatchDriver`, the wiring behind `ShownWorldControl`) |
| api-21 | — | done | (`Sadk.ReadModel.Generator`'s streams, the render inputs on them, the work views as members) |
| api-22 | — | done | (with api-20's `MatchContext.Watch`) |
| api-23 | — | done | (`WorldFeeds.cs`, the feeds, `BuildingLayer.cs`, `StreetLayer.cs`) |
| components on screen | — | done | (`ComponentRows.cs`, `ComponentSectionsView.cs`, `InfoBox.cs`, `ComponentAction`, the HUD's panels) |

Both are built (0.4.0).

### 5.8 Decisions for the maintainer

1. **The host's shape** (decided 2026-12-21, built). A match part gets the narrow marked `IMatchHost`; tick advancement,
   the pause and the hold stay on the driver's `ISimHost` (§5.2).
2. **The host's wiring off the stable surface** (decided 2026-12-21, built). `ShownWorld`'s wiring is behind
   `ShownWorldControl`, which only the driver holds; `FramePublication`, `PublisherSet` and `GridPatcher` are unmarked; the
   grid mirror stays readable as `MatchContext.Grids`. A break of 0.4.0 without a deprecation, in `breaking.md` (§5.2).
3. **The generator's aim** (decided 2026-12-21, built). The read model's generator writes change streams (§5.3), with
   core.game's three render-input streams as its first users and proof.
4. **The frame's future** (decided 2026-12-21, built). `WorldFrame` stays as the carrier of standing answers and the
   session values; the view publication (`[Published]`, `SwitchOver`, the snapshot generator) is removed, its two
   attributes deprecated without effect (SADK0008, §5.3).
5. **`construction.builderFinished`** (decided 2026-12-21, built). The acting half is the piece `construction.builder`; no
   choice is left for a pure rule; the rule is deprecated, its layers still asked (§5.3).
6. **The feed registry** (decided 2026-12-21, built). One registry of record consumers shared with api-24: the feeds are
   its entries under `core.game.feeds.<name>`, their state the match's services (§5.5).
7. **Where a player's and the world's components show** (decided 2026-12-21, built). A player's in a panel of the top bar,
   the world's beside the quest log, both HUD entries a mod replaces by name; a mod's own part is always possible (§5.6).
8. **A component's view: question or stream** (decided 2026-12-21, built). A component is asked while a box or panel reads
   it (free while closed); only values the world's drawing needs are streamed (§5.3, §5.6).
9. **The route test** (decided 2026-12-21, built). A test that fails on a marked view without a route, with an exception
   list that only shrinks, each entry with its reason (§5.3).

---

## 6. The migration plan

Phases: **A** instruments, **B** engine primitives, **C** state and kinds, **D** the read model's share, **E** core.game
through the front door, **F** simulation areas, **G** presentation areas, **H** editor, **I** assets, session and SDK.
Sizes: S an hour, M a day, L several days, XL a round. The dependencies are those of today's code, checked again on
2026-12-20.

| Gap | Ph | What | Size | Depends on | State |
|---|---|---|---|---|---|
| api-1 | A | `[ModApi]` in the lowest assembly, class marks, closure test | M | — | done, 527f81c8; 241 closure exceptions left |
| api-2 | A | shipped mods on the surface; P4 baseline; P6 reference check | M | api-1 | done: tests and baseline 527f81c8, P6 e7a44760; 5 allowed references left (0.4.0, api-35 marked the render classes), none of a gameplay mod |
| api-3 | A | open-by-default analyzer and dispositions | M | api-1 | done, 527f81c8; 864 closed ports left (the sweep is api-27 to api-33) |
| api-4 | B | one event dispatcher | M | — | done, 72621dd0 |
| api-5 | B | one slot resolver | L | — | done, 2cbe54e0 |
| api-6 | B | one layer base; generated layers and handles | M | api-5 | done, 2cbe54e0 (rule handles; pieces by name) |
| api-7 | B | generic slot-use check; base names out of the engine | M | api-5 | done, e7a44760 (with the spelling of decision 1) |
| api-8 | B | systems: settings, periods, lifecycle, capabilities | M | api-5 | done: `Every`, `[Capability]` 2cbe54e0, settings 2529c606; core.game's own counters surveyed (M4: none but the AI tick, which is the original's and not the world's phase); the services between systems by name built in api-29's lane (M2); `OnWorldDropped` and `World.Drop` with the host's ownership (M4), the map editor's worlds by their lines (`EditorWorldDrops`, M4) |
| api-9 | B | mod lifecycle and services | M | — | done, 2529c606 |
| api-10 | B | one settings model | L | api-5 | done, 2529c606, the slot scope, settings on component states, the sections registry, typed options items, the base game's settings by attribute and the analyzer in the SDK 0.4.0; the slot column in the set-up screens and a room's set-up from the session's slots 0.4.0; the catalog's own declarations, core.game's AI profile per slot, a slot setting of a registry kind's entries and for computers only, the column's opener of the rest 0.4.0; a mod's own settings section stored and placed, the chosen settings alone kept 0.4.0; the engine screen's rows reviewed (M10: the fallback core.game's panel replaces) |
| api-11 | B | one presentation registry with scopes and owners | L | — | done, 39f92e88; the remaining statics in M11 |
| api-12 | B | service containers; presentation slots | M | api-5, api-11 | done: services 39f92e88; presentation rules (M2), first used by the audio (api-37) |
| api-13 | C | components on every entity, player and the world | L | api-4 | done, 72621dd0; components on screen done (§5.6) |
| api-14 | C | mod states by name | M | api-6 | done, 72621dd0; the soldiers with api-30 (`military.soldierJobs`) |
| api-15 | C | declared grid layers | XL | — (the grid patches exist) | done: `map.gridLayer`, the world's store (`World.GridLayers`), saved, hashed, in check parts and grid patches by declaration, the map's grids listed by name with the declared ones, `IMapView.Layer<T>`, object layers by entity kind (`MapLayer.ObjectsOf`, `IMapView.ObjectAt(cell, kind)`, core.game's and the client's readers by kind); the base game's per-player grids sized to the match (a plane per slot that holds one, the save's `Map Exploration` v2), a layer in a map file (a section per layer) and through the editor's Resize; left (backlog rows): the editor's Copy and Mirror of a layer, its drawing (M7 [TODO]) |
| api-16 | C | the kinds pattern and the simple simulation kinds | L | api-1 | partly (6b8e9edb): order categories, sacrifice modifiers, building buffs, expansion producers, statistics series (on the statistics screen's filter after the eight, 0.4.0), projectile ends (a mod's aimed at a cell, a settler or a building), chest contents; left (backlog row): the client's |
| api-17 | C | placement classes and street kinds | L | api-16 | done in the simulation (`placement.class`, `net.streetKind`, `net.streetSearch`); left (backlog rows): the client's plot-class vocabulary and street looks, the size mask's bits still read in the AI and the work code |
| api-18 | C | soldier kinds and ship types | XL | api-16 | done: soldier kinds, ship types; a mod type's look and the base interface's view of the kinds and types in known-bugs.md |
| api-19 | C | defaults as data | L | api-16 | done: `[OmitWhenDefault]`, the military's, gatherers', settlers', buildings' and animals' constants, the computer players' periods, build-order stages, request priorities and radii and their tasks' limits; left (backlog): the computer players' scoring formulas' constants, with the rules of api-32 |
| api-20 | D | the match's host: `IMatchHost`, `IMatchDriver`, wiring off the surface | M | api-12, api-24 | done (§5.2); `MatchContext` stays marked by member, a reviewed closure exception |
| api-21 | D | a route per marked view; change streams from the generator; work views as members | L | api-13 | done: the route per marked view and its tests; the stream generator, its engine types and the test mod; core.game's three render inputs on it; the work views as members; the builder's finish as a piece and the attack query by id and view; the view publication retired (§5.8 q4); §5.3 |
| api-22 | D | questions for availability, placement, planner, box choice | M | — | done, 395c3631, 2c766e60; `MatchContext.Watch` with api-20 |
| api-23 | D | the record consumers' registry with the feeds; feed services | L | api-11, api-24 | done: the feeds as entries (`BaseFeeds`), their state as services, the layers' composable sources, `MatchStreams` (§5.5) |
| api-24 | E | every match part and record consumer registered | L | api-11, api-4 | done; left: the match view's own wiring after the parts (backlog row) |
| api-25 | E | HUD services, in-game menu, typed commands | M | api-12 | done |
| api-26 | E | one layout interpreter: global widget kinds, open widgets, theme data | L | api-11 | done: every kind global, `IUiWidget` open, `action="intent"`, fonts and button styles as registries (M12); left: the theme data as a document, three original kinds unported (M12 [TODO]) |
| api-27 | F | operations and events sweep | XL | api-3, api-4 | partly: moments made while wanted (`World.Wants`, `EventInterest`); M5's list of moments, each at its address (M5); open: M6's leftovers in the area rows (api-28 to api-33, M6's [TODO]) |
| api-28 | F | settlers | L | api-5, api-6 | partly (§5.8 question 5 built in api-21: the piece `construction.builder`; the leftovers in docs/known-bugs.md, "what api-28 leaves": the services by slot, the working mode read beside the traits, the closed ports of `Settlers/**`): the step library's steps as step kinds (`work.step.*`, `LibrarySteps`) and its queries as the piece registry `work.targetQuery` (E10); work behaviours on the layer base (`WorkBehaviourLayer`), the base game's unsealed (E5); `work.area` over the original's five searches and `work.restTime` (E6); the rule `settlers.home` over the settler code's five home searches; the six settler classes open, a derived class's state saved in a block after its base's; `resources.depositGrowth` (E7) and the carriers' periods and the deposit removal as data; `Package`'s state by P14 role (`AssignToNeed` opened); the resource system's closed ports opened or closed with a reason |
| api-29 | F | village and economy | XL | api-5, api-16 | partly: the production cycle per building type (`ProductionSection.Cycle`, the barracks' `village.training`), the sacrifice checks as rules, `village.upgradeTarget`, `production.mustEat` (`IMustEatRule`, asked only while layered and only for a mine), `PlaceOptions`; the closed ports swept (the format and the placement's steps closed; the sacrifices': their effects' operations and `RemoveSacrifice` open; the village's: the order code's original selectors, the soldier counts, the building's places and `RemoveRemains` open; the tick's steps and caches closed with reasons); `transport.goodsOrders` built in api-28's lane (`IGoodsOrders`, `GoodsOrderService`, E1); the services between the systems by name, asked once at the start (M2 "Services between systems"); `sacrifice.targets` with `SacrificeDef.TargetGroup` (mod-surface.md A14), asked by the computer players' base policy too |
| api-30 | F | military and navy | XL | api-18, api-14 | partly: `military.fight` (`FightTactics`: target kind, score, group plan, cells, leaving, conquest; `Retreat`, `LinkToFight`), `military.attack` (`AttackPolicy`: target state, availability, who provides, who goes), `military.catapult` (`CatapultPolicy`: target, candidates, choice, hit; event `BuildingHit`), `military.soldierJobs` (`SoldierStateMachine`: a handler per state, mod states, the match's state table), the rule `military.regeneration`, `navy.seaStreet` (`SeaStreet`), the rule `navy.shipCapacity`, `Fight` and `Ship` state by P14 role (their links and transitions public); the menu's path cache out of the state hash; the victory system marked whole (`VictorySystem`, `VictoryConditions`, `VictoryEntry`; `CheckPlayerEliminated` opened, the tick's progress step closed); the military's and the navy's closed ports swept (the garrison's links, `ReleaseAttackers`, `Shoot`, the ship's movement operations, the route links and the harbour queries open; the format, the tick's steps and the one-sided links closed with reasons); left (known-bugs.md "The military and the navy: what api-30 leaves"): the lobby's gate by a condition's sides (mod-surface.md A11, the client's), the base game's look of the new events and states |
| api-31 | F | world, transport and routing | L | api-17, api-13 | done: `net.routing` (the street net's searches over a struct provider), `terrain.walk` (one table per world), the animals' behaviour piece, `map.siteTest`, `map.cellOwner`, `map.resourceConsume`, the flag's and street's state by role, the files' suppression lines gone; left in other areas' files: docs/known-bugs.md |
| api-32 | F | computer players | XL | api-3, api-19 | partly: the bundled base tasks as named steps with the profile's periods (`AiTaskNames.StepsOf`, `AiPlayer.RunSteps`, a profile's task after a step); `ai.siteScore`, `ai.streetKind`; `ai.buildingRole` and good roles by name; the upgrade target by `village.upgradeTarget`, the site search's bound by the world's walking table; the construction's order owners by name (`aiOrderOwner`, `IAiOrderOwner`, `AiProfileDef.OrderOwners`); the tasks' priorities, radii and limits as data (`AiProfileDef.Orders`, `.Limits`); `ai.profile` (a mod's choice; the base game's per-slot choice in the set-ups' difficulty list, `AiDifficulties`: the levels, then every offered profile that is no level, the campaign's three withdrawn); the pure rules of A8 (`ai.constructionScore`, `ai.militaryRanking`, `ai.siteRank`, `ai.soldierKind`); the closed ports of `AI/**` swept (71 opened, 221 closed with a reason); the pieces A5–A7 (`ai.buildOrder`, `ai.attackTargeting`, `ai.sacrificePolicy`); left: the other formulas' constants (`docs/known-bugs.md` "Computer players: what api-32 left") |
| api-33 | F | players, match, statistics, cheats, editor set-up | L | api-13, api-16 | done: `players.hostility` with the relations table, `players.startLevel`, `match.playerStart`, `players.lowStock`, `PlayerTable.TransferAssets`, the capabilities `ICinematicPause` and `IEditorSetUp`, the cheats as the piece registry `debug.cheat`, which the god mode's sight and top-up go through (`IGoodsCheat`); the area's ports open or closed; the mines obey `MinesNeedFood` (api-29's `production.mustEat`); `StatisticsSystem`, `PlayerStatistics` and `ProductivityTable` marked; the client shows the rule's answer (`PlayerRow.IsEnemyOf`, `IPlayerView.IsEnemyOf`); left: known-bugs.md's api-33 row (the god mode unmarked, the rest of `MapOperations`) |
| api-34 | G | selection and build mode | L | api-12, api-22 | partly: `selection.box` and `selection.actions` as presentation rules (`SelectionDecisions`); the hover tips' sources ordered in `core.game.hoverTips`; the placement classes' looks by name (`core.game.plotLooks`: tab, icon, help, lift, dust, the extent's pick) and the street preview by the kind's `OnWater`; left the selectable-kind registry (backlog row) |
| api-35 | G | entities and world rendering | XL | api-23, api-21, api-12 | done: the character families as render classes with their flags (`CharacterClass`, the base game's `CoreGame…Class`), the clip event kinds (`core.game.clipEventKinds`), a building's clips by name (`BuildingClip`, `IBuildingPlaces.PlayClip`), the render classes the shipped mods use marked (`MapRenderer`, the effect and model classes), looks as documents keyed by kind with a default (`visuals/streets.xml`, `visuals/borders.xml`, the defaults of `visuals/buildings.xml` and `shaders/terrain/types.xml`), the minimap's parts by registration (`core.game.minimapContributors`) and symbols by name, the exploration source (`IExplorationSource`), a soldier kind's flag, the map's environment as a service (`IMapEnvironment`, the editor through it), the map layers' order as constraints by name (`RegistryAnchors.Constraints`, `MapLayers.Fog` … `.BuildOverlay`), the shader globals as declarations with owners and a type check (`engine.shaderGlobals`, `ShaderGlobalServer`); left as backlog rows: buff looks, a mod's border post kind, the editor's street kinds, the scene effects' names, the upgraded street's type (`docs/known-bugs.md`) |
| api-36 | G | HUD content kinds and match screen rules | L | api-11, api-16, api-25 | partly: message kinds (`core.game.messageKinds`), the map scripts' interface handlers (`core.game.scriptUiHandlers`), the camera modes by name (`core.game.cameraModes`); the match outcome a service (api-25) and the options sections (api-10); the statistics over api-16's series (`IStatisticsView.ModSeries`, `StatisticsSeriesFilter`); left the overlay kinds and the graphics presets (backlog rows) |
| api-37 | G | audio | M | api-12 | done: the audio system marked; `audio.audible`, `audio.emitterTarget`, `audio.ducking`, `audio.pickTrack`, `audio.battleMusic` as presentation rules (M2) with core.game's `CoreGame…` bases; `SoundStarted` through the registry `SoundEvents.Started`; the interface sounds by role (`audio/ui.xml`); `AudioService` in the set's services (`ModHost.ProvideServices`) and the match's |
| api-38 | G | profile, host and menu | L | api-11 | done: the profile a service with sections, the set's consumers as a registry, panel controllers by name, the lobby's presets and classes as registries (M11, M13); left: the object details as data (M11 [TODO]) |
| api-39 | H | map content kinds and section capabilities | XL | api-11 | done, b1e11432 |
| api-40 | H | editor registries, parts and statics | L | api-11 | partly, b1e11432; the formats, importers, brush forms, mirror shortcuts and rows, environment tabs, parameter kinds, `[EditorMode]`/`[EditorDialog]` for mods (0.4.0); left in `docs/known-bugs.md` "The map editor's closed lists and statics" |
| api-41 | I | conversion and raw-file importers; asset kinds | L | api-11 | done; left (backlog rows): the game running a mod set's conversion kinds and mounting their output, `.npc`, Lua and the terrain's picture arrays through the importers, a cache on disk |
| api-42 | I | session and network | L | api-10 | partly: the session messages with sender policies (`SessionMessages`), the slot's values on the wire, the slot's tribe as the nation's id, the slot count from the set-up with the room dialog's eight rows, the link and transport registries, `session.playerLeft` as the leaver command's handler stack, one wire form, the sender from the link; the slot values into `MatchSlot` and the host's check by the declarations; a LAN room whole on a mod's link (its announcement, join and fetch) and the ways back bound to the match (`IRejoinLink.Match`, `IHostLink.Match`); open: the lobby's ladder on a mod's link (a new contract, a scope question in docs/known-bugs.md) |
| api-43 | I | SDK packaging, generated reference, guide by mechanism | M | api-1, api-6 | built: one `Mod.props` for every mod, `sdk/surface.md` generated, the guide by mechanism with examples the tests keep |

**What 0.4.0 leaves open, and what each costs later** (the release's accounting of every partial row and of the leftovers
under the done ones; the backlog rows in `docs/known-bugs.md` hold the detail). "Additive" means a later release adds
members, entries or behaviour and changes no marked line; the deferrals the maintainer approved for 0.4.0 are marked
(approved).

| Item | Rows | In 0.4.0 | Later |
|---|---|---|---|
| Player slots beyond eight | api-15, "Player slots beyond eight" | eight everywhere; the grids and the save take any slot | additive (approved) |
| Event pooling | api-28 (the settlers' events per change), M5 | today's lifetimes, written down (A11) | a pool keeps the written lifetime (approved) |
| More constants as data | api-19, api-32 | the read ones are data with the exe's defaults | additive (approved) |
| Street strategies and route costs by kind | api-32, api-17 ("Street kinds") | the original's six strategies and two kinds' costs; a mod's kind is laid where `ai.streetKind` names it | the pieces `aiStreetStrategy`, `ai.streetCost` of mod-surface.md §4.4: additive (approved, A12) |
| A mod's conversion kinds run by the game, a cache on disk, `.npc`, Lua and the terrain's arrays through the importers | api-41 | the registry and the record; the game runs the engine's kinds, the SDK guide says so | behaviour, no marked line (approved) |
| The editor's statics and closed lists | api-40, M6 (its set-up operations) | reviewed, listed in the backlog row | a static moved onto `EditorContext`/`EditorSettings` that is marked (`ObjectsTab.SeenMargin`, `EditorSettings.RecentCount`, `ObjectPictures.Size`, `TextureMaking.MaxSide`, `BrushEditor.SaveDelay`, `MapResize.StartSearch`) goes through `[Obsolete]` for a release (approved) |
| A mod's kind in the base game's look | api-18, api-30, api-31, api-16 (a chest content) | drawn as the base game's (the ship model, the two soldier rows, no hit effect, no movie for a mod's soldier state, no animal animation) | looks by the kind's name (M12): additive (approved) |
| The original's `textblock`, `shapedobject`, `inventorybutton` | api-26 | built as a plain node | parity work (approved) |
| The theme as a document; the panels' readers by element | api-26 | fonts and button styles are registries; `BuildMenuLayout`, `SelectionLayout`, `OptionsLayout` pick their elements in code | additive |
| The selectable kinds | api-34 | `GameSelection` (marked, in `SelectionTarget`) holds the base game's six | additive when a mod's kind takes a value from a registry beside the base values (as the statistics series from 8); replacing the enum by names would be a break |
| The info overlay's kinds; the graphics presets | api-36 | `InfoOverlayPanel.OverlayKind`, `GraphicsPresets` (both unmarked) | additive |
| The working mode read beside the behaviour's traits | api-28, api-32 | the computer players, the farming buff, the product amount and `BuildingDef` read the mode: a mod's behaviour with a gatherer's traits is no gatherer there | behaviour, no marked line |
| Closed ports without a reason | api-3, api-28, M6 | 119 on the suppression list (`Settlers` 49, `Transport` 29, `MapScript` 18, `Chests` 9, `Map` 8, `Entities` 5, `Logic` 1); `MapOperations` internal | each opened or closed: additive |
| `village.territoryRange` (E8) | api-29, api-31 | `RefreshTerritory` with the type's range | a rule: additive |
| The lobby's gate by a condition's sides | api-30 (mod-surface.md A11) | the start button's "more than one side" | additive (the client) |
| The continents by the routing's `Usable` | api-31 | `NetContinent` keeps `Street.IsUsable`: a mod that refuses a link changes the searches, not which flags count as connected | behaviour, no marked line |
| A mod's placement class as a mine; a large class's levelling | api-17 ("Placement classes") | `ProductionWork.IsMine` by `MineRules.MineSize`, `village.levelPlot` by `GameQuery.IsLarge` | a class field or role: additive |
| Declared grid layers in the editor and on screen | api-15 | Copy and Mirror leave a layer, no tool draws one, the Original format drops it; a mod draws its layer from the mirror | additive |
| A component's parameters across an upgrade | M7 ("Components: an upgrade keeps…") | the state and its use kept as they were | behaviour: a new type's parameters taken |
| The match view's own wiring | M11 | the failure screen, the stats readout and `Finished` wired by `MatchView` after the parts | base parts: additive |
| The lobby's object details | api-38 | the exe's switch over the option's three values | additive |
| The lobby's rooms on a mod's link | api-42 | a LAN room whole on a mod's link; the lobby's ladder on UDP's socket | a contract for the ladder: additive, a scope question |
| Tests not written | api-17, api-28 | no carrier walks a mod's street kind; the carriers' retry and swap periods run at their defaults only | tests |

The rows the other lanes of 0.4.0 close are theirs: the statistics screen's series (api-16, api-36), the upgrade target's
readers and a refusal's text (api-29), the room's eight rows and a room on a mod's link (api-42), the environment's
services and the looks' order (api-35).

Open as a decision, not a deferral: the base game's rules in a modded match's checksum (U4, `docs/known-bugs.md`): decided
after 0.4.0, a modded command log of 0.4.0 replays with its world part differing once more.

What each open gap changes (the review's findings, in short; the files are those the gap owns):

- **api-15** `MapSystem*.cs`, `MapGrid.cs`, `Sadk.Engine/Simulation/MapView.cs`, `WorldEvents.cs`,
  `ReadModel/PublishedGrid.cs`, `Sadk.Client/MapChangeRelay.cs`: one layer registry shared with `[PublishedGrid]`
  [implemented: `GridLayerStore.Published`, the map's grids by name with the declared layers; `World.GridLayers`];
  `IMapView.Layer<T>(name)` as spans [implemented: on the live map and the mirror]; object layers keyed by entity kind
  [implemented: `MapLayer.ObjectsOf`, `IMapView.ObjectAt(MapPos, EntityKind)`; core.game's readers by kind];
  player slices sized by the set-up [implemented: a declared layer's plane per player in use; the base game's exploration and
  construction flags a plane per slot that holds one, `MapSystem.ExplorationSlots`, the save's `Map Exploration` v2]. Proof: base layers byte-identical in save and checksum; with no mod layer nothing is written [the regression
  capture equal, `GridLayerTests`].
- **api-17** `Map/GameQuery.cs`, `Net/Street*.cs`, `Transport/TransportSystem.Needs.cs`, `BuildMode/*.cs`,
  `Streets/StreetLayer.cs`: placement classes (footprint, ground bits, slope, entrance, clearance) with one evaluator;
  street kinds (carriers, water, route, upgrade, speed, step cost) as M1's pattern; plot classes and street looks as
  presentation data under the same names.
- **api-18** `Military/*.cs`, `Navy/Ship*.cs`, `Content/ConfigDefs.cs`: soldier kinds by count, per-fight arrays sized by it,
  allocation-free; ship types with `Ship.Type` (decision 5).
- **api-19** `AI/**`, `Military/*.cs`, the gatherers' and homes' settlers, `Entities/ResourceSearches.cs`,
  `Village/Kernels/BuildingTimings.cs`, `Content/ConfigDefs.cs`: the constants as definition sections with the exe's
  defaults and addresses.
- **api-27** `Sadk.Simulation/**`: M6 across core.game by P14 role; M5's missing moments.
- **api-28** `Work/*.cs`, `Settlers/*.cs`, `Entities/ResourceSystem*.cs`: the built-in job steps registered as job step
  kinds [implemented, 0.4.0: `work.step.find` … `work.step.take`, `LibrarySteps`, resolved per world in `JobStepKindSet`]; a
  `work.targetQuery` registry [implemented, 0.4.0: `ITargetQueryKind`, `work.query.shore`]; work behaviours on the layer base,
  the core ones unsealed [implemented, 0.4.0: `WorkBehaviourLayer`, the twelve base classes open with their template steps
  protected], their traits declared once; the gatherers' rules keeping the single draw [implemented, 0.4.0: `work.area` (`IWorkAreaRule`, `WorkSearch`) asked before the search, `work.restTime`, through `WorkAreas`]; `settlers.home` [implemented, 0.4.0: a rule (`ISettlerHomeRule`, `HomeSearchSite`, `SettlerSystem.FindHome`)]; the settler classes
  unsealed [implemented, 0.4.0: `Worker`, `Carrier`, `Constructor`, `Specialist`, `Npc`, `Soldier` with a `protected X(SettlerInit)` constructor; `SaveOwn`, `LoadOwn`, `WriteOwnChecksum` on `Settler`]; the services by slot (M2).
- **api-29** `Village/**`, `Transport/TransportSystem.Needs.cs`, `Sacrifices/*.cs`: `transport.goodsOrders` beside
  `village.orders` [implemented, 0.4.0: `IGoodsOrders` (`SelectNeed`, `HasFreePackage`, `FindFreePackage`, `FindSupplier`,
  `PreferPackage`), `GoodsOrderService`, `NeedGood` and `NeedBucket` as views]; production per definition (`village.training` for barracks) [implemented: `ProductionSection.Cycle`,
  `VillageSystem.CycleOf`, `TrainingCycle`]; sacrifice checks as rules [implemented: `sacrifice.order`, `sacrifice.start`,
  `sacrifice.abort`, `sacrifice.research`; a layer's own code above 100 with its text key (`RefusalText`), which the
  commands refuse with (`CommandResult.Text`) and the interface shows (`ISacrificesView.RefusalText`)]; `village.upgradeTargets` [implemented as `village.upgradeTarget`: the command
  names no target, so a building has one, the rule's answer, which the computer players and the interface ask too (the
  menu's upgrade by the read model's `UpgradeTargetOf`; the building layer draws the start's target)]; `PlaceOptions` [implemented: `VillageSystem.PlaceBuilding(owner,
  type, cell, in PlaceOptions)`, the village's placing state gone].
- **api-30** `Military/**`, `Navy/**`, `Victory/**`: pieces `military.fight`, `military.attack`, `military.catapult`,
  `military.soldierJobs` (with mod states), the rule `military.regeneration`, the military constants as data, `Ship` and
  `Fight` state by P14 roles, `navy.seaStreet`, `navy.shipCapacity`; the victory system on the marked surface [implemented,
  0.4.0: `VictorySystem` whole with its state `VictoryConditions` and `VictoryEntry`, the operation `CheckPlayerEliminated`].
- **api-31** `Net/**`, `Map/Kernels/*.cs`, `Map/MapSystem.Territory.cs`, `Entities/GroundResources.cs`,
  `Entities/ResourceSystem.Animals.cs`, `Settlers/Kernels/Paths.cs`: `net.routing` through a struct provider [implemented,
  0.4.0: `IRoutingRule`, the flag graph search generic over its link answers `ILinkCosts`, `NetLinkCosts`]; one
  `terrain.walk` table per world build [implemented, 0.4.0: `ITerrainWalkRule`, `TerrainWalk` read by the steps, the
  streets' lengths and the free walkers' step cost]; an animal behaviour piece with mod states [implemented, 0.4.0: `animal.wild`, `WildAnimal`,
  `AnimalDef.Behaviour`]; `map.siteTest` [implemented, 0.4.0: `ISiteTestRule.Waives` over the sub-tests `SiteTests`]; E7 and E8 in its files [implemented, 0.4.0:
  `map.cellOwner` resolved once per recomputation, `map.resourceConsume`]; package, flag and
  street state as components [implemented: components on every entity since api-13; the flag's and the street's state
  by P14 role, `StreetNetSystem.UpdateLength`; `Package` left, docs/known-bugs.md]; the files' ported steps open or
  closed with reasons [implemented].
- **api-32** `AI/**`, `CoreGameMod.cs`: a schedule of named sub-tasks with the profile's periods (port pieces, M3)
  [implemented, 0.4.0: the steps of the cells, the expansion, the military, the construction and the economy, each a task of
  `ai.task` under its name (`ai.military.attack`, `ai.economy.lockSmith`, …) run by its base task in the original's order];
  `ai.siteRules`, `ai.streetRule` [implemented, 0.4.0, as `ai.siteScore` (`IAiSiteScoreRule`: the site's score over the
  original's, S 00534830, for the place search and the demolition) and `ai.streetKind` (`IAiStreetKindRule`: the kind of
  every street a computer player lays, S 005a3050), each asked only while layered]; building roles and good roles by name
  [implemented, 0.4.0: `ai.buildingRole` (`IAiBuildingRoleRule`, `AiRoleNames`: the original's tests of the tribe finders
  S 0059f580 .. S 0059fb80 and of the mine size) and `AiGoodRolesDef.Has`/`Names`; the producer rule's normal map asks the role `mine` too
  (`AiProducerQuery.Roles`, `OriginalAiProducer.IsNormal(BuildingDef, IAiBuildingRoleRule)`)]; order owners and expansion producers by name [expansion producers implemented (6b8e9edb);
  order owners implemented, 0.4.0: the piece registry `aiOrderOwner` (`IAiOrderOwner`, `AiOrderOwner`: `Id`, `RequestOf`,
  `Placed`, `Finished`), the original's nine as `CoreGame…Orders` under `AiOrderOwnerNames` polled by every player in the
  original's order, a mod's owner (an id above 9) polled after them by the players whose profile lists it
  (`AiProfileDef.OrderOwners`), one registration path for a new and a loaded player
  (`ConstructionSystem.RegisterOrderOwners`), the active owner saved by its id as before]; `ai.profile` [implemented, 0.4.0:
  `IAiProfileRule` (slot, level, tribe, map type and the level's profile → a profile's key), asked for each computer slot of a
  new match and for a former human's slot a load makes a computer (`ComputerPlayerSystem.ProfileFor`) while a mod layers it;
  the base game's answer is the level's profile, S 005abb60; `ActivateComputer`'s last parameter is the profile's id, as the
  original's `level` was; [TODO] the base game's own choice per slot, with the room's column (`docs/known-bugs.md`
  "Computer players: what api-32 left")]; the pure rules of mod-surface.md A8 [implemented, 0.4.0: `ai.constructionScore`
  (`IAiConstructionScoreRule`, S 00593190), `ai.militaryRanking` (`IAiMilitaryRankingRule`, S 005a8310), `ai.siteRank`
  (`IAiSiteRankRule` over the facts of S 005a8040, `CoreGameAiSiteRank`'s limits as properties), `ai.soldierKind`
  (`IAiSoldierKindRule`, S 0059f370, the draw passed in), each asked only while a mod layers it; the base runs the base
  class's `Original`]; the pieces A5 to A7 [implemented, 0.4.0: `ai.buildOrder` (`IAiBuildOrder`: `Advances`, `StageNeeds`,
  `GrowthQuota`, `GrowthPeriod`, S 0058d370), `ai.attackTargeting` (`IAiAttackTargeting`: `IsTargetPlayer`, `AreaValue`,
  `Radius`, `CandidateKey`, S 005a8750, S 005a0dd0) and `ai.sacrificePolicy` (`IAiSacrificePolicy`: `CanUse`, `ConditionMet`,
  `TargetCandidates`, S 0059ce50, S 0059cb10, S 0059d120; the draw stays), each a piece registry with the original's class
  under its name, asked while a mod registers its own; `ISacrificeEffect.GivenGood`].
- **api-33** `Player.cs`, `PlayerTable*.cs`, `MapScript/GameCinematic.cs`, `Debug/*.cs`, `Editing/*.cs`, `Statistics/*.cs`:
  `players.hostility` with the relations table [implemented, 0.4.0: `IHostilityRule` (`IsEnemy`, `SharesSight`) asked by
  `Player.IsEnemyOf` and `SharesSightWith` only while a mod layers it or a relation is set; `PlayerRelation` per pair in the
  players' record tails; `PlayerRelationChanged`, `PlayerTeamChanged`; the players' rows carry `Enemies` for the interface],
  `players.startLevel`, `match.playerStart` [implemented, 0.4.0: `IStartLevelRule` asked by `Player.GetsStartBonus` and
  `MinesNeedFood` while layered (the village's mines read it: `MineOwner`, and api-29's `production.mustEat` takes it),
  `IPlayerStartRule.Plan` over the original's `StartPlan`, `PlayerStarted`], `players.lowStock` [implemented, 0.4.0:
  `ILowStockRule` (`Goods`, `Soldiers`), asked once per player and tribe, `PlayerTable.LowStockOf`];
  `PlayerTable.TransferAssets` [implemented, 0.4.0: with `PlayerAssetsTransferred` and `StreetNetSystem.SpawnCarrier`];
  a cinematic capability [implemented, 0.4.0: `ICinematicPause` (`[Capability]`), which `GameCinematic.Begin`/`End` call
  in tick order; core.game's computer players, chests and sacrifices implement it]; cheats as a named contract
  [implemented, 0.4.0: the piece registry `debug.cheat` (`ICheat`: `Validate`, `Apply`), core.game's explore and jackpot,
  `CheatCommand` by name, `Cheats.Allowed` marked]; an editor set-up capability [implemented, 0.4.0: `IEditorSetUp`
  (`PlaceForEditing`, `TakeOffMarks`), which `EditorWorlds.Build` and `ExportMap` call in tick order; core.game's
  village, navy and chests implement it]. The area's suppression lines are gone: every port of `Player.cs`,
  `PlayerTable*.cs`, `PlayerCommands.cs`, `Debug/*.cs`, `Editing/*.cs` and `Statistics/*.cs` is open or closed with its reason [implemented,
  0.4.0]; what is left is known-bugs.md's api-33 row.
- **api-34** `Selection/*.cs`, `BuildMode/*.cs`: a selectable-kind registry (exists, owner, box, ring, bounds, ray test,
  hover tip, cell); slots `selection.box` and `selection.actions`; hover tips ordered in a registry; plot classes from
  api-17. Built: the two slots as presentation rules (`ISelectionBoxRule`, `ISelectionActionsRule`, core.game's
  `CoreGameSelectionBox` and `CoreGameSelectionActions`, handed to the menu selection as `SelectionDecisions`), the
  hover tips' sources (`HoverTips.Registry`), the placement classes' looks (`PlotLooks.Registry`, read through a
  `PlotLookSet` of the world's classes) and the street preview's water by the kind. The markers are drawn by the
  selection ring's shader and the plots as meshes on the terrain (decided 2026-12-19), not as pooled decals. [TODO] the
  selectable-kind registry.
- **api-35** `Characters/*.cs`, `Buildings/*.cs`, `Clips/*.cs`, `Particles/*.cs`, `Objects/*.cs`, `Streets/*.cs`,
  `Borders/*.cs`, `Minimap/*.cs`, `FogOfWar/*.cs`, `Environment/*.cs`, `Terrain/*.cs`, `Sadk.Presentation/Rendering/*`:
  render classes and clip-event kinds as registries [implemented, 0.4.0: `CharacterFamilies` of `CharacterClass` with the
  base game's `CoreGameSettlerClass`, `CoreGameOxClass`, `CoreGameAnimalClass`, `CoreGameShipClass`, whose flags replace
  the branches on a family's name in the layer, the picks and the evasion; `ClipEventKinds` with `CoreGameSoundEvent` and
  `CoreGameParticleEvent`], building clips by name [implemented, 0.4.0: `BuildingDescriptor.Clips`, `BuildingClip.Door`,
  `IBuildingPlaces.PlayClip`], looks as documents (M12) [implemented, 0.4.0: `StreetLooks`, `BorderLooks`, the
  defaults of `BuildingLooks` and `TerrainTypes`; a soldier kind's flag from `<MilitaryFlags>`, `<Default kind>` for a
  kind without one], minimap contributors and an exploration source [implemented, 0.4.0: `MinimapContributors` with the
  base game's seven parts in the original's order, `MinimapContext`, symbols by name in `mapSymbols.xml`;
  `IExplorationSource` with `ViewerExploration`, read by the fog, the minimap, the hover tip and the effects, a followed
  player's changes relayed as the viewer's; `IFogOfWar.Suspend`], the environment's services [implemented, 0.4.0:
  `IMapEnvironment` with the editor's members, `EnvValues`; the editor through the service], layers declaring their globals
  and order [implemented, 0.4.0: `engine.shaderGlobals` with `ShaderGlobalServer`, each layer's `Globals` registered by
  `RendererMod.RegisterGlobals`; the map layers' constraints by name, `RendererMod.RegisterLayers`]. It draws from api-23's
  feeds and api-21's streams.
- **api-36** `InfoMaps/*.cs`, `Messages/*.cs`, `Hud/Statistics*.cs`, `Cinematics/*.cs`, `ScriptUiPresenter.cs`,
  `MatchOutcome.cs`, `Camera/*.cs`, `Options/*.cs`: overlay kinds, message kinds, the statistics over api-16's series,
  the script interface's handlers, the match outcome as a service, camera modes, options sections and presets as
  registries or documents. Built: the message kinds (`MessageKinds.Registry`: icon, sound, minimap symbol, filter entry
  per type), the script interface's handlers (`ScriptUiHandlers.Registry`, by the request's function) and the camera's
  modes (`CameraModes.Registry`: the original's four by name over their ported steps, a mod's own entered by name); the
  match outcome is a service (api-25), the options sections a registry (api-10), and the statistics screen lists a match's series after the original's eight (`IStatisticsView.ModSeries`, `StatisticsSeriesFilter`, the title the text `!<name>`). [TODO] the overlay kinds, the graphics presets (the settings model).
- **api-37** `Sadk.Presentation/Audio/*.cs`: the system marked whole; presentation slots for audibility, the emitter, the
  track and the battle music; a `SoundStarted` event; the interface sounds' names as data. Proof: a `--trace-audio` run
  before and after.
- **api-38** `Sadk.Presentation/Campaign/*.cs`, `Sadk.Game/*.cs`, `Sadk.MainMenu/*.cs`, `Sadk.Presentation/Lobby/*.cs`: the
  profile as a host service with sections for mods; an ordered registry of the mod set's consumers; the main menu's panel
  controllers as named pieces; the lobby's rules and camera presets as data.
- **api-41** `Sadk.Convert/**`, `Sadk.Engine/Assets/*.cs`, `Sadk.Presentation/AssetLoading/*.cs`,
  `Sadk.Formats/Settings/*.cs`: a conversion registry; each job's import registered by extension and cached by content
  hash; asset kinds owned with their extensions; one decoder table.
- **api-42** `Sadk.Session/Net/*.cs`, `ICommandTransport.cs`, `Sadk.Client/Lobby/*.cs`: a session-event registry with sender
  policies [implemented: a mod's session messages, `SessionMessages.Registry` with `EventSender`, multiplayer.md §5; the
  session's own events keep their closed table, a format]; the slot's values (M10's slot scope) [implemented: the wire
  `SessionSlot.Values`, multiplayer.md §2; into `MatchSlot` by `BuildRoomSetup`; the host's check by the declarations,
  `SlotColumn.Accepts`, which takes no setting for computers only from a player and checks a registry kind's key; the rows' slot
  column; a joined player's own value through two peers, `OwnSlotValueTests`]; the slot's tribe as the
  nation's id [implemented: `SessionSlot.Tribe`, `RoomTribes.Entries`] and the slot count from the set-up [implemented in the
  session, `SessionDescription.MaxSlots`; the room dialog's eight rows, `RoomRows`]; transport and link registries
  [implemented: `NetLinks.Registry`, `CommandTransports.Registry`, multiplayer.md §2 "Links"; a LAN room's announcement and fetch on the room's link; the lobby's ladder stays UDP's, its contract a scope question];
  `session.playerLeft` [implemented as the rule slot `core.game.playerleft`, the leaver command's handler stack; the host's
  session makes the command by its type, multiplayer.md §5 "A player who leaves"]; one wire form [implemented: protocol
  6, multiplayer.md §2 "One wire form"]; the sender from the link [implemented with R1: multiplayer.md §5 "Who may send
  what", the session message's slot too].

---

## 7. Proof

The base game's behaviour, checksums and saves do not change. Each gap names its proof; the kinds:

| Change | Proof |
|---|---|
| a merged mechanism (resolver, dispatcher, layer base, registry) | golden tests of the old and new paths over the same inputs (identity records and fingerprints, handler order, registry dumps: `RegistryDumpTests` over `tests/Sadk.Tests/Mods/registries.txt`, `SettingsDumpTests`); the regression capture |
| a moved decision (a slot, a port piece) | the base implementation is the moved code; a forwarding layer changes nothing; the capture (checksums, state hashes, save sections) |
| a kind made data | the registry checksum of the converted installation unchanged; entry ids equal to the enum numbers; per-kind property tests old against new |
| attached state | with nothing attached, byte-identical saves and checksums on the three sessions of mods.md §14.2; a save round trip per migrated mod |
| a change stream | the differential test: the main thread's copy against the simulation's values for every entity after every tick of a replay; with the marks checked (`World.CheckRenderInputMarks`) |
| a presentation registry or service | dumps of registrations and of node trees equal; screenshot comparisons on the rig for looks |
| generated code | the generator's output compiled in the test assembly and compared with the hand-written code it replaces before that code is deleted |
| hot paths | allocation tests (`GC.GetAllocatedBytesForCurrentThread`) and the `--stats` line on the late Ship Ahoi save |
| the surface | the closure test, the baseline and `breaking.md`, the shipped mods' reference test |
