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
grows.

**U5. Open by default, closed by reason.** Everything is public. A ported function is reachable unless it carries
`[decision: closed — <reason>]` (an invariant, a format, a measured hot path). An analyzer enforces it (M14).

**U6. Marked where stable, generated where regular.** The stable surface carries `[ModApi]` at class level and is kept by a
signature baseline. Regular surfaces are written by source generators shipped in the SDK (the read model's snapshots and
publishers, the rules' layer classes; port pieces, change streams and the surface reference to come). Hand-written code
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
| M4 | **Systems and capabilities** | run per tick; offer or find a capability | built (api-8 in part) |
| M5 | **Events** (one dispatcher) | react to a moment, in the tick and on the main thread | built (api-4); the missing moments built, made while wanted (api-27) |
| M6 | **Operations** | act: every transition the base game makes, with its event | opened area by area; the sweep [TODO] (api-27 to api-33) |
| M7 | **Attached state** (components, mod states, grid layers) | keep state on anything that exists | built: components and mod states (api-13, api-14), declared grid layers (api-15) |
| M8 | **Records, questions and the grid mirror** (the read model) | read the game from the main thread; stream its own state | built by pattern 3; the doors for mods [TODO] (§5) |
| M9 | **Commands** | add a player action, or wrap one | built; one wire form [implemented, api-42]; ownership as a declaration [TODO] |
| M10 | **Settings** (one declaration, one descriptor) | make a value a startup, match, slot or user choice | built (api-10 in part: a mod's own section, the engine screen's rows) |
| M11 | **Presentation registries and services** (scoped, owned) | add, replace or wrap a presentation part | built (api-11, api-12) |
| M12 | **Layouts, widgets, intents and looks** | change or add UI elements and how kinds of things look | layouts, intents, widget kinds and theme data built (api-26); looks [TODO] |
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
  constructors wraps when something is below and replaces otherwise (decision 2).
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

**[TODO].**
- Two rules' queries carry concrete simulation classes: `BuilderFinishedQuery(Building, Constructor, VillageSystem)`
  (`Sadk.Simulation/Settlers/BuilderFinishedRule.cs`; the rule also acts: it unlinks or sends the builder) and
  `AiAttackQuery(int, Building, AiProfileDef, float)` (`Sadk.Simulation/AI/Military/AiMilitaryRules.cs`). §5.3.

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

**Rules.** A system's own decisions are slots (M2) or port pieces (M3), not virtual members of the system. A mod's own
match state on its system is `[Saved]`.

**[TODO].**
- `OnWorldDropped`: waits for the match's driver (api-20, §5.2): no caller until the session drops a world in one place;
  today each maker of a `SimHost` lets its world go (the match mode, the editor's worlds, replays, the headless commands),
  and the match's end is `IMatchDriver`'s, with `SimHost.cs` and `MatchSession.cs` among api-20's files.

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
- Components on screen (§5.6): the row kinds, a place for a player's and the world's components, a component's view on
  the main thread.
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
`ISimHost.Submit` is a request: with the simulation thread on it posts the command, which that thread submits between two
ticks (`Sadk.Session/SimHost.cs`, `Submit`).

**[TODO].**
- **Ownership as a declaration**: an `[Owned]` id field on the record, checked by the engine before `Validate`. Today each
  command checks by hand (`VillageCommands.Owned`, `Sadk.Simulation/Village/VillageCommands.cs`); R1 added the checks the
  base commands lacked.
- **One wire form** (decision 7) [implemented, api-42]: every command travels in the remake's form, a base command under
  its original id as its wire id (multiplayer.md §2 "One wire form"); the original's per-command layout (`OriginalLayout`,
  `CommandRegistry.WriteOriginal`) is gone, the lockstep tests carry a mod's command between peers.
- A marked way for a match part to send a command (§5.2).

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
A3) [implemented, 0.4.0].

**[TODO]** (`docs/known-bugs.md` "One settings model: what is left").
- A settings section a mod registers is neither stored nor placed; the engine's own options screen builds its mod rows by
  type.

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
`Registrar` (`ctx.Registrar`). `ctx.Own` remains only for a mod's own disposables and for what is no registry (a shader
global, an input action, a C# event subscription).

**[TODO].**
- The statics that still stand beside the registries, each with its reason (`docs/known-bugs.md` "Statics beside the open
  registries"): `RenderGlobals.Declare`, `InputActions.Declare`, `AudioBuses.ByType`, the built-in
  kinds under `EditObjectKinds`, `LogicBase`'s grid flags and `AssetKinds`, `CoreGameSettings.Current`,
  `UserProfile.Current` (the host's profile, which core.game's match code reads where it has no mod context).
- The lobby's object details (`LobbyObjectRules.CategoriesAtDetails`, the exe's switch over the option's three values,
  S 005006e0) stay code: a level of a mod's own would need the option too.
- The feeds as entries of the record consumers' registry (§5.5); the match view's own wiring after the parts.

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
- Looks as documents keyed by kind (api-35, api-36): message kinds, buffs, clip events, building clips by name, street
  looks, border kinds, map-object kinds, minimap symbols. A kind the simulation adds (M1) gets its look from an entry of
  the same name; an unknown kind falls back to a default look, never dropped.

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
  written exception (`tests/Sadk.Tests/Repository/ModApiClosureExceptions.txt`, 252 entries).
- **The baseline** (mod-surface.md P4): `src/Sdk/api/modapi.txt` with `breaking.md` (`ModApiBaselineTests`); a change of a
  marked signature fails until the baseline and the note are written.
- **The shipped mods stay on the surface** (`ModReferenceTests`): a Cecil pass over the built mods fails on an unmarked
  reference outside `ModReferences.allowed.txt` (254 entries, a list that only shrinks).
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
  match identity only when something beyond the base game is in play (U4); presentation mechanisms (M11, M12,
  presentation slots) never do.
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
  questions' answers and the session view of its tick. Of the game's views only `IPlayerContactsView`
  (`Sadk.Engine/Simulation/PlayerViews.cs`) and `ISessionView` carry `[Published]`, and the game switches none over:
  `ShownWorld.SwitchOver` has no caller outside the engine and the tests; `IBuildingView` is not published (breaking.md,
  "The buildings are not published to the read model's frames"). The snapshot generator `Sadk.ReadModel.Generator`
  (diagnostics SADKRM001 to SADKRM005, SADKRM101, SADKRM102) is built and shipped in the SDK, with almost nothing to
  generate.
- **Grid patches.** The grids marked `[PublishedGrid]` (three of the engine's in `ReadModel/PublishedGrid.cs`, ten of
  core.game's in `Sadk.Simulation/Map/MapSystem.Publish.cs`) and the mod set's declared grid layers (M7,
  `GridLayerStore.Published`) travel as `GridPatch`es with the tick records into the `GridMirror` the driver sets up
  (`SimHost.MirrorGrids`), read by name with `IMapView.Layer<T>`.
- **Change streams.** What the world's drawing needs beyond motion comes as change events: render inputs per settler,
  building and ship, announced by every system that implements `IRenderInputSource`
  (`Sadk.Engine/Simulation/Motion.cs`) after each tick, in tick order, comparing only marked entities; and
  `PackageHolderChanged`, `SiteStockChanged`, `ShipRouteServedChanged`, `DepositGrowthChanged`. Each stream has its
  differential test (`SettlerStreamTests`, `WorldStreamTests`, `RenderInputMarkTests`).
- **Questions.** Standing questions (`ISimHost.Watch`, `WatchedAnswer`, `StandingAnswers`), answered at every handover,
  serve the base game's interface: the player roster, the selection's ring and facts, the street cursor, the hover, the
  minimap's symbols, the info overlays, the goods bar, statistics and sacrifices. One-shot questions (`ISimHost.Ask`,
  `Questions`, `MatchContext.Ask`) serve a click's check or a panel's opening. Code that runs on the simulation thread for
  the interface is marked `[ReadsWorld]`: an info box's content (`BoxContent.Read`) and the selection's functions
  (`SelectionAction.Availability`, `Shown`, a box's `Actions` and `Keeps`, run by `MenuSelection.Reader`).
- **The fences.** `ClientBoundaryTests` keeps it: the presentation reads no concrete simulation class, the settlers' and
  the world's drawing read only records, the interface and the mods' interface code read no live world.

So phase D is about four doors for a mod: the host a match part talks to (api-20), the form in which a mod's state
reaches the main thread (api-21), questions (api-22), and the consumers of the records (api-23).

### 5.2 api-20: the match's host

**Today.**
- `MatchContext.Host` is the concrete `SimHost` (`Sadk.Client/MatchContext.cs:31`), not marked. `SimHost.World` is the
  live `World` (`Sadk.Session/SimHost.cs:317`; only `ISimHost.World` gives the facade, line 318), so any match part can
  reach the live world without the facade. `ClientBoundaryTests` keeps the repository's code from reading it; a mod built
  outside the repository is not checked, and the mods' test does not flag a call such as `c.Host.World.System<T>()`
  [inferred from the test's logic, not run against such a mod].
- `MatchContext` is a record marked per member; among the unmarked are `Host`, `Events` (its class `MatchEvents` is
  marked) and `Render`. `MatchContext`, `ISimHost` and `TickRecord` are signature-closure exceptions.
- **No marked way for a match part to send a command or to watch a question.** `MenuSelection.Send(IGameCommand)`
  (`Sadk.Client/Selection/MenuSelection.cs:836`) is the only marked send, for a selection's code; `MatchContext.Ask` exists,
  but `Watch` is on `ISimHost` only, and the marked `WatchedAnswer`, `StandingAnswers` and `Questions` take the unmarked
  `ISimHost`.
- **What the shipped mods do about it.** SadkMcp finds the `SimDriver` in Godot's tree and takes its host
  (`src/Mods/SadkMcp/GameScreen.cs:69`), sends commands with `ISimHost.Submit` (`PlayerTools.Settings.cs:144`) and reads
  `ISimHost.Clock`: its references to `SimDriver.Host`, `ISimHost` and its members stand on
  `ModReferences.allowed.txt`. FirstPerson's client reads `MatchContext.Render`. Fleet and the box mods send through
  `MenuSelection.Send`; Fleet and SadkMcp ask one-shot questions; no mod watches a standing question.
- **What the base game's parts need beyond `ISimHost`**: `RequestSave` and `World` for the save's file extension
  (`Sadk.Client/CurrentMatch.Save.cs:121-123`), `SaveDue` and `Options.TickInterval` (`Autosave.cs:109-112`), `FinishLog`
  (`MatchSession.cs`), `SetLocalTimeScale` (`Cinematics/CinematicScreen.cs:472`), `Owed` (`MatchPerformance.cs:52`, by a
  cast).
- **The host's wiring is on the stable surface.** `ShownWorld`'s `Seal`, `Show`, `ShowGrids`, `ShowTick`, `SwitchOver`
  and `SwitchBack`, and `FramePublication`, `PublisherSet`, `GridPatcher`, `GridMirror`, are marked
  (`src/Sdk/api/modapi.txt`): a mod could unseal the facade it is meant to be kept behind.
- Built already: `Submit` is a request under the thread (M9).

**Target.**
- `MatchContext.Host` is a narrow marked interface, `IMatchHost` (`Sadk.Session`): `Clock`, `Local`, `Net` (read only),
  `Commands`, `Submit`, `Ask`, `Watch`. `ISimHost` stays the driver's (`Advance`, `SetPaused`, `SetHeld` are no member a
  part may call). `MatchContext` gains `Submit` and `Watch` beside `Ask`, so a part never needs the host itself.
- What a base part needs beyond it is a service of the match, `IMatchDriver` (save now or when due, the save's extension,
  finish the log, the local time scale, the ticks owed), provided by `MatchSession` in `MatchContext.Services` and marked:
  a mod's autosave or cinematic uses it as the base game's do.
- `MatchContext` marked whole as a class once its members are reviewed (`Render`, `Ui`, `Match`, `Params` name concrete
  client types: each marked or replaced by a service).
- The host's wiring leaves the stable surface: `ShownWorld`'s wiring members move to a control object only the driver
  holds; `FramePublication`, `PublisherSet` and `GridPatcher` become unmarked (reachable, not stable); the mirror stays
  readable as `MatchContext.Grids` (an `IMapView`). A break, written in `breaking.md`.
- SadkMcp takes the match through a match part of its own (the context's `Submit`, `Clock`), and its references leave the
  allow-list.

**Steps, files, proof.**
1. `IMatchHost` and `IMatchDriver` (`Sadk.Session/SimHost.cs`, `Sadk.Client/MatchSession.cs`); `MatchContext.Host`
   retyped, `Submit`/`Watch` added (`Sadk.Client/MatchContext.cs`, `MatchMode.cs`, `MatchInstallers.cs`).
2. The base parts on the service (`CurrentMatch.Save.cs`, `Autosave.cs`, `QuickSave.cs`, `Cinematics/CinematicScreen.cs`,
   `MatchPerformance.cs`); the question helpers on `IMatchHost` (`Sadk.Session/QueryAnswers.cs`).
3. `ShownWorld`'s wiring behind its control object (`Sadk.Engine/Simulation/ReadModel/ShownWorld.cs`, `SimHost.Thread.cs`).
4. SadkMcp moved (`src/Mods/SadkMcp/*`).
5. Proof: `ClientBoundaryTests` extended (no presentation or mod code names `SimHost`, `ISimHost` or `SimDriver.Host`, and
   no expression of the concrete `World` type); a save through the service equal byte for byte to one made before;
   `ModApiBaselineTests` with the breaks; `ModReferenceTests` with SadkMcp's lines gone.

Size M. Depends on api-12 (done) and api-24 (done), which reshapes `MatchView`'s installers in the same files: after it.

### 5.3 api-21: what a mod's state streams with

The design asked that every marked view be published and that rules be evaluable on frames. Under pattern 3 neither
holds: nothing publishes views to the main thread, and no rule is evaluated there (the presentation reads only
`world.Rules.Layered` and `Fingerprint` for the match's summary in the log, `MatchMode.cs`, and a placement rule's count,
`BuildPlacement.cs`). What remains is the coverage the design wanted, restated, and the means for a mod to stream its own
state.

**Today.**
- 44 view and query interfaces are marked (`I…View`, `I…Queries` in `modapi.txt`). Each reaches the main thread in one of
  three ways, or none: a stream (the render inputs, the change events), a question answered on the simulation thread, or
  not at all (simulation-only). Nothing states which, per view.
- A mod's state reaches the main thread through its own events (`World.Emit` in the tick, `MatchContext.Events` on screen)
  or by a system that implements `IRenderInputSource` and announces its own change events. That is the base game's
  pattern, written by hand each time: a values record, the last announced values per entity, the event type, the marks,
  the main thread's copy, the differential test. core.game has three of them (`SettlerRenderInputs`,
  `BuildingRenderInputs`, `ShipRenderInputs`); no shipped mod has one.
- `ISettlerWorkView` answers by type tests on the settler's class (`Sadk.Simulation/Settlers/SettlerSystem.WorkViews.cs`:
  `is Worker`, `is Constructor`, `is Carrier`, a switch in `RenderInputsOf`): a mod's settler class derived from one of the
  three (open since 0.4.0) gets theirs; one derived from `NamedSettler` gets no work target, site or street in its render
  inputs.
- The two rules' queries with concrete classes (M2): `BuilderFinishedQuery` is no pure rule (it acts on the builder) and
  belongs to a piece; `AiAttackQuery` carries a `Building` where an id and the view would do.

**Target.**
- **A route per marked view**: every `[ModApi]` view interface is a stream, a question, or simulation-only, said by an
  attribute (`[Streamed]`, `[Asked]`, `[SimulationOnly]` or one with a kind argument), checked by a test like the closure
  test. A view a mod reads on the main thread is a stream or a question; nothing is "published" without a reader.
- **Change streams from the generator** (the read model's source generator, which the maintainer asked for, aimed at
  streams instead of frames). A mod declares the values it shows of an entity as a `readonly record struct` and the system
  that computes them:
  ```csharp
  [Stream("archery.wounds", Kind = "settler")]          // the values the main thread keeps per settler
  public readonly record struct WoundsShown(int Count, bool Bleeding);

  public sealed class WoundsSystem : SimSystem, IStreamSource<WoundsShown>
  {
      public WoundsShown ValuesOf(EntityId settler) => …;   // reads only
  }
  ```
  The generator writes the change event (`StreamChanged<WoundsShown>` or a named record), the announcer over the marks
  (the last announced values per id, presentation bookkeeping outside save and hash; a mark method the system calls where
  a source is written; the compare-all path for the world's build and a gap's commands), the main thread's store
  (`StreamStore<WoundsShown>`: values by id, fed from the records, with a `Changed` callback), and the differential test
  helper that compares the store with `ValuesOf` for every entity after every tick of a replay. core.game's three
  render-input streams become its first users, so the generated code is proven against the hand-written before that is
  deleted (§7).
- **Work views as members**: the work target, deposit, site, street and animation speed become virtual members of the
  settler classes (or a piece step of the settler class registry) every class answers, `NamedSettler` included; the type
  tests go.
- `BuilderFinishedQuery`'s rule becomes a piece step of the construction (its acting half) with a pure rule for the
  choice if one remains; `AiAttackQuery` carries the target's id and `IBuildingView`.

**Steps, files, proof.**
1. The route attribute and its test (`Sadk.Engine/Simulation/*Views.cs`, `tests/Sadk.Tests/Repository/`).
2. The stream generator in `Sadk.ReadModel.Generator`, its engine types (`IStreamSource<T>`, `StreamStore<T>`, the marks)
   in `Sadk.Engine/Simulation/ReadModel/`, a test mod streaming a component's view.
3. core.game's settler, building and ship render inputs on the generator
   (`Sadk.Simulation/Settlers/SettlerSystem.WorkViews.cs`, the village's and navy's render inputs,
   `Sadk.Client/Characters/SettlerFeed.cs`, `ShipFeed.cs`, `Buildings/SimulationBuildings.cs`); `SettlerStreamTests`,
   `WorldStreamTests` and `RenderInputMarkTests` unchanged and green, the generated against the hand-written before the
   hand-written goes.
4. The work views as members (`Settlers/Settler.cs`, `SettlerClasses.cs`, `NamedSettlers.cs`).
5. The two queries (`Settlers/BuilderFinishedRule.cs`, `AI/Military/AiMilitaryRules.cs`); regression capture equal.

Size L (the generator M, the migration of the three streams M, the rest S). Depends on api-13 (done). Independent of
api-20 and api-23, but api-23's feed registry is where a generated stream's store is installed: the store can stand on
`MatchContext.Events` first.

### 5.4 api-22: questions for availability, placement, the planner and the box choice

**Built** [implemented, 395c3631, 2c766e60]. The selection's availability and shown state, the box's actions and kept
choice, the box choice (the presentation rule `selection.box`, api-34), placement (`PlacementRulesRefuse`), the street planner (`StreetPlan`,
`StreetCursor`), the attack slider (`AttackerCounts`), the hover (`HoverQuestion`), the box contents (`BoxContentQuery`)
and navalcombatfix's invasion button (`InvasionBlockReason`) are questions or `[ReadsWorld]` functions on the simulation
thread. The design wanted availability as a query record; the build kept it a delegate, marked `[ReadsWorld]` and run by
`MenuSelection.Reader` on the simulation thread, so a mod's action works as the base game's: no record type per action.

**Left.** The standing question's door for a match part outside the selection: `MatchContext.Watch` (§5.2). Nothing
else.

### 5.5 api-23: the record consumers as a registry

**Today.**
- The feeds read only the records [implemented, 18831233]: `ClientBoundaryTests.TheWorldsDrawingReadsOnlyTheRecords`.
- `WorldFeeds` (`Sadk.Client/WorldFeeds.cs`, unmarked) is a fixed list of private feeds (streets, animals, growth, map
  changes, buoy fires, doors, settlers, ships, goods, effects; `Objects`, `Buildings`, `Ships` exposed), made and ordered by
  itself, wired with about fifteen closures (`Install`), each profiled under its name in `Apply`. It sets the one source of
  the building layer (`BuildingLayer.Source = Buildings`, an `IBuildingSource`) and of the street layer
  (`StreetLayer.Source`). The instance is a private field of `MatchView` (`MatchMode.cs:219`), handed only to the base
  game's build mode.
- A mod gets the records' events through `MatchContext.Events`, after all base consumers (`MatchMode.cs:539`). It cannot
  put a consumer of its own before or between the base game's, replace or wrap a feed, or give the building layer a
  second source. It cannot read what a base feed keeps (a building's render inputs in `SimulationBuildings`): a mod that
  draws on buildings keeps its own copy from the same events (Archery's flag reads only what `BuildingFlags` hands its
  provider).
- `MatchView.Apply` hand-wires the base consumers of the record (messages, quests, the HUD's note, the script interface,
  the feeds, the outcome, the debug commands); api-24 (done) registers them.

**Target.**
- **One registry of record consumers** in the match scope, of which the feeds are entries: `RecordConsumers.Registry`
  (`Registry<IRecordConsumer>`, ordered, `after:`/`before:`), each entry `Apply(TickRecord)`, profiled under its name.
  core.game's feeds are entries under `core.game.feeds.<name>`, in today's order; a mod inserts, replaces or wraps one.
  This is api-24's registry, not a second one: api-23 adds the feeds as its entries.
- **A feed's state as a service**: what a base feed keeps that a mod may want is offered in `MatchContext.Services`
  through an interface (`IBuildingInputs`: a building's last render inputs by id; `ISettlerInputs`, `IShipInputs`), so no
  mod mirrors it again. A generated stream store (§5.3) is installed the same way.
- **Composable sources**: the building and street layers take a list of sources (or a source a mod wraps through the
  services) instead of one property.
- The design's "feeds diff snapshots" goes: feeds take change events (§5.3); one-shots (a strike, a projectile, a
  sacrifice) stay events.

**Steps, files, proof.**
1. On api-24's registry: `WorldFeeds` splits into entries (`Sadk.Client/WorldFeeds.cs`, `Characters/SettlerFeed.cs`,
   `Characters/ShipFeed.cs`, `Characters/EntrancePasses.cs`, `Buildings/SimulationBuildings.cs`, `Buildings/BuildingFeed.cs`,
   `Particles/SceneEffects.cs`).
2. The feed services (`MatchServices` entries) and the layers' sources (`Buildings/BuildingLayer.cs`,
   `Streets/StreetLayer.cs`).
3. Proof: the layer call log and the stream tests over the replays equal; the frame profile names the same feeds; a test
   mod that inserts a consumer between two base feeds and one that wraps the building source; the registry dump.

Size L (the design said XL with the snapshots; without them it is the split and the services). Depends on api-11 (done)
and api-24 (done): after it, in the same files.

### 5.6 Components on screen

**Today.**
- **Row kinds.** A component's rows are four sealed records under `ComponentRow` (`ComponentText`, `ComponentBar`,
  `ComponentGood`, `ComponentButton`; `Sadk.Engine/Simulation/ComponentViews.cs`), drawn by a closed switch
  (`Sadk.Client/Selection/ComponentSectionsView.cs`): a mod's own kind of row is not drawn.
- **Holders without a place.** `BoxContent.Read` fills a box's component sections only for a building
  (`Sadk.Client/Selection/InfoBox.cs:232`): a settler's, a ship's, a player's or the world's components show nowhere,
  though `IComponentView.SectionsOf(ComponentHolder)` answers for every holder. A component's button sends
  `ComponentAction(long Entity, string Component, int Action)`
  (`Sadk.Simulation/Village/VillageSystem.Components.cs:140`), which names an entity only. Hill, whose state is a player
  component, ships no client part.
- **A component's typed view** (`IComponentStateView<TView>`) is made when it is asked for, on the simulation thread:
  GarrisonSlots reads `StateOf<SlotsView>` in its box's content reader (`src/Mods/GarrisonSlots/Client/SlotsBox.cs`). That
  works and costs nothing while no box is open.

**Target.**
- A row-kind registry in the match scope (`core.game.componentRows`: the row record's type to a drawer), the four base rows
  its entries, `ComponentRow` open for a mod's record.
- `BoxContent.Read` asks the sections of the selected target's holder whatever its kind; a player's and the world's
  components get a place (§5.8 question 7); `ComponentAction` names a holder (kind and id) instead of an entity: a new
  field on a base command, so its version rises (game-commands' record shapes).
- A component's view stays a question while it is read by a box or a panel; a component whose state is drawn in the world
  (a mark over a building) streams it through the generator of §5.3.

**Steps, files, proof.** The registry and the drawer (`Selection/ComponentSectionsView.cs`, `ComponentViews.cs`); the holder
in the box's read and the command (`Selection/InfoBox.cs`; `VillageSystem.Components.cs`, where the record carries its
`Validate` and `Execute`); a test mod with its own row and a player component with a button; the
registry dump; the command's save and replay round trip. Size M. Depends on api-13 (done), api-24 (done) for the place
of a player's panel.

### 5.7 Order and dependencies

| Gap | Size | Depends on | Files it owns |
|---|---|---|---|
| api-20 | M | api-12 (done), api-24 (done) | `MatchContext.cs`, `MatchSession.cs`, the save and cinematic parts, `SimHost.cs`, `QueryAnswers.cs`, `ShownWorld.cs`, SadkMcp |
| api-21 | L | api-13 (done) | `Sadk.ReadModel.Generator`, `ReadModel/`, the settlers' work views, the render-input feeds |
| api-22 | — | done | (its last door is api-20's `Watch`) |
| api-23 | L | api-11 (done), api-24 (done); the stores of api-21 when both are built | `WorldFeeds.cs`, the feeds, `BuildingLayer.cs`, `StreetLayer.cs` |
| components on screen | M | api-13 (done), api-24 (done) | `ComponentSectionsView.cs`, `ComponentViews.cs`, `InfoBox.cs`, `ComponentAction` |

api-21 can start now: it touches no file of api-24's lane. api-20, api-23 and the components wait for api-24 to land,
then run beside each other (their files are disjoint but for `MatchMode.cs`, which api-20 touches only where the context
is built).

### 5.8 Decisions for the maintainer

1. **The host's shape.** (a) `MatchContext.Host` typed as `ISimHost` and `ISimHost` marked as it is, or (b) a narrow
   `IMatchHost` for parts and the driver-only members kept off it. *Recommendation: (b)*: `ISimHost` carries `Advance`,
   `SetPaused` and `SetHeld`, which a part must never call; a narrow interface is the surface a mod can rely on.
2. **The host's wiring off the stable surface.** Unmark `ShownWorld`'s wiring members and `FramePublication`,
   `PublisherSet`, `GridPatcher` (a break of 0.4.0, in `breaking.md`). *Recommendation: yes*: no mod uses them, and a mod
   that calls `Seal(false, …)` undoes the boundary.
3. **The generator's aim.** The read model's generator writes change streams (§5.3) rather than frame snapshots.
   *Recommendation: yes*, with core.game's three render-input streams as its first users and proof.
4. **The frame's future.** `WorldFrame` stays as the carrier of standing answers and the session view; the view
   publication (`[Published]`, `SwitchOver`, the snapshot generator) is either kept for a later use or removed with its
   two published views. *Recommendation: keep the frames as the answers' carrier and remove the view publication* once
   the streams of §5.3 exist: it has no reader, costs a walk of every published view when switched on, and two ways to
   reach the main thread contradict U1.
5. **`construction.builderFinished`.** The rule acts on the builder; make its acting half a piece step and keep a pure rule
   only for a choice. *Recommendation: yes*, in api-28 (settlers), where its files are.
6. **The feed registry.** One registry of record consumers shared with api-24 (the feeds as entries), or a feed registry
   of its own. *Recommendation: one registry*, built by api-24, with api-23 adding the feeds and their services after it.
7. **Where a player's and the world's components show.** (a) a section in the statistics' player rows, (b) a panel of
   the player's own from the top bar, (c) the quest log for the world's, (d) only through a mod's own part.
   *Recommendation: (b) for a player's and (c) for the world's*, as registry entries a mod may replace, with (d) always
   possible; a decision of the interface's look, so the maintainer's.
8. **A component's view: question or stream.** *Recommendation: a question while a box or panel reads it (today's
   behaviour, free while closed), a generated stream only when the world's drawing needs it.*
9. **The route test.** The coverage of §5.3 (each marked view a stream, a question or simulation-only) as a build error or
   a test that lists. *Recommendation: a test that fails*, like the closure test, with an exception list that only
   shrinks.

---

## 6. The migration plan

Phases: **A** instruments, **B** engine primitives, **C** state and kinds, **D** the read model's share, **E** core.game
through the front door, **F** simulation areas, **G** presentation areas, **H** editor, **I** assets, session and SDK.
Sizes: S an hour, M a day, L several days, XL a round. The dependencies are those of today's code, checked again on
2026-12-20.

| Gap | Ph | What | Size | Depends on | State |
|---|---|---|---|---|---|
| api-1 | A | `[ModApi]` in the lowest assembly, class marks, closure test | M | — | done, 527f81c8; 244 closure exceptions left |
| api-2 | A | shipped mods on the surface; P4 baseline; P6 reference check | M | api-1 | done: tests and baseline 527f81c8, P6 e7a44760; 254 allowed references left |
| api-3 | A | open-by-default analyzer and dispositions | M | api-1 | done, 527f81c8; 864 closed ports left (the sweep is api-27 to api-33) |
| api-4 | B | one event dispatcher | M | — | done, 72621dd0 |
| api-5 | B | one slot resolver | L | — | done, 2cbe54e0 |
| api-6 | B | one layer base; generated layers and handles | M | api-5 | done, 2cbe54e0 (rule handles; pieces by name) |
| api-7 | B | generic slot-use check; base names out of the engine | M | api-5 | done, e7a44760 (with the spelling of decision 1) |
| api-8 | B | systems: settings, periods, lifecycle, capabilities | M | api-5 | partly: `Every`, `[Capability]` 2cbe54e0, settings 2529c606; core.game's own counters surveyed (M4: none but the AI tick, which is the original's and not the world's phase); the services between systems by name built in api-29's lane (M2); left `OnWorldDropped`, after api-20 (M4) |
| api-9 | B | mod lifecycle and services | M | — | done, 2529c606 |
| api-10 | B | one settings model | L | api-5 | partly, 2529c606, the slot scope, settings on component states, the sections registry, typed options items, the base game's settings by attribute and the analyzer in the SDK 0.4.0; the slot column in the set-up screens and a room's set-up from the session's slots 0.4.0; the catalog's own declarations, core.game's AI profile per slot, a slot setting of a registry kind's entries and for computers only, the column's opener of the rest 0.4.0; left a mod's own settings section, the engine screen's rows (M10) |
| api-11 | B | one presentation registry with scopes and owners | L | — | done, 39f92e88; the remaining statics in M11 |
| api-12 | B | service containers; presentation slots | M | api-5, api-11 | done: services 39f92e88; presentation rules (M2), first used by the audio (api-37) |
| api-13 | C | components on every entity, player and the world | L | api-4 | done, 72621dd0; components on screen in §5.6 |
| api-14 | C | mod states by name | M | api-6 | done, 72621dd0; the soldiers with api-30 (`military.soldierJobs`) |
| api-15 | C | declared grid layers | XL | — (the grid patches exist) | done: `map.gridLayer`, the world's store (`World.GridLayers`), saved, hashed, in check parts and grid patches by declaration, the map's grids listed by name with the declared ones, `IMapView.Layer<T>`, object layers by entity kind (`MapLayer.ObjectsOf`, `IMapView.ObjectAt(cell, kind)`, core.game's and the client's readers by kind); the base game's per-player grids sized to the match (a plane per slot that holds one, the save's `Map Exploration` v2), a layer in a map file (a section per layer) and through the editor's Resize; left (backlog rows): the editor's Copy and Mirror of a layer, its drawing (M7 [TODO]) |
| api-16 | C | the kinds pattern and the simple simulation kinds | L | api-1 | partly (6b8e9edb): order categories, sacrifice modifiers, building buffs, expansion producers, statistics series, projectile ends (a mod's aimed at a cell, a settler or a building), chest contents; left (backlog row): the statistics screen's view of a mod's series, the client's |
| api-17 | C | placement classes and street kinds | L | api-16 | done in the simulation (`placement.class`, `net.streetKind`, `net.streetSearch`); left (backlog rows): the client's plot-class vocabulary and street looks, the size mask's bits still read in the AI and the work code |
| api-18 | C | soldier kinds and ship types | XL | api-16 | done: soldier kinds, ship types; a mod type's look and the base interface's view of the kinds and types in known-bugs.md |
| api-19 | C | defaults as data | L | api-16 | done: `[OmitWhenDefault]`, the military's, gatherers', settlers', buildings' and animals' constants, the computer players' periods, build-order stages, request priorities and radii and their tasks' limits; left (backlog): the computer players' scoring formulas' constants, with the rules of api-32 |
| api-20 | D | the match's host: `IMatchHost`, `IMatchDriver`, wiring off the surface | M | api-12, api-24 | open; §5.2 |
| api-21 | D | a route per marked view; change streams from the generator; work views as members | L | api-13 | open; §5.3 |
| api-22 | D | questions for availability, placement, planner, box choice | M | — | done, 395c3631, 2c766e60; the last door with api-20 |
| api-23 | D | the record consumers' registry with the feeds; feed services | L | api-11, api-24 | open; §5.5 |
| api-24 | E | every match part and record consumer registered | L | api-11, api-4 | done; left: the match view's own wiring after the parts (backlog row) |
| api-25 | E | HUD services, in-game menu, typed commands | M | api-12 | done |
| api-26 | E | one layout interpreter: global widget kinds, open widgets, theme data | L | api-11 | done: every kind global, `IUiWidget` open, `action="intent"`, fonts and button styles as registries (M12); left: the theme data as a document, three original kinds unported (M12 [TODO]) |
| api-27 | F | operations and events sweep | XL | api-3, api-4 | partly: moments made while wanted (`World.Wants`, `EventInterest`); M5's list of moments, each at its address (M5); open: M6's leftovers in the area rows (api-28 to api-33, M6's [TODO]) |
| api-28 | F | settlers | L | api-5, api-6 | partly (with §5.8 question 5 open; the leftovers in docs/known-bugs.md, "what api-28 leaves": the services by slot, the working mode read beside the traits, the closed ports of `Settlers/**`): the step library's steps as step kinds (`work.step.*`, `LibrarySteps`) and its queries as the piece registry `work.targetQuery` (E10); work behaviours on the layer base (`WorkBehaviourLayer`), the base game's unsealed (E5); `work.area` over the original's five searches and `work.restTime` (E6); the rule `settlers.home` over the settler code's five home searches; the six settler classes open, a derived class's state saved in a block after its base's; `resources.depositGrowth` (E7) and the carriers' periods and the deposit removal as data; `Package`'s state by P14 role (`AssignToNeed` opened); the resource system's closed ports opened or closed with a reason |
| api-29 | F | village and economy | XL | api-5, api-16 | partly: the production cycle per building type (`ProductionSection.Cycle`, the barracks' `village.training`), the sacrifice checks as rules, `village.upgradeTarget`, `production.mustEat` (`IMustEatRule`, asked only while layered and only for a mine), `PlaceOptions`; the closed ports swept (the format and the placement's steps closed; the sacrifices': their effects' operations and `RemoveSacrifice` open; the village's: the order code's original selectors, the soldier counts, the building's places and `RemoveRemains` open; the tick's steps and caches closed with reasons); `transport.goodsOrders` built in api-28's lane (`IGoodsOrders`, `GoodsOrderService`, E1); the services between the systems by name, asked once at the start (M2 "Services between systems"); `sacrifice.targets` with `SacrificeDef.TargetGroup` (mod-surface.md A14), asked by the computer players' base policy too |
| api-30 | F | military and navy | XL | api-18, api-14 | partly: `military.fight` (`FightTactics`: target kind, score, group plan, cells, leaving, conquest; `Retreat`, `LinkToFight`), `military.attack` (`AttackPolicy`: target state, availability, who provides, who goes), `military.catapult` (`CatapultPolicy`: target, candidates, choice, hit; event `BuildingHit`), `military.soldierJobs` (`SoldierStateMachine`: a handler per state, mod states, the match's state table), the rule `military.regeneration`, `navy.seaStreet` (`SeaStreet`), the rule `navy.shipCapacity`, `Fight` and `Ship` state by P14 role (their links and transitions public); the menu's path cache out of the state hash; the victory system marked whole (`VictorySystem`, `VictoryConditions`, `VictoryEntry`; `CheckPlayerEliminated` opened, the tick's progress step closed); the military's and the navy's closed ports swept (the garrison's links, `ReleaseAttackers`, `Shoot`, the ship's movement operations, the route links and the harbour queries open; the format, the tick's steps and the one-sided links closed with reasons); left (known-bugs.md "The military and the navy: what api-30 leaves"): the lobby's gate by a condition's sides (mod-surface.md A11, the client's), the base game's look of the new events and states |
| api-31 | F | world, transport and routing | L | api-17, api-13 | done: `net.routing` (the street net's searches over a struct provider), `terrain.walk` (one table per world), the animals' behaviour piece, `map.siteTest`, `map.cellOwner`, `map.resourceConsume`, the flag's and street's state by role, the files' suppression lines gone; left in other areas' files: docs/known-bugs.md |
| api-32 | F | computer players | XL | api-3, api-19 | partly: the bundled base tasks as named steps with the profile's periods (`AiTaskNames.StepsOf`, `AiPlayer.RunSteps`, a profile's task after a step); `ai.siteScore`, `ai.streetKind`; `ai.buildingRole` and good roles by name; the upgrade target by `village.upgradeTarget`, the site search's bound by the world's walking table; the construction's order owners by name (`aiOrderOwner`, `IAiOrderOwner`, `AiProfileDef.OrderOwners`); the tasks' priorities, radii and limits as data (`AiProfileDef.Orders`, `.Limits`); `ai.profile` (a mod's choice; the base game's per-slot choice waits for the room's column); the pure rules of A8 (`ai.constructionScore`, `ai.militaryRanking`, `ai.siteRank`, `ai.soldierKind`); the closed ports of `AI/**` swept (71 opened, 221 closed with a reason); the pieces A5–A7 (`ai.buildOrder`, `ai.attackTargeting`, `ai.sacrificePolicy`); left: the other formulas' constants (`docs/known-bugs.md` "Computer players: what api-32 left") |
| api-33 | F | players, match, statistics, cheats, editor set-up | L | api-13, api-16 | done: `players.hostility` with the relations table, `players.startLevel`, `match.playerStart`, `players.lowStock`, `PlayerTable.TransferAssets`, the capabilities `ICinematicPause` and `IEditorSetUp`, the cheats as the piece registry `debug.cheat`, which the god mode's sight and top-up go through (`IGoodsCheat`); the area's ports open or closed; the mines obey `MinesNeedFood` (api-29's `production.mustEat`); `StatisticsSystem`, `PlayerStatistics` and `ProductivityTable` marked; the client shows the rule's answer (`PlayerRow.IsEnemyOf`, `IPlayerView.IsEnemyOf`); left: known-bugs.md's api-33 row (the god mode unmarked, the rest of `MapOperations`) |
| api-34 | G | selection and build mode | L | api-12, api-22 | partly: `selection.box` and `selection.actions` as presentation rules (`SelectionDecisions`); the hover tips' sources ordered in `core.game.hoverTips`; the placement classes' looks by name (`core.game.plotLooks`: tab, icon, help, lift, dust, the extent's pick) and the street preview by the kind's `OnWater`; left the selectable-kind registry (backlog row) |
| api-35 | G | entities and world rendering | XL | api-23, api-21, api-12 | open |
| api-36 | G | HUD content kinds and match screen rules | L | api-11, api-16, api-25 | partly: message kinds (`core.game.messageKinds`), the map scripts' interface handlers (`core.game.scriptUiHandlers`), the camera modes by name (`core.game.cameraModes`); the match outcome a service (api-25) and the options sections (api-10); left the overlay kinds, the statistics over api-16's series and the graphics presets (backlog rows) |
| api-37 | G | audio | M | api-12 | done: the audio system marked; `audio.audible`, `audio.emitterTarget`, `audio.ducking`, `audio.pickTrack`, `audio.battleMusic` as presentation rules (M2) with core.game's `CoreGame…` bases; `SoundStarted` through the registry `SoundEvents.Started`; the interface sounds by role (`audio/ui.xml`); `AudioService` in the set's services (`ModHost.ProvideServices`) and the match's |
| api-38 | G | profile, host and menu | L | api-11 | done: the profile a service with sections, the set's consumers as a registry, panel controllers by name, the lobby's presets and classes as registries (M11, M13); left: the object details as data (M11 [TODO]) |
| api-39 | H | map content kinds and section capabilities | XL | api-11 | done, b1e11432 |
| api-40 | H | editor registries, parts and statics | L | api-11 | partly, b1e11432; the formats, importers, brush forms, mirror shortcuts and rows, environment tabs, parameter kinds, `[EditorMode]`/`[EditorDialog]` for mods (0.4.0); left in `docs/known-bugs.md` "The map editor's closed lists and statics" |
| api-41 | I | conversion and raw-file importers; asset kinds | L | api-11 | done; left (backlog rows): the game running a mod set's conversion kinds and mounting their output, `.npc`, Lua and the terrain's picture arrays through the importers, a cache on disk |
| api-42 | I | session and network | L | api-10 | partly: the session messages with sender policies (`SessionMessages`), the slot's values on the wire, the slot's tribe as the nation's id, the slot count from the set-up (the room dialog's rows 7 and 8 a backlog row), the link and transport registries, `session.playerLeft` as the leaver command's handler stack, one wire form, the sender from the link; the slot values into `MatchSlot` and the host's check by the declarations; open: the room dialog's rows 7 and 8, the lobby's ladder on a mod's link |
| api-43 | I | SDK packaging, generated reference, guide by mechanism | M | api-1, api-6 | built: one `Mod.props` for every mod, `sdk/surface.md` generated, the guide by mechanism with examples the tests keep |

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
  `sacrifice.abort`, `sacrifice.research`]; `village.upgradeTargets` [implemented as `village.upgradeTarget`: the command
  names no target, so a building has one, the rule's answer]; `PlaceOptions` [implemented: `VillageSystem.PlaceBuilding(owner,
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
  render classes and clip-event kinds as registries, building clips by name, looks as documents (M12), minimap
  contributors, an exploration source, the environment's services, layers declaring their globals and order. It draws
  from api-23's feeds and api-21's streams.
- **api-36** `InfoMaps/*.cs`, `Messages/*.cs`, `Hud/Statistics*.cs`, `Cinematics/*.cs`, `ScriptUiPresenter.cs`,
  `MatchOutcome.cs`, `Camera/*.cs`, `Options/*.cs`: overlay kinds, message kinds, the statistics over api-16's series,
  the script interface's handlers, the match outcome as a service, camera modes, options sections and presets as
  registries or documents. Built: the message kinds (`MessageKinds.Registry`: icon, sound, minimap symbol, filter entry
  per type), the script interface's handlers (`ScriptUiHandlers.Registry`, by the request's function) and the camera's
  modes (`CameraModes.Registry`: the original's four by name over their ported steps, a mod's own entered by name); the
  match outcome is a service (api-25), the options sections a registry (api-10). [TODO] the overlay kinds, the statistics over api-16's series (with the simulation's series), the graphics presets (the settings model).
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
  session, `SessionDescription.MaxSlots`; the room dialog's six rows a backlog row]; transport and link registries
  [implemented: `NetLinks.Registry`, `CommandTransports.Registry`, multiplayer.md §2 "Links"; the lobby's ladder stays UDP's];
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
