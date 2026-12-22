# Core design principles

How code in this repository is designed, and why. Read it before designing anything here, whether you are an agent or a
developer new to the project. It gives each principle, the reason behind it, what it looks like in the code, and what
checks it. It condenses the binding design documents and the maintainer's decisions into one place. Where a principle
rests on a design document, the section names it: that document wins where the two differ, and this one is then
corrected.

| Document | What it holds |
|---|---|
| `docs/remake-architecture.md`, `docs/remake-rendering.md` | the binding architecture and rendering decisions |
| `docs/remake/` (`README.md` first, then `sim-boundary.md`) | the design set: the simulation boundary, renderer, assets, mods, Lua, performance |
| sadk-resurrected `docs/sim/` | the original's subsystems as read in the binary: what a port reproduces |
| `docs/development.md` | building, running and testing; the code conventions in detail ("Code") |
| `src/Sdk/README.md` | the same surface as a mod author sees it |
| `docs/known-bugs.md`, `docs/ui-coverage.md` | the backlog; the state of every element of the original's UI |

---

## The short version

1. **The original is the reference.** Read its whole code path before writing a line, then port it completely or name
   each omission (§2.1, §2.3).
2. **The original's rules, without its bugs.** Port the rule as read; fix the original's bugs instead of preserving
   them, and note what the original did. How the code gets there is free (§2.2, §2.5).
3. **Modding comes first**, after lockstep between remakes and before everything else (§1.2).
4. **The engine owns mechanisms and vocabulary; the base game is content plus the original's behaviours**, registered
   through the extension points any mod uses. core.game uses only what any mod can use (§3).
5. **A mod can define it, react to it and act on it.** Decisions are named slots, moments are events, actions are
   `[ModApi]` operations, lists are data. No closed switch (§4).
6. **The simulation is a function of the initial state and the command stream.** Commands go in; events and views
   come out. It is deterministic, runs headless, has a thread of its own and uses no Godot (§5). §5.4 lists the habits
   that break this, and which of them the guards do not catch.
7. **State, save and checksum live together** (§5.6).
8. **The presentation follows the simulation and uses Godot first.** It changes nothing in the simulation and builds on
   Godot's nodes, servers and features before writing its own (§6.1, §6.2).
9. **No game data in code, no special case for one type or name.** Values come from the conversion; needs are data
   flags and open registries (§6.3, §6.4).
10. **Integrated graphics are a target.** Static work is baked on the CPU, and every expensive option has a cheap
    setting (§6.5).
11. **Understandable over clever.** Plain C#, one place per concept, no runtime tricks (§7).
12. **Honest status everywhere.** Tags say what is proven, known, inferred or missing, and docs state the current model
    as fact (§2.6, §9).

---

## 1. What shapes every decision

### 1.1 The goal

This is a remake of *Die Siedler: Aufbruch der Kulturen* in Godot 4.7.2 .NET and C#. It ships no original data: on
its first start it converts the player's own installation into open formats. It is meant to be **strictly better than
the original** (the maintainer, 2026-12-10): the original defines the game (its rules, data and look), the remake keeps
them and fixes the original's bugs and limits instead of reproducing them. It plays with other remakes, not with the
original client.

Modding is the top priority. The game should be as open as possible for SAdK mods: a mod author should not find out
that something cannot be modded. It is not a base for other games: nothing is abstracted for a hypothetical second game.

### 1.2 When principles collide

Apply them in this order:

1. **Never traded:** reading the original before porting, complete ports (or named omissions), honest status. Not for
   speed, not for token budgets, not for a deadline.
2. **Lockstep between remakes:** every machine computes the same results from the same commands (§5).
3. **Modding:** where ease of modding competes with anything but (2), modding wins.
4. **The original's look and feel** as the default, with the better variant as a setting (§6.6).
5. **Everything else:** performance budgets, convenience, code size.

Two consequences are easy to miss:

- A bug of the original is fixed, in the simulation as outside it, without a setting; a change of taste that is not a
  bug becomes a setting (§2.5).
- Following the original never excuses a closed design. The original's code is the base implementation behind an open seam
  (§4.4).

---

## 2. Fidelity: the original is the reference

### 2.1 Read before you write

Every system is a port of the original's code path, read in Ghidra (`/sadk_noav.exe`, never `/SADK.exe`) and
specified in sadk-resurrected `docs/sim/`. Before writing, read the whole path:

- the entry point and every callee;
- the handlers and observers it fires;
- the UI and 3D code that consumes the state;
- its limits: unchecked indexes, counts, null objects.

Then write it whole.

- **Never patch reactively from a play-test report.** A report tells you where to look; the original's code tells you
  what the rule is. A tester's report is checked against the original before anyone acts on it.
- **A plausible value is not a source.** If the binary can settle an `[inferred]`, settle it. Never fill a gap with
  what "looks about right".
- **A port that finds the spec wrong corrects the spec** in sadk-resurrected, in the same piece of work.

### 2.2 The rules bind, not the steps

A port reproduces the original's rules: what a building needs and makes, how far a settler walks, who wins a fight,
what a load restores. Where the original has a bug, the port fixes it (§2.5). Bit-identity with the original client is
not a goal (the remake plays only with remakes), but the ported code keeps what it already reproduces: random
draws and their order, the original's tie-breaks (`CrtQsort` ports the C runtime's `qsort`), single-precision float
results as the x87 computed them (`X87Single`), unique ids and their counter. They are how the game plays, the
regression capture guards them (§8), and changing one needs a reason, not a habit. Determinism between remakes is not
optional (§5).

**Free:** structure, function boundaries, algorithms, containers, events in place of callbacks, threads, and where
seams go. Choose what reads best and opens best to mods. The original's address is the reference for *what* happens,
not a recipe for *how*. For the presentation, the result on screen counts: a UI trick of the original is reproduced
in its result, done the way Godot does it best, not transcribed from the pseudocode.

The proof is a measurement (§8): per-tick checksums, state hashes, byte-equal saves, reload round trips, and the
regression capture before and after a change, whose every difference is a named, intended change.

### 2.3 Complete ports

A port is complete, or it names each omission as `[TODO] S <address>` with a few words on what is missing.

- **A citation is not a port.** Code that cites an address but implements half of its branches is the most expensive
  kind of bug, because it looks finished.
- **Complete means every branch and every effect:** state, events, messages, animation and sound triggers, order, and
  the callees too.
- **A merge that ports original code carries a completeness table:** function, address, state (complete; partial with
  its `[TODO]`s; not ported). Read the omissions before merging.

### 2.4 The vocabulary of deviations

Code cites the original as `S <address>` and marks every difference with one vocabulary that can be searched with grep
(`docs/development.md` "Code"):

| Mark | Means |
|---|---|
| `[TODO] S <address>` | original behaviour not ported yet |
| `[deviation: crash] S <address>` | a guard where the original would crash or read out of bounds. The comment says what the original does and what the remake does instead |
| `[original-bug] S <address>` | a bug of the original. The comment says what the original did and that the remake fixes it; a bug the remake still reproduces says so and is a fix candidate (`docs/known-bugs.md`) |

`Repository/StatusTagTests` enforces this: prose about an omission ("stub", "not built", "not yet here") needs a
`[TODO]` in the same comment block.

### 2.5 The original's bugs are fixed

- **A bug of the original is fixed in the base game**, in the simulation as outside it, with no setting and no branch
  that keeps the original's behaviour. The port reads the original's code as always (§2.1), writes the rule, and fixes
  the bug in core.game's implementation; the doc comment notes what the original did as `[original-bug] S <address>`.
  Example: the blessing of the fields (`production.productAmount`) doubles every farm's harvest; the original compared
  the product with the literal `corn` (S 00661c6f) and left the Egyptians' fields out.
- **A change of taste is a setting, not a fix.** What is not a bug but a design the remake can do differently (a longer
  water street, a balance change) is a match setting of core.game or a mod, off by default, so the original's game
  stays the default.
- **No data patch and no new binding to work around a bug.** Every modder would have to repeat a fix made in data; a
  fix made in the mechanism holds for all of them.
- **Match settings are fixed per match.** They are taken when a match starts and recorded in its saves, command logs
  and identity, and never toggled while a match runs.
- **Where the original looks worse**, its look stays the default and the better variant becomes a setting (§6.6). The
  look is not the simulation: a faithful look is a choice of the player, a bug in the rules is not.

### 2.6 Honest status

The tags are used in docs, code comments and commit messages alike:

| Tag | Means |
|---|---|
| `[PROVEN]` | binary address plus live evidence |
| `[known]` | read in the binary or in a named data file |
| `[inferred]` | concluded, not read |
| `[TODO]` | missing |

A tag is never upgraded by repetition. When asked whether something matches the original, answer with a measurement or
a read code path, not with reassurance.

---

## 3. The engine and the base game

### 3.1 Mechanism in the engine, content in the base game

**The engine fixes what is a mechanism; the base game defines what the original keeps as data** (architecture §4).

- **The engine knows the game.** Buildings, workers and their jobs, placement, goods and stocks, and building panels
  are the engine's own extensible mechanisms, not code hidden inside core.game.
- **The engine holds the vocabulary every mod builds on:**
  - the definition types (`BuildingDef`, `GoodDef`, …), the registry kinds and the `properties` data-stage API
    (`Sadk.Engine.Content`);
  - the world renderer base, the shared shaders, the global shader parameters and the camera actions
    (`Sadk.Presentation`).
- **The base game is built in, as mods.** core.game (`Sadk.Simulation`, `Sadk.Client`) and core.mainmenu
  (`Sadk.MainMenu`) are built-in mods: always loaded, always first, never switched off. Their content and behaviours
  are still registered through the same extension points a mod uses, they keep a mod's identity, and their rules stay
  overridable by name.

Before proposing a new core mod, or a type inside core.game, ask whether it is vocabulary that every mod needs (engine)
or content and behaviour (a mod). A mod should never have to depend on another mod for a type.

### 3.2 The test: core.game uses only what any mod can use

The base game is built in so that the engine's surface becomes open enough for any mod to change anything. Wherever
core.game reaches into private code, dispatches through a closed switch, uses a sealed panel or keeps a hard-coded
limit, that is a hole in the surface, not an implementation detail.

The accessibility audit lists these holes: cross-system non-public calls, closed dispatch over content, sealed and
static extension points, entity state, fixed limits. Run it with `Sadk.Headless audit` (`src/Sadk.Audit`).

### 3.3 A whole surface, not holes one at a time

When a system gets a view, an extension point or published state, cover the system whole, not only the members a caller
of today uses: a surface opened one hole at a time leaves a mod author finding walls (the maintainer, 2026-12-17). Where
such a surface is large and regular, generate it instead of writing it by hand. What is not abstracted is another game.

Three things are never abstracted: the hex grid, the tick (10 per second at speed 1) and the number model (single
precision). The game's rules rest on them, and a degree of freedom there is a way to break lockstep. A mod that changes
them takes responsibility for that.

### 3.4 Assemblies and their directions

An arrow points from an assembly to the assemblies that reference it:

```
Sadk.Formats
     │
     ▼
Sadk.Engine ──► Sadk.Session ──► Sadk.Simulation (core.game)             (no Godot)
     │               │                  │
     └──► Sadk.Convert (no Godot; the conversion's kinds and the importers it shares with mods' raw files)
                     │                  │
                     ▼                  ▼
              Sadk.Presentation ──► Sadk.Client (core.game) ──► Sadk.MainMenu (core.mainmenu)

Sadk.Game: the executable, a host only, over all of them and the shipped mods
Sadk.Headless: the command line, over Convert, Engine, Session and Simulation (no Godot)
mods (src/Mods): built against the assemblies they need
```

- **Simulation assemblies never reference Godot.** This covers `Sadk.Engine`, `Sadk.Session`, `Sadk.Simulation` and
  every mod's simulation assembly. `ModSet` refuses a mod's simulation assembly that references Godot.
- **The presentation reads views and sends commands.** It reads the simulation only through the world's views between
  two advances and changes it only through commands. It never holds the concrete `World`, looks up a system or reads an
  entity's class (`Repository/ClientBoundaryTests`). What it draws of the world it takes from the tick records' changes
  (sim-boundary.md §4.4, pattern 3): no drawing code reads the world, only the interface does (info boxes, tooltips, bars,
  panels), through views and queries. The map editor is the one exception: its world stands still, no tick driver runs it,
  and it changes it on the main thread through `Core.Game.Editing` (`docs/remake/map-editor.md` §1).
- **`Sadk.Game` is a host only.** It finds and checks the installation, converts it, mounts the file system, loads the
  mods and shows their modes. Game code does not go there.
- **`Sadk.Viewer` is a testbed.** It finds things out; the game is built in the engine and the base game.
- **One mod id per assembly.**

### 3.5 Where does it go?

| You are adding | It goes into |
|---|---|
| a reader for one of the original's file formats | `Sadk.Formats` |
| a step of the first-start conversion | `Sadk.Convert`, one job per kind |
| a definition type, a registry kind, an engine event or view interface, a framework every mod uses (rules, named pieces, components) | `Sadk.Engine` |
| the tick driver, command transports, replays | `Sadk.Session` |
| the original's behaviour: a system, command, rule implementation, work behaviour | `Sadk.Simulation` (core.game), one namespace per folder |
| loaders, settings, audio, the layout UI, the renderer base | `Sadk.Presentation` |
| core.game's renderer layers, HUD, panels, info boxes | `Sadk.Client` |
| the main menu | `Sadk.MainMenu` |
| a built-in mod's data (`mod.xml`, `intents.xml`, `assets/`) | `src/Base/<id>/` |
| an optional feature or a tool | a mod in `src/Mods/` |
| a command-line operation | `Sadk.Headless` |

---

## 4. Open for mods

### 4.1 Define, react, act

A feature is moddable when a mod can do all three of these without Harmony:

- **define** it: a registry entry, a named piece, a declaration in data;
- **react** to it: every moment is an event a mod can subscribe to;
- **act** on it: every action the base game takes is an opened operation a mod can call.

Checking only "can it be replaced by name" misses the other two. The proof is a test mod that builds without Harmony.
The Salzfeld (`src/Mods/Salzfeld`, the SDK's example) is the model: a building in XML, placed only near a shore, whose
worker fetches water and makes salt.

The levels of change, from light to deep (architecture §3):

1. change registry values in a later data stage;
2. add components and named pieces;
3. patch any method with Harmony.

Harmony is for what the first two cannot express. It is never the plan for an ordinary need.

### 4.2 Content is data in one registry

- **Every type is a registry entry.** Any mod may change any entry during the data stages (definitions, updates,
  final fixes). Then the registry is frozen and checksummed: definitions derive from `Freezable`, and a write after
  the freeze throws.
- **core.game runs the original's property scripts.** It fills the registry by running them against the engine's
  `properties.*` bindings. No game data is shipped, and the ids and record order come out as in the original.
- **Names are the keys inside the remake.** The original's ids stay as data, because maps, saves, commands and
  checksums use them (and its tables iterate in order of the signed id). A mod's entry without an original id gets a
  deterministic id from a hash of its key; a collision is a load error.
- **Mods define entries in C# or XML.** An XML entry may name a parent by key and state only what differs. Lua stays
  the format of the original's property scripts.
- **Three attributes keep the base checksum stable:**
  - `[Presentation]` marks a field only the presentation reads, which leaves it out of the registry checksum;
  - `[OmitWhenDefault]` marks a field or section of the executable's constants (mod-api.md M1, "defaults as data"): its
    initial values are the original's, and while it holds them it is left out of the checksum;
  - `[OmitWhenEmpty]` marks a field the remake adds to an original definition. While it is empty the base registry's
    checksum stays as it was.
- **Kinds are entries, not enums.** A sort of thing the original keeps as numbers in its code (order categories,
  sacrifice modifier types, building buffs) is an open registry whose entries carry the original's number as their id
  and say by flags and slot names what the original's code decided by comparing the number; code reads the flags, never
  an id. An enum stays only for a contract nobody extends (a state code, a file format, a wire tag). The rules are in
  mods.md §14.6; a new enum over content, or a literal id in a comparison, is a review finding.

### 4.3 Decisions are named slots

There is one extension primitive, the **named slot**: a name plus an interface, declared by whoever owns the
vocabulary (the engine, or a mod under its own id). A mod fills a slot in one of two ways, and load order stacks the
layers:

- a class with a parameterless constructor **replaces** the layer below;
- a class whose constructor takes the contract **wraps** the layer below, and may call it or not;
- a class with both wraps when something is below it, else replaces.

The slot forms:

- **Game rules.** `[Slot("area.decision")]` goes on a small interface whose query is a `readonly record struct`;
  implementations carry `[SlotImplementation]`. A rule is a pure function of its query: no match state, no random draw, no state of
  its own. So the presentation may evaluate a rule as the simulation does, and the simulation thread needs no lock.
  Every rule has an abstract **layer class** beside its interface (`ProductAmountLayer`, base `StackedRule<TRule>`)
  whose virtual members ask the layer below, written by the slots' source generator (`Sadk.Slots.Generator`, in the
  SDK's `analyzers/`); a wrapper derives from it:

  ```csharp
  [SlotImplementation(Setting = "doubleEverything")]          // only while the mod's setting is on
  public sealed class Twice(IProductAmountRule below) : ProductAmountLayer(below)
  {
      public override int Amount(in ProductAmountQuery q) => base.Amount(q) * 2;
  }
  ```

  A rule grows by a member only when it answers the same question more fully (mod-surface.md §7, decision 5), else a
  new rule is declared. The new member goes into two places: the interface, with a default body over the old members
  (for replacements written before it), and the base implementation (`Original…`), explicitly; the generated layer class
  gains it as a virtual that asks below. A wrapper on the interface itself would run the default and silence the layers
  below it; `RuleSet.Resolve` warns of that, and `RuleLayerTests` keeps one forwarding layer class per rule.

- **Named implementations.** `[Slot(registry, Pieces = true)]` goes on the interface. A class registers with
  `[SlotImplementation(name)]` (`[SlotImplementation("work.mining")]`). Data names the implementation it wants
  (`BuildingDef.Production.Behaviour`, a placement rule's `use`); a mod adds a name or replaces one. One object serves
  every match of the mod set, so it holds no match state.
- **Definitions name slots, not C# classes.** Write `<Rule use="placement.nearWater" distance="6"/>`, not a class
  name, so another mod can wrap `placement.nearWater` for every building without touching a definition. Lists stay in
  data: data says *which* pieces apply, slots say *what* a piece does.
- **Systems are placed by position.** `[SimSystem(id, After = …)]` or `Before = …` puts a system right beside its
  anchor; `Replaces` takes over a system's slot in the tick. The order is the same on every peer.
- **Components hold their own state.** A named component type sits on the definition, with a `ComponentState` per
  instance (`Tick`, `Save`, `Load`, `WriteChecksum`). The base game saves and checksums the states; the engine never
  interprets them.
- **Capabilities, not types.** Interfaces describe what a thing can do: `IStorage`, `IWorkplace`, `IInspectable`, and
  views such as `IProductionView`. Systems and UI ask for a capability; inheritance is the exception.

A match records its rule layers and named registrations only when something beyond the base game is in play, slot by
slot: a slot whose layers are all the base game's records nothing, beside a mod's slot too. A set whose every slot runs the
base game's implementation records nothing, so the base game's saves and checksums stay as
they are.

### 4.4 No closed dispatch

Every `switch` or if-chain on a type, mode, kind or name is a candidate seam. It becomes a registry or a named slot,
or it stays and the reason is written beside it.

- **The original's code becomes the base implementation**, registered under its name. The original's twelve working
  modes are the registered behaviours `work.foresting` … `work.scholar` (`WorkBehaviourNames`). The base game keeps the
  original's code and order, and a mod can add a thirteenth.
- **The same holds for UI.** When porting a screen, its per-element actions become intents declared in the built-in
  mod's `intents.xml`, with the original's set as the default declarations; the code owns only the mechanism. A port of
  the original's button handler as a C# switch over button keys follows the original and is still closed to mods.

### 4.5 Every moment is an event

- **Events are open, plain records.** `SimEvent` is an open base record, and a mod emits event types of its own. An
  event carries ids and the values its consumer needs at emission time, because the object may be gone by the time the
  consumer runs.
- **Events are named subject first, past tense:** `BuildingCompleted`, `SoldierTrained`, `GoodFlagChanged`. A name
  says what happened to what; a noun (`PackagePile`) says neither and is renamed before it is marked `[ModApi]`.
- **One dispatcher, one delivery rule** (`EventDispatcher`, used by the world and by the match): a handler of a type
  receives that type and every type derived from it, so `On<EntityRemoved>` also gets every `BuildingRemoved` and
  `On<SimEvent>` gets everything. One event's handlers run in the order they subscribed, whatever type each asked for.
  A handler that means one kind of a base event tests the event (`e.Kind == EntityKind.Settler`). `On<T>` returns the
  subscription; disposing it stops the handler. A delivery allocates nothing, and a type nobody listens to costs one
  dictionary read.
- **A derived event is for a kind that needs more at emission** (`BuildingAdded : EntityAdded`): derive from the base
  event so that a consumer of the common part needs no list of kinds, and never emit the base and the derived record
  for the same moment.
- **In the simulation:** subscribe with `World.On<T>` (or `SimSystem.On<T>`) in `Start`. Delivery happens inside the
  tick, right after the emitting command or system and between systems, in an order that is the same on every machine.
  A world without handlers ticks byte-identically.
- **In the presentation:** subscribe through the match's `MatchContext.Events`, which runs on the main thread after the
  ticks, by the same dispatcher and rule.
- **What a listener receives never depends on other listeners.** Events enter neither the checksum nor the save. A
  moment that happens often (a good delivered, a need served) makes its event only while it is wanted
  (`World.Wants<T>`: a handler of the world for its type or a base type, or an interest declared in `World.Interest`, which
  the main thread's `MatchContext.Events` declares for its handlers), so a base match pays nothing for it; every listener
  of such a moment receives every one of them while it listens, and its doc comment says "made while wanted".
- **Ask which event announces each new state change.** A change nobody can observe is a hole.

### 4.6 Every action is an opened operation

An operation opened to mods comes whole (`docs/development.md` "Code"):

- it is a port of the original's code path with its `S <address>`, or says that it is a remake addition;
- it carries `[ModApi]` and an XML doc comment;
- it has a test and an entry in the SDK guide (`src/Sdk/README.md`);
- it has a **friendly form** on the object it acts on, so a mod reads as the game is spoken about:
  `building.ChangeType(coastal)`, `type.CanPlaceAt(World, cell, player)`, `depot.SendOut(good)`. The form calls the
  operation and adds nothing. On core.game's objects (`Building`) it is a member. On the engine's (a definition, the
  registry, the world), which know nothing of core.game, it is an extension method in core.game.

### 4.7 Open and marked

- **Everything is public.** A mod can reach anything, and patch it with HarmonyX where it must. The supported surface,
  which mods can rely on across versions, is marked `[ModApi]`. The SDK's reference lists it by mechanism and by
  namespace (`src/Sdk/surface.md`, generated by `Repository/SurfaceReferenceTests`), and
  `Repository/ModApiSurfaceTests` keeps the list and the marks equal. Do not make host types `internal` to protect
  them.
- **Tunable values are never C# `const`.** The compiler copies constants into the code that uses them, out of reach of
  mods and Harmony, so a value is a registry field, a setting or a property (architecture §5). Identifiers that form a
  contract, such as a registry name (`WorkBehaviourNames.Mining`) or one of the original's state codes, may be `const`:
  what they mean cannot change anyway.
- **No hard limits in code.** No sealed or static extension point where a mod would want to extend, and no fixed limit
  that could be data or a setting.

### 4.8 The presentation's extension points are open registries

- **Composition points are registries of one shape** (`Registry<T>` behind a `RegistryKey<T>`, docs/remake/mods.md
  §14.5): `MapLayers.Registry`, `WorldLayers.Of(world)`, `HudWidgets.Registry`, `InfoBoxes.Registry` and
  `InfoBoxes.Extensions`, `MatchParts.Registry`, `SelectionActions.Registry`, `UiTips.Providers`, the map editor's
  `MapEditorParts.*`. An entry has a name, an owner (the mod) and an order; a mod registers with
  `ctx.Register(key, name, value)` or wraps the entry below with `ctx.Wrap`, and its entries go with it by its id.
- **The base game registers through the same door.** core.game, core.mainmenu and core.mapeditor call `ctx.Register`
  in their entry points; no facade has a static `Register` method, a static list or a singleton a mod could not reach.
- **A new extension point is a key, not a class of its own:** declare a `RegistryKey<T>` on the facade, read
  `key.Current` (or the scope at hand: `MatchContext.Registries`, `EditorContext.Registries`), document it with a
  `ctx.Register` example and add it to the table of mods.md §14.5. What parts of one scope offer each other is a
  `ServiceContainer` with a `ScopeService` registry (`MapServices`, `HudServices`, `MatchServices`).
- **Not partial methods, closed switches or type checks in the renderer.**
- **Before writing a presentation API, ask:** could a mod add another one of these without touching this code?

### 4.9 Intents: requests as plain data

- **Screen flow runs through intents:** modes, overlays, handlers, events, listeners and routes. An intent is a key with
  named parameters of type `string`, `int`, `float` or `bool`.
- **Plain data**, because an intent may cross a mod-set reload, be logged or arrive over the network, and nothing of a
  mod may travel in it.
- **Not Godot signals.** Signals bind to live objects and would keep an unloaded mod's code alive.
- **Declared once**, as C# attributes or in `intents.xml`; both forms merge, patch and validate the same way. A mod
  declares intents only under its own id.
- **Mods share no types.** Another mod's intent is emitted as a key and plain data, never with its record.
- **`Emit` only queues.** The bus runs once a frame, so a mode switch never happens inside a button's own signal.

### 4.10 Mods unload while the game runs

A mod set is unloaded in the running process ("Apply" on the mods screen). Afterwards the engine collects garbage up to
twenty times and names every mod whose load context is still alive (`ModSet.WaitForCollection`). That mod's code stays
in memory, and the game needs a restart to load it again. One stray reference to one object of the mod is enough to
cause this.

**What the engine undoes by itself:**

- everything found by attribute: systems, commands, rules, named pieces, components, and intents (modes, overlays,
  handlers, listeners, routes). They are collected per mod set and dropped with it;
- the registry entries, the settings and the Lua libraries (`ctx.ExtendLuaTable`), rebuilt for the next set;
- the mod's Harmony patches made through `ctx.Harmony`, unpatched at unload;
- `World.On` subscriptions, which live as long as the world and so end with the match;
- the match's `MatchContext.Events` subscriptions, which belong to the match's context and end when the match closes;
- the entries of the open registries (`ctx.Register`, `ctx.Wrap`, the registry attributes), taken away by the mod's
  id after `OnUnload` (§4.8);
- everything handed to `ctx.Own(…)`, disposed after `OnUnload`, the last one first.

**What stays the mod's job:**

- **Own what is not a registry entry in the same expression that makes it:** an input action, a service offered to a
  container that is not the mod's, a resource of the mod's own. (A shader global is a registry entry,
  `RenderGlobals.Registry`, and goes with the mod.)

  ```csharp
  ctx.Own(services.Provide<IMyClock>(new MyClock()));
  ```

  A handle that is dropped keeps what it stands for, and with it the mod, alive.
- **Undo every C# event subscription** (`+=`) to the engine or another mod in `OnUnload` (`-=`), or wrap it in a
  disposable and own it.
- **Leave nothing in other code:** no Godot signal connected to a node the mod does not own, no object or delegate of
  the mod in another type's static field, no thread, timer or task that outlives the mod.
- **Leave node lifetimes to the game.** The host frees mod views (`Free`, not `QueueFree`) before unloading. Mods may
  define their own Godot node types; such a type unloads with its last object.

**For engine code that offers an extension point:** make the lifetime automatic wherever a scope exists. Scope a
subscription to the world (`World.On`) or the match (`MatchContext`; a `MatchParts` install returns its own undo), or
discover the extension by attribute, or make it a registry (§4.8), whose entries are tied to their mod by its id. Only
where none of these fits (a resource of a Godot server), return an `IDisposable` and show `ctx.Own(…)` in the doc
comment's example. A registration that returns nothing but keeps a delegate is a leak waiting for its first mod.

### 4.11 Lua's place

Lua reads the original's data (the property scripts) and runs the map scripts through the original's `logic.*` API.
Lua numbers round to single precision as the original's do. Mods extend the game in C#: there are no Lua behaviours, no
Lua systems and no Lua forms of extension points.

### 4.12 Settings belong where their meaning belongs

- **Generic settings** (graphics, window, audio, language, input, generic UI) are the engine's. Settings about this
  game's content and rules are core.game's declared mod settings, and a mod's are its own.
- **Scopes** (`SettingScope`):

  | Scope | Read by | Lives in |
  |---|---|---|
  | `Startup` | the data stage | the mod set's identity; the host's values win |
  | `Match` | simulation code | the match and its saves, fixed for the match |
  | `Slot` | simulation code, a value per player slot | the match set-up and its saves, fixed for the match |
  | `User` | the presentation only | the local profile; simulation code never reads it |

---

## 5. The simulation

### 5.1 A function of the initial state and the command stream

The simulation reads no frame time, wall time, local player identity, camera, selection, language or window state. It
runs the same with or without a presentation attached, which is what headless tests, replays, the regression capture
and lockstep between remakes rely on (sim-boundary.md §2).

There is no "local player" inside the simulation. It addresses players by index, and each presentation decides what
concerns its own player. Text is a key (a computer player's name is `<tribe>_AI_<level>_<slot>`), so the simulation
does not depend on the language.

### 5.2 One way in: commands

- **Every player action is a `GameCommand`:** a record with
  `[GameCommand("core.game.speed", Original = 0x20023, Version = 1)]` that implements `IGameCommand`. `Validate` has no
  side effects; `Execute` acts. The command is queued, sent in lockstep, and validated and executed at the same tick
  on every machine.
- **The sender is envelope data** (`CommandContext.Sender`), never a field, so a peer cannot act in another's name.
- **Wire ids:** a command the original has carries its wire id and maps to its wire layout. A remake command's wire id
  is a hash of its id.
- **UI callbacks into map scripts and the end of a cinematic are commands too.**
- **The UI never changes simulation state.** A button emits an intent, and its handler submits the command. Local
  feedback comes from `CommandResolved` events, previews from side-effect-free queries. Nothing is predicted inside the
  simulation.

### 5.3 Two ways out: events and views

- **Events** (§4.5): ordered per tick. A tick's boundary commands come first, then the systems in tick order, then the
  map script's `onLogicTick`.
- **Read-only views:** component-shaped capability interfaces (`IConstructionView`, `IHitpointsView`, …), valid between
  two advances. A mod's component adds a view of its own.
- **Motion samples** per tick carry logic values only, meaning what the simulation stores and saves. The presentation
  turns them into world positions.
- **One code path for a new game and a load.** After a load the simulation announces every entity again
  (`LoadRebuildBegin`, `EntityAdded` with reason `Loaded`, …, `LoadRebuildEnd`), so the presentation builds its mirror
  the same way in both cases.

### 5.4 Determinism rules

These apply to all simulation code: the engine's, core.game's and every simulation mod's (architecture §7).

- **Single-precision floats.** Use C# `float` (IEEE single, round to nearest), which matches the original's x87 control
  word; `X87Single` covers the operands where it does not. No `System.Math` or `MathF` trigonometry or powers (own
  implementations); `Sqrt` is exact and allowed.
- **32-bit integers** (`uint`) where the original uses 32-bit arithmetic.
- **Float-to-int casts saturate.** A C# cast truncates like the original's `_ftol2` for operands in the range; NaN gives
  0 and an operand outside the range the type's limit (.NET 9 and later, on every processor), where `_ftol2` gives
  0x80000000. Saturation is the remake's rule: a conversion is a plain cast, deterministic on every processor. The older
  helpers that reproduce `_ftol2` (`VillageUpgrades.Ftol`, the Lua and property conversions) say so.
- **No iteration over `Dictionary<,>` or `HashSet<>`.** Use ordered containers where the original iterates in order.
- **One random generator.** `SimRandom` is drawn only by simulation code, in the original's order. The presentation
  has random streams of its own and never touches `SimRandom`.
- **Nothing non-deterministic in a tick:** no `System.Random`, no clocks, no threads or parallel loops, no Godot.
- **A fixed system order per tick** (§4.3).
- **Queries have no side effects.** A query draws no random number, never lazily fills a cache the checksum covers, and
  uses scratch buffers of its own.
- **Component and mod state is integers.**
- **Everything a system remembers across ticks is saved.** Mark it `[Saved]` (or write it in a save section of your
  own); nothing lives in a captured lambda or a static field.

**The footguns.** A game rule is a pure function and hard to get wrong. The risk starts when code goes beyond that: a
`SimSystem`, a `ComponentState`, a `World.On` handler, a command, a work behaviour. These are the habits that break
lockstep there. Code written by an LLM reaches for them by reflex, so check every simulation diff for them, a mod's
included:

| Written as | Why it breaks lockstep | Write instead |
|---|---|---|
| `foreach` over a `Dictionary<,>` or `HashSet<>`, or LINQ over one (`.Keys`, `.Values`, `.First()`, `.Sum()`) | the order is not part of .NET's contract: it follows the history of adds and removals, not the keys. A dictionary rebuilt from a save (saves write dictionaries in key order) iterates differently from the one that was never saved, so a loaded match parts from the uninterrupted one. A float sum also depends on the order. Ported code iterates in the original's order anyway | `SortedDictionary<,>` or `SortedSet<>`, a `List<>` kept in id order, or the keys sorted by a total order before the loop. Lookups by key are fine; only the enumeration is the hazard |
| `MathF.Sin`, `Cos`, `Tan`, `Atan2`, `Pow`, `Exp`, `Log`, and the same in `Math` | the results come from the platform's math library and can differ in the last bit between Windows and Linux, between processors and between runtime versions | integers where possible; an implementation of the simulation's own where a function is needed. Operations that IEEE makes exact (`Sqrt`, `Floor`, `Ceiling`, `Abs`) are fine |
| `double` where the original computes in `float` | the rounding differs, and a value that is compared or truncated later lands on the other side | `float`, step by step as the original computes it (§2.2) |
| `new Random()`, `Random.Shared`, `Guid.NewGuid()` | a different sequence on every machine, not saved, not reproduced after a load or in a replay | `World.Random`, the simulation's one generator, drawn in a fixed order |
| `DateTime.Now`, `Stopwatch`, `Environment.TickCount`, frame time | the wall clock differs on every machine | `World.Tick` and the tick interval |
| `Parallel.For`, `Task.Run`, threads, `async` inside a tick | completion order differs between runs | sequential code in the tick |
| `GetHashCode()` of a string or object as a key, an order or a decision | a string's hash differs per process, an object's per instance | the registry key or the entity id; a stable hash (FNV-1a) where a hash is needed |
| `List.Sort` or `Array.Sort` with a comparison that leaves ties | an unstable sort's order of equal elements is an implementation detail | a total order (tie-break by id), or the stable `OrderBy`; for the original's order, its sort (`CrtQsort`) |
| reflection order (`GetTypes`, `GetMethods`, `GetProperties`) | not guaranteed by .NET | sort by full name, as the catalog does |
| a field not marked `[Saved]`, state captured in a handler's lambda, a static field | lost on a load, or shared between worlds and between matches | a `[Saved]` member of the system or the component state |

**What catches them and what does not.** The runtime guards were built for the boundary between simulation and
presentation, not for these habits:

| Check | Catches | Does not catch |
|---|---|---|
| the thread guard (`World.GuardThread`; debug builds, tests, `core.game.match?guard=true`) | the world touched from a thread that does not hold it | anything done on the right thread |
| the random and id fences (`SimHostOptions.Fences`) | `SimRandom` draws and unique ids taken outside a tick or command | `System.Random`, iteration order, platform math |
| `[Saved]` members | saved, loaded, checksummed and hashed with no code of the mod's; dictionaries and sets written in key order | what is not marked |
| `Simulation/StateHashCoverageTests` | a field of core.game's main entities that the state hash misses | a mod's state, a new system's state |
| `Sadk.Headless world --roundtrip=<tick>,<tick> --enable=<mod>` | state a load loses or changes: unsaved fields, an order a load rebuilds differently; it names the systems that differ | a divergence that every run on one machine shares |
| `Sadk.Headless host` and `join` with `--enable=<mod>` | divergence between two processes; the per-system state hashes name the system | a divergence two processes on one platform share (platform math) |
| a network match | the desync at the next net tick (`!DESYNC DETECTED`, naming the systems) | — but by then a player has found it |

No static check looks for these hazards in simulation code yet [TODO]: `ModSet` refuses a simulation assembly that
references Godot, but not one that iterates a `Dictionary`. Until one exists, new simulation code (a system, a component,
a mod's simulation part) is shown deterministic by a save–reload round trip and a two-process run of a match that
exercises it, before it merges or ships.

### 5.5 One thread holds the world

The simulation runs on a thread of its own. Determinism rests on the order of work *within* the
simulation, not on which frame a tick falls into. The world is the simulation thread's alone for as long as that thread runs:
it paces the ticks by its own clock and never waits for a frame, and the main thread never holds the world; what it wants
of it (a command, the pause, a save) it posts as a request, served between two ticks (sim-boundary.md §4.3). Therefore:

- **Simulation code touches no Godot API.** This covers systems, commands, `World.On` handlers and rules. To show
  something, emit an event and handle it on the main thread.
- **The presentation reads no live world in a match.** It has the tick records, the grid mirror, the match's fixed
  values and the answers to its questions (a standing question for what is shown every frame, a one-shot question for a
  click or a panel that opens; sim-boundary.md §4.4 "The interface's reads"). An answer is plain data without a reference
  into the world. A function that reads the world for a question is marked `[ReadsWorld]`.
- **Guards catch violations.** The sealed facade refuses an unpublished read in every build; the thread guard
  (`World.GuardThread`, pinned to the simulation thread) and the random and id fences catch them in debug builds and
  tests; `ClientBoundaryTests` fails on a live read written in the interface's code.
- **Headless runs, replays and tests** run the ticks in the caller's frame (`SimHost.Step`).

### 5.6 State, save and checksum live together

- **One place per type.** A simulation type's serialisation lives next to it: in its Store file
  (`Building.Store.cs`), or in the type's own file when the type is small. That file holds all four forms, each in the
  field order its format has:

  | Form | Holds |
  |---|---|
  | `Save`, `Load` | the original's save layout (so the original's saves load), or the remake's extension record |
  | `WriteChecksum` | the record in the original's checksum form (S 00784080), where the original hashes one |
  | `WriteState` | the remake's state hash: the record, then what it leaves out |

- **A new field touches all four:** `Save` + `Load` + `WriteChecksum` (if the checksum covers it) + `WriteState`,
  all in that file. `Simulation/StateHashCoverageTests` catches a mutable field the state hash misses.
- **The lockstep checks the state hash, a part at a time.** Every net tick carries the random generator, the unique id
  counter and one part's state hash, the world's own values and every system (core.game's and the mods' alike) in turn by
  their ids (`World.ComputeNetTickCheck`, docs/remake/multiplayer.md §6). Everything `WriteState` writes is compared between
  peers.
- **State on a thing is a component.** What a mod (or a remake addition of core.game) remembers about one entity, one
  player or the match lives in the world's component store (`World.Components`, mods.md §14.2): the store saves it,
  hashes it and drops it with its holder. A dictionary keyed by entity id in a system, with a removal handler beside it,
  is that store written again.
- **Client state stays in client code.** A mod's simulation assembly holds only what the simulation touches, because
  everything it saves is checked between peers.
- **Saves run at a tick boundary.** A load that draws a random number or takes a unique id fails.

### 5.7 The simulation never reads an asset

Everything the simulation uses comes from the registry. It never waits for an animation and never names a clip, and
every duration it needs is data. So a texture pack or a replaced model can never desynchronise a match, and the
simulation runs headless without a single asset.

---

## 6. The presentation

### 6.1 It follows the simulation

The presentation draws what the tick records and views say and changes nothing. Every object has an identity shared
with the simulation: the original's 64-bit unique ids, with sub-objects written as `(EntityId, subIndex)`. The renderer
batches for drawing but addresses each object by its identity, and game elements are inspectable nodes while their
drawing stays batched.

### 6.2 Godot first

Name the Godot feature first. Write your own code only for one of three stated reasons:

- **determinism:** no Godot physics, navigation or float timing in simulation logic;
- **the faithful look** the original's shaders define;
- **a measured scale limit**, such as thousands of instances.

For example, the game speed is `Engine.TimeScale` and the offline pause is `SceneTree.Paused`, so animation players,
particles and tweens follow speed and pause without code of their own.

### 6.3 No special cases

No `if (type == 6)` and no element, shader or content name in code.

- **What a material needs is a flag in a data table mods can patch:** `mirror="true"` on ice in
  `shaders/terrain/types.xml`, or the water's entry in `shaders/water/water.xml`.
- **Shared services take generic requests.**
- **Composition points are open registries** (§4.8).

A counterexample: a `HasIce` property on the map data, made for the one reflective terrain the base game ships, closes
the door to every other reflective material.

### 6.4 No game data in code

Every value that exists in the original's data (settings XML, scripts, maps, `menu.cfg`, text tables, paths, colours,
scales) is read through the virtual file system, the presentation documents, the registry or the map package. When a
value is absent, report it and do without; never substitute.

Constants allowed in code:

- the original executable's own defaults and algorithm constants, each with its address;
- the remake's own design values, labelled as such;
- neutral starting values (zero, one) that something sets later.

A counterexample: a fallback water preset with colours copied from `graphics.xml` hides missing or modded data and
quietly reproduces one installation.

### 6.5 CPU and GPU in balance

Integrated graphics are a target.

- **Bake static work on the CPU.** What is static or rarely changes (the terrain's surface, the heights after a
  building is placed) is computed once on worker threads and stored. The GPU gets only per-frame work: level blending,
  skinning, waves.
- **Every expensive option has a cheap setting**, and the defaults run on integrated graphics.
- **Every look works on Forward+, Mobile and Compatibility.** Features that need `RenderingDevice` are optional extras
  with a switch.
- **Per-instance variation goes through instance data**, never copied materials.
- **Batch by region and choose the technique by count:** region MultiMeshes for tens of thousands of map objects,
  single instances for hundreds of buildings, skinned MultiMeshes for thousands of characters.
- **A hot path makes no garbage.** What runs every frame or every tick (Godot's `_Process`, `_Draw` and input handlers,
  a member marked `[HotPath]`) keeps the nodes and handles it uses once found and makes a string only when what it shows
  changed. The reason is measured: the allocation bench of 2026-12-21 found 13 KB a frame with the statistics panel open,
  most of it Godot paths made from strings to find the same labels every frame, and the collections such garbage brings
  cost frames on integrated graphics. `src/Sadk.Analyzers` warns of each allocation in a hot path (SADK1004 to SADK1011,
  `docs/development.md` "Code", "Hot paths"); a warning kept stands with its written reason.

### 6.6 The faithful look plus a toggle

The original's look is the default. Where a better-looking variant exists, keep it as a setting rather than dropping
it. Prefer a global shader parameter, which switches instantly, over shader variants.

### 6.7 UI from the original's layouts

- **Every element comes from the original:** its layout XML (`menuingame.xml`, `templates.xml`, the `menu*.xml`
  screens) and the code that builds, fills and animates it. That covers positions, sizes, fonts, colours, atlas
  pictures, states and animations. Record the source per element (XML element plus code address), and mark
  `[inferred]` where a value could not be found.
- **Coverage is recorded.** `docs/ui-coverage.md` holds the state of every element, and `Renderer/UiCoverageTests`
  keeps it complete against the layouts.
- **Inventories show their empty slots.**
- **Moddable UI stays XML**, merged and patched by XPath and built into `Control` nodes at run time. No `.tscn`: scenes
  do not merge across mods, and their `res://` references bypass the virtual file system. There is one layout
  interpreter with registries mods extend, not a layout reader per panel.

### 6.8 Shaders

- Shared behaviour lives in include files: one small shader per object kind, no `#ifdef` variant soup.
- Run-time switches are global shader parameters.
- Shaders are assets, so a mod replaces one by its logical path.
- A shader change is seen on Forward+ on real hardware before it merges. The Compatibility renderer hides Forward+'s
  limit on varyings.

---

## 7. Code craft

### 7.1 Understandable over clever

Solve a problem at the design level, in a form the next reader can follow. No runtime-internals tricks, and no code
generated at run time where a plain design does the job.

A counterexample: a mid-match switch of rule layers built from runtime-generated forwarders was removed in favour of
fixing match settings when the match starts. There was no gameplay need for it, and the mechanism was hard to follow.

### 7.2 Names

Public names read as the game is spoken about: `building.ChangeType(type)`, `depot.SendOut(good)`,
`OnBuildingPlaced`. The `S <address>` citation ties the code to the binary, so a name is free to say what the thing is
in the game.

### 7.3 Files and namespaces

- **One namespace per folder** in `Sadk.Simulation` (`Core.Game.Village`, `Core.Game.Settlers`, …). A type's namespace
  is the folder of its main declaration (`Repository/SimulationNamespaceTests`).
- **Large types split into partial files by concern:** `VillageSystem.Commands.cs`, `VillageSystem.Buildings.cs`,
  `Building.Api.cs`, `Building.Store.cs`. One concern per file keeps changes reviewable and lets parallel work merge
  cleanly.
- **No two paths that differ only in case** (`Repository/PathCaseTests`). The tree is also opened on Windows, which
  keeps only one of them.

### 7.4 Types

- **Data that crosses a boundary is a record:** events, commands, intent parameter records, rule queries. Rule queries
  are `readonly record struct`s passed with `in`.
- **Type and instance stay separate.** A `BuildingDef` exists once per type; a placed `Building` points to its type and
  carries only its own state.
- **Definitions are mutable until the freeze and read-only after it.**

### 7.5 Doc comments are XML

Write `<summary>`, `<para>`, `<c>`, `<code><![CDATA[ … ]]></code>`, `<list>` and `<param>`. Mod authors read these
comments in their editors through the SDK, and malformed XML (CS1570) breaks the clean build.

- **What goes in:** what the thing is in game terms, the original's source (`S <address>`, the spec's section) and the
  deviations, with their marks (§2.4).
- **What stays out:** history, who fixed what, how it was found.

### 7.6 Errors: strict at load, resilient at run time

- **Load errors name the mod.** A problem in a mod's own declarations is a load error: a declaration without code, a
  wrong rule shape, a broken namespace, an id declared twice. A reference to something nobody declares is a warning and
  is left out (`Diagnostic`, `DiagnosticSeverity`).
- **At run time the game goes on.** A part that throws (a mode, an overlay, a handler, a match part) is logged and left
  out; a mode that fails falls back to `engine.shell`.
- **In the simulation, a guard where the original would crash is a `[deviation: crash]`.** A command the original would
  silently ignore is refused with a result code (`CommandResolved`).

### 7.7 Known traps

`docs/development.md` "Code" lists the binding traps with their reasons, for example adding mesh surfaces through
`MeshSurfaces.Add` and not `ArrayMesh.AddSurfaceFromArrays`. Add a trap there when you find one.

---

## 8. Proof

- **Behaviour is proven by measurement:** per-tick checksums, state hashes, byte-equal saves and reload round trips.
  The regression capture (`docs/development.md`) runs fixed sessions before and after a change: a refactor leaves it
  identical, and every difference a change makes is named (which fix, which sessions, from which tick).
- **Tests encode the original's behaviour as read in the binary**, not what the author believes it to be. A test that
  only restates the implementation proves nothing.
- **A modding feature's proof is a test mod** that builds without Harmony.
- **A UI or renderer change runs the game unattended** (`--emit`, `--script`, `--shot`); then look at the screenshot.
- **Repository tests keep these principles:**

  | Test | Keeps |
  |---|---|
  | `Repository/StatusTagTests` | the deviation vocabulary (§2.4) |
  | `Repository/ClientBoundaryTests` | the presentation off the concrete world and the simulation's concrete classes (systems, entities); the settlers' drawing off the world but its grid mirror (§3.4; sim-boundary.md §4.4) |
  | `Repository/ModApiSurfaceTests` | the `[ModApi]` marks and the SDK reference's list (`src/Sdk/surface.md`) equal; every type a marked signature names marked or a written exception (§4.7) |
  | `Repository/SurfaceReferenceTests` | `src/Sdk/surface.md`, the marked surface by mechanism (rules, pieces, services, systems, events, commands, operations, definitions, settings, registries), equal to what the code gives; `SADK_API_WRITE=1` writes it (§4.7) |
  | `Repository/GuideExcerptTests` | the SDK guide's examples (a block after `<!-- excerpt: <path> -->` in `src/Sdk/README.md`) are the text of a mod the solution builds; every part of the guide starts with one (§4.7) |
  | `Repository/ModApiBaselineTests` | every change of the marked surface seen against `src/Sdk/api/modapi.txt`, breaks named in `breaking.md` (§4.7) |
  | `Repository/ModReferenceTests` | the shipped mods on the marked surface, today's exceptions on a list that only shrinks (§4.7) |
  | `src/Sadk.Analyzers` (SADK1001) | a ported method of core.game's simulation open to mods, or closed with a written reason (§4.7) |
  | `src/Sadk.Analyzers` (SADK1004 to SADK1012) | no allocation in a hot path without a written reason (§6.5) |
  | `Repository/BaseSystemListTests` | the SDK reference's list of base systems in tick order (§4.3) |
  | `Repository/SimulationNamespaceTests` | one namespace per folder (§7.3) |
  | `Repository/PathCaseTests` | no case-only path differences (§7.3) |
  | `Repository/AuditTests` | the accessibility audit's known cases (§3.2) |
  | `Simulation/StateHashCoverageTests` | every mutable field in the state hash (§5.6) |
  | `Renderer/UiCoverageTests` | the UI coverage inventory complete (§6.7) |

- **Run the light suite while working and the full suite once, when the task is complete** (`docs/development.md`
  "Tests").

---

## 9. Docs

- **Docs state the current model as clean fact.** No session diaries, no stories of what was superseded: when
  something was wrong, correct it. History lives in git.
- **The design lives with the code; the original with the research.** The remake's design (`docs/remake/`,
  `docs/remake-architecture.md`, `docs/remake-rendering.md`) changes here, in the same commit as the code it describes;
  the original's specifications (`docs/sim/`, its formats and protocols) change in sadk-resurrected.
- **The docs move with the code:**
  - a change a mod author sees updates the SDK guide;
  - a UI element's new state updates `docs/ui-coverage.md`;
  - a known gap becomes a row in `docs/known-bugs.md`.
- **Anonymized:** no real names, e-mail addresses, public IPs or host names, and no home paths (write `~`).

---

## 10. Checklists

**Before you write:**

1. Which of the original's code paths is this? Have you read all of it, and the spec?
2. Is it a mechanism or content? Does it belong to the engine, core.game or a mod?
3. Which seam is it: a registry entry, rule, named piece, system, component, event, command, intent, or presentation
   registry?
4. Can a mod define it, react to it and act on it without Harmony?
5. Simulation or presentation? For the simulation: what keeps it deterministic, which events announce it, and what is
   saved and checksummed.
6. What in Godot already does this?

**Before you merge:**

- ported code has a completeness table, and every omission is a `[TODO] S <address>`;
- marks and status tags are honest;
- new state has `Save`, `Load`, `WriteChecksum` (if the checksum covers it) and `WriteState` in its Store file;
- the regression capture is identical, or each difference is a named, intended change;
- new simulation code (a system, component, handler or command, a mod's included) has none of §5.4's footguns, keeps
  everything it remembers in `[Saved]` members, and stays in sync through a save–reload round trip and a two-process
  run;
- every registration of a mod is a registry entry (`ctx.Register`, §4.8), is owned (`ctx.Own(…)`) or is scoped to the
  world or match, and `OnUnload` undoes its event subscriptions (§4.10);
- no game data, special case or closed switch was added;
- opened operations have `[ModApi]`, an XML doc comment, a test, an SDK guide entry and a friendly form;
- the build is free of XML doc warnings;
- the docs are updated: the spec in sadk-resurrected, `docs/ui-coverage.md`, `docs/known-bugs.md`, the SDK guide;
- the full suite has run once.

---

## Glossary

| Term | Means |
|---|---|
| `S <address>` | a function or instruction of the original executable (`/sadk_noav.exe` in Ghidra; static addresses equal runtime ones) |
| regression capture | fixed sessions of the base game whose per-tick checksums, state hashes and saves are compared before and after a change |
| faithful look | the original's look as the default of a render setting (§6.6); the simulation has no faithful mode |
| core.game, core.mainmenu | the base game's built-in mods: always loaded and first, still overridable by name |
| data stage | the load stage in which mods define and change registry entries (definitions, updates, final fixes) |
| freeze | the end of the data stage: the registry becomes read-only and is checksummed |
| game rule | a named decision of the simulation (`[Slot]`), a pure function of its query, replaced or wrapped by mods |
| named piece | an implementation registered by name in a contract's registry (`[Slot]`, `[SlotImplementation]`) that data refers to with `use=` |
| system | one step of the tick (`SimSystem`, `[SimSystem]`), placed by position |
| component | a named piece on a definition with a state per instance (`IComponentType`, `ComponentState`) |
| command | the one way into the simulation (`GameCommand`), executed at the same tick on every machine |
| event | a record the simulation emits (`SimEvent`), handled inside the tick (`World.On`) or after it (`MatchContext.Events`) |
| view | a read-only, component-shaped interface onto the world, valid between two advances |
| intent | a request as plain data (key plus parameters) answered by a mode, overlay, handler or listener |
| checksum | the transmitted lockstep checksum: the original's records, then the simulation mods' |
| state hash | the remake's whole-state hash: what the checksum leaves out as well |
| Store file | `<Type>.Store.cs`: the type's `Save`, `Load`, `WriteChecksum` and `WriteState` |
| `[ModApi]` | the mark of the supported mod surface |
