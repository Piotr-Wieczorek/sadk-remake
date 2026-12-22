# Remake: the boundary between simulation and presentation

Draft of 2026-10-15. Part of the remake design set ([README.md](README.md)). It fixes how the deterministic C#
simulation and the Godot presentation (renderer, audio, UI) talk to each other: the clock, the tick records with
their events and motion samples, the read-only views, the way back through commands, the separation of random
numbers, and what must never cross. The renderer ([renderer.md](renderer.md)) and the Lua layer ([lua.md](lua.md))
build on it.

Tags: **[binding]** = decided by the maintainer; **[draft]** = proposed here; facts about the original carry the tag
of the cited document. Short names: LC = `../sim/logic-core.md`, RE = `../sim/rendering.md`, AM =
`../sim/animation-models.md`, SJ = `../sim/settlers-jobs.md`, GC = `../sim/game-commands.md`, LR =
`../sim/lua-runtime.md`, CI = `../sim/camera-input-cutscenes.md`, MR = `../sim/map-resources.md`, SF =
`../sim/save-format.md`, NS = `../sim/network-session.md`, ST = `../sim/streets-transport.md`, VB =
`../sim/village-buildings.md`, PV = `../sim/players-victory.md`, MI = `../sim/military.md`, QS =
`../sim/quests-sacrifices-stats.md`, FS = `../sim/frontend-screens.md`, PA = `../sim/particles.md`, AP =
`../sim/ai-player.md`.

## 1. How the original couples them

Single thread. Per frame [known, LC §3.1, §4.1; CI §4]: input (between frames; offline commands execute at once
inside the UI call) → camera → UI (cinematic screen among the dialogs) → network pump → Lua threads woken by wall
time → **0..n logic ticks** of 0.1 simulation seconds (10, 20, 30 per second at speed 1, 2, 3; catch-up without a
cap; a frame over 5 s counts as one tick) → sound → render (picking inside the render step).

The scene mirrors the simulation through two channels [known, LC §3.7, RE §3.2, §5]:

- **push**: 56 synchronous `NLogic::CallbackManager` events plus 5 rectangle events of the map, fired from
  constructors, destructors, state changes and post-load, i.e. **inside** the tick; "added" events are fired again
  after a load so the scene rebuilds;
- **pull**: render objects hold pointers into logic objects and read them every tick (`Scene::SyncLogicTick`, the
  step after the 20 subsystem steps) and every frame (construction progress, hit-point ratio, settler state and
  action timer, movement progress, growth, ship state, cargo, ...).

The renderer shows the world **one tick behind** with `f = 1 − (nextTickTime − now) / 0.1` and never extrapolates
[known, RE §2.2, §3.10]. No simulation function calls render, audio or animation code directly, and the renderer
writes nothing the simulation reads [known, EC §3.7; RE §10 Q18 open for some handlers]. The hazards are in the UI
and script layer: the cinematic screen switches AI, chests and sacrifices at frame time; the UI calls map-script
callbacks that change simulation state; scripts read local values (`getSpeed`, `pl_getUser`); player messages are
aged by frame time inside the tick and removed by the HUD; simulation code branches on "the local player" in
several places (victory quest text, defeat letter, profile writes, quest-log refresh) [known, CI §8, LR §8,
players-victory §3.6].

## 2. Principles [draft]

1. **The simulation is a function of (initial state, command stream).** It reads no frame time, wall time, local
   identity, camera, selection, language or window state, and runs the same with or without a presentation
   attached ([binding] architecture §2: headless tests, replays, checksum comparison against the original).
2. **Two channels out**, both output only: an ordered **event stream** per tick, and **read-only views** plus
   per-tick **motion samples**.
3. **One channel in: `GameCommand`s** [binding] architecture §6. Script callbacks from the UI and the end of a
   cinematic are commands too.
4. **Separate random sources.** The simulation generator is unreachable from presentation code.
5. **Events carry what the consumer needs at emission time**, because consumers run after the tick, when the
   object they describe may be gone (the original's "building removed" handler reads `LeavesRemains` from the
   dying building).
6. **No "local player" inside the simulation.** It addresses players by index; each presentation decides what
   concerns its own player.

## 3. Assemblies [draft]

| Assembly | Godot | Holds |
|---|---|---|
| `Sadk.Engine` | no | registry and load stages, mod loader, virtual file system, Lua host, number model and simulation math, hex grid, tick scheduler, component framework, commands, events, views (interfaces), save framework, checksum |
| `Sadk.Session` | no | the tick driver (`SimHost`), lockstep gate, net tick length, hang state, the original's network protocols, replays |
| `Sadk.Formats` | no | readers of the original's formats (taken over from the testbed viewer) |
| `Sadk.Convert` | no | the first-start conversion ([assets.md](assets.md) §4) |
| `Sadk.Presentation` | yes | renderer, audio, UI framework, input, camera, presentation random streams |
| `Sadk.Game` | yes | the executable: bootstrap, screens, glue |
| `Sadk.Simulation` | no | the built-in `core.game`'s simulation: components, systems, commands, game rules, Lua bindings |
| `Sadk.Client`, `Sadk.MainMenu` | yes | `core.game`'s presentation handlers, renderer and UI; `core.mainmenu` |
| `Sadk.MapEditor` | yes | `core.mapeditor`, the map editor: it holds the concrete world, which stands still (no tick driver), and changes it on the main thread through `Core.Game.Editing` ([map-editor.md](map-editor.md) §1) |
| `Sadk.Headless` | no | command-line runner: conversion, mod validation, replays, checksum comparison |

`Sadk.Presentation` references `Sadk.Engine` only through the view interfaces and event types. Simulation objects are
not public to it; mods reach everything through Harmony anyway ([mods.md](mods.md) §7.3), so the run-time fences of
§10 check the contract.

## 4. Clock and tick driver

### 4.1 The driver [draft]

```csharp
namespace Sadk.Session;

public readonly record struct SimClock(
    int    Tick,            // last executed tick, -1 before tick 0
    double TickInterval,    // 0.1 s (GameConfig; not a const, architecture §5)
    double NextTickTime,    // simulation seconds at which Tick + 1 is due
    double Now,             // accumulated simulation seconds (the original's accumulatedTime)
    double SimDelta,        // this frame's scaled delta; 0 while paused or (better look) stalled
    double RealDelta,       // unscaled frame seconds: UI, camera, audio
    float  TimeScale,       // 0 paused, 1..3, cinematic blend values
    bool   Stalled,         // the lockstep gate refused a due tick this frame
    HangState Hang)
{
    // Interpolation factor between the previous and the current tick sample (RE §2.2).
    public float Alpha(bool faithful) =>
        Stalled && !faithful ? 1f : Math.Clamp((float)(1.0 - (NextTickTime - Now) / TickInterval), 0f, 1f);
}

public interface IMatchHost               // what a match part sees (mod-api.md §5.2); the questions besides
{
    SimClock Clock { get; }
    IWorldView World { get; }              // what is published to the main thread (§4.4)
    SubmitResult Submit(IGameCommand command); // the local player's commands
}

public interface ISimHost : IMatchHost    // the driver's alone
{
    FrameTicks Advance(double simSeconds, double realSeconds); // the records since the last frame; without the simulation
                                           // thread it runs the due ticks itself: 5 s clamp, catch-up without cap, lockstep gate
    void SetPaused(bool paused);
    void SetHeld(bool held);
}

public sealed class TickRecord             // immutable once published
{
    public int Tick { get; }
    public ReadOnlyMemory<SimEvent> Events { get; }   // emission order (§5)
    public MotionFrame Motion { get; }                // samples at the end of the tick (§6.2); the host reuses
                                                      // their arrays: read in the frame that receives the record
    public NetTickCheck? Checksum { get; }            // on net tick boundaries: the net tick's check (multiplayer.md §6)
}
```

- The accumulator semantics are the original's (they decide the feel of speed changes). The simulation does not
  run in Godot's physics step: a lockstep stall or a pause must not produce physics frames that Godot would
  interpolate across ([godot-capabilities.md](godot-capabilities.md) §6).
- **Speed and pause in Godot** [implemented; the maintainer's direction 2026-10-15]: the driver's node sets
  `Engine.TimeScale` from the shown clock's time scale (only from simulation state: the speed command's tick and cinematic
  blends; `SimClock.TimeScale` mirrors it), and an offline pause is `SceneTree.Paused` rather than a time scale of 0.
  Animation players, particles, tweens and the presentation time then follow speed and pause without code of their own;
  `RealDelta` comes from `Time.GetTicksUsec`, since Godot exposes no unscaled step
  ([godot-capabilities.md](godot-capabilities.md) §6). The fixed-tick accumulator stays the remake's: with the ticks on
  their own thread (§4.3) that thread feeds it from its own clock, and no frame's timing decides when a tick runs;
  without the thread the node feeds it Godot's scaled delta from `_Process`. The 5 s clamp applies after the speed
  (`dt = seconds × speed; if dt > 5`, logic-core §3.1, game-commands §4): at speed 3 a turn of the clock over about
  1.67 s counts as one tick.
- **Built** [implemented, sadk-remake a7a220c]: `Sadk.Session.SimHost.Advance(simSeconds, realSeconds)`,
  fed by the pausable `SimDriver` node (`Sadk.Presentation/Simulation`), which also sets `Engine.TimeScale` from the
  world's speed and back to 1 when it leaves the tree; `Step(n)` and `Flush()` for headless runs. Tick 0 runs at once
  (the first frame, or the simulation thread's first turn); all due ticks run without a cap; the tick interval comes from the registry
  (`GameConfig.GameSpeed`). A refused gate puts the accumulator back to one interval before the due time
  (`Alpha(faithful)` follows the saw-tooth in the faithful look, the better look holds 1). The next tick time is the
  original's float32 sum of the interval (`NLogic::System` +0x78, S 00527070), the time the save stores and the simulation
  reads; the accumulated time is a double, since a float32 accumulator loses frame time once a match has run for hours, and
  a save writes it below the next tick time, as the original's loop leaves it, so a save re-saves byte-equal after its load.
  Hang reasons: the transport's, `NotStarted` (no tick
  yet: the original drops commands before tick 0) and `NoTick` (2 s of real time without a tick); `Submit` drops
  commands while hanging unless forced (`QueueGameCommand`). Net ticks: `S = NetTickLength × GameSpeed`, also offline
  (length 1); on the tick that closes a net tick: the transport's boundary commands, net tick + 1, the net tick's check
  (`World.ComputeNetTickCheck`, [multiplayer.md](multiplayer.md) §6), the transport exchange (`EndNetTick`), then the systems;
  net tick 0 is the world as built. Random and id fences are
  checked before each tick and before gap commands. `ICommandTransport` (`Start`, `Pump`, `Submit`,
  `TakeGapCommands`, `CanAdvance`, `TakeBoundaryCommands`, `EndNetTick`, `Waiting`, `Hang`) is the seam:
  `OfflineTransport` is the original's DummyNetwork (commands run in the gap before the next tick with the previous
  tick's counter, logged as tick, gap and order, their events published as a record of their own); a lockstep
  transport implements `CanAdvance` as the original's `CanAdvanceTick` and exchanges packages in `EndNetTick`
  without touching `SimHost`'s callers. `CommandLog` (`.sadkreplay`, versioned: registry checksum, mod set, setup,
  the commands with tick, phase and sender, every net tick's check, the end's state hash) replays through `ReplayTransport`;
  the headless runner's `replay --log=` compares the checks and names what differs.
- **Offline pause** [the maintainer's decision 2026-10-16: as the original; implemented, sadk-remake 57cca2a; known:
  `TogglePause` S 005da400, `SetPaused` S 005ea9b0]: `SceneTree.Paused` stops the world's Godot animations; the driver's node
  keeps processing and tells the host the pause (`ISimHost.SetPaused`, a request, §4.3): the clock takes 0 simulation
  seconds while real time goes on, so no tick is due, and the due ticks that had not run are dropped (the game stands at
  once). Commands run between two ticks (at the simulation thread's next service point; without the thread inside
  `Submit`), as the original's `QueueGameCommand` runs them inside the UI call. After 2.0 s of real
  time without a tick the session hangs: commands without `force` are dropped, and the game screen swallows character
  keys and left clicks on the world except the pause key (`OnChar` S 005eb180, `OnMouseButton0Down`), while the camera
  (key-down events, wheel, right and middle buttons) stays usable. Pause is allowed only in a local session with the
  game screen open and no cinematic; it keeps the time scale and restores max(kept, 1.0), never touches the
  simulation's speed and never goes through a command; the speed button does not act while paused; leaving the screen
  unpauses. The pause panel (`menuingame.xml <pause>`, read at run time) fades in and out over 1.0 s with smootherstep
  on alpha (`AnimationAlphaFade::Update` S 004d2220); its text pulses at alpha 0.7 to 1.0, 1 Hz (S 005ecaf0), on its
  own, since a widget's opacity is set, not multiplied by its parent's (S 004a0630). The water and the map objects
  freeze while paused: the scene's frame delta is the logic's `frame × speed` (S 0067f6b0), which
  `UpdateWaterAnimation` S 006a65a0 sums. Not reproduced: the original latches a speed click made while paused and
  sends it after unpausing. Open: whether the sky, environment and particles stop as well; the pulse's phase origin.
- **Offline commands** execute in the gap between two ticks, with the tick counter of the previous tick, as the
  original executes them inside the UI call (GC §3.1). Network commands execute at the closing tick of net tick
  `N+2`, at the start of that tick before its subsystems (GC §3.2). Both are scheduled by `SimHost`; the UI only
  submits.
- **Stall picture.** The original rolls the accumulator back when the gate refuses, which (inferred, not observed)
  replays the last tick as a 10 Hz saw-tooth. The faithful look keeps that; the better look holds `Alpha` at 1 and `SimDelta` at 0 while stalled. A look switch ([renderer.md](renderer.md) §19).

### 4.2 One presentation frame [implemented]

1. Input → UI → `Submit`; camera and UI advance with `RealDelta`.
2. `Advance(simSeconds, realSeconds)`: with the ticks on the simulation thread (§4.3), the records that have arrived since
   the last frame (none, one or many: the frame waits for none) and the shown clock; the time scale changes only through
   the speed command, pause (offline) and the cinematic screen, as in the original.
3. For each `TickRecord` in order: its events reach every consumer, once and in order (render objects, sounds, messages,
   the HUD, the map script's screens, the build mode, the mods' `MatchContext.Events`). The figures' per-tick work runs
   once per frame, with the frame's last record (`TickRecord.MoreFollow` false on it): the records before it hand over
   their events and leave their motion samples as the figures' last (`SettlerFeed.Between`; the door passes take the
   figures they have a sample of); with the last record the characters' movement catches up on the frame's earlier ticks
   at once (`CharacterEvasion.CatchUp`: the yaw, the lateral offset and the height stepped per tick with the inputs the
   records left, the step's position from the last sample), and the pose then drawn starts the pair the frames
   interpolate toward the last tick; then the render logic, the animation choice, the movement's update, the street pass,
   the poses to the layer and the logic state, as for a frame of one tick, and the buildings' buff emitters. The original
   runs the render logic and the movement's update per tick (`Scene::SyncLogicTick` S 00680550 →
   `CCharacterMgr::UpdateLogicAll` S 006929e0 → `CCharacter::UpdateLogic` S 006909f0, `CharacterMovement::UpdateLogic`
   S 006c4f40) but applies the queued animation type (`CCharacter +0xa4`, `CCharacter::Update` S 00690bd0), the street
   pass (`CCharacterMgr::Update` S 00692a30, flagged by the tick loop, run once per frame) and the drawn transforms
   (`CharacterMovement::Update` S 006c57b0) once per frame, between the frame's last two ticks; a frame of one tick is
   the original's tick. What steps per tick counts the ticks since the last frame, so a record of commands between the
   same two ticks steps nothing. The ships, the animals, the goods, the building clips' countdown and the falling trees
   stay per record (their cost is their few entities). [deviation: the render logic of a frame's earlier ticks (what a
   figure faces, a worker's work start, the death sink's start test) is not run; its effects are taken from the last
   tick.]
4. `Alpha`, interpolation, animation with `SimDelta`, particles with simulation time, audio with `RealDelta`.
5. Render; picking for the next frame's input.

### 4.3 Threading [the maintainer's decisions 2026-10-18, 2026-11-03, 2026-12-10 and 2026-12-17; implemented]

**The simulation runs on a thread of its own, on its own clock** [implemented, P3-2]. The original runs it on the main
thread between UI and render, so every tick is paid for inside a frame. Determinism does not depend on that: it rests on
the order of work *within* the simulation (the fixed system order, the single random stream, single-precision floats,
commands at fixed ticks and gaps), and one simulation thread keeps that order exactly. Which frame a tick falls into, and
at which real moment it runs, is presentation. The simulation thread is the only thread that runs ticks; inside a tick it
stays sequential. From `SimHost.StartThread` to `StopThread` the world is that thread's alone: the main thread never holds
it, and neither thread ever waits for the other.

**The pacing loop** (`SimHost.Thread.cs`, `Loop` and `Turn`). The thread reads a monotonic clock
(`Stopwatch.GetTimestamp`; `SimHostOptions.Timestamp` gives a test its own) and turns:

1. it serves the **requests** the main thread posted, in the order posted (below);
2. it feeds the accumulator the real time since its last turn times the time scale (the session's speed, or the local
   time scale over it), under the driver's rules of §4.1: the 5 s clamp after the speed, the owed time kept up to
   `SimHostOptions.MaxFrameSeconds` (5 s of game time) and the rest dropped, so a simulation that cannot keep up slows
   the game [the remake's own rule]; it pumps the transport and runs the gap's commands;
3. it runs **one** due tick, if one is due and the gate lets it (the lockstep gate of the transport, the save gate of a
   network match): a refused gate rolls the accumulator back as before;
4. it hands the turn's records to the main thread's queue with the clock after them (`ClockStamp`), answers the
   questions asked (§4.4) and publishes a frame of the read model if one is wanted;
5. it goes on at once while a tick is due or a request waits; else it sleeps until the millisecond in which the next
   tick becomes due, at most 50 ms (`SimHostOptions.LongestSleepMilliseconds`; 2 ms in a session with other machines,
   whose transport it pumps), and a request, a question or a frame taken wakes it. It never spins: a tick starts up to
   a millisecond late, and the accumulator keeps the rate exact. The clock stamp is renewed only when the last one no
   longer tells the moment (a tick ran, the rate changed), so an idle turn allocates nothing.

No value from the main thread paces it: not the frame's delta, not `Engine.TimeScale`, not whether a frame is drawn. A
frame of any length, or none (a dragged or minimised window, a stalled main thread), changes nothing of when a tick
runs. One tick per turn keeps the service points close: a request waits for at most the tick that runs.

**The main thread's frame** (`SimHost.Advance` → `AdvanceThreaded`). It waits for nothing. It takes the records that have
arrived, in order (`TickRecord.MoreFollow` false on the last), applies their grid patches to the mirror, takes the newest
published frame and the answers, tells the saves that are complete, and works out the **shown clock**: the tick of the
newest records it took, with the accumulated time carried on from the simulation thread's newest stamp of that tick to
the frame's own moment (`Now + elapsed × rate`, by the same time source), never past the time the next tick is due. So
`SimClock.Alpha` moves with simulation time between two ticks whatever the frame rate, holds at 1 while the next tick is
late (it runs, the gate refuses it, or its record has not arrived), and stands while the game is paused or held (rate 0).
The motion is interpolated between the samples of the shown tick and the one before (§6.2), by that factor.

**Requests** (`SimHost.Requests.cs`, `HostRequest`). What the main thread wants of the world it posts; the simulation
thread serves the requests between two ticks, first of all in its turn, in the order posted. Without the thread each is
served at once, inside the call. The kinds:

| Request | Posted by | Served as | The main thread learns |
|---|---|---|---|
| a command (`CommandTicket`) | `Submit`, `Post` | `Submit`'s checks (the watcher's rule, the hang), then the transport: offline it runs in the gap before the next tick and is logged with tick, gap and order | `CommandTicket.Result`; the command's effect with a later frame's records (`CommandResolved`) |
| the pause, the hold (`SetPaused`, `SetHeld`) | the driver's node every frame (`SceneTree.Paused`, a minimised window, `SimDriver.Hold`) | the clock takes no simulation seconds (pause), or none at all (hold: no hang either); the due ticks that had not run are dropped | the stamp's rate is 0; `ClockStamp.Control` names the last request served |
| the local time scale (`SetLocalTimeScale`, `ClearLocalTimeScale`) | the cinematic screen, a debug speed | the thread's time scale; a speed command drops it | `Clock.TimeScale` shows the asked scale at once, the ticks follow from the next turn |
| a save (`SaveTicket`, `RequestSave`) | F5, the save panel, the autosave, a network match's common save, a resync's save | §9: captured between two ticks, written by a worker | the request's continuation, on the main thread, by a later `Advance` |
| the log's end (`LogTicket`, `RequestLog`; `FinishLog` waits for it) | the match's end, the desync report | a copy of the command log with the last tick and the state hash | `LogTicket.Log` |

`Submit` on a host whose thread runs answers with the main thread's own check (the watcher's rule and the hang as the
last stamp tells it) and posts the command; the authoritative result is the ticket's. `FinishLog` and `Save` wait for the
next service point (at most the tick that runs); they are for a match's end, tools and tests, and the game's saves go
through `RequestSave`. A question (`Ask`, `Watch`) is no request: it reads and changes nothing (§4.4).

**The command log replays.** The order of work inside the simulation is the synchronous driver's, and every command is
logged with the tick, phase and order it ran at; when a command arrives relative to a tick is the only thing the threads'
timing decides, and the log holds it. A threaded session's log therefore replays on the synchronous driver to the same
check at every net tick, whatever the main thread did meanwhile.

**The record queue** (`SimHostOptions.RecordQueueLimit`, 256 records) [the remake's own rule]. Neither side waits on it.
A main thread that takes nothing must neither block the simulation nor let what waits for it grow with the stall's
length, and no event may be lost. So: up to the limit the records wait with everything they carry. Beyond it the newer
hand-overs are kept back on the simulation's side, and there a **motion sample is dropped as soon as a newer kept-back
record holds one of the same entity**: a position at a tick the main thread will never draw. Each entity keeps its newest
sample, in the record of its tick, so what is kept back holds one sample per entity at most, and its events. **No record,
event, grid patch or net tick check is ever dropped or merged** (what is dropped is never an event). When the main thread takes
again, everything kept back follows at once, in order. The limit is a rule, not a capacity: 256 records are 25 s of ticks
at speed 1 and about 1.3 s at speed 20, so only a stall is thinned, and nothing the game can hold is bounded by it. What
the thinning costs: a consumer that steps per record with the record's samples (a figure's door pass, the evasion's
catch-up, an animal's heading) sees, for the ticks of a stall beyond the limit, only each entity's newest sample; those
ticks were never drawn. The records' motion arrays come back to the simulation thread's free list when the main thread is
done with them. The free list is a stack (a tick takes the topmost array that fits), and an array that no tick has taken
for `SimHostOptions.MotionKeepSeconds` (60 s of the host's clock) goes to the collector (`SimHost.MotionPool`): a larger
frame that comes back within that time (the frames of speed 20 vary from one to fourteen ticks, a collection holds one
up) finds its arrays, so a steady match allocates none (`ALargeFrameNowAndThenFindsItsArraysAgain`,
`OverManyStretchesTheMotionPoolKeepsWhatTheFramesNeed`), and after a stall the arrays its waiting records held go once that
time has passed without a need for them, not one kept per record that once waited
(`AfterAStallTheMotionArraysGoBackToWhatTheFramesNeed`). Measured with a late save on the free-running thread at speed 20,
its main thread taking the records at the frame times of a rig run: on the second megagrid from tick 300,000 (arrays of
1.3 MB) 23 arrays are made in 64 s of frames, all in the first 500 frames while the pool fills, none after them; on Ship
Ahoi 6 in 28 s, all at the start.

**The lockstep** keeps its rules. The tick stays the unit; the gate is asked before each due tick on the simulation
thread, a refusal rolls the accumulator back and owes nothing, and the thread then pumps the transport every 2 ms until
the gate opens (a request wakes it at once). The net tick, the exchange of the checks, the common save's gate, resync,
reconnect and host change run where they ran: inside the transport's calls, now made by the simulation thread, and in the
match's frame on the main thread, which reads `SimHost.Net` and `Hang` from the last stamp. The session's own lock guards
its state between the two; its events for the interface (`DescriptionChanged`, `ChatReceived`) are raised on the main
thread alone (`NetSession.EventThread`, `RaiseEvents`; [multiplayer.md](multiplayer.md) §3). A machine whose simulation
lags holds the others at the gate as before.

- **The presentation's work per frame** does not grow with the ticks a frame takes, but for their events: §4.2 step 3.
- **The thread guard** (§10) [implemented]: with the fences on (debug builds, tests; `core.game.match?guard=true` in a
  release build) the world's entry points (systems, views, entities, queries, commands, ticks, events, the save) throw on
  any thread but the simulation thread, from the thread's start to its stop, with no exception for the host's own
  main-thread code: it has none that touches the world. The host refuses calls from a third thread.
- **Godot state.** `Engine.TimeScale` and `SceneTree.Paused` are set on the main thread from the shown clock and the
  records; the simulation thread touches no Godot API. The simulation's in-tick handlers (`World.On`, mods.md §14) run on
  the simulation thread and must not touch Godot objects; the presentation's twin is the match's events
  (`MatchContext.Events`: every event of the taken records on the main thread, after the base game's consumers). A mod
  that reacts in the tick and shows something emits an event of its own and handles it there.
- **A minimised window** [the maintainer's decision 2026-12-17: on by default]: the ticks would run on unseen, so a match
  without other machines pauses while its window is minimised (`core.game.pauseMinimised`, the host's pause; the player's
  own pause is untouched) and goes on when the window is back. A network match runs on.
- **Headless runs, replays, tests and the map editor** have no simulation thread: the ticks run in the caller's call
  (`SimHost.Step`, `Advance`), every request and question is served at once, and the reads are live.
  `core.game.match?thread=false` does so in the game.
- **A failure.** An exception on the simulation thread ends its loop and is thrown again by the main thread's next
  `Advance`; the driver's node stops the match and names the mods whose patches may have caused it.
- **The profile** (`stats=true`): a `SLOW FRAME` line has `ticks=` (the ticks whose records the frame took) and `owed=`
  (the due ticks that had not run at the frame); the `STATS` line has `sim` (the share of the time the simulation thread
  spent in ticks), `ticks/frame`, `owed/frame` (above 0 the simulation does not keep up with the game speed), `publish`
  and `consumers` (the records' consumers per frame). No part of a frame is a wait for a tick.

Proof (sadk-remake `SimThreadTests`; `[Heavy]` the whole matches): paced by the same time, the thread runs the
synchronous driver's ticks; **a free game with its computer players (MP_2P_steinfjord, 2,500 ticks) and C01 with its map
script (1,500 ticks) on the free-running thread, against a main thread that takes the records and posts speed commands at
random moments, replay from their command logs on the synchronous driver to the same check at every net tick and the
same state hash**, and the main thread got every tick's record in order; a main thread stalled for three seconds does not
stall the ticks, what waits for it stays within the queue's rule, and afterwards it has every record, event count,
check and grid patch of the synchronous run and each entity's newest sample; a save asked for mid-run loads to the
state hash of the synchronous run's save at that tick; two peers on threads of their own over the loopback
stay equal (`LockstepTests.TwoPeersOnThreadsOfTheirOwnStayEqual`).

**The frame-time hazards of §1** (audited 2026-11-03): the cinematic screen's switches come from the map script and end
through a command (`core.game.cinematicfinished`); the interface's map-script callbacks are commands; `pl_getUser` reads
the match setup and `getSpeed` the session's speed, both simulation state; player messages are aged and removed by the
presentation's message store, fed by events; the "local player" branches use the setup's local slot (a multiplayer
question, not a threading one); the simulation reads no wall clock; `Default.Wait` (woken by wall time in the original)
is called by no shipped script and is not built (lua-runtime.md). Nothing of the presentation runs inside a tick; the
terrain's workers read their own copy of the heights.

CPU-heavy presentation work (terrain region rebuilds, decal clipping, particle simulation) runs on worker threads
and is applied on the main thread. Measured at a god-mode building placement: the terrain costs 2 to 5 ms of main
thread per height change; the simulation's tick 2 to 4 ms (Release, its systems, the command and the events timed one by
one on MP_2P_steinfjord, sadk-remake 1cb6bec), against 1.4 to 1.8 ms for an ordinary tick. The frames of 35 to 74 ms
seen at a placement were the building type's visuals being read and built on first use, which the load now prepares
([renderer.md](renderer.md) §10.5). The thread takes the ticks off the frame.

**Parallel work inside a tick** [TODO, later]: *inside* a tick (path searches, AI evaluation, territory and
visibility maps computed against a read-only view, applied in a fixed order; deadline jobs started at tick N and
applied at N + k). Not designed yet; it may not draw random numbers or combine floats out of order.

### 4.4 The read model [the maintainer's decisions 2026-12-17: option D, then pattern 3; implemented: from the change stream the grids and the whole drawing of the world, the interface's reads as questions]

**The presentation takes published answers** [implemented]. At a tick boundary the thread that holds the world fills a
**frame** (`Sadk.Engine.Simulation.ReadModel.WorldFrame`) in place: the tick, the session values and the answers of the
standing queries; the match's fixed values (setup, rules, match settings, registry) are the world's own.
Three frames rotate (`FramePublication`): the main thread reads the one it took (*front*), the newest complete one waits
(*ready*), the filling thread fills the third (*back*); the swaps are lock-free, a frame is refilled only after the main
thread has moved past it, and a publication is made only when the main thread has taken the last one and a tick or a
command changed the world since (or a question was asked): at most one per frame of the main thread, in the first turn
after that frame in which the world had changed, so while several ticks run per frame (a high speed) a frame's values
are up to one frame's ticks older than the newest records. The simulation thread publishes at the end of a turn of its
loop (§4.3), after it handed that turn's records over, and the main thread takes the frame and the answers before the
records: so what a frame or an answer knows of, the records taken with it or before have told, and the records may be a
tick or more newer (the frame of delay; only records kept back behind a full queue, §4.3, come after). A frame's values and the records' events are each exact for their own tick (`IWorldFrame.Tick`). The frame holds no view, no
entity and no grid ("What a frame holds").

**Pattern 3: changes, not snapshots** [the maintainer's decision 2026-12-17]. The simulation runs as fast as it can on its
own thread and clock and never waits for the renderer; the presentation keeps its own state per entity and takes only the
changes the tick records carry (events, motion samples, grid patches), and interpolates the motion by simulation time, so a
simulation that cannot keep the set speed slows what happens on screen while the frames stay smooth. No handover may cost in
proportion to the world: no snapshot of every view per frame, no reads on a schedule under a lock. Each group's change stream
is proven complete by a differential test: the state rebuilt from the records alone equals what the world's views say at
every tick. The frame below carries only the standing queries' answers and the session values; no view is published, the
world comes from the change stream group by group (the grids, "Grid patches"; the settlers, "The settlers from the change
stream"; the goods, buildings, flags, streets, ships, animals, deposits and effects, "The world's drawing from the change
stream"). The interface (info boxes, tooltips, bars, panels, the build mode) asks the simulation's thread, "The interface's reads".

**The facade** [implemented]. `IMatchHost.World`, `MatchContext.World` and the feeds' `FeedTarget.World` return the host's
`ShownWorld`: the standing answers of the shown frame (`TryAnswer`, `Answer`), the shown tick and session values (`Tick`,
`Session`, following `ISessionView`'s events) and the live world's reads where no simulation thread runs. `Map` reads the grid mirror once
the host mirrors the grids (the game does at the match's start, "Grids and queries" below); the match's fixed values
(`Setup`, `Rules`, `MatchSettings`, `Registry`, `Config<T>`) are the world's own and never change. **While a simulation
thread runs the facade is sealed** (`ShownWorld.Sealed`, from `SimHost.StartThread` to `StopThread`) [implemented]: `Tick` and
the session values are the shown ones, and any read of the live world (`View<T>`, `TryGet<T>`, `Query`, `Map` before the grids
are mirrored) throws an
`InvalidOperationException` that names what was read and the replacements (the events, the grid mirror, a question); it is
never answered from the live world and never stale. This holds in every build; the world's own thread guard below it needs
the fences (§10). Where no simulation thread runs (headless runs, replays, tests, `thread=false`, the map editor's still
world, a match's set-up before its thread starts and its teardown after it stopped) every read is live and a frame only
holds the standing answers; `SimHost.PublishNow` publishes and shows one on demand (tests; refused while the thread runs). The grid mirror is
made before the thread starts (`SimHost.MirrorGrids`). The facade's wiring (the seal, the shown frame, tick and grids) is
internal to the engine and reached only through the `ShownWorldControl` made with it, which the driver holds
(`SimHost.ShownControl`): a reader given the facade cannot unseal it (mod-api.md §5.2).

**What a frame holds** [implemented]. Three `WorldFrame`s rotate (`FramePublication`): the simulation's thread fills the back
one between two ticks with the tick, its own copy of the session values (`ISessionView`) and every standing query's answer,
and the main thread takes the newest. A frame holds no view of the world (`View<T>` null, `TryGet<T>` false, `Query`
nothing, `Map` null): the view publication of snapshots (`[Published]`, generated snapshot classes and publishers, the
facade's switch-over) is retired (mod-api.md §5.3, §5.8 q4); what a mod's code could name of it (the attributes,
`FrameSnapshot`, `ViewPublisher`, the facade's `Routes`) stays deprecated and without effect for this version (SADK0008). A frame is published while a standing question is watched and a tick, a command or a change of the watched set
happened since the last. `ReadModelTests` and `ReadModelDifferentialTests` prove it: the session values and a standing
question over the players' contacts equal the live world's at the frame's tick, on the synchronous driver and at the handoff
of the simulation thread.

**Change streams from the generator** [implemented] (mod-api.md §5.3; the maintainer's decision of 2026-12-21: the generator
writes change streams). A mod declares the values the main thread keeps per entity of one kind as a
`readonly partial record struct` marked `[Stream("name", Kind = "settler")]`; `Sadk.ReadModel.Generator` writes the struct's
stream members (`IStreamValues<T>`: the name, the kind, the start values, the event's making and reading, all static) and its
change event, a sealed record `<Struct>Changed(EntityId Entity, <Struct> Values)` (the names given by `Event`, `Entity`,
`Values`; the start by `Start`, `default` when not given; `AnnouncesNew` announces a new entity's first values even at the
start). The struct holds values only (numbers, enums, strings, structs of them, `[SharedWithFrames]` types): a member that
would share a live object is a compile error (`SADKRM205`; `SADKRM201` not a readonly partial struct, `SADKRM202` no name or
kind, `SADKRM203` a name that is no identifier, `SADKRM204` a start that is no static member of the struct). The rest is the
engine's, generic over the struct and compiled for it, so no further code is generated:
- *The source* is the system that implements `IStreamSource<T>`: `TryValuesOf(id, out values)` (false: the stream does not
  follow the entity) and `ListStreamed(list)` (every entity it follows, in a fixed order). The world binds it to its
  announcer when it is built (`World.Streams`, `World.Stream<T>()`; two sources of one stream are an error).
- *The announcer* (`StreamAnnouncer<T>`) keeps the last values per entity (presentation bookkeeping: neither saved nor in the
  state hash) and emits the change event where they differ: after every tick's systems (`World.CollectMotion`, after the
  systems' own announcements), at the end of the world's build and after a gap's commands (`World.AnnounceRenderInputs`), so
  the event reaches the records' consumers and no in-tick handler. After a tick it compares every listed entity, or, for a
  source that marks (`MarksChanges`), only the entities marked since (`StreamAnnouncer<T>.Mark` where the values' sources are
  written; `World.CheckRenderInputMarks` compares the others too and throws on one written without its mark). An
  `EntityRemoved` of the stream's kind resets the entity's slot (the announcer handles it as an in-tick handler of the
  source system), so an id made again in the same tick starts from the start values on both sides; an entity no longer
  followed gets its start values announced and is dropped.
- *A direct path* for a source with a walk of its own (`AnnouncesItself`): it keeps a `StreamSlot<T>` on each entity and calls
  `StreamAnnouncer<T>.Announce(id, ref slot, values)` itself, which reads no dictionary; the world does not drive it.
- *The store* on the main thread (`StreamStore<T>`): values by id from the change events in record order, forgotten at the
  entity's `EntityRemoved` and all at a world's build (`WorldBuildBegin`: a new match, a loaded save, a resync, whose build
  record then announces what the new world holds), with `Changed`, `Removed` and `Cleared` callbacks; `Get` answers the start
  values for an entity it holds nothing of. A part installs it on `MatchContext.Events.OnRecord`.
- *The differential check* (`StreamDifferential.Differences`) compares a store with its source entity by entity; a test runs
  it after every tick of a match.

Proof: `ReadModel/StreamGeneratorTests` (the generated members and event compile and run against the store; each diagnostic),
`ReadModel/StreamTests` (two probe sources of the test types, compared whole and by marks, in a match: the store equals the
sources after every tick through spawns at and off the start, changes, quiet ticks without an event, removals, an id made again
in the same tick with the same and with other values, values given up and taken again; the same events in the same order in
two runs; a loaded save's build announcing what a fresh store needs, with the state hash of the original's; a store handed a
new world forgetting the old; a change without its mark throwing), `Mods/StreamModTests` (`tests/TestMods/StreamMod`: a
component's values on buildings streamed by a mod, compared after every tick and across a save). core.game's three render
inputs are such streams on the direct path (`settler.renderInputs`, `building.renderInputs`, `ship.renderInputs`, below);
`SettlerStreamTests` and `WorldStreamTests` keep each stream's store and compare it with the events and the source after
every tick.

**`ViewList<T>`** [implemented] is the list a view hands out: walked by index, by `foreach` over its struct enumerator or as
a span; walked through `IEnumerable<T>` it hands out one kept enumerator while no other walk holds it. Its owner refills it in
place. View members that are lists are to be declared `ViewList<T>` [TODO: the live views, step 1A; `IBuildingView`'s stocks
and good flags are still `IEnumerable`, and the live `Requests` builds an array per read].

**Questions the frame cannot answer** [implemented; the sites in "Grids and queries"] (placement checks, the street planner,
action availability, block reasons, a statistics series) are queries: `IWorldQuery<T>`, a record with a pure
`Answer(IWorldView live)` under the rules of §6.1. A **standing** query (`IMatchHost.Watch`) is answered at every publication
and belongs to the frame's tick (`ShownWorld.Answer`, `IWorldFrame.TryAnswer`); a **one-shot** query (`IMatchHost.Ask`) is
answered at the simulation thread's next service point between two ticks and handed over with a later frame, with its tick
(at once where no simulation thread runs). What changes the world or the clock is a **request** (§4.3): a command, the
pause, the local time scale, a save, the log's end.

**Grid patches** [implemented]. A grid published as patches (`PublishedGrid`, `[PublishedGrid]`, an open registry the catalog
fills, and each grid layer the mod set declares, mod-api.md M7: the world lists them by name, `GridLayerStore.Published`, which
the host's patcher takes) travels in the records: for each `MapChanged` of its layer, and for each rectangle its own dirty tracking reports
(`PublishedGrid.TakeChanges`, for writers that announce nothing), the host copies the changed rectangle's values into a rented
buffer (`TickRecord.Grids`, `GridPatch`), returned to the pool two advances later as the motion samples' arrays are; a
`MapChanged(Reinitialised)` sends every grid whole, a per-player grid's change for player −1 every slot's plane. Made only with
`SimHost.GridPatches` on.

**Grids and queries** [implemented, step 1B].
- *Published grids*: the engine's heights, patterns and territory; core.game's (`Core.Game.Map.MapSystem.Publish.cs`) grid
  states (`MapLayer.GridStates`), ground resources, continents, exploration and construction flags per player (one plane per
  slot; the mirror holds a slot's plane only once it is not all zero: a slot no one plays reads as zeros from a buffer the
  mirror shares, `GridMirror.PlaneBytes`) and the five object layers (`MapLayer.Objects(CellLayer)`). Ground resources, continents, exploration and construction
  flags announce their changes with `MapChanged`; the grid states and the object layers are written a cell at a time without a
  notice (the original's `MapModifier` writers), so the map marks the 16 × 16 tile of every write (`DirtyTiles`) and hands the
  changed tiles over after each record; a declared grid layer's writes mark theirs the same way. The tracking is no state of the game: neither saved nor in the state hash, and the
  simulation never reads it (`TheMirrorFollowsAFreeGameRecordByRecord` compares the state hash with a run without patches).
- *The grid mirror* (`GridMirror`, an `IMapView`): `SimHost.MirrorGrids` copies every published grid from the world, turns the
  patches on and shows the mirror as `ShownWorld.Map`; the main thread applies each frame's records' patches in record order as
  it takes them (`SimHost.Publish`), through the `GridMirrorControl` only the driver holds (a reader cannot write the mirror). `MatchMode` mirrors the grids once the world is built, so every grid read of the
  presentation goes to it: `MapChangeRelay` (the shown map's heights, patterns, territory and the viewing player's exploration
  on each `MapChanged`, the grid states from their patches), `MinimapPixels` and `MinimapView`, `BuildOverlayBlocks` and the
  cursor's construction flags (`BuildController`), `ObjectAt` at picks, tooltips and the planner's start flag
  (`SelectionRules`, `WorldTooltip`, `StreetBuildMode.IsValid`), `IsExplored` at picks, the pointer and effects (`WorldPicks`,
  `WorldPointer`, `SceneEffects`), and the feeds' water cell and street lookups. A declared grid layer and a
  mod's own published grid are read by name (`IMapView.Layer<T>(layer, player)`, `GridMirror.Values<T>`). Measured [known] (Debug, the test machine): steinfjord with its computer players,
  178 patches in 1,500 ticks. The map editor's still world has no host: its relay reads the live map.
- *Standing queries* (`Core.Game.ReadModel.Queries`): the action panel's availability and block reasons through
  `MenuSelection.Answer` (a question keyed by the static delegate that makes it, watched while the selection's target and game
  target stay, `Sadk.Session.StandingAnswers`): `UpgradeBlockReason`, `FlagRemoveBlockReason` (also the remove command),
  `SeaRouteActions`, `ToggleSoldierKindBlockReason`, `AttackAvailability`, `SacrificeActions`, and NavalCombatFix's
  `InvasionBlockReason`, asked the same way; the street cursor's markers (`StreetCursor`, watched anew when the anchor, the
  cursor, the placement kind or the path change, `WatchedAnswer`); the attack slider's numbers (`AttackerCounts`).
- *One-shot queries* (`AskedAnswer`; until the answer comes with a later frame the last one stands): the street planner's steps
  (`StreetPlan`: a click's segment, the hovered cell's plan, the re-plan after a street command; the planning itself is
  `StreetPlanning`, the original's `PlanSegment`, `ExtendTo` and `RebuildPath`, run by the query over the live street queries;
  a click answers `StreetClick.Pending` until its plan is there; the clicks wait in their order
  (`MenuSelection.StreetClickPending`, `LastStreetClick`) and `MenuSelection.TakeAnswers` handles them with the frame their
  answer comes with, so none is dropped; the preview stands
  until the new one is answered); the build menu's placement rules at a cell (`PlacementRulesRefuse`: a type
  with rules shows disabled until the answer, then the menu is shown again); a sacrifice button's click (`SacrificeOrderCheck`, the clicks sent in their order);
  the statistics panel's nearest building (`NearestBuilding`).
- *A frame of delay*: a standing query is answered with the first publication after it was watched and read from the
  shown frame from then on; a one-shot query is answered at the simulation thread's next service point and its
  continuation runs with the frame that takes the answer. Until an answer is there the interface shows what it showed
  ("The interface's reads" names each).

**The settlers from the change stream** [implemented, P3-1a]. The settlers' drawing (`SettlerFeed` and what it drives:
`CharacterEvasion`, `EntrancePasses`, `CarrierBoats`, `CharacterLayer`) reads nothing of the world; each figure keeps what the
records last said of its settler:
- *Events*: `EntityAdded` (followed by the settler's state, `EntityStateChanged`, also the state it is made in),
  `EntityRemoved`, `EntityStateChanged`, `ActionTimerStarted`, `WorkplaceChanged`, `SettlerLookChanged`, `SettlerPathChanged`,
  and `SettlerRenderInputsChanged`: the values the original's render logic reads of the logic settler every tick besides its
  motion (`SettlerRenderInputs`: the look-at cell, the ship a standing settler faces, a soldier's opponent at its fine position
  and its presence in its building, a builder's site, a worker's work target, deposit, behaviour trait and work animation speed,
  a carrier's street, the speed effect). They change rarely, so they are an event: core.game's settler system computes them
  after the tick's systems, with the motion samples (`SettlerSystem.CollectMotion`, `RenderInputsOf`), each as the view it was
  read through answers it, for the settlers marked where a source of them was written and those whose inputs follow something
  that moves ("The marks" below), and announces those that differ from the last announced: the values are the change stream
  `settler.renderInputs` ("Change streams from the generator" above; the event is its generated one, the last announced values
  are each settler's `StreamSlot`, presentation bookkeeping: neither saved nor in the state hash); a loaded settler announces
  its own in the post-load announcement. Being emitted after the systems, they reach the records' consumers (`MatchContext.Events`) and no in-tick
  handler.
- *Motion samples*: while a step runs, the rough path's cell count, index and two ends (`MotionSample.PathCount`, `PathIndex`,
  `PathStart`, `PathTarget`), which the route spline's step and segment range read (§6.2); standing, none, so a standing
  settler's sample does not change with its path.
- *The cells of a walk along no street* (`SettlerPathChanged.Cells`: a free walk, or a street path without a valid street;
  null for a street walk and a fine walk), copied when the path changes, which the free walk's own spline runs through. The
  spline is built from the tick's last sample, so the cells must be those of the tick's end: a settler whose walk the tick
  changed once more without a notice (its street went later in the tick) gets its `SettlerPathChanged` again after the systems,
  with the cells it ends the tick with (`Settler.PathCells`, bookkeeping as above).

The grids the drawing needs (the street at a cell, a cell's water bit) are read from the grid mirror the records' patches keep
("Grid patches"). The feed applies a record's state changes and render inputs before its events in order, so the render logic
and an event's handling read the state after the record's tick. The good a figure holds (its selection key A) comes from the
goods' item layer, which is fed by the records too ("The world's drawing from the change stream" below).

Proof: `ReadModel/SettlerStreamTests` rebuilds the settlers from the records alone and compares, after every tick, the
settlers there are, profession, owner, state, workplace, carried good, the motion sample, the rough path, the cells of a
changed walk along no street and the render inputs with the world's views, read as the drawing read them (`ISettlerView`,
`ISettlerWorkView`, `ISoldierView`, `IWorkBehaviourView`), with the host's fences on (the announcement draws no random number
and takes no id) and the marks checked (`World.CheckRenderInputMarks`, "The marks" below); a match ticked without any
collection ends in the same state hash. The long runs (`[Heavy]`) cover work,
carrying, fights and deaths [known, the test machine, Debug]: steinfjord 5,000 ticks (96,093 settler comparisons, 34 deaths,
275 strikes), Ship Ahoi with a sea attack 12,934 ticks (3,055,186 comparisons, one path change sent again), C01 6,563 ticks
(611,587 comparisons, 33 deaths). Not exercised by them: a settler waiting for a ship and facing it (`ShipRide` stayed none).
`Repository/ClientBoundaryTests` keeps the drawing off the world (`TheSettlersDrawingReadsOnlyTheRecords`): the files of
`src/Sadk.Client/Characters/` but the ships', the types it is handed (`DepositWorkObjects`) and every lambda the client assigns
to a member of a type declared there touch no view interface and no world but its `Map`.

Timing [the remake's own]: a work start in an earlier record of a frame reads that record's tick's inputs (before: the world
at the end of the frame); the catch-up of a frame's earlier ticks steps the spline with the index of the sample whose progress
it uses (before: the live index of the frame's last tick); what a command in the gap changes reaches a figure with the next
tick's record, as the motion does (before: with the next frame's live read). Cost: measured with the world's collection
below; a tick that changes nothing announces nothing and its collection allocates nothing (`CollectingAnUnchangedTick...`);
an event object per change (0.03 to 0.34 a tick in the long runs) and the cells of a walk along no street, which the
presentation copied before.

**The world's drawing from the change stream** [implemented, P3-1b]. What the scene shows of the world besides the settlers
comes from the records as well: the feeds take a record and nothing else (`WorldFeeds.Apply(TickRecord)`), no drawing code
reads the world, and the sampling of the world after a frame's ticks is gone (`WorldFeeds.Sample` and `MatchMode.Sample`
with their profile scopes). The one thing the drawing reads beside the records is the grid mirror (`MatchContext.Grids`,
`FeedTarget.Grids`), which the records' patches keep. What the original's render objects read of their logic objects every
frame or tick is announced by the simulation where it changed: after every tick's systems, with the motion samples, the world
asks each system that implements `IRenderInputSource` (`World.CollectMotion`, in tick order), and once more at the end of the
world's build (a new game and a loaded one alike, `World.Build`) and after the commands of a gap between two ticks
(`World.AnnounceRenderInputs`, called by the tick driver, and by the map editor after an edit), so the build's record and a
gap's record carry the state they leave. Each system compares what it would announce with what it announced last (bookkeeping
on the entity: neither saved nor in the state hash, named in `StateHashCoverageTests`) and emits an event per difference; an
entity announced again under its id (`EntityAdded`: a type change, a transfer, a load) starts from nothing announced. After a
tick a system compares only the entities marked since the last announcement and those it watches
(`IRenderInputSource.AnnounceMarkedRenderInputs`, "The marks" below); the build's and a gap's announcement compare every
entity (`AnnounceRenderInputs`). The
announcements are emitted after the systems, so they reach the records' consumers and no in-tick handler, draw no random number
and take no id. A value that changes rarely is an event; one that changes with every step is a motion sample; one that changes
every tick by a fixed step is a course, announced where it starts, turns or ends and stepped by both sides in between.

- *The goods* (`GoodsFeed`, `ItemLayer`; the original's `S2CG::Item`). A package's holder, which `Item::Update` S 006d9500
  reads of the logic package every tick (lying on a flag, its carrier, its cargo ship), comes as `PackageHolderChanged`
  (core.game's transport system, `TransportSystem.AnnounceRenderInputs`). The feed keeps each package's holder and runs the
  item's holder rule (`ItemLayer.UpdateHolder`, a state machine that takes one step per tick) once per tick record, for the
  items that are not settled: one whose holder or pile changed, until a step changes nothing. A building site's pile of goods
  (`RenderScaffoldGoods` S 006d8240) comes as `SiteStockChanged` (the goods the site holds, in the stock's order, while the
  building's own construction runs and no upgrade) and the cell of its entrance flag with the building's render inputs (below).
  The good a figure holds follows from the item's holder (`ItemLayer.HeldChanged`).
- *The buildings and their door paths* (`SimulationBuildings`, `SimulationStreets`). `BuildingRenderInputsChanged` carries a
  building's `BuildingRenderInputs`: the cell of its entrance flag (the door path, `Building::CreateEntranceStreet` S 006aa7b0,
  and a site's pile), whether it is occupied (`Building::IsOccupied` S 0055c400), its territory updater active, the flag's
  soldier count (S 0055fd40), the wanted soldier kind and the zone (the military flag, `DrawFlags` S 006d2820), a catapult's
  running shot (`CatapultBuilding::Update` S 006d6000), whether its own construction runs, and its buff tests
  (`BuildingBuffState`, `Building::Update` S 006abcf0: the buff emitters of `SceneEffects`) (core.game's village system,
  `VillageSystem.RenderInputsOf`, each value as the view it was read through answers it; the change stream
  `building.renderInputs`, announced on the direct path from the village's marks). The military flag is a function of the
  building's type and these inputs (`BuildingRules.FlagOf`, a mod's `IMilitaryFlagProvider.FlagOf`), asked when they change.
  Construction progress, the hit points, the upgrade and the doors were events before (`ConstructionProgressed`,
  `BuildingCompleted`, `BuildingDamaged`, `UpgradeStarted`, `UpgradeChanged`, `EntrancePassed`).
- *The ships* (`ShipFeed`; `Ship::Update` S 006a54c0, `UpdateVisuals` S 006a5cc0). `ShipRenderInputsChanged` carries a ship's
  `ShipRenderInputs`: its state (the sink clip in states 6 and 7) and the two remaining-work values of a ship on the slipway
  (the fade, the frame and its stages; both 0 for a ship afloat) (core.game's navy system, `NavySystem.RenderInputsOf`; the
  change stream `ship.renderInputs`). The position, the heading and whether it is under way are its motion samples, as before.
- *The sea routes' buoys* (`RouteBuoyFires`; `ShipRoute::Update` S 006a6d50). Whether a route is served, a living ship among
  those assigned to it (`NavySystem.IsServed`), comes as `ShipRouteServedChanged`; the fire burns on the buoys of a served
  route.
- *The animals* (`AnimalFeed`). An animal's position, step and heading are motion samples (`ResourceSystem`, an
  `IMotionSource`): one after it appears (its heading at rest), one per tick while it walks, and one when it stops or
  anything else of the sample changed, so an animal at rest sends none. Its state was an event before
  (`EntityStateChanged`).
- *The deposits' growth and removal* (`DepositGrowth`; `Deposit::Update`). A deposit's growth and its removal counter change
  every tick while it grows or disappears, by a fixed step: they come as a course, `DepositGrowthChanged(deposit, growth,
  growthPerTick, depletedTicks, depletedPerTick)`, announced when the course starts, turns or ends (`DepositShown` starts one
  that stands at its growth). The scene steps its copy once per tick record (`growth = growthPerTick + growth` in single
  precision, as the simulation adds it); the simulation steps the course it announced the same way and announces again only
  where the deposit left it, so the two never differ. Core.game follows only the deposits its update list holds and those
  still on a course (`ResourceSystem.AnnounceRenderInputs`).
- *The map objects* (`SimulationObjects`). They were events already; a flag that serves a harbour is drawn as the harbour
  flag when a `HarbourLinked` names it, in the record that adds it or an earlier one, and a loaded world announces its linked
  harbours again with its build.
- *The scene's effects* (`SceneEffects`). The buff emitters follow the buildings' render inputs; a running sacrifice's
  remaining ticks, which back-date its movie after a load, come with `SacrificeState.RemainingTicks`, and an applied effect's
  definition with `SacrificeEffectApplied.Definition`.

**The marks** [implemented]. An entity is marked where a source of its inputs is written, so the announcement after a tick
walks the marked entities and those it watches, not the world. A mark is bookkeeping (a flag and a list per system: neither
saved nor hashed) and changes no result of the simulation.

- *Settlers* (`SettlerSystem.MarkMotion`, `MarkRenderInputs`). The motion sample is marked by the writes of the fine
  position, fine mode, the path mode and the path (`Movement.Moved`, `PathChangedOf`); the sample and the render inputs by the
  writes of the cell, the start and end of a walk, the flag queue and the ship (`Movement.Changed`), the state and the look-at
  cell, the references a class holds (a worker's workplace, a carrier's street, a builder's site and ship, a soldier's
  building, opponent and fight), the creation, a profession change and a load, and every settler when a sacrifice table is
  written (`SacrificeModifiers.Version`: the speed effect, the production time). A worker's or a soldier's mark marks its
  building too (the building's occupation and flag read them), and a change of a building's links (its deposit, field, animal
  or type) marks its workers. Watched every tick: the sample of a settler that moves; the inputs of a settler whose inputs
  follow something that moves without a write to it (`Settler.RenderInputsFollowMovement`, a member every class answers): the ship it waits for or builds, a soldier's
  opponent, a worker's work target when its workplace's behaviour says the target moves (`IWorkBehaviour.WorkTargetMoves`,
  true unless a behaviour declares otherwise; core.game's hunter while an animal is linked), and a worker's animation speed
  while it works at its workplace (the production cycle, a named piece a mod may replace, computes it).
- *Buildings* (`VillageSystem.MarkRenderInputs`). Marked by the writes of the entrance flag, the territory updater, the soldier
  kind, the flag's count, the workers, the enemy distance (the zone), the catapult's fire stamp, the added event (a type change,
  a transfer), a mark of one of its workers or soldiers, and every building when the sacrifices view's modifiers change (the
  buffs; `ISacrificesView.ModifiersVersion`).
  Watched every tick: a site under construction and a headquarters, whose stocks (the pile, the stored soldiers the flag
  counts) change with every delivery. The buffs ask the rule `production.productAmount`, a function of its query, whose inputs
  are marked. The view counts its own changes: `ModifiersVersion` changes whenever an answer of `Effective` or `Flag` does
  (core.game's tables count their writes), and a mod's system that offers `ISacrificesView` first counts its own on top, so no
  view makes every building be compared after every tick; the check (`World.CheckRenderInputMarks`) throws on a buff that
  changed without the number.
- *Packages* (`TransportSystem`): the writes of the carrier, the flag and the cargo ship, and the added event. *Ships*
  (`NavySystem`): the writes of the state and the two remaining-work values, and the added event; the routes are compared
  every tick (few, and their ship lists are a public list). *Animals* (`ResourceSystem`): the writes of the next cell, the
  heading and the state, the start and end of a step, the added event; watched while a step runs; every animal after a build
  or a load. *Deposits*: the update list and the courses, as before.

`World.CheckRenderInputMarks` (for tests and debugging; it doubles the collection's work) makes every announcement compare the
entities it did not walk as well and throw at a difference: a source written without its mark, named with its tick and entity.
The stream proofs run with it on.

A world that stands still (the map editor's, `FeedTarget.Standing`) is drawn from its events alone: what the scene took after
a frame's ticks before (the military flags, the catapults, the goods' holders and sites' piles, the deposits' courses and
objects, the buoys' fires) is left out there, and the editor announces after each edit, so a placed building's door path and
a ship's state arrive.

Proof: `ReadModel/WorldStreamTests` rebuilds each group from the records alone and compares it after every tick with the
world's views, read as the drawing read them, with the host's fences on: every package's holder (`IPackageView`,
`IPackageCargoView`), every site and its pile (`IBuildingView.SiteStock`, the entrance flag's `IEntityView`), every
building's render inputs, its buffs (`IBuildingBuffsView`) and the military flag the original's rule makes of them
(`IBuildingView`, `IMilitaryBuildingView`, `IMilitaryQueries.IsOccupied`, `IFlagView`), every ship's inputs (`IShipView`) and
every route's fire (`IShipRouteView.Ships`), every animal's motion (`IMotionView`, the position the samples leave) and every
shown deposit's growth and removal counter (`IGrowthView`, bit for bit); a match ticked without any collection ends in the
same state hash. Every run checks the marks (`World.CheckRenderInputMarks`), and `ReadModel/RenderInputMarkTests` follows
the cases where a mark is easy to miss record by record: a match loaded from a save, a sacrifice of the carriers' and of the
production speed started and aborted, the buffs from a sacrifices view a mod's system offers (a finished guard house of a god
player, buffed while the view says so), a buff through a product rule a mod layers over core.game's, a territory taken from a
player in a tick, and the editor's edits (an animal and a building added, undone and done again). Light runs: steinfjord 600
ticks for the goods, the buildings, the animals and deposits; sown, harvested and
killed deposits over 1,300 ticks (9 course events for 3,099 steps of growth and removal); a sacrifice that buffs the start
castle, from its start to its end 6,000 ticks later; a ferry with a ship on the slipway over 400 ticks. The long ones
(`[Heavy]`) [known, the test machine, Debug], comparisons of packages / buildings / animals / deposits: steinfjord 9,000 ticks
(62,835 / 53,224 / 638,987 / 6,824,059), Ship Ahoi with a sea attack 9,000 ticks (724,414 / 587,683 / 1,379,255 / 9,499,203,
with 9,001 ship and 54,006 route comparisons; three buildings announced again under their id; 316 course events for 52,883
steps), C01 12,000 ticks (57,744 / 108,604 / 380,272 / 8,199,229), and goods over a sea street on Ship Ahoi (943 comparisons
of packages in a hold, one unloaded; a ship built on the slipway and launched, 3,368 ship comparisons). Not exercised by them:
a catapult's shot and a sinking ship. `AnnouncingAnUnchangedTickAnnouncesNothingAndAllocatesNothing` holds each announcing
system, and the whole collection after a tick, to no event and no allocation when nothing changed.
`Repository/ClientBoundaryTests` keeps the drawing off the world: `TheSettlersDrawingReadsOnlyTheRecords` the characters'
files (the settlers' and the ships'), `TheWorldsDrawingReadsOnlyTheRecords` the other groups' (`StreamedDrawing`:
`src/Sadk.Client/Goods/`, `Buildings/`, `Streets/`, `LivingMap/`, `Objects/`, `Particles/` and `WorldFeeds.cs`).

Timing [the remake's own]: an item's holder rule runs once per tick record, in the records' order, for the items a record
touched (before: once per frame with ticks for every package, from the world after the frame's last tick; the original runs it
every tick for every item), so at a high speed an item passes through each tick's state; a figure's held good and the turn of a
handover (`HeldChanged`, `DirectionHanded`) reach the settler feed within the record's goods step, after its settlers step
(before: after the frame's ticks); a site's pile is laid again when its stock or flag event arrives (before: compared every
frame); a military flag, a catapult's shot and a door path change with the record that carries them (before: after the frame's
ticks, the door path with the record that first found the flag in the world); a ship's clip, swell and slipway follow the
inputs each record carries (before: the view as the frame's last tick left it), a new ship's from the end of its record; an
animal's heading and death sink step once per tick record (before: once per frame, the heading caught up by at most 8
steps), and its pose goes to the character layer with the frame's last record, as before; only the animals with a new sample,
a heading still turning or a sink are walked per record; the growing and disappearing deposits'
objects and the buoys' fires are set with the frame's last record (before: after the frame's ticks), the buff emitters
likewise, from the inputs the records left; a sacrifice's movie is back-dated by the remaining ticks at its event's tick;
what a command in a gap changes comes with the gap's record. Cost [known, the test machine, Debug]: on Ship Ahoi at tick
2,500 a full announcement (the build's, a gap's) takes about 97 µs for 64 buildings (six buff tests each), 6 µs for 68
packages, under 1 µs for 1,120 deposits and 149 animals and for the routes; an event object per change. After a tick only the
marked and watched entities are compared ("The marks"). In Release on a save of the same map at tick 11,999, run for 3,000
ticks to 499 settlers and 151 buildings (164 walking settlers' samples a tick; the test machine's processor capped at 15 W
under other jobs' load; three runs each, back to back with the comparison of every entity they replaced, in parentheses), the
collection after a tick takes 0.34 to 0.58 ms (1.14 to 1.25 ms): the settlers' 0.25 to 0.42 ms (0.77 to 0.84), the
buildings' 0.05 to 0.08 ms (0.22 to 0.32), the packages' 4 to 11 µs (38 to 42), the animals' 15 to 28 µs (55 to 59); the
processor time of the whole run is 19.1 to 19.6 s (19.5 to 20.2), the checksum and state hash after it equal. What is left
grows with what moves and what follows a moving thing, not with the world.

**The interface's reads** [implemented]. The interface of a match (the base game's client, the main menu and
the presentation library: `Sadk.Client`, `Sadk.MainMenu`, `Sadk.Presentation`) reads no live world on the main thread. What
it shows of the world comes one of four ways, and each answer is plain data with no reference into the world, sized by what
is shown:

- *The tick records*, where an event already says it (the drawing, the pick list of what stands where, the overlays that
  exist, the minimap's dirty marks).
- *Values fixed for the match or taken at its set-up* (`Setup`, `Registry`, `Config<T>`, the map's name, type and start
  cells in `MapFacts`), and the *grid mirror* (`Map`).
- *A standing question* (`MatchContext.Watch`, `IMatchHost.Watch`, held through `WatchedAnswer<TQuery, TResult>`): answered by the thread that holds
  the world with every publication and read from the shown frame, for what is shown every frame. It is watched only while
  its panel shows, unless noted. The first answer comes with the frame after the question was asked; from then on the answer
  is the last published tick's.
- *A one-shot question* (`IMatchHost.Ask`, through `Questions`, `MenuSelection.Ask` or `MatchContext.Ask`): answered between
  two ticks, its continuation runs on the main thread with a later frame, in the order asked. For what is read when
  something opens or on a click.

Where no simulation thread runs (`thread=false`, the tests' synchronous driver, the map editor's still world, the match's
set-up before its thread starts) a question is answered at once, so the interface behaves as one that reads directly. A
function of the interface that takes a view of the live world is marked `[ReadsWorld]` and is called only from a question's
`Answer`, from another marked function or from the set-up; `ClientBoundaryTests.TheInterfaceReadsNoLiveWorld` compiles the
three projects and fails on a read anywhere else (a `View`, `TryGet` or `Query` of the world, a member of a live view, a
question answered by hand, a call of a marked function). At run time the sealed facade and, with the fences, the pinned
thread guard refuse the same reads (§4.3, §10).

*Mods* [implemented]. A mod's code on the main thread keeps the same rule, and `MatchContext.World` /
`IMatchHost.World` are the same sealed facade: the fixed values, the grid mirror, the roster (`MatchContext.Players`), the
map's facts and the events are read at once; anything else is a question (`MatchContext.Ask` with a function of the world or
a query type, `MenuSelection.Ask` from a selection action, a standing `MatchContext.Watch`), and an info box's content is read
by its `BoxContent.Read` on the simulation's thread. A read that is not routed throws and
names the replacement (`src/Sdk/api/breaking.md`, 0.4.0). `ClientBoundaryTests.TheModsInterfaceCodeReadsNoLiveWorld` holds
the shipped mods and the test mods to it, outside their types of the simulation's side (systems, rule layers, pieces,
commands, component states), which run on the simulation's thread. Of the shipped mods, the first person's wall test reads
the grid mirror, and the readers of Fleet, GarrisonSlots and WarehouseBan already ran on the simulation's thread and carry `[ReadsWorld]`.

*The selection and its info box* [implemented; `QueryTests.AClickSelectsAndItsBoxIsReadOnTheSimulationThread`]. The
menu selection (`MenuSelection`) reads nothing of the live world on the main thread. What it needs of the world is worked out
by the thread that holds the world with a copy of the selection (`MenuSelection.Reader`, loaded with the question's
`SelectionState`), whose `World` is the live world: there the boxes' and the actions' reading functions run, the base game's
and a mod's alike (`IInfoBox.Actions`, `IInfoBox.Keeps`, `SelectionAction.Availability`, `SelectionAction.Shown`,
the presentation rules `selection.box` and `selection.actions` (`SelectionDecisions`); all marked `[ReadsWorld]`). The answers are plain data:

| Question | Kind | Answer | When the main thread has it |
|---|---|---|---|
| a world click (`SelectionPickQuery`) | one-shot | `SelectionPick`: the selection the click makes with and without the building on the cell being drawn (the main thread knows what is drawn), each a `SelectionChoice` (target, kind, buttons) | the frame after the click; the click's continuation then selects or begins a placement (`BuildController.Click`) |
| a selection from outside, a kind set (`SelectionRefreshQuery`, `SelectionKindQuery`) | one-shot | `SelectionChoice` | the frame after; a set kind stands at once, its buttons follow |
| the selection's test every frame (`SelectionFactsQuery`) | standing, while something is selected | `SelectionFacts`: the object exists, the box keeps it, the buttons' shown actions and availability, what the selection becomes when the box lets go or chooses again | every frame; the first a frame after the selection changed |
| the shown box's content (`BoxContentQuery`) | standing, while the box is shown | the box's `BoxContent` (a class per box: `FlagBoxContent`, `ProductionBoxContent`, `DepotBoxContent`, `MilitaryShown`, `ShipShown`, …), filled again into the frame slot's object | every frame; a box opens, and follows another object, a frame after the selection |
| an action's step that needs the world (`MenuSelection.Ask`: destroy, remove flag, retreat, start sacrifice, begin a street) | one-shot | the tested value | the frame after the press; the command goes out with the answer |

A selection waiting for an answer is not tested (the facts would be of a selection about to be replaced), and an answer asked
before the selection moved on (another click, a reset) is dropped. An info box is two classes: its content, read on the
simulation's thread (`BoxContent.Read`, then the mods' content readers, `BoxExtension.Read` of `InfoBoxes.Extensions`), and its shown part on the
main thread (`InfoBoxPart`, which builds and writes its members from `Shown`); a mod's own data travels in the content
(`BoxContent.Extra<T>()`). Without a simulation thread (`thread=false`, the tests' synchronous driver, the map editor's still
world) every one of these is answered at once, so a click has selected when its call returns. The street mode's test of its
start flag is a standing question (`FlagOwnerAt`).

*The rest of the interface* [implemented]. What each read of the world became:

| Shown | Was | Is | When the main thread has it |
|---|---|---|---|
| the players of the match (names, colours, tribes, teams, victory states: the statistics' rows, the diplomacy page, the sacrifice targets, the goods bar's tribe, the quest log's difficulty, the avatars, the match's outcome, the build menu's tribe) | the players view, read where shown | `PlayerRoster`, one standing question for the whole match (`MatchContext.Players`), and `MapFacts` | the last published tick's |
| the tooltip under the pointer | `HoverTipRules.For` over the views, every frame | standing `HoverQuestion` (the cell, the hits made from what is drawn) while the pointer is on an explored cell and nothing is paused; `HoverAnswer` holds the tip with and without the candidate building being drawn, the main thread picks by what it draws | a frame after the pointer reached the cell; until then the shown tip stays |
| what the pointer hits (the click's and the tip's `WorldHits`) | the views of the hit entities (owner, cell, fog) | the pick list from the records (`MapObjectPickList.TryBuilding`) and the grid mirror; the question tests on the simulation's thread that a hit entity still exists | at once |
| a selection's ring and a ship's path marks | the views, every frame | standing `SelectionMarksQuery` while something that has marks is selected (`SelectionMarks`) | a frame after the selection; the marks of the selection before stay until then |
| the statistics panel's pages | the statistics view, the players, the buildings, every refresh | one standing `StatisticsQuestion` while the panel is visible, for the shown page only (`StatisticsShown`: the curves of the shown category, the goods' balances, the chosen goods' histories, the building rows); asked anew when the page or a curve's switch changes | a frame after the panel opened or the page changed (the page shows its last values until then) |
| a click on a statistics building row | the nearest building, read at once | one-shot `NearestBuildingPlace` | the camera moves a frame later |
| the settings panel (distribution, priorities, arrangement) | the player's settings, read when opened and after each change | one-shot `PlayerSettingsQuestion` when the panel opens; the panel keeps a plain copy and writes the player's own changes into it as it sends the commands | the panel opens a frame after the press |
| the sacrifice bar | the sacrifices view and each building's owner, every frame | standing `SacrificeBarQuestion` for the whole match (the bar always shows); the bar draws from its own copy (`SacrificeBarFrame`) | the last published tick's |
| the info overlays | every shown overlay's building, soldier or fight, every frame | the overlays are made and removed by the records (`BuildingAdded`, `SoldierFightLinkChanged`, `EntityAdded`, `EntityRemoved`); one standing `OverlayQuestion` for the whole match whose wanted set is the overlays on the screen and every fight (`OverlayWanted`, swapped when it changes), answered with `OverlayContent` | an overlay's content a frame after it began to show (it fades in from nothing); a fight's overlay is placed with its first answer |
| the overlays of a loaded world | a walk of the world at set-up | one-shot `OverlaySeedQuery` at set-up | at once (the set-up) |
| the music's state | the contacts and the fight list, every frame | standing `MusicQuestion` for the whole match (`MusicFacts`) | the last published tick's |
| the minimap's ships and fights | all ships and fights, once per tick | standing `MinimapSymbolsQuestion` for as long as the minimap stands | the last published tick's |
| the minimap's object overlay | all buildings and their chests at a capture | one-shot `MinimapObjectsQuery` per capture, one at a time | the overlay is painted a frame after the capture's mask and territory |
| the build menu's locked types (`menu.lockBuilding`) | the map script's view when the menu is built | standing `LockedBuildingsQuestion` for the whole match: the menu opens with a click, at once, so the locks are kept ready | the last published tick's |
| the build overlay's "no active player" test | the players view per cell | the roster | at once |
| a click on a good button (focus its unit) | `GoodButtonRules.TryResolveCell`, at once | one-shot `GoodButtonCellQuery` | the camera jumps a frame later |
| the soldier's rich tip | the soldier's view when the tip opens | one-shot `SoldierTipQuery`; the tip is made at once and shows nothing until the answer | a frame after the tip opened |
| the UI automation's pointers at a settler or ship (`--script`) | the first matching entity, at once | one-shot through `MenuSelection.Ask`; the step's click follows the answer | a frame later |
| the save's file name | the world's map name | `MapFacts.Name` (`CurrentMatch.MapInfo`) | at once |

**Nothing flows back**. Publishing and queries run on the thread that holds the world between two ticks; with the fences on
(`SimHostOptions.Fences`) a query that draws a random number or takes an id throws. The profile's `STATS` line has `publish`
(the simulation thread's time per frame for the publications: the standing queries' answers).

## 5. The event stream

### 5.1 Types [draft]

Identity: the original's 64-bit unique ids (`NLogic::Unique`, MR §2.6) for everything that has one, so map objects,
deposits, doodads, flags, buildings, settlers and ships already carry the identity the architecture asks for
([binding] §5). Presentation sub-objects (a buoy at either end of a route, a fire point, a pile slot) are
`(EntityId, subIndex)`, never new simulation ids.

| Group | Events (payload) | Replaces in the original |
|---|---|---|
| world | `WorldBuildBegin/End`, `LoadRebuildBegin/End` (bracket around the re-sent "added" events after a load) | callback slots +0x00, +0x04 |
| entities | `EntityAdded(id, kind, type, owner, cell, finePos, reason)` with reason Placed, Loaded, TypeChanged, Transferred, Spawned; `EntityRemoved(id, kind, reason, info)` with `info` = cell, fine position, type, owner, `leavesRemains`, `destroyed` | the 34 add / remove slots (buildings, flags, settlers, streets, deposits, animals, packages, remains, doodads, ships, harbours, routes, projectiles, sacrifices, chests, spawn points) |
| state | `EntityTurned(id, kind, direction?)` (the remake's own: the direction a map or a mod gives an object, `EntityAdded.Direction` when it appears with one), `UpgradeStarted(building, targetType)`, `UpgradeCancelled`, `StreetUpgraded`, `DepositShown`, `DepositDepleted(id, depletedTicks)`, `SettlerPathChanged(id)`, `PackagePile(id, flag, attached)`, `ChestOpened(id, player)`, `HarbourLinked(harbour, flag, owner)`, `FightChanged(id)`, `CarriedPackageChanged(settler)`, `ActionTimerStarted(entity, kind, totalTicks)`, `EntityStateChanged(entity, state)`; what the render objects read every tick, announced after the tick where it changed (§4.4): `SettlerRenderInputsChanged`, `PackageHolderChanged(package, holder)`, `SiteStockChanged(building, goods)`, `BuildingRenderInputsChanged(building, inputs)`, `ShipRenderInputsChanged(ship, inputs)`, `ShipRouteServedChanged(route, served)`, `DepositGrowthChanged(deposit, growth, growthPerTick, depletedTicks, depletedPerTick)` | slots +0x10..+0x14, +0x44..+0x50, +0x5c, +0x60..+0x6c, +0xc8..+0xd0; the per-tick polling of action timers and states |
| one-shot | `Strike(attacker, target)`, `ProjectileLaunched(id, kind, source, target, launchTick, impactTick)`, `ProjectileEnded(id, impact)`, `SpawnTriggered(id)`, `SacrificeEffect(kind, subject)`, `SacrificeState(building, state)` | slots +0x30, +0x98, +0x9c, +0xa0..+0xc4, +0xdc |
| map | `MapChanged(layer, rect, player)`, layer = Heights, Patterns, Territory, Exploration, ConstructionFlags, GroundResources, Reinitialised; one merged rectangle per layer, player and tick | `NMap::CallbackReceiver`; **new**: territory with a rectangle (the original rebuilds all borders), construction flags (the original recomputes the build overlay per frame) |
| players | `PlayerAdded/Renamed/Removed`, `MessagePosted(player, messageKey, type, args, cell?)`, `MessagesLoaded(player, messages)`, `QuestChanged(slot)`, `StatisticsSampled(player)`, `PlayerDefeated(index)`, `MatchDecided(winners)` | player table notifications; message and statistics listeners; the victory code's local-player branches |
| session | `SpeedChanged(speed)`, `CommandResolved(sender, commandType, result)` | the speed command's local effects; the executors' direct calls into the local street placement mode (GC §3.4) |
| script UI | `ScriptUi(player or all, request)`: book pages, tutorial page, minimap symbol, letter, action override, cinematic pages, particle at a cell, lock-map refresh | the UI-only `menu.*`, `ui.*`, `gfx.*` calls of map scripts ([lua.md](lua.md) §6) |
| services | `ChestClaimed(chest, player, value)`, `MatchDecided` | the referee's ClaimChest and FinishGame, the campaign progress and profile writes |
| loading | `LoadProgress(step, of)` | the ten "Finalizing world" progress steps; the simulation never draws a frame |

As built (sadk-remake, 2026-10-16): `type` is the registry entry itself, not a key string; `EntityKind` and the map
layers are open names, so a mod adds kinds and layers without touching the engine; `EntityAdded` and `EntityRemoved`
can be subclassed, and a sea route's added event (`ShipRouteAdded`) also carries its path and whether both harbours
are linked. `PlayerAdded` carries the slot kind; a computer's name change at the start is `PlayerRenamed`, and the
name is a text key (`<tribe>_AI_<level>_<slot>`), so the simulation does not depend on the language. An empty world
also emits `WorldBuildBegin` and `WorldBuildEnd`.

Settlers as built (sadk-remake a2bd808): `SettlerPathChanged` is emitted at the start of a walk and at a step on a
changed path, where the original calls callback slot +0x5c (a street step never reports one: `StreetPath +0x48` is
always 0 in the original, SJ §3.8.5, so a replan raises no event either); `ActionTimerStarted`, `EntityStateChanged` and
`CarriedPackageChanged` replace the scene's per-tick polling of timers, states and carried goods. `EntityRemoved`
carries a `RemoveReason` (`Entered`, `Died`) and, for a settler that entered a building, `Into` (that building). A
settler's `EntityAdded` comes before the `LeaveBuilding` walk its constructor starts, with no step between, and is followed by
its state (`EntityStateChanged`, also the state 1 it is made in, which no change announces). `Died` is emitted when the settler
is erased, one tick after it reached state 6 (SJ §3.3). `SettlerRenderInputsChanged` follows the tick's systems for every
settler whose render inputs changed, and a `SettlerPathChanged` again for a settler whose walk's cells the tick changed after its
change (§4.4, "The settlers from the change stream").

Living map as built (sadk-remake 514d96c): the engine holds the event types (`LivingMap.cs`). `DepositShown(id, type,
cell, finePos, reason, growth)` is the deposit's `EntityAdded`, emitted where the original raises "deposit shown"
(sowing, a deposit made full, a load with growth ≥ 0, MR §5.3): a deposit planted but not yet sown is not announced,
and a field sown anew is shown again with its new growth. `DepositDepleted(id, depletedTicks)` comes from the marking
(growth ≥ 0), `SpawnTriggered(id)` from both spawn kinds. An animal's `EntityRemoved` carries `Obstructed` (erased
under a new building, MR §3.10) or `Destroyed` (a hunt abort).

Messages as built (sadk-remake cc12218): `MessagePosted` carries the original's three posting rules as flags.
`Refresh` is "post or refresh" (`PlayerMessages_SendOrRefreshToPlayer` S 005c0270): a listed message of the same type,
key and argument whose cell lies at a hex distance below `RefreshDistance` only has its time reset to 600 (S 005c0230),
the first match oldest first; `RefreshDistance` is 1 for every poster except the geologist's find, which passes 7
(S 0077b2f0). `UnlessPending` is "post unless pending" (`NotifyLostTerritory` S 006797f0: nothing posted, nothing
reset), and `MatchKeyOnly` leaves the argument out of the match (`Messages::FindMatching` S 005c1fd0 instead of
`FindMatchingWithArg` S 005c1e40). `MessagesLoaded(player, messages)` comes inside the load's re-announcement and
restores a player's list as the save holds it, with no sound and no minimap symbol (`Messages::Load` S 005c2520 pushes
without the listener).

`SimEvent` is an open base record: a mod's component emits its own event types, and the presentation maps event
types to handlers, so a mod brings render and audio behaviour for its own events ([mods.md](mods.md) §8.2).

### 5.2 Order and consumption [draft]

- Events are appended in emission order: the commands of the boundary first, then the subsystems in the fixed tick
  order (LC §4.2), then `onLogicTick`. Each carries `(tick, seq)`. A removal and a re-creation inside one tick (an
  upgrade's completion: "removed" with the building flagged destroyed, then "added", RE §3.9) keep that order.
- The presentation consumes after the tick, never inside it. Subscribers run in registration order, but none may depend
  on another's order (the original orders receivers by heap address, LC §8).
- Simulation code may handle events inside the tick [implemented, sadk-remake 1cb6bec]: `World.On<T>(owner, handler)`
  (`SimSystem.On<T>` in a system's `Start`, which runs in the system order for a new and a loaded world alike). A
  command's events reach the handlers right after the command (`World.Execute`, in a tick or in the gap before one), a
  system's right after its `Update` and before the next system (`World.UpdateSystems`); in emission order, one event's
  handlers in subscription order (their systems' order), a handler of a type receiving the types derived from it too
  (`EventDispatcher`, which also serves the main thread's `MatchContext.Events`); the events a handler emits in the same
  pass. The build's events reach no handler.
  A handler runs between systems, never inside one, so it may change the world; the order is the same on every machine.
  Nothing is held across a tick, so saves carry nothing new, and a world without handlers ticks byte-identically (the
  base game registers none). This is how mods react to the game (mods.md §14.1).
- What a listener receives never depends on whether anyone else listens, and nothing about events enters the checksum or
  the save. A moment that happens often makes its event only while it is wanted [implemented, 0.4.0]
  (`World.Wants<T>`: a handler of the world for the type or a base type of it, or an interest declared in `World.Interest`
  from any thread: the main thread's `MatchEvents.On<T>` declares its handler's type, a record consumer `MatchEvents.Want<T>`,
  a tool or a test `World.Interest.Want<T>`); a base match then makes none, and its tick records carry what they carried.
  Such a moment's doc comment says "made while wanted" (docs/remake/mod-api.md M5).
- An event and the array of a tick's events (`TickRecord.Events`) are immutable once published and live as long as anyone
  keeps them: the presentation reads them in the frame that receives the record, and a mod may keep an event
  (`MatchEvents.On<T>`) or a whole record (`MatchEvents.OnRecord`, `OnFrame`) for as long as it likes. So the host pools
  neither, unlike the motion arrays (valid through the receiving frame and the next, §4.3). They are the larger part of
  the tick thread's garbage: on a late 1,024 × 1,024 match (tick 300,000) 306 events a tick, 11.5 KB of event objects and
  2.5 KB of the tick's array of 24.0 KB a tick; on a late Ship Ahoi 1.2 and 0.3 KB of 3.3 KB (headless `world --census
  --gc`, 2026-12-20).
- After a load the simulation publishes `LoadRebuildBegin`, an `EntityAdded(reason = Loaded)` for every entity in
  the original's post-load order (SF §3.6: buildings, remains and orders, flags and streets, the navy, ..., chests,
  then spawn points; a fresh map has only navy routes and harbours, deposits with growth ≥ 0, animals, doodads and
  spawn points), `MapChanged(Reinitialised)` per layer and `LoadRebuildEnd`. The presentation builds
  its mirror the same way for a new game and a load: one code path.

## 6. Views and motion samples

### 6.1 Read-only views [draft]

```csharp
public interface IWorldView
{
    int Tick { get; }
    IMapView Map { get; }          // heights, patterns, territory, exploration(player), constructionFlags(player),
                                   // grid states, ground resources, water level
    IPlayersView Players { get; }  // colour, tribe, team, spotted / reached, stocks, quests, victory progress
    bool TryGet<TView>(EntityId id, out TView view) where TView : IEntityView;
    void Query(EntityKind kind, RectI cells, ICollection<EntityId> into);   // ordered by id
    IQueries Queries { get; }      // pure queries for the UI
}
```

As built (sadk-remake, 2026-10-16): `IWorldView` has `Map` (`IMapView`: sizes, water level, spans of heights,
patterns, grid states and territory, per-cell resources, exploration, continents, construction flags and the five
object layers), `TryGet` and `Query` (ordered by id), and `Rules` (the resolved game rules, [mods.md](mods.md) §14
item 7). The players stay core.game's view (`PlayerTable`); the engine reads them only through small interfaces it
declares, such as `IPlayerContactsView` (`Sadk.Engine/Simulation/PlayerViews.cs`), which the engine's match audio
uses for the tribe music and the battle music [implemented, sadk-remake bed9379]. `IQueries` is not built yet.

Entity views are component-shaped (`IConstructionView`, `IHitpointsView`, `IProductionView`, `IMovementView`,
`IActionTimerView`, `IMilitaryFlagView`, `IGrowthView`, ...), so a mod's component adds its own view interface and
the panels and render kinds ask for capabilities, not types ([binding] architecture §5). As built (sadk-remake
514d96c): `IGrowthView` (growth and removal counter) and `IMotionView` (the last motion sample) are engine
interfaces.

**`IQueries` rules**: own scratch buffers (the original shares A* instances, the visited grid and flood-fill marks
inside flags between the simulation and the street preview, MR §2.8, §2.9), no random draw, and **no lazy filling
of a cache the checksum covers** (street-net path costs, attack path lengths; LC §3.6). The original already needed
this once: the action panel turns the path-cost cache off around one availability query (`cacheDisabled`,
streets-transport §2.1); the remake makes it structural.

**Stale caches stay stale**: several original queries read per-player caches recounted every 22 ticks
(`pl_getGoodAmount`, building and construction counts; LR notes). Views that the simulation's behaviour depends on
(script bindings, AI) read the same caches; presentation panels may read the live values.

### 6.2 Motion samples [draft]

```csharp
public readonly record struct MotionSample(
    EntityId Id,
    FinePos  From,       // logic position at the start of the current step
    FinePos  To,         // target of the step (From when not moving)
    float    Progress,   // the interpolator's progress; -1 = not moving (SJ §3.8.1)
    EntityId Street,     // street walked, for the route spline (RE §3.10); None = free walk
    byte     Heading,    // hex direction of the step
    byte     Flags);     // swimming, aboard, dying, ...
```

As built (sadk-remake a2bd808): `TickRecord.Motion` holds the samples taken after each tick from the systems that
implement `IMotionSource`, in tick order (`World.CollectMotion`). A `MotionSample` carries the from and to fine
positions, the progress, the street, the heading and the flags `FineMode`, `Queued`, `Aboard` and `Dying`. `Street` is
the street the settler serves (`CurrentStreet`), not the street of the leg it walks; which one the route spline needs
is open (§11 item 4). While its step runs, a settler's sample carries its rough path's cell count, the index of the cell it
walks to and the path's two ends (`PathCount`, `PathIndex`, `PathStart`, `PathTarget`: the street path in street mode, else the
free path, `SettlerMovement +0x44`), which `StepAlongSpline` S 006c4d90 and `SetPath` S 006c5160 read [implemented, P3-1a]. A
sample also carries the settler's logic `Cell` (`SettlerMovement +0x128`; the original's
movement +0x04 explored test, S 006c57b0, reads it) [implemented, sadk-remake 9fb619f]; other sources leave it None.
The presentation builds each street's route spline itself and walks a step along it as `StepAlongSpline` S 006c4d90
does ([animation-models.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/animation-models.md) §3.19). Animals publish the same types: `MotionSample`,
`MotionFlags` and `EntityStateChanged` are
defined once in the engine (`Motion.cs`, `EntityStateEvents.cs`) for settlers and animals (sadk-remake 514d96c). An animal's
sample is in a record after it appears, while it walks and when it stopped or changed otherwise; one at rest sends none
[implemented, P3-1b].
The ships' samples carry the position, the step and the heading as the settlers' do.

The simulation publishes **logic** values only: what it stores and saves. The presentation turns them into world
positions per tick (route spline, height snap, evade offset, boat bobbing) and keeps `prev` / `current` per object,
the original's split (RE §3.10, AM §3.17, §3.18). Only entities that moved or changed are in a frame. On
`EntityAdded`, `prev = current = sample` (no glide from the origin). What a settler's render logic reads of
its settler besides the motion comes as `SettlerRenderInputsChanged` (§4.4) [implemented, P3-1a]. Other state that the scene
follows per tick without moving (construction progress, growth, `depletedTicks`, hit-point ratio, military flag, a ship's
remaining work) comes as events where it changes (§4.4, "The world's drawing from the change stream") [implemented, P3-1b]
and is kept with a `prev` value where the original interpolates (the construction plane, growth fades).

Animation choice remains a presentation rule over simulation state (AM §3.9: action timer kind → slot; keys from
the carried good, profession, workplace, tribe). The simulation never waits for an animation (AM §8); every duration
it needs is registry data ([mods.md](mods.md) §8.3).

### 6.3 Presentation hints that are simulation state

Values the original draws from the **simulation** generator and only displays stay simulation state, read from
views [known, sources as cited]: the deposit display position (`Deposit::ctor_AtCell`, one draw per deposit, MR
§3.9), randomised walking paths (SJ §3.8.3), the soldier's alternative work clip length (`attackWaitTime + rnd %
10`, SJ §8), carrier parking spots (SJ §3.8.6), sow patterns (MR §3.9), and `lookAtPos` (hashed, SJ §8).

### 6.4 The settler core as built [implemented, sadk-remake a2bd808]

- **Services**: the settler services and job interfaces are named services (`[Service]`, `World.Service<T>()`, mod-api.md
  M2), asked once at the start: core.game's systems serve them unless a mod's system that implements one replaces them.
- **Debug command** `core.game.debug.spawnsettlers`: no original id; refused in a session that has a game seed.
- **Measured** in the remake's tests, against SJ: ticks per cell on flat ground 18, 17, 17, 17, 18, 17, 17, 17; fine
  steps 5, 4, 4; factor 0.8: 22, 22, 21, 22, 21, 22; 0.6: 29, 29, 29, 28, 29, 29; 0.4: 44, 43, 43, 43, 43, 43; downhill
  and water as flat (all as SJ §3.8.1). A 0.4 cell after flat cells on `MP_2P_steinfjord` took 41 ticks: the carry-over
  of a faster cell can end a slower one early (SJ §3.8.1).
- **Measured, going home**: a homeless settler's strays start at tick 3 + 19k, exactly 27 strays with 27 random draws;
  dying starts at tick 515, the skeleton appears at 529, state 6 at 543, the settler is erased at 544 (`Died`). A
  soldier with 3 hit points dies after 3 strays. A settler that reaches its home is in state 2 at tick 39 and erased at
  40 (`Entered`, with `Into`). The stray count matches SJ §3.4, the dying times SJ §3.2 (dying time 28, skeleton
  after 14) and the removal ticks SJ §3.3.

### 6.5 The street net as built [implemented, sadk-remake fb451d1]

- **Seams**: the village, the settlers and the transport plug into the street net through `IStreetNetHooks`
  (registered with `AddHooks`). Without them nobody carries, nothing is ordered and no building blocks a flag's
  removal. `FlagQueue` is null when no navy is loaded. `StreetType` is an engine type.
- **First carrier**: a street orders its first carrier of the good whose `GoodRulesDef.StreetCarrier` is set
  (`good_helper`); the data stage attaches that rule (§6.7).
- **Scripted sessions**: `Sadk.Headless world --commands=<file>` runs one command per line (tick, command id, the
  fields as JSON) and can log the session; the match mode replays such a log (`replay=`).
- **Measured**: an 18-command script starting at the castle flag (46, 55) built 6 streets and 7 flags, the split at
  (49, 55) included; its replay gave 128 net-tick checksums, none of which differed.

### 6.6 The living map as built [implemented, sadk-remake 514d96c]

- **Presentation**: `AnimalFeed` takes the animals from the motion samples. The render type is the animal type's
  `gfxName`; it plays Walk while moving, Stand1 or Stand2 at rest (chosen from a private presentation stream seeded
  0x5432ACE0, §8), and Dying once. `DepositGrowth` scales a tree by (min(1, 3g), g, min(1, 3g)), raises a field's
  wheat by g and sinks a disappearing deposit by `depletedTicks / 20`; `growthWidth` and `growthHeight` come from
  `visuals/map-objects.xml`.
- **Ambients**: the original's ambient sound emitters and swarms are presentation only (the swarms are dormant,
  `../sim/ambient-swarms.md`), so the living map simulates nothing for them.
- **Measured**: 20 maps run for 2000 ticks, twice, gave equal state hashes; about 0.4 ms per tick on average
  (noisy).

### 6.7 Transport as built [implemented, sadk-remake a9f6762]

- **The original's good rules**: `GoodRulesDef.AttachOriginalRules` attaches, in `core.game`'s data stage, the rules
  to `corn`, `wood`, `stone`, `good_helper` and `fish` by the literal ids the executable compares (each with its
  address: VB §8, MR §3.8). The registry fingerprint changed with it from 22926df0 to 142868c8.
- **Checksum**: the layout of `CarrierMovies` and of the three subsystem bytes is the remake's own.
- **Read as inferred** (the original's code not followed to the end): a claimed package that is not carried is
  released, not discarded, by `ISettlerTransport.DiscardPackage`; a free package in a carrier's hands heads for the
  flag at his `RouteTarget`. **Not yet**: the trimming in `AssignToStreet`.
- **Measured** (`MP_2P_steinfjord`): a woodcutter site at (46, 60) with a street of 5 cells, (46, 59) to the castle
  flag (46, 55), length 10. Tick 0 the street orders a carrier, 1 he is linked, 11 and 22 packages are created at the
  castle, 80 the carrier stands at the street's middle, 120 the first package leaves a flag, 238 and 486 planks are
  delivered. A blocked carrier (blocked from tick 120) got `!flag blocked` at 1791 and 3591 (1,671 ticks after his
  first try, then every 1,800) and gave up at 3601, 3,481 ticks after it (ST §3.9: the message every 180 failed
  tries, the give-up past 360). A free package on a site flag was assigned to the castle at tick 85 and delivered by
  244.

### 6.8 Construction and production as built [implemented, sadk-remake 3adb8f5]

- **Measured, reference for a live check against the original**: from the command to `!Building constructed` takes
  about 668 ticks for a woodcutter 4 cells from the castle. In the remake (`MP_2P_steinfjord`, placed at tick 0 at
  (46, 60), a street of length 10 to the castle flag): builder at 2, carrier 12, helpers 22 and 33, completed 668,
  worker 769. Test session: first package 22, first delivery 257, first stroke 277, completion 666.
- **Measured, float32 construction** (VB §8): with transport, a pause after 120 strokes gives 4 requests on continue
  (`remainingB` = 0.5000005); 121 strokes per unit; completion on the drop below 0 (main total 4: stroke 480, the
  117th of the 4th unit).
- **Statistics** are in the remake's state hash only; the original's checksum has no statistics section (`ComputeChecksum` S 00784080).
- **Open**: the AI hooks; save and load (the checksum is written in `StoreForChecksum` order, without section
  tags); `ConstructionChanged` is raised per stroke. The military, the barracks, the sacrifices, the upgrades, the
  gatherer and specialist jobs, the navy and the catapult followed (§6.9 to §6.15).

### 6.9 The military as built [implemented, sadk-remake 848852d]

- **Measured** (`MP_2P_steinfjord`, command script `attack.commands`, the same in two runs): the guard house is
  completed at tick 1147; claymores are ordered at 1155 and spawned at 1176; the first soldier is present at 1352
  (the territory becomes active), the second at 1373; the attack at 1400 posts `!You are under attack!`; the enemy
  castle spawns its 10 stocked soldiers at 1410; the first strikes fall at 1686; `!attack failed` and
  `!attack averted` at 1785; the attacker dies at 1815, the fight is deleted at 1986 and the guard house is refilled
  at 2003.
- **Kept from the original**: the paired-type comparison that is always false, attacks on own and
  allied buildings, the double kill credit of an overkill (MI).
- **Crash guards**, where the original reads unchecked: an allocation index of −1; an empty attacker
  list or no path in the gathering and origin steps; an undefined level in `ConquerBuilding`. Kill credit goes only to
  valid slots.
- **Removal reasons**: a captured building leaves with `Transferred`, one destroyed by a catapult with `Destroyed`.
- **Views for the attack menu and the music** [implemented, sadk-remake 8f20eb9, cc0b7e4]: `IFightView` has `Active`,
  `StartCountdown` and `CountByKind` (the fight box and actions 11 / 12); `IAttackQueries.AvailableAttackers`
  (`GetAvailableAttackers` S 00575dc0, with its transient cache) and the per-kind count of
  `Military_CountAttackersByKind` S 00575fd0 (with `GetAttackAvailability` S 005759f0; military §3.5) feed the attack
  slider's labels; the remake's callers all use the transient cache, and the persistent one the computer player's
  caller passes (S 0059e930) is forwarded once the AI's attack half is built ([TODO] S 005a0dd0); the engine view `IFightListView`
  answers `FightList::IsPlayerInvolved` S 00573ad0 for the battle music. The attack count keeps the original's x87 rounding in the slider and in both dispatches, `(int)(float)((float)(n·f) + 0.5f)`, not a
  double-precision product ([military.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/military.md)): the two differ at some fractions.
- **Views for the presentation** [implemented, sadk-remake 9fb619f, b4dbe0c]: `ISoldierView.Opponent` (a standing
  soldier faces it, `CharacterSoldier::Update` S 006c7f80 / `FaceEntity` S 006c7b10) and `IsPresentInBuilding`
  (S 00658f90, the soldier's inside flag); `IMilitaryBuildingView.CatapultFireStamp` (`NVillage::Catapult +0x18`, the
  shot sound).
- **Open**: capture (built, not yet exercised in a run); `FindOrderForSoldier`; the AI hooks; the hook of the heal
  sacrifice 1003. The catapult is in §6.15; the sea branches, the soldiers' ship states and order category 6 are
  in §6.14.

### 6.10 Barracks, statistics and victory as built [implemented, sadk-remake 6860305]

- **Measured**: the barracks trains one soldier per 333-tick cycle. The statistics series are sampled at ticks 0,
  600, 1200 (series 0 and 7), 1 and 601 (3 and 5), 2 (1), 3 (2 and 4) and 4 (6), at most 960 samples per series
  (PV §3.11). The two live victory cases of PV §3.7 replay with the original's `stateTime` (246, 146, 246, 0 and 277,
  277, 177, 0). `0x2002B` eliminates and declares the winner in the same tick.
- **The victory state** is saved in the remake's extension [implemented, sadk-remake 8d0b24a] (§9.1); the original
  loses it on load.
- **`!DEFEAT`** [implemented, sadk-remake 2509f83]: posted only in a network match, as the original's
  `VictoryConditions::CheckPlayerEliminated` S 00535b90 does through `NComm_Manager_IsRole0` S 004083d0, and only for
  an eliminated player of kind 3 (PV). The session's mode is `MatchSetup.Network` (setup form 3, `CommandLog`
  format 3; forms 1 and 2 are still read); offline campaign maps post no `!DEFEAT`. The original saves the letter
  as its composed, localised text (S 00535b90, S 005c05b0; PV §3.6.1), so the message carries
  `MessagePosted.TextFormat` (`VictorySystem.DefeatLetterFormat`, `"{0}: {1} ({2})"`): the message store composes
  the text in the local language and keeps the result as the message's key with an empty argument, so a save holds
  the composed string as the original's does.
- **Victory mode 5 and the quest-0 slot** are built with the map-script host (§6.18).
- **Open**: `FinishGame` and the profile write. `Player::Update` is in §6.15.

### 6.11 Sacrifices as built [implemented, sadk-remake 322de69]

- **Measured** (QS §3.2.5 to §3.2.8): carriers ×3, production ×0.75, the own damage bonus 1.4, armour 1.2, the worker
  pause aimed at the enemy with divisor 1/3 (effective 3.0); a workshop's 333-tick cycle becomes 250 under
  `sacrifice_prodSpeed` (ceil(333 × 0.75)); the territory expansion range grows by 5; the sacrifice is removed exactly
  at start + duration.
- **Seams**: the effect event is `SacrificeEffectApplied`; `Building.TerritoryBonus` is cached and pushed after each
  territory rebuild.
- **Lua**: `sacrifice_execute` runs through `ISacrificeScript` (§6.18); the cinematics' `EndCinematic` is the command
  `core.game.cinematicfinished`. The save sections are written (§9.1) but no whole-world round trip exercises a
  sacrifice yet.
- **Effects** ([renderer.md](renderer.md) §16.1): the sacrifice movies and the building buffs [implemented,
  sadk-remake 5281ab9].
- **The blessing of the fields** (QS): the original doubles only the good `corn` (the literal compare at S 00661c6f in
  `GetEntryWithModifiers` S 00661c50, `ApplyAmountDoubling` S 00663450 while flag 12 is above 0), so the Bavarian
  `farmBav` gives 4 instead of 2 per harvest and the Egyptian `farmClay` (`egyptCorn`) stays at 1. [original-bug] core.game
  doubles every farm's grain; the decision is the game rule `production.productAmount` (`CoreGameProductAmount`,
  [mods.md](mods.md) §14 item 7). Measured on `MP_2P_fata_morgana`: original Bavarian 2 → 4, Egyptian 1 → 1;
  core.game Bavarian 2 → 4, Egyptian 1 → 2.
- **Grouped goods**: sacrifice sites receive grouped goods only as entries of `InitFromTribe` S 005c1370 groups; a
  temple's product `sacrificeGood` collects every sacrifice cost, the olympic flame's `sacrificeGoodOlympicFlame`
  lists six goods, so in the original a flame never receives milk and never starts such a sacrifice
  [original-bug]. core.game's `transport.groupMembership` rule (`CoreGameGroupMembership`) admits the need.
- **Open**: the heal for stocked soldiers; border contact; the navy and script effects.

### 6.12 Upgrades as built [implemented, sadk-remake 8225872]

- **Measured** (a Scots guard house at (51, 56) upgraded to a tower): completed at tick 1032, upgrade started 1200,
  builder 1201, carriers 1221 to 1397, work done 3567, message 3575, type change 3576; input
  plank 3 and `stoneScots` 4. The same upgrade at (52, 56) is blocked with reason 2: the tower fails the medium slope
  rule (VB §3.13).
- **Seams**: the `UpgradeChanged` event carries the upgrade's progress; `IUpgradeQueries` answers the block reason.
  The transport's site test uses the effective construction (S 00652b70, VB §3.13); with the building's own
  construction no upgrade material was ever sent.
- **Cancel**: the footprint is blocked with the building's own type's size again ([original-bug] S 00567320: the
  original's cancel keeps the target's size mask, so a cancelled tower → fortress upgrade left the three cells the
  fortress adds blocked for streets, flags and buildings and the tower could never be upgraded again, issue #7;
  `VillageUpgrades.Cancel`, `UpgradeTests.ACancelledFortressUpgradeFreesTheThreeCellsTheFortressAddsAndCanBeStartedAgain`).
- **Open**: the other readers of the effective construction (S 0055bf90): the AI's `MilitaryMap::UpdateCell`
  S 00586790, `StreetRouteOptimizer::ProcessEntry` S 005a52c0, the missing-goods overlay (S 00640418, S 0063ff9f) and
  `RefreshAvailability` (S 006240e6).

### 6.13 Gatherers and specialists as built [implemented, sadk-remake 2540ec0]

- **Measured** (`MP_2P_steinfjord`, a Scots woodcutter): completed at tick 666, deposit linked 717, the worker
  leaves the castle at 767 and arrives at 897; `LeaveBuilding` 898 (44 ticks, an uphill cell), `MoveToDeposit` 942,
  `Working` (kind 4) at 956 for 55 ticks, the tree is depleted at 1011, the wood is in his hands at 1015, put down at
  1038, `EnterBuilding` 1046, then a rest of 222 ticks; the first log reaches the castle at 1202, the next ones at
  1423, 1874, 2358 and 2841. The stone pit makes its first stone at 1043, which reaches the castle at 1282. The fisher
  works in 333-tick cycles. A farm sows at 2832 and 4058 and reaps at 5276. A scholar sets an iron sign at 985 with
  `!Found Resource` (SJ, MR §3.8).
- **Data**: the good flag `FoundOnBuildableGround` names the good a sign on buildable ground reports, in place of the
  water good's literal id 0xa9676263 (`PlaceResourceSignAndNotify` S 0077b2f0, MR §3.8).
- **Open**: `Worker::GetWorkProgress` S 0065ce80; `StreetLink_UnlinkFlagSpecialist`. A new package's
  `EntityAdded` carries its cell (§6.15).

### 6.14 The navy as built [implemented, sadk-remake 71c3954]

- **Measured** (`MP_6P_ship_ahoi`): the harbours link to players 0 to 4 on tick 0; player 5's harbour (id 197897)
  does not link, which is not checked against the original. A shipyard placed at tick 1 at (37, 70) gets its
  constructor at 2 and creates the ship (id 204165) at 162 on (36, 69); a plank arrives about every 359 ticks over
  the one carrier street, a builder's visit takes about 22 ticks of walking plus 31 strokes, and `!Ship
  constructed` comes at 4426. The ship takes 12 visits of 31 strokes (navy §3.3); a Bavarian ship (speed 0.06)
  needs 17 ticks per cell (navy §3.4); an idle anchored ship takes up ferry service after at least 102 still ticks
  (navy §3.7, §3.8).
- **Seams**: one street planner per player in the navy (the original has one for all players, each call naming
  the player, navy §2.1); the ship links to its shipyard through `Ship.Shipyard`, not through the village
  construction record (+0x50) as in the original (navy §3.2). The constructor's job builds the ship, so a ship
  site no longer sends its builder home (§6.8).
- **Crash cases**, where the original writes through a null or dummy docking position (navy §3.1 rules 3 and 4):
  no docking position found, and a search toward the dummy position (−1, −1), reserve nothing and are refused.
- **Checksum**: routes and harbours are hashed in the remake's own form. The navy's `initialized` byte is written
  only by `WriteState` (the save), as the original leaves it out of the state hash (navy §7); the net-tick
  checksums therefore differ from those of earlier remake builds.
- **Cargo**: a package's cell is the ship's cell at loading and is not updated while the ship sails.
- **Part 2** [implemented, sadk-remake 0a8d5b6]: the flag queue (`FlagQueue`, handed out by the street net:
  settlers wait for the ship at a harbour flag, park, are called out, board with the original's `EnterShip`,
  cross and walk on; ST §3.13, SJ §3.8.6, navy §3.9); expeditions (the route commands `0x2001A` / `B` / `C` as
  `core.game.assignship` / `abortexpedition` / `foundcolony`, the soldier order of category 6, the materials as
  need-category-1 requests of the ship, sailing, waiting for orders, founding; navy §3.10); sea attacks (the
  harbour finders, the ship of `SendSoldiersBySea`, the mission, the soldiers' ship states 0x21, 0x28, 0x31 to
  0x34 and 0x37; navy §3.11); `TransferShipsOfPlayer` (navy §3.2; nothing calls it yet, the remake has no
  `TransferPlayerAssets`); goods crossing a sea street to a site behind the far harbour; the ship feed and the
  swell in the character layer (AM §3.17).
- **Measured** (`MP_6P_ship_ahoi`, the expedition script, the same in every run): site at tick 1, ship 162,
  `!Ship constructed` 4398, ship assigned 4500, soldier 4571, `!Ship waiting for Orders` 5929; at 5951 the guard
  house is placed and completed at (46, 55) with the harbours linked, a street and a sea street; garrison 6031. A
  sea-attack mission passes its states 0 to 7 at +1, +2, +69, +71, +72, +480, +502 and +503 ticks after the
  linking.
- **Crash guards**, where the original reads unchecked or never ends: `ChooseStartHarbor` null → no
  move, the state advances; `FindBuildingPosition` with a range ≤ 0 → no position; `TransferShipsOfPlayer` with
  `from == to` does nothing (the original's loop never ends, navy §3.2); mission state 0 without an own route end
  → state 1; state 3 without a fight or a defender end → 7; `SendSoldiersBySea` without a landing harbour sends
  nobody; an attack origin with a harbour and no building → the soldier's cell (MI §3.5).
- **Views for the selection** [implemented, sadk-remake dd389da]: `IShipView` gained `Route`, `Shipyard`,
  `LyingStill`, `ExpeditionActive`, `ExpeditionState`, `MilitaryActive`, `Packages`, `CargoSettlers`,
  `MilitarySoldiers`, `ExpeditionUnits` and `ExpeditionOrders`; `IShipRouteView`; `INavyQueries` (the block reasons of
  `GetAssignShipBlockReason` S 005ba970 and `GetFoundColonyBlockReason` S 005baa50, a ship's requests, its name key);
  `ISettlerView.AboardShip`. The route actions read the game's selection and send the route commands as the
  original does ([ingame-ui.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/ingame-ui.md) §3.5, [game-commands.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/game-commands.md) §5.1).
- **Measured** (`MP_6P_ship_ahoi`, god mode): an expedition reaches state 5 at the far harbour with 3 packages and
  1 soldier; without a street from the stores to the harbour flag it waits in state 3 with its soldier order open,
  the original's rule ([navy.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/navy.md) §3.10).
- **Open**: why player 5's harbour on `MP_6P_ship_ahoi` does not link; the soldiers' ship states are not tested
  end to end; `TryCompleteOrderAtCurrentPos` is a stub; the unfinished ship's look, the cargo and expedition
  overlays, `ShipFX`.

### 6.15 The catapult, the player update and loose ends as built [implemented, sadk-remake c16efa5]

- **Catapult** (MI §3.10): the target search, the attack movie (rotation, shot, rotation back), `Fire` (the
  ammunition is the first cost of the product slot's good, the tribe's stone, taken out and requested again unless
  a cinematic runs; the stamp is `GameSystem+0x78`; flight `trunc(distance × 5)`), the worker's mode 5 and states
  0x1d / 0x1e, the projectiles of a removed building, the `CatapultAttack` record at its place in the worker's
  record, which the checksum hashes untagged.
- **Measured** (`MP_2P_steinfjord`): player 0's catapult destroys player 1's guard house in 9 shots; per shot
  a rotation of 15 ticks, a flight of 55 ticks over 11 cells, the shot 25 and a rest of exactly 55 in state 0x1e;
  the first hit takes 10 hit points. Player 1's catapult with production switched off never selects a target; its
  candidates list player 0's catapult twice and the seed cycles through them.
- **`Player::Update`** (PV §3.9) in step 3 of the tick (after the street planners, before the village): the 22-tick
  recount with `CollectPlayerUnitCounts`, the building counts in phase 1, `!low resources` and `!low soldiers` in
  phase 10 after tick 50, posted or refreshed. The strength and population statistics read the stock cache and
  follow it. **Measured**: the warnings come at ticks 53 and 75, for player 0 only.
- **Views**: the building panels read views only ([renderer.md](renderer.md) §15.3).
- **A new package's cell**: `CreatePackage` takes the cell and fine position the package will have (the settler's
  hands, the flag) and sets them before `EntityAdded`, which keeps its place in the order; the original raises
  "created" inside the constructor and its observer reads the position later (ST §2.5).
- **Pattern changes** rebuild the terrain blocks that hold the changed cells ([renderer.md](renderer.md) §10.5).
- **Open**: `Worker::GetWorkProgress` S 0065ce80; a projectile lands at launch + flight − 1, so
  `ProjectileAdded.ImpactTick` is one tick late (presentation only); a catapult site whose production was switched
  off at placement never finished (not investigated); `MapData.Blocks.PatternIds` is not refreshed on pattern
  changes.

### 6.16 The free game as built [implemented, sadk-remake 636da4c]

- **Menu**: `core.game` adds "Free game" to the main menu ([mods.md](mods.md) §11a.1) and opens the overlay
  `core.game.freegame {map?, back?}`; the handlers `.map`, `.row`, `.options`, `.choosemap` and `.start` drive it
  unattended, `core.game.gameend` the end dialog.
- **Panel** (FS §3.4): built from `menufreegame.xml` with the original's rules in `FreeGameSetup`: `SetMap`
  S 005e8410 (every team its row number; colours, computer levels and closed or computer rows from the map; each
  computer row's tribe the map's when the tribe list has it, every other row's its combo's, Bavarian at first: the
  remake's own, the original takes every tribe from its combo, [map-editor.md](map-editor.md) §4.3), the row controls S 005e8050 / S 005e8200, the start rule S 005e77c0,
  the start's copy of each row into the slot of its chosen start position S 005e7350, the start markers
  S 005e7cc0.
- **Maps** (FS §3.5): the converted packages whose manifest has `type="free"` (20: 15 `MP_*` and 5 `sp*`), titled
  from each package's `locale/<lang>/map.txt`, with its `preview.png`, in `MapListEntry::Less` order S 00612ec0
  and the row colours of S 00614ec0.
- **Start**: emits `core.game.match` with the slots, start resources, win condition, reveal and `loading=true`;
  the match shows the loading panel of `menuLoading.xml` and loads in steps [implemented, sadk-remake 2026-10-25]: the
  bar moves by the original's stages and weights (`EmitTick` S 00683b50, 600 in all: scene 50, map renderer 50, config
  50, characters 100, building configs 100, rest 50, elevation map 100, finalizing 10 × 10; FS §3.9), a frame is drawn
  whenever the status text changes and while the world is built on a worker thread, then `!completed` at the full bar
  and a 2 s fade-out. The remake's work stands at the original's stages by counterpart [inferred] (`LoadStages`,
  `src/Sadk.Client/MatchLoad.cs`); an unattended start runs the same steps without frames. Before the fade the panel
  stays over the match (the remake's own [implemented]; `MatchLoadingView` over the engine's `LoadingScreen`, which the
  game's start shows too): the renderer's first three frames are drawn
  under it, the load's garbage is swept (`MemorySweep`, mods.md §11a.2), and it waits while a layer of the renderer still
  makes its part of the first picture in the background (`IWorldLayer.Preparing`: the terrain's baked normals, the
  ground occlusion's first bake), at most 10 s. The match runs meanwhile, as it runs under the fade.
- **End**: `GameEndDialog` from `menuGameEnd.xml` (FS §3.10): `!Continue Game` goes on, `!Quit` leaves through
  the statistics to the main menu, as the back button does.
- **UI**: the set-up's lists and combo boxes are the interpreter's own kinds (`UiCombo` for `comboboxnew`, `UiList` for
  `listbox2`, `UiWidgetKinds.Base`); shapes take borders per side.
- **Not built**: the row portraits, the player previews, the picture slider.

### 6.17 The computer player's economy as built [implemented, sadk-remake 8ba0948]

- **Place in the tick**: `ComputerPlayerSystem` (`core.game.ai`, step 16, after the statistics; `NAI::System::Tick`
  S 00581a30). It plays through the simulation's own functions inside the tick, as the original does (AP §1): it
  places buildings, flags and streets directly, not through commands.
- **Activation and ids** (AP §2.3): a new game's computer slots are activated through `INewPlayerHandler`
  (`NAI::System::ActivatePlayer` S 00581c40, `Player::Activate` S 00582870): the castle draws its building id, the
  AI cell (castle + 1) and the flag (castle + 2); every new building then draws its productions, its new needs and,
  at a new coarse position, the new AI cell. The ids of a free game with computer slots follow the original's.
- **Built**: the building mirror, the cells and the cell validator, need creation, the needs arrangement with the
  group needs, the needs construction and its arbitration, the site search and score, the street builder (the AI's
  own street planner), the expansion (resource, territory and military maps, the military building creation) and the
  economy controls (lock smith, production control, cell clearing, depot creation, destruction, food arrangement),
  with the original's order owner ids (AP §3).
- **Measured** (`MP_2P_steinfjord`, a computer Scots player at level 2, 20 000 ticks): the sites come in the order
  sawmill (tick 129), stone pit 290, guard house 529, woodcutter 672, …, locksmithery 7980, …; at the end 44
  buildings (7 of them sites), 60 flags and 76 streets; the territory grows from 271 to 360 within 3000 ticks; a tick
  takes about 3 ms with an active computer.
- **Tests**: the mechanic tests run with `MatchKit.WithoutComputers` (computer slots played as remote humans).
- **Script switches** [implemented, sadk-remake 2509f83]: the scripts' `ai_*` functions drive the computer players
  (§6.18, LR §3.6).
- **Save and load** [implemented, sadk-remake 8db0d0a]: `NAI::System::Store` S 00581ad0 and `Load` S 005821f0 in
  the original's layout, with every section name, version and version gate (AP §7). References are resolved after
  everything is read, as `Player::PostLoad` S 00582e10 does; the values the original does not save are looked up
  again where its Load functions look them up (AP §7). State the original lacks (the construction back-off pair, the
  street builder's source cell) goes into the extension of the tick-less system `core.game.ai.remakestate`, placed
  after the AI and before the sacrifices. A remake save without that extension (written before the AI was saved) is
  repaired at its first tick: the shared grids are rebuilt and each computer slot of the setup is activated again
  (S 00581c40, profile = level + 1). `World.BuiltTick` holds the tick the build ends at, so the AI's game time no
  longer lags one tick in a new game; `ConstructionOrder` starts in mode 1 (S 005a17a0).
- **Measured** (`MP_6P_ship_ahoi`, five medium Bavarian computers): first placements at ticks 210, 229, 236, 271 and
  414; after 20 000 ticks 30 to 38 buildings each. A save at tick 2500 re-saves byte for byte and every system stays
  identical for 144 ticks; at 2644 the village part differs (a castle releases a constructor in the loaded game, a
  carrier in the uninterrupted one), because the load rebuilds the village order index from the order vector as the
  original does (S 005625c0, [village-buildings.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/village-buildings.md) §7) [inferred as the only cause].
- **Open**: the military half (AP §3.10 to §3.16): its records are written in their activated state and dropped on
  load ([TODO] S 00585280 / S 00585d60), and CatapultConstruction and Casern are not registered as order owners
  after a load ([TODO] S 00582e10); the expedition; `AddHarbor` / `RemoveHarbor` when a navy object links to a flag.
  `RefreshPlayersAndResourceMap` S 00581960 is [implemented, sadk-remake `ComputerPlayerSystem.RefreshPlayersAndResourceMap`]
  with the continent rebuild S 00679430 (`MapSystem.RebuildContinents`), both called by the map scripts' blocking doodads.

### 6.18 The map-script host as built [implemented, sadk-remake fcee142]

- **Host**: `MapScriptSystem` (step 23) keeps one MoonSharp state per world, seeded from the game seed. The property
  scripts are replayed into it (the vocabulary, `core.game` only); the map's top-level chunk runs at the `MapScript`
  build phase, `onStarted` and `onLoaded` at tick −1, `onLogicTick` at every tick; `sacrifice_execute` runs through
  `ISacrificeScript`; `Default.CallScript` takes a bare file name. An error aborts the callback and is reported once
  (`ScriptReport`). `logic.getRandom` is one `SimRandom` draw. All 168 functions of `logic`, `gfx`, `menu`, `ui` and
  `txt` exist; one not yet built reports once and returns a neutral value ([lua.md](lua.md)).
- **Quests and victory**: 40 quest slots and the `sd_` store, announced by `QuestChanged`; `VictorySystem` writes
  quest 0 into the real slots and runs mode 5 (`VictoryCond_Update` S 00535d70, PV, QS).
- **Commands**: `core.game.cinematicfinished` (`EndCinematic` and `quest_cinematicDone`) and
  `core.game.scriptcallback` (§7).
- **Presentation**: `ScriptUi` events go to `ScriptUiPresenter` (pages, letters, books and tutorials as entries of
  the message list); the map's own texts are loaded.
- **Save**: the hook `CaptureSection` / `RestoreSection`; a load runs the top-level chunk, then `RestoreSection`,
  then `onLoaded`; `onStarted` does not run again (§9.1).
- **The computer player's switches** [implemented, sadk-remake 2509f83]: the `ai_*` bindings act on the computer
  player as the original's do (LR §3.6), and the campaign maps' use of them runs (C02 to C10).
- **Measured**: C01 to C11 run 5000 ticks with no Lua error. C01's opening: the quests Intro (slot 0) and sawmillInfo
  (18) at the start, the cinematic at tick 0, Start and "1intro" at tick 1, C01_Q01 (slot 8, the temple at 76/65),
  ReachIce (15), EgyptReachPlace (2) and the tutorial chain at tick 2; `onStarted` places the Olympic temple for
  player 3, halves its stock seven times and destroys its castle.
- **Open**: `map_createChest`; the continent rebuild after blocking doodads;
  the NPC functions `se_*`; the waits ([lua.md](lua.md) §2.8); the cinematic camera paths; the book and tutorial
  screens; the minimap's quest symbols.

### 6.19 God mode, a debug aid, as built [implemented, sadk-remake a5258b9]

Remake-only (no original id): a debug feature put together from three paths of the original.

- **Placement**: the batch-editing branch of `Building::ctor_Place` S 0055d980 / `Construction::StartWithType`
  S 0055efa0 ([village-buildings.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/village-buildings.md) §3.2), taken per owner through the village's
  seam `IVillageBatchEditing`: a god's buildings are complete at once, their territory active, the worker inside
  or a territory building's first soldier. Ship sites (size 0x10) are left out and built normally, the constructor
  making the ship from the god's stores [the remake's own, sadk-remake cc12218]: the batch branch has no ship-site
  case (S 0055d980, S 0055efa0), so it completes the site without a constructor and no ship is ever made, as the
  original's debug tool leaves it ([navy.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/navy.md) §3.2).
- **Scope**: god mode is infinite resources (the stock below), instant building (above) and full sight, nothing
  else; work, transport, production, training and garrisons run as for any player, so the god's buildings need
  streets. A god's hunter, for example, keeps the original's first wait of the lodge's `restTime` (1500 ticks),
  because his lodge has no animal linked yet when he is created inside it.
- **Stock**: `ItsLikeAJackpot` (`Cheat_FillStoreWithGoods` S 005eba50,
  [camera-input-cutscenes.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/camera-input-cutscenes.md) §3.12) made continuous: every tick, before the
  village, the system `core.game.godmode` tops every completed depot of a god up to 100 of each good of the
  tribe's goods and jobs lists.
- **Sight**: `WhatCanEyeSee` (S 005ec340) once at the start.
- **Removal**: the original's `RemoveBuilding` S 00559db0 asks the same batch-editing query and then spills nothing,
  leaves no remains and plays no collapse; god mode answers the query for placement only, so a god's destroyed
  building refunds its full cost halved onto its flag, which then stays (a finished building's normal rule).
- **Setup**: the gods are a field of the match setup, ignored in a network match (in the free-game screen a
  `GodMode` combo of the remake's own at y 202 of `GameSettingsPanel`, the next 48-px slot after the original's
  three options at 58 / 106 / 154; the original has no such element, [frontend-screens.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/frontend-screens.md)
  §2.2); the debug command
  `core.game.debug.godmode` is refused in network matches; the system has its own save section.

## 7. The way back: commands [draft]

**As built** [implemented, sadk-remake a7a220c]: a command is a record with
`[GameCommand("core.game.speed", Original = 0x20023, Version = 1)]` implementing `IGameCommand` (`Validate` without
side effects, `Execute`). The sender is envelope data (`CommandContext.Sender`, the player index the session fills
in, −1 the session itself), not a field, so a peer cannot act in another's name. `World.Execute` validates, executes
and emits `CommandResolved(sender, id, result)` for every command. `SimulationCatalog` collects commands and systems
(`[SimSystem(id, After, Before)]`, an order that must follow uniquely from the constraints) from the engine and every
mod's simulation assemblies at mod-set load; ids are namespaced, a client assembly declaring one is a load error, the
wire id is the original id or an FNV-1a hash of the id with the top bit set (collisions refused). The codec writes the
record's constructor parameters (little endian, floats as raw bits, varint counts, UTF-8, enums, nullables, lists,
nested record structs); fields may be added at the end with defaults. Every command travels in that form, under its
wire id, a base command as a mod's (multiplayer.md §2 "One wire form"); the original's per-class event layout (GC §2.2)
went with crossplay. The UI path: a
button emits an intent (`core.game.cyclespeed`), its handler submits the command.

**As built, the transport settings commands** [implemented, sadk-remake 0e3771f]: `core.game.transportpriorities`
(0x20021), `core.game.transportprioritiesreset` (0x20022), `core.game.distributionweight` (0x2001F) and
`core.game.distributionreset` (0x20020) run as the original's executors (GC §3.4, PV §2.6). The priority list travels as
a count and its entries (the remake's form), so the original's ragged `EventData` byte count, on which its executor
S 007844b0 copies past its vector's end, cannot come in. The refusals
are `no-such-player`, `no-such-good`, `no-such-group`, `no-such-entry` and `empty-priorities`, the cases in which the
original does not survive (§11 item 4).


- Every player action is a `GameCommand` carrying ids, cells and registry ids, executed at a tick boundary on every
  machine and validated again there [binding] §6.
- **UI callbacks into map scripts** (`quest_cinematicDone`, `createQuestUi`, `destroyQuestUi`,
  `<widget>_isClicked`, `<widget>_isPressed`) become the command `ScriptCallback(name)`. The end of a cinematic is
  the command `CinematicFinished`, so `EndCinematic` (AI, chests and sacrifices switched back, sacrifice ticks
  shifted) happens at a tick. Offline the timing equals the original's (between two ticks). As built
  [implemented, sadk-remake fcee142]: `core.game.scriptcallback` and `core.game.cinematicfinished`, which runs
  `EndCinematic` and `quest_cinematicDone` in one step (§6.18).
- **Local feedback** that the original's executors provide by direct calls (closing the street placement mode,
  refusing a waypoint) comes from `CommandResolved` events; previews come from `IQueries`. Commands travelling
  through the network (up to three net ticks) may show a pending ghost in the UI; nothing is predicted in the
  simulation.
- The selection, the placement modes, the street build mode and the message list are presentation state. The
  original allocates the selection in the logic system and keeps messages (with their remaining time) in the saved
  player object; the remake's save adapter writes the presentation's message list into the original's `Messages`
  record and reads it back, the one place the two meet. As built [implemented, sadk-remake cc12218]: the engine
  interface `IMessageArchive` hands the presentation's list (oldest first) to the save, F5 and the save panel both
  pass it, and a player whose list no presentation keeps (another machine's, or a headless run) is saved with the
  list it was loaded with; the load restores the local list through `MessagesLoaded` (§5.1). The records are the
  original's (`Message::Store` S 005c0300: `Message` v2, the time left as a float, cell, text, second text, type,
  read flag, unique id, argument); they enter neither the state hash nor the checksum.
- While the session hangs, a command of the local player is dropped, as in the original (GC §3.1); the submit returns
  the hang as its reason (`SubmitResult.Dropped`).
- **The typed cheats and the chat.** The remake sends `WhatCanEyeSee` and `ItsLikeAJackpot` as commands of the local player
  (`core.game.cheat.explore`, `core.game.cheat.jackpot`, refused in a network match) and `WhatTheHell` as the speed command
  `core.game.speed` (20), so the command log and a replay hold them; chat lines travel through `Sadk.Session.IChatTransport`,
  a session seam beside the command transport, not through the command queue.

## 8. Random numbers [draft]

| Stream | Owner | Seed and scope | Used for |
|---|---|---|---|
| `SimRandom` (Park-Miller) | simulation, `internal` | 0x5432ACE0 at every new game; saved | every simulation draw in the original's order (LC §3.3); `logic.getRandom` |
| chest generator | simulation | from the session's game seed | chest contents (LC §2.7) |
| `ScriptRandom` | simulation | from the game seed | `math.random` in scripts that change simulation state ([lua.md](lua.md) §2.6); never used by shipped scripts |
| presentation streams (Park-Miller), one per purpose | presentation | faithful look: process-wide, seeded as in the original (0x5432ACE0, 0x400, 0x53a0, 0x7D6, 0x7C0), advanced in creation order; better look: `hash(mapId, entityId, stream)` | map-object yaw and scale, settler palettes, fallback fire points, animal idle choice, idle variations, particles, resource hints, projectile visuals, initial facing |
| UI and audio randomness | presentation | any | sound variants, playlists, UI pulses (the original shares C `rand()` between audio, UI and Lua `math.random`) |

The faithful look reproduces the original's first map after a start exactly (yaws and palettes depend on creation order
since program start); the better look gives every peer, every load and every session the same picture. A switch
([binding] rendering §2.3).

## 9. Saves [draft]

- The save holds simulation state only; the presentation rebuilds from the load events (§5.2). An optional
  presentation section (camera, selection, open panels, message timers) is skipped by the simulation.
- Saves and the autosave run at a tick boundary, never mid-tick.
- **Two phases** [implemented, P3-2] (`SimHost.RequestSave`, `SaveTicket`). A save is a request (§4.3). Before it is
  posted, the main thread copies what the save takes of the presentation (the message lists, §7). *Phase one, the
  capture*: the thread that holds the world writes the world into memory between two ticks, with the driver's timing, the
  tick and the net tick state (`World.Save`; the only part a tick waits for, growing with the world [not measured]). *Phase two, the file*: a worker thread encrypts and writes it (`SaveGame.WriteFile`, a temporary file moved
  into place); neither a tick nor a frame waits for the disk. Then the main thread is told, by its next `Advance`
  (`SaveTicket.Error` on a failure): the save panel's list, the last save's name, the autosave's pruning. F5, the save
  panel, the autosave, a network match's common save and the save a resync sends ([multiplayer.md](multiplayer.md) §9)
  all take this path; a common save's request carries its tick as the gate, and the capture lets the ticks go on
  (`SimHost.SaveTaken`), so the machines stand for the capture only. A save that is only captured (a resync's) has no
  phase two. `StopThread` waits for the files still being written. Without the simulation thread both phases run inside
  the call. A save asked for in a free-running match loads to the state the synchronous run's save at that tick loads to
  (`SimThreadTests.ASaveAskedForMidRunIsTheSynchronousRunsSave`).
- Saves in the original's format carry the original's presentation-flavoured fields (messages with
  remaining time, the victory quest's text for the local player) through the save adapter (§7).

### 9.1 Save and load as built [implemented, sadk-remake 8d0b24a]

- **File**: the original's container (SF); the map part in the map-file layout; the logic part (`Game File Logic`
  v6: the random generator, players, village, settlers, transport, military, street net, AI, statistics, script and
  quests, sacrifices, chests); then the remake's block (the match identity, the setup, the session values and per-system
  extension sections with their lengths) behind a 16-byte footer the original never reads. `S2mWriter` writes all
  31 shipped maps byte for byte. `tools/sadk_crypt.py` reads the remake's `.aav`. Strings are Latin-1.
- **Sections**: `ISaveSection` (`Save`, `Load`, `Relink`, `PostLoad`, `AfterPostLoad`), ordered by After / Before.
  A load checks each section's name and version.
- **Load** is the normal build, with the logic part read between the map script and the post-load
  (`LoadRebuildBegin` / `LoadRebuildEnd`); a load that takes a unique id or draws a random number fails. Rebuilt as
  the original rebuilds them: the construction flags, the object layers, the indexes, the stock running total; the
  street planners are cancelled. The game speed is not restored, as in the original. The map script runs its chunk,
  `RestoreSection`, then `onLoaded` (§6.18).
- **Entry points**: `SimHost.Save` / `SaveFile`; headless `--save`, `--load` and `--roundtrip`; the match option
  `load=<file>`; **F5** saves into `<user data>/saves/` under the original's default name.
- **Measured**: the round trips are exact (checksum and state hash at every tick, a byte-equal re-save) for the
  construction, fight and upgrade sessions and for all 31 maps at ticks 0 and 3000.
- **Beyond the original**: the remake keeps state the original loses on load: the active deposit order, the animal
  time stamps (the original's post-load clamp changes later checksums on `sp02_perpetual_ice`), the victory state,
  the ship sinking timer, the open-need index and a few appended fields. Ships go into an extension (the map part's
  navy writes 0 ships), and so do the buildings' remake-only fields (the regeneration tick, a sacrifice's free ticket
  and target player), in the "Remake Buildings" section of the tick-less system `core.game.village.remakestate`: the
  `VillageBuilding` record keeps the original's v0–v2 layout (`Building::StoreSavegame` S 0055c470, `Load`
  S 0055d290) [implemented, sadk-remake p0 round]. The messages are written as the original writes them, from the presentation's list (§7);
  the AI is written in the original's layout (§6.17); the chests and the quests are written in empty or default form
  into the original's sections. The remake part (v4) and the command log (format 8) record the match identity
  (`MatchIdentity`, form 3): the registry checksum, the match set (mods with their versions), the systems, each game
  rule's layers, the startup settings, the engine version and the match settings with their values; a load or replay
  warns of each part that differs from the running mod set's (a match setting's value does not warn: the match takes the
  recorded value) ([mods.md](mods.md) §6.2, §10, §14 item 7) [implemented, sadk-remake 070fd2d]. Older versions are still
  read with what they record, their match settings at the declared defaults (remake part v3 and command log format 6:
  without the engine version and the match settings; remake part v2: the checksum, the systems, the rules; command log
  format 5: the checksum, the mods, the rules). The military's transient
  path cache is emptied and stamped with the load tick, as the original's `Attack::PostLoad` S 00575800 does (MI §7); it is
  in neither the checksum nor the state hash, since only the attack menu's questions fill it. The saved next-tick time is
  the float32 sum.
- **Open**: the AI's military half (§6.17); a loaded game parts from the uninterrupted one where the village order
  index is rebuilt (§6.17, as the original); reading the original's saves of older
  versions (the shipped `C02.sav` is plaintext from an older build, SF); ships, expeditions, the catapult, the
  specialists, fishing, hunting and sacrifices are not yet exercised in a whole-world round trip.

## 10. What must never cross, and the guards

From the presentation into the simulation: any write outside a `GameCommand` (Lua callbacks and cinematics
included); a draw from `SimRandom`; anything that advances the unique id counter; the lazy computation of a hashed
cache; frame time, wall time, the local time scale, the local player's identity, camera, selection, window state,
language; Godot types.

From the simulation into the presentation: live mutable objects or references kept beyond a tick; synchronous calls
into presentation code; "local player" decisions; widget handles; sounds; file, profile or network writes (output
services consume events); drawing a frame; anything whose emission depends on whether a presentation is attached.

Run-time guards, on in debug builds and in the test harness [draft]:

- **random fence**: `SimRandom` counts draws; the count at the end of tick *k* must equal the count at the start of
  tick *k + 1*;
- **id fence**: the same for the unique id counter;
- **state fence** (test harness): hash the whole save stream at the end of tick *k* and at the start of tick *k + 1*
  with a presentation attached;
- **headless equality**: a replay run headless and with the presentation gives the same per-net-tick checks;
- **thread guard** [implemented]: with the random and id fences (`SimHostOptions.Fences`) the world's entry points throw
  on any thread but the simulation thread for as long as that runs (`World.GuardThread`), so a main-thread use of the live
  world during a threaded match throws (`SimThreadTests.TheWorldIsTheSimulationThreadsWhileItsThreadRuns`). Nothing is
  admitted past it: the host's main-thread code posts requests and touches no world. Outside it: a match's set-up before
  its thread starts and its teardown after it stopped, the match's fixed values (never guarded: they do not change), the
  map editor's still world and `thread=false` (no simulation thread, so no guard). The fenced tests (`SimKit.Options`) and
  the game's Debug build run with it; a release build with `core.game.match?guard=true`;
- **sealed facade** [implemented]: in every build the facade the main thread is given refuses a read of the
  live world while a simulation thread runs (§4.4, "The facade");
- **the interface's boundary test** [implemented]: `ClientBoundaryTests.TheInterfaceReadsNoLiveWorld` and
  `TheModsInterfaceCodeReadsNoLiveWorld` fail the build's tests on a live read in the interface's or a mod's interface
  code (§4.4, "The interface's reads");
- **read model fences** [implemented]: a query that draws a random number or takes an id throws (§4.4).

These matter more in the remake than in the original, because Harmony patches can bypass assembly boundaries.

## 11. Open points

1. Cinematics and map scripts in network matches (remakes only) run on every peer; the cinematic ends when every
   peer has sent `CinematicFinished`, or for everyone when the first does. **Decision for the maintainer.**
2. Whether the scene handlers not yet re-read call a logic mutator (RE §10 Q18); the event table assumes not.
3. Settled 2026-10-16 (Ghidra): the military defaults are one source, `NPlayer::Military::ResetDefaults` S 005c0930
   calling `MilitaryConfig::GetDefaultDistanceAllocationFactor` S 00553f40 per tier (0.1 / 0.3 / 1.0; +0x14 and +0x18
   set to 0; +0x1c from the float at 007d877c). The unique id counter (S 00889ad0, 0 in the image) is written only by
   `AssignNew`, by `LogicId_ResetGlobal` at `Shutdown` and by `LogicId_LoadGlobal` from `NLogic::System::Load`, which
   the map part runs too: an empty world starts at 0, a world from a map at the map's stored counter. Still open: a
   reconnect resets `S` to speed × 4 and the sub-tick to 0 on every peer, which the network transport will need a way
   to do in `SimHost`.
4. Decisions the remake took while the maintainer was away, to confirm, per subsystem:
   - **General**: exactness against the original (ids, grids, order) wherever it does not need the AI; the building
     command validated at execution ([original-bug]: the original does not check lock, tribe or construction time there); no chests offline (as the original); map scripts deferred to campaign maps (the 20 shipped
     free-game maps have none); user maps whose stored ids collide with the counter behave as the original (a
     duplicate within a class replaces the earlier object) with a warning; no start-position shuffle.
   - **The match from a map**: the whole state goes into the state hash, part by part (the world's own values, then every
     system with its `[Saved]` members), and the lockstep checks one part a net tick with the random generator and the id
     counter ([multiplayer.md](multiplayer.md) §6; the maintainer's design 2026-12-17, replacing the original's checksum
     `ComputeChecksum` S 00784080, whose nine records stay the first part of those systems' state hashes, each in its checksum
     form, sadk-remake 4b2d0a3); a mod's system is a part as any other. core.game's parts that exist only with a mod or a
     cheat (mods' components and step jobs, the god flags) write nothing without them; a unit type the registry lacks leaves the
     object out with a warning (the original inserts default properties); the whole-map exploration notice goes to
     every player (the original sends it for its local player); a map reference's hash covers the world part's bytes
     including mod overlays.
   - **The placement core**: where the original reads memory unchecked (an anchor or flag cell outside the map, an
     `IsGroundLevel` neighbour outside the vertex grid) the remake returns false or skips; with no batch open the
     construction flags are recomputed over the area's bounding rectangle instead of the original's spiral (same
     result); computer slots draw their AI ids through the computer player (§6.17), so the ids follow the
     original's in free games with computer slots; 0x20002 is checked at execution (`village.placeBuilding`, `CoreGamePlaceBuilding`: the sender's tribe, the lock, a
     construction time; `[original-bug]` S 00781980).
   - **The settler core** (§6.4): the motion sample's `Street` is the street the settler serves, not the street of
     the leg it walks; the route spline does not read it: the presentation takes the leg's street from the map's
     object layer 2 at the step's cell or its target cell, as `CharacterMovement::SetPath` S 006c5160 does
     (S 00665160); settler services and job interfaces resolve to
     the first system implementing them; the debug command `core.game.debug.spawnsettlers` has no original id and is
     refused in a session with a game seed.
   - **The build mode** ([renderer.md](renderer.md) §15.3): **B** opens the build menu without a cell, the
     original's "choose a type, then click cells" mode, which the original has but never reaches (ingame-ui §3.8.10),
     as the remake's own addition; the cell marker is a translucent hexagon where the original lays the decal
     `buildingselect.dds` (style 1 [inferred], S 006b0d00, [rendering.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/rendering.md) §3.14); the info box
     has its fade-in only.
   - **The street net** (§6.5): `StreetType` is an engine type; `0x2000B` is always refused (result "no-effect"; the
     original's executor does nothing, GC); no owner check on `0x20005` and `0x20009`, as in the original, until a
     mode switch exists; the hook defaults (nobody carries, nothing is ordered, no building blocks); `Initialised`
     and `NetContinents.InUse` are set at `Start` [inferred]; the checksum writes each record's fields in the
     original's order but the flag cores first rather than interleaved as `StoreForChecksum` does, and the flag-stack
     part leaves out each package container's active byte, so the street net's checksum bytes differ from the
     original's [inferred]; a split whose half cannot be built hands the carrier to the other half (the original
     would crash).
   - **The living map** (§6.6): guards against division by zero (move distance 0, idle quotient 0, spawn interval 0,
     empty spawn list); the roam search refuses a start cell outside the map (the original reads past its grids,
     MR §3.10); the removal reasons `Obstructed` and `Destroyed`; the sowing's `SetCellPattern` takes effect at once,
     as the original's (`defer = 0`, MR §3.4); growth visuals step per tick instead of the original's 0.1 s fade
     [presentation]; the good flag `GroundResourceOnWater` replaces the hard-coded fish id.
   - **The map changes in the presentation** ([renderer.md](renderer.md) §10.5, §12, §15.2): the border posts are
     laid again on a height change (the original keeps their old height until the next territory change, so its posts
     float or sink, RE §3.8; presentation only); `IFlagView.Harbour` added for the harbour flag model. A pattern new
     to the map is not a deviation: it keeps the record and draw order it has had since the map was shown, since the
     original makes records for every pattern property in `CTerrainPatternManager::Init` S 006bb3a0 (RE §3.3).
   - **Transport** (§6.7): the original's good rules attached by their literal ids in the data stage
     (`GoodRulesDef.AttachOriginalRules`; registry fingerprint 22926df0 → 142868c8); the checksum layout of
     `CarrierMovies` and the three subsystem bytes is the remake's own; a claimed package that is not carried is
     released, not discarded, by `ISettlerTransport.DiscardPackage` [inferred]; a free package in a carrier's hands
     heads for the flag at his `RouteTarget` [inferred].
   - **The transport settings commands** (§7): refused only where the original does not survive (a sender outside
     the player table, an unknown good, no group, an entry out of range, an empty priority list, GC §3.4); 64-bit list
     elements get no `EventData` mapping.
   - **Construction and production** (§6.8): an order's category is fixed when it is linked (the original recomputes
     it on removal); commands for a missing building are refused (the original ignores them); `IsOccupied` skips
     empty slots among the first `workerCount` (in the original a hole can hide a later worker, VB §3.18);
     `RebalanceInputRequests` is approximate; remains that name a doodad only warn (none in the shipped data).
   - **Selection and street placement** ([renderer.md](renderer.md) §15.3): **Esc** cancels the street placement
     (the original's Esc reaches only a visible box's close button); the action panel closes only after the cursor
     has been over it and left; the street preview is extended click by click and replaced by the simulation's path
     on its event (the original re-plans the whole chain [inferred]); the first segment's pre-tests are folded into
     the searches; after a street is completed an extra `0x20007` can go out and is refused (as in the original's
     network flow; harmless); no separate water-street mode, the water preview is a plain strip; the marker's look and
     the tints are the remake's own.
   - **Characters** ([renderer.md](renderer.md) §9): the height of a figure doing inside work uses this frame's
     posed box (the original's the previous frame's); its notifier box is the look's bounds, not the original's 10×
     radius; a spline segment past the street's end falls back to the straight step (the original reads out of
     range); a work object whose deposit is gone is let go (the original keeps the pointer); a zero-length direction
     causes no turn and no fall (the original produces not-a-number).
   - **Ships in the selection** ([ingame-ui.md](https://github.com/J4n1X/SAdK-Resurrected/blob/master/docs/sim/ingame-ui.md) §3.5): the pick list holds only buildings and
     route buoys, so removing another map object does not reorder it (in the original it can, S 0068cff0, which
     decides only a tie between a buoy and a building on one ray); `Math_FastSqrt` is not used in the ship pick
     (only which of two ships is nearer can differ).
   - **Goods** ([renderer.md](renderer.md) §14): the spill quirk and the `MergeStacks` transform are reproduced, with
     the switch `ItemPile.PlaceMergedItems` (off); carried goods keep their own size (the character scale 1.2
     is in the skeleton and taken out of the attachment rotation); the holder rule runs once per frame (the original's
     per tick); a new held-good key changes the animation at once (the original's a tick later); no notifier per item;
     items cast shadows; `IPackageCargoView` is declared but not implemented.
   - **Military** (§6.9): crash guards (an allocation index of −1, an empty attacker list or no path in
     the gathering and origin steps, an undefined level in `ConquerBuilding`); the original's quirks kept (the
     always-false paired-type comparison, attacks on own and allied buildings, the overkill's double kill credit); kill
     credit only for valid slots; the removal reasons `Transferred` (capture) and `Destroyed` (catapult); the
     catapult's fire stamp is the start clock plus one f32 tick interval per tick (the first tick [inferred],
     §6.15).
   - **Barracks, statistics and victory** (§6.10): `!DEFEAT` goes to every other active, not eliminated human slot,
     and only in a network match (`MatchSetup.Network`, the original's `NComm_Manager_IsRole0` test) for an
     eliminated player of kind 3; `PlayerDefeated` is raised
     for unused slots too, on tick 0 (`WasActive` false); `VictoryProgress` per active player, on change only;
     `0x2002B` accepts any sender; index guards on `0x20018` and `0x20017`; crash guards (a good with no history, a
     level gap in the promotion, a slot with no level-0 soldier, a kind with no levels, an owner out of range); the
     victory state is saved in the remake's extension (the original loses it on load, §9.1); `Player::Update` runs in
     the player table's step without a system of its own (§6.15).
   - **Sacrifices** (§6.11): tests place the flame with `PlaceBuilding` (no placement test); the effect event is
     named `SacrificeEffectApplied`; an enemy-aimed start with a target that is not a player is refused (the original
     reads out of bounds); the original's silent ignores are refusals with the check's code; the lock maps live in the
     sacrifice record (not saved, as in the original); `Building.TerritoryBonus` is cached and pushed after each
     rebuild; a full territory recomputation posts no lost-territory messages; the state hash includes unsaved state.
   - **Upgrades** (§6.12): a blocked start is refused as `blocked-<n>`, a cancel without an upgrade as
     `not-upgrading`; the `UpgradeChanged` event for the upgrade's progress; `IUpgradeQueries` for the block reason.
   - **Gatherers and specialists** (§6.13): `GoAfforest` without a planting type fails (the original creates type
     −1); `MoveToDeposit` ends when its deposit vanished; a good with no sign list gets no sign (the original
     crashes); `!Found Resource` refreshes its message within hex distance 7 through `MessagePosted.Refresh` and
     `RefreshDistance` (§5.1); the good flag
     `FoundOnBuildableGround` replaces the hard-coded water good id.
   - **Building panels** ([renderer.md](renderer.md) §15.3): the panels read views only, the productivity through `IStatisticsView.TryGetProductivity`
     (§6.15); parents and layout details are [inferred]; the settings panel opens with **L** or `btSettings`.
   - **The navy** (§6.14): one street planner per player (the original shares one); `Ship.Shipyard` in place of
     the village construction record (+0x50); no docking position and a search toward the dummy (−1, −1) dock
     reserve nothing and are refused (the original writes through them); routes and harbours hashed in the
     remake's own form; the `initialized` byte only in `WriteState`, as in the original, so the net-tick checksums
     changed; a cargo package keeps the ship's cell at loading while it sails. Part 2: the crash guards of §6.14
     (`ChooseStartHarbor` null, a range ≤ 0, `TransferShipsOfPlayer(from == to)`, mission states 0 and 3,
     `SendSoldiersBySea` without a landing harbour, an attack origin without a building); one `NeedGoods` object (the original has two); the ships share one swell phase (the original's per-ship start value at `+0x74` not read), sample their height
     at the water plane and add the original's +π/2 to the heading (AM §3.17).
   - **Fog of war** ([renderer.md](renderer.md) §4.5): no left-over-texel quirk; no separate black `Unexplored`
     pass; the overlay clamped in every shader (the original wraps it, except in `water_shader.fx`); a border post is
     kept or hidden whole; flags follow the block rule; hiding a building's node hides its decal and flag. Characters and their carried goods use the settler's logic cell, as the original (`MotionSample.Cell`,
     S 006c57b0, S 006919b0).
   - **HUD frame, minimap and messages** ([renderer.md](renderer.md) §15.5): a message's remaining time falls by
     the tick's simulated time (the original subtracts the frame time once per logic tick, so its lifetime
     depends on the frame rate); the minimap picture is the overview render of the scene from above
     ([renderer.md](renderer.md) §8.5) in the original's 512 × 512 picture, the overlays 256 × 256 as the original's;
     no statistics key (**S** moves the camera); no build or pause button
     (the original has neither); the back button sits where the menu combo box is; unexplored minimap cells are
     transparent as documented, not seen in the original; the message list at the top left, where the layout puts
     it; the statistics curve colours from `menu.cfg` (the original's table S 0087f8c8 not compared); `debug=true`
     shows the developer panel.
   - **The free game** (§6.16): eight rows, the original's six and core.game's seventh and eighth (`patches/free-game-rows.xml`;
     a row past the map's start positions is disabled, starts nobody and carries no value; rows seven and eight start without a
     team, past the original's six team icons); the panel lives in `core.game`; the map's stored player
     names (row 0 shows `!Player`, the human keeps the map's name); plain text at the size of `Body_Arial.fnt`
     (13); the start's copy of rows into slots keeps the original's quirk with closed rows, the cleaner
     `Slots(activeOnly)` is a switch; the layout readings of FS §3.5, §3.9 and §3.10: the map list takes the
     container's width and the list's height [inferred], the chooser frame's label is hidden (whether the original
     draws it is not established), the loading bar's negative-width pictures are drawn mirrored [inferred], the end
     dialog's title and text sit inside the centred 480 × 244 frame [inferred].
   - **Particles** ([renderer.md](renderer.md) §16.1): GPU particles with hash draws, not the original's sequence
     (PA §8 allows it); caps of 192 emitters per effect and 24,000 particles in all at Faithful, 64 and 8,000 at
     Low, a refused start retried at the next state change; `sadk_time` wraps every hour; pass 2's volume uses the
     box fixed at the start; work-clip emitters fade out when the clip stops [inferred]; a one-shot of an endless
     effect stops it at once; one fallback fire-point stream per building layer (the original's is process-wide);
     building attachments (the sacrifice movies) advance per frame, the original's per logic tick (`EffectList::Update`
     inside `Building::Update` S 006abcf0); an emitter takes its link's rotation without scale (a scaled link gives
     the original a non-unit quaternion [inferred]).
     The effects follow-up (5281ab9): the effect and movie names (`sacrificeWaitForGoodsGfx`,
     `sacrificeResearchGfx`, `HitDamage`, `ShipSpeedUp`, `BuildingArmor`, `WorkerPause`) are constants citing the
     exe's strings (they could move to `visuals/particles.xml`); a movie's effects are placed once per keyframe at
     the bone [inferred]; the research back-date quirk is kept; the projectile's launch point is approximated by the
     source box's centre; the buffs ignore `showEffects` (its meaning is open).
   - **The computer player** (§6.17): mechanic tests use `MatchKit.WithoutComputers` (computer slots as remote
     humans); the literal good ids are handled two ways (`AiGoodRolesDef` role flags and `GoodRulesDef` flags), to
     be unified; the construction back-off pair and the street builder's source cell go into the extension of
     `core.game.ai.remakestate` (the original's `Store` lacks them); a remake save written before the AI was saved is
     repaired at its first tick (the computer slots activated anew; script-enabled campaign AI profiles are not
     restored);
     references are `Int64` (the original's are 20-byte `Unique`s); crash guards (a profile ticker of 0, a group
     weight total of 0, stage-1 needs without a depot, the production control's endless loop without a controllable
     good). The grids are sized as the original's `Game_LoadWorldFromDescriptor` S 005ac770 does: in
     `WorldBuildPhase.NewGame` before `core.game.players`, for new-game map types only; a save restores them from
     the AI section (`NAI::System::Load` S 005821f0).
   - **The map-script host** (§6.18): `logic` and `gfx` are registered in every match state (the original only
     offline; the network rule is open, [lua.md](lua.md) §4.5); a cinematic ends in one step (the original's steps are
     at least 1.5 s apart); the vocabulary replay covers `core.game` only; page and tutorial messages are type 7,
     letters type 8 [inferred]; `pl_changePlayer` skips a street it cannot rebuild (the original crashes).
   - **The script switches and the defeat letter** (§6.10, §6.18): removing a harbour position or an enemy exclusion
     that is not listed does nothing (the original runs past the vector's end); offline campaign maps post no
     `!DEFEAT`.
   - **Save and load** (§9.1): the remake keeps state the original loses on load (the active deposit order, the
     animal time stamps, the victory state, the ship sinking timer, the open-need index, a few appended fields); the
     game speed is not restored (as the original); ships and the buildings' remake-only fields go into extensions; the chests and the quests are written
     in empty or default form into the original's sections; a load checks section names and
     versions; strings are Latin-1; the original's rebuilds are kept (construction flags, object layers, indexes,
     cancelled street planners, the stock running total); the military's path cache is empty with stamp 0 after a
     load (the original stamps the load tick); the saved next-tick time is the float32 sum.
5. The unnamed `rand() % 6` caller of `StepDirection` (MR §3.1); if it is simulation code it is a C-runtime draw
   inside the simulation.
6. The stall picture (§4.1) is inferred; one look in a two-player match with a pulled cable settles it.
7. Message ids: the original's counter is not saved and repeats ids after a load (EC §7); the remake keys messages
   by the `(tick, seq)` of the posting event.
