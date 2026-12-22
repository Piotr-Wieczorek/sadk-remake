# Remake: performance — budgets, the original's techniques, what the remake does

Draft of 2026-10-15. Part of the remake design set ([README.md](README.md)). How fast the remake has to be, how that
is measured, and every technique the original uses to save CPU, GPU, memory or load time, with what the remake does
with each one: keep it exactly, adopt the idea with modern means, leave it to Godot, or drop it. Rendering details are
in [renderer.md](renderer.md), the simulation interface in [sim-boundary.md](sim-boundary.md).

Tags: **[binding]**, **[draft]**, and the source tags of the cited documents (sections of `../sim/*.md`);
**[measured]** = counted with the testbed viewer on 2026-10-15 (the viewer's map half is retired, so new map measurements use `core.game.mapview` with `stats=true`, or the map editor `core.mapeditor`; Compatibility renderer under a virtual display on the
Linux box: draw calls and triangles are real, times are not). Short names: R = `../sim/rendering.md`, WO =
`../sim/world-objects-rendering.md`, P = `../sim/particles.md`, AM = `../sim/animation-models.md`, LC =
`../sim/logic-core.md`, MR = `../sim/map-resources.md`, ST = `../sim/streets-transport.md`, AI = `../sim/ai-player.md`,
AU = `../sim/audio.md`, PV = `../sim/players-victory.md`, RR = `../remake-rendering.md`.

## 1. Budgets [draft]

- **GPU**: the remake must not load the GPU more than the original for the same picture (maintainer, 2026-10-14;
  RR §4.2). The faithful presets (light shadows, planar mirror at reduced size, no SSAO) are the reference; the
  refined extras cost more by choice and are switches.
- **Simulation**: a headless run of a converted late-game save, eight players, must manage **several hundred ticks
  per second** on one core. The original needs 30 ticks per second at speed 3 on 2008 hardware; the margin covers
  the slowest peer of a lockstep match and fast replays.
- **Frame**: the presentation's own CPU work (applying tick records, interpolation, uploads) stays below a few
  milliseconds at the default zoom; nothing scales with the map's size, only with what is in view.
- **Loading**: a match loads in a few seconds after the first start (the conversion is cached, [assets.md](assets.md)
  §4); nothing is read from disk during play except streamed music and voices.
- **Cores while loading**: the presentation's background work (the parallel loops of the terrain normals and bakes, the
  shore field, the ground occlusion, the terrain's level of detail and the street lays, and the world's build in
  `MatchMode`) runs on one scheduler of every core but two, at least one (`Sadk.Presentation.Rendering.ParallelWork`:
  the concurrent half of a `ConcurrentExclusiveSchedulerPair` over the thread pool). The limit covers all of it together,
  so overlapping loops cannot fill every core, and the main thread and Godot's audio mixing thread keep two. A thread
  that starts a loop waits while the scheduler's threads run it; a loop nested in a task of the scheduler runs inline on
  that task's thread, so nesting cannot deadlock (checked: nested loops, a loop in a task of the scheduler waited from a
  thread outside it, and overlapping loops from three threads with one and two threads, none blocks; the peak of loop
  bodies at once is the limit). The world's build hides the scheduler from its own code
  (`TaskCreationOptions.HideScheduler`): it compiles the map's C# script and blocks on Roslyn, whose continuations would
  otherwise queue behind the slot the build holds. It holds one slot while it runs, so with one thread (two or three
  cores) a loop started meanwhile waits for it; the presentation's loops start after the build, when its layers are
  shown. Not limited: Godot's worker pool (shader compilation, the terrain's group tasks), the editor's and the
  converter's loops. What the audio probe (`tools/audio-probe`) measured with it and what is left to measure (the load
  time with the limit): [known-bugs.md](../known-bugs.md), the music while a map loads.

## 2. Measuring [draft]

- **GPU time per view, not clock speed** (RR §4.2): the debug overlay shows per-view GPU and CPU time, draw calls of
  the visible and shadow passes, triangles and video memory (the viewer's readout), plus the renderer's own counts
  (render objects per kind, batches, instances, uploads per frame).
- **Benchmarks** run unattended:
  1. the same map, the same camera positions, the original against the remake: GPU time per frame, CPU frame time,
     video memory;
  2. the headless simulation on converted late-game saves: ticks per second, allocations per tick (the target is
     none in the steady state);
  3. regression pictures of fixed camera positions, compared within a tolerance.
- With vertical sync on, the frame rate shows only the cap: comparisons are made with vsync off or by GPU time.

What the viewer measured so far [measured], `MP_6P_ship_ahoi`, before and after the optimisations of 2026-10-15
(sadk-remake branch `viewer-perf`):

| View | Before | After |
|---|---|---|
| normal camera (50°): main view / mirror draw calls | 2 572 / 1 447 | 2 199 / 1 119 |
| flat camera (20°): main view draw calls | 3 452 | 2 810 |
| flat camera with the fog on: main view / mirror draw calls | — | 1 410 / 722 |
| flat camera, fog off → on: main view triangles | — | 1 076 k → 683 k |

The changes: blended foliage batched per region instead of per 4 × 4-cell block (1 614 of 2 373 object batches held
four instances or fewer); the far plane, shadow range and mirror range ending at the fog; animals out of view not
animated; foliage as opaque cutouts by default ([renderer.md](renderer.md) §12). The terrain's ~1 400 surfaces per map
are the largest remaining source of draw calls; the block-instanced terrain of [renderer.md](renderer.md) §10.3 removes
most of them.

## 3. The original's techniques

Recommendation codes: **keep** = reproduce exactly (simulation results, saves, the checksum, the regression capture or the faithful look depend on it); **adopt** = take the idea, implement with modern means; **Godot** = an engine mechanism does it;
**drop**.

### 3.1 Simulation: keep exactly

The original's simulation is cheap by construction, and almost every saving changes **which tick** something happens
on or which stale value a decision reads. Two caches are saved and part of the lockstep checksum. The remake keeps all of this bit for bit except where core.game fixes a bug of the original (`[original-bug]`); every such difference is a named, intended change.

| Technique | Detail | Source |
|---|---|---|
| fixed tick | 0.1 s, unbounded catch-up, a frame over 5 s counts as one tick, single precision throughout | LC §3.1, §8 |
| staggered periodic work | `tick % N` tests offset by the object's unique id or the player index; `Ticker` fires every `period + 1` calls; unsigned / 64-bit remainders | LC §3.5, §8 |
| player recount | 22-tick cycle per player, phase `index × 2`: stocks at phase 0 (hashed), building counts at phase 1, warnings at phase 10 | PV §3.9 |
| statistics | `tick % 600`, work spread over phases 0 to 4, series capped at 960 | PV §3.11 |
| transport | needs every 11 ticks, package revalidation every 3, package needs every 5; one need node per connected network | ST §3.11, §4 |
| carriers, settlers | `(tick + id) % 20` look for work, `% 10` retry put-down, `% 200` street swap, `% 23` replan while parked; street routes planned one leg at a time | ST §4, `../sim/settlers-jobs.md` §3.8 |
| buildings, spawns | worker request 101, deposit search 51, mine search 101, stock keeping `(tick + id) % 30`, regeneration ≥ 100 apart; spawn points `(tick + phase) % (rate × 1200)` | `../sim/village-buildings.md` §4, LC §3.5 |
| military | enemy distances every 11, garrison allocation every 21, promotion `(tick + id) % 20`, one soldier leaves per building every 10; fight assignment only when dirty | `../sim/military.md` §3 |
| navy | `% 3`, `% 5`, `% 11`, `% 111`, `% 1000` (with the id), searches every 101 and 102 | `../sim/navy.md` §4 |
| AI | per player `tick + 5 × index`, mostly prime periods (3 to 1423), incremental sweeps of its maps, at most 10 site candidates per step, placement back-off; it acts on stale data by design | AI §3.5, §4, §8 |
| active lists, early outs | deposits only while growing, depleting or timed; static doodads checked only when a map-update batch closes; at most 2 animal roam searches per tick, the longest waiting first; exploration two-state and reveal-only | MR §3.7, §3.9 to §3.11 |
| caches that are state | street-net path costs (saved, hashed; emptied only when the continent is recomputed, so the ×3 busy factor stays as first computed); net-continent ids; package next hop (revalidated every 3rd tick, replanned after 200 checks); attack path lengths (flushed after 111 ticks, one half saved); street traffic over 6 001-update windows | ST §3.5 to §3.7, `../sim/military.md` §3.5 |
| batched map updates | `MapUpdateBatch` grows dirty rectangles and flushes at tick step 8; construction flags in spiral radius 4 (`r + 4` after territory changes); territory only in the source's spiral of radius `r`; elevation flush with 16 vertices of margin | LC §4.2, MR §3.4 to §3.6 |
| data stored in the map | grid bits, continents and ship routes used as stored; levelling never refreshes water, shore or cliff bits | MR §3.3, `../map-format.md` §5.5 |
| searches | reverse A* that stops when the start is first reached, FIFO among equal costs, random choices during the read-back; fixed spiral and neighbour orders; Dijkstra on the flag graph with early exit | MR §3.12, §3.13, ST §3.6 |
| minimal movement state | the cell changes when a step completes; a single-precision interpolator advances per tick; everything else is presentation | `../sim/settlers-jobs.md` §3.8 |
| network | one package per net tick with the checksum first, the host's merge order, net tick length adapted 1 to 10 from the pings | `../sim/network-session.md` §3.7, LC §3.2 |

Two consequences for the remake's code:

- **Presentation queries can never fill a hashed cache** (the original had to switch the path-cost cache off around
  one UI query; the remake makes it structural, [sim-boundary.md](sim-boundary.md) §6.1).
- **Periods are data**, not constants ([binding] architecture §5: no `const`): a table per subsystem that a mod may change and that core.game keeps at the original's values.

Adopted on the simulation side without changing results: the visited grid with a generation counter instead of
clearing (MR §2.9; per-thread scratch if searches ever run off the main thread).

The AI is a special case: a bit-identical AI matters only for replays compared against the original (the remake does not play with the original client); AI §9 judges it a large effort and allows a replacement behind the same
interface, which then keeps the periods as a table for the original's staggered feel.

### 3.2 Presentation: adopt

| Technique of the original | In the remake |
|---|---|
| the terrain block (4 × 4 cells) as the unit of culling, LOD, reveal and hiding objects; a quadtree with nearest-first order and a horizon occluder (R §2.5, WO §3.14) | block as the LOD unit, region (4 × 4 blocks) as the batch unit ([renderer.md](renderer.md) §4.3, §10.3); Redot's frustum culling; the visible block rectangle computed once per frame and shared |
| terrain LOD 0 to 2 by distance with stitched edges (R §3.3) | nesting levels, geomorphing, instanced blocks ([renderer.md](renderer.md) §10.3); the faithful look draws the full grid |
| one instanced renderer per map-object kind, batches of 50, instance colour (R §3.11) | MultiMeshes per kind and region with stable slots ([renderer.md](renderer.md) §4.2) |
| objects hidden with their block until it is revealed (R §3.7) | the block reveal mask read in the vertex shader ([renderer.md](renderer.md) §4.5) |
| cosmetic motion in vertex shaders (R §3.11) | the same, the route buoy included (RR §2.2) |
| one evaluated pose per looping animation, shared by every character playing it (AM §3.8) | the shared clip time of the GPU skinning ([renderer.md](renderer.md) §9); it is also the faithful look (walkers in phase) |
| skinning in the vertex shader, LOD meshes on one skeleton, a palette atlas instead of textures (AM §3.6, §3.14, §3.15) | the same ([renderer.md](renderer.md) §9) |
| characters outside the visible block rectangle not updated (AM §4) | only movers in view are interpolated on the CPU; death sinks become time-based |
| baked light maps, shared materials, rigid single-bone building parts; construction by clip plane and frame subsets (R §3.9) | the same ([renderer.md](renderer.md) §13) |
| one fog-of-war texture read by every shader, no fog pass (R §3.7) | the same ([renderer.md](renderer.md) §4.5) |
| closed-form particles from elapsed time, frozen when hidden, sorted in 20 buckets, one atlas (P §3.5 to §3.12) | the same simulation, on worker threads; one MultiMesh per pass ([renderer.md](renderer.md) §16) |
| the mirror view only while water or ice is in view, with reduced content and resolution (R §3.1) | the same, plus the fog-limited range ([renderer.md](renderer.md) §8.3) |
| no shadow pass while the shadow factor is 0 (sun lower than 20°); caster masks per quality preset (R §2.2, §3.13) | the same skip; casters per descriptor; light shadows by default ([renderer.md](renderer.md) §8.4) |
| one global light per frame from the environment spheres at the focus point (R §3.13) | global shader parameters ([renderer.md](renderer.md) §7.3) |
| a short fog range and a small camera envelope (eye at most 84 units, far plane 500) bound everything drawn | fog that follows the zoom, with far plane, shadow and mirror range and LOD bands ending at the fog ([renderer.md](renderer.md) §11.1) |
| the minimap rendered once, overlays rebuilt when dirty (`../sim/hud-panels.md` §3.7) | the base picture rendered once (`MinimapOverview`, [renderer.md](renderer.md) §8.5); event-driven overlay textures |
| meshes for streets, decals and building sites built on events (WO §3.3, §4) | the same, on worker threads, kept on the GPU |
| at most four ambient sounds, a start-time audibility cut-off at 30 × the minimum distance, footsteps only near the camera, one UI sound per frame (AU §3.3 to §3.9) | a voice budget with the same rules |
| mesh cache, compiled effect cache, map-info cache, failed loads cached, first-run preset from a fill-rate test (AM §3.3, WO §3.11, `../sim/app-shell.md` §3.10) | the converter's output and Redot's caches; shaders compiled behind the loading screen; a negative cache for missing mod assets; a short GPU test for the first preset |

### 3.3 Waste the remake does not copy

| Waste | Where | Instead |
|---|---|---|
| particles drawn **and** updated twice per frame with post effects | P §3.11, R §4.3 | once |
| every effect start re-reads and parses its `.pfx` | P §3.2 | parsed once into descriptors |
| a caustics pass over all visible terrain that adds nothing | R §3.5 | dropped (RR §2.4) |
| a bloom term computed and never shown | R §3.13 | dropped |
| every sound sample decoded at start-up | AU §3.1 | loaded per match, on first use |
| the build checksum recomputed (every script and settings file decrypted) on every call | `../data-loading.md` §3 | once per mod set |
| one synchronous present per loading step, waiting for the vertical sync (about 230 per match) | `../sim/frontend-screens.md` §3.9 | the panel drawn once per change of status text and while the world is built on a worker thread; the layers' `Show` and the HUD stay on the main thread [implemented, sadk-remake 2026-10-25] |
| all scene data and models reloaded for every match | `../data-loading.md` §2 | resident across matches, reloaded only when the mod set changes |
| street geometry streamed into a dynamic buffer every frame, for each view | WO §3.8 | static meshes per street |
| all eight players' border lists rebuilt on any territory change | R §3.8 | the changed rectangle only |
| build-placement icons and HUD rows recomputed every frame | R §3.14, `../sim/hud-panels.md` §4 | on events, or a few times a second |
| goods drawn one call each without culling, every item updated every frame | WO §3.4 | MultiMesh per good and region; only moving items updated |
| every map object ticked each logic tick, visible or not | P §3.14 | events (route ships for the buoy fire) |
| a second fog-of-war texture with no known reader | R §3.7 (open) | dropped unless a reader turns up |
| selection decals re-clipped every frame | WO §3.9 | re-projected on change |
| no frame limiter in menus and pauses | `../sim/app-shell.md` §3.4 | a frame cap and low-processor mode there |
| Nagle's algorithm left on for the host's sockets | `../sim/lan-and-transport.md` §3.4 | no delay on every socket (the wire format is unchanged) |
| frame-rate dependent smoothing and sinking | `../sim/camera-input-cutscenes.md` §8, AM §4 | time-based |

### 3.4 Garbage on the main thread

The main thread draws while the simulation runs on its own thread; a collection stops both, and a gen1 collection costs what
survived gen0. Godot's C# binding tracks every wrapper of a native value (each `GodotObject`, `StringName`, `NodePath`,
`Callable`, `Godot.Collections.Array` and `Dictionary`, and each `Variant` holding anything but a bool, a number, a vector, a
rectangle, a plane, a quaternion, a colour or a `Rid`: a matrix, a basis, a transform, a box, a string, an object, a packed
array) with a disposer, a `WeakReference<IDisposable>` and a node of a `ConcurrentDictionary`. The weak reference has a
finalizer of its own, so it survives one collection even when the wrapper was disposed: such an object made every frame is
promoted to gen1 whatever its user does. In a heap census of a late Ship Ahoi match at speed 20 on the game PC (2026-12-20)
gen1 held 17,331 of those dictionary nodes and weak references, 9,662 variant disposers and 6,799 `StringName`s.

Code that runs every frame or for every tick record on the main thread, and a worker's code per job, makes none of these:

| Not per frame or per record | Instead |
|---|---|
| a `StringName` from a string: `GetThemeFont("font")`, `Play(clip)`, `SetShaderParameter("x", v)`, `SetMeta("x", v)`, `Input.IsActionPressed(action)` | `static readonly StringName X = "x";`, or a dictionary of names made once (`BuildingClips.NameOf`, `MatchCamera.ActionName`) |
| a Godot collection: `camera.GetFrustum()`, the empty lists an API wants | read and kept (`FrustumPlanes` asks again only when the camera's projection or camera transform changed); empty collections shared (`MeshSurfaces`) |
| a heap `Variant`: a matrix global every frame, a packed array into a mesh's arrays | an unchanged value not set again (`RenderGlobals.Set(string, Projection)`); an unavoidable one released at once (`GroundLevelMeshes.Put`) |
| a lambda's closure, which is made where the scope of its captured variables begins, on every path through it, also when the lambda is never reached | the lambda in its own method, called only when it is needed (`TerrainNormals.StartPatch`); state passed instead of captured (`ItemPile.Add<TState>`); fields read by a delegate made once (`MapEnvironmentLayer.ExtrasAt`) |
| a delegate from a method group passed every frame | made once in a field (`f ??= Method`) |
| LINQ, `Skip`/`Take`/`ToList`, `string.Split`, a new list per call | loops; lists kept and refilled in place; results kept until their inputs change (`MessageListModel.Shown`, `QuestBook.Lines`); spans (`UiLayout.NextToken`) |
| `foreach` over an interface (`IReadOnlyList<T>`, `IEnumerable<T>`), which boxes the enumerator | an index loop, or `foreach` over the concrete `List<T>` |

How it is checked: the frame log's `main_alloc_b` ([development.md](../development.md) "Game", `--frame-log`) holds the main
thread's exact bytes per frame, and a frame without records shows the nodes' own garbage; an allocation trace names the sites;
`FrameGarbageTests` count the bytes of the interface's Godot-free per-frame calls with `GC.GetAllocatedBytesForCurrentThread`,
which stay at 0. What is still made per record is listed in `docs/known-bugs.md` ("GC: the client's garbage").

### 3.5 Record consumers on the main thread

The main thread takes a frame's tick records in their order (`SimDriver._Process`: `MatchEvents.Publish` for each record, then
`PublishFrame` once); the frame log's `consumers_ms` is that time ([development.md](../development.md) "Game", `--frame-log`).
A late match at speed 20 hands a frame several records with hundreds of events each, so what a consumer does per event or per
record is multiplied by them, and what it does per frame is not.

A consumer applies a record's own events and motion samples per record. What depends only on the state at the frame's end runs
once, with the frame's last record (`TickRecord.MoreFollow` false: `SettlerFeed`, `EntrancePasses`, `CharacterEvasion.Tick`),
and the earlier records keep only what that run needs (`SettlerFeed.Between`, `CharacterEvasion.CatchUp`). Mods' consumers
(`MatchEvents`) get every record and event in order; coalescing is the consumer's own business, never the stream's.

| Not per event, per record or per frame | Instead |
|---|---|
| a walk over every block, cell or entity of the map for one event (a plot's kept ground and a height change each tested all 65,536 terrain blocks of a 1,024 × 1,024 map) | the runs or the band of columns and rows a rectangle overlaps (`TerrainMesher.BlocksUnder`, `BlocksTouching`, `MapData.BlocksOverlapping`), or an index by cell |
| a call into Godot for a value that changes only on an event (every street's world box, asked every frame by the street evasion) | kept and made again by the event that changes it (`StreetLayer.WorldBounds`: after a lay, or when the root moves) |
| a lookup or a call for an item that cannot produce anything (the box of a street with fewer than two figures, which has no pair) | the cheap test first (`CharacterEvasion.Tick`) |
| a profile scope per event (`FrameProfile.Time`: two timestamps and a dictionary write while a frame is timed) | the shares summed in locals and added once per record (`FrameProfile.Add`, `WorldFeeds.ApplyEventsTimed`) |
| the per-frame update of an item whose inputs did not change and whose update would change nothing (a standing figure's logic update and pose check in the street evasion, every frame) | the item marked at rest when its update is a fixed point bit for bit, skipped until an input changes, and every writer of an input clears the mark (`CharacterEvasion`: `CharacterTurn.Rests`; `ConsumerShortcutTests` runs it beside a copy kept from resting) |
| a search of a list for an item it may already hold (a path change per figure, `List.Contains`) | a flag on the item |
| the same value made twice in a row (a moving figure's box of its previous pose, which its sample before made as its current one) | the last result kept with the inputs it was made for, compared bit for bit (`CharacterLayer.BoxAt`) |
| a lookup by id of an object the consumer made itself (the settler feed's figures' layer records, three to five times a frame each) | the reference kept, with the owner's mark that it still holds it (`SettlerFeed.RecordOf`, `CharacterRecord.Live`) |
| a delegate or property read per item for a value that is one for the match (the tick's length through the characters' clock, the grid mirror through a closure and the match context, per carrier) | read once per record (`SettlerFeed.TickInterval`, `CarrierBoats.Grids`) |
| work over a whole row or the whole map for a change of a rectangle (the water's shore overlay over whole rows, the mirror request's boxes from all 65,536 blocks) | only the texels and blocks the rectangle can reach, the rest kept: every changed value lies in a change's rectangle (`WaterMesher.OverlayColumns`, `MirrorBoxesChanged`) |
| the same choice made twice in one record (a figure's type after its sample and again at the record's end) | passed over when nothing it reads changed in between (`SettlerFeed`: `AnimatedSerial`) |
| Godot's math through its indexers in a hot loop (`Transform3D * Aabb` reads `Basis[i][j]` and `Vector3[j]`, a switch each) | the same arithmetic in the same order on the fields, checked bit for bit against Godot's (`WorldBoxes.Transformed`: the characters', the buildings', the objects' and the items' world boxes) |

A kept lookup or a skipped update keeps its plain path (`Plain` on `SettlerFeed`, `CarrierBoats`): the
record consumers' equivalence test (`Renderer/ConsumerEquivalenceTests`) drives a feed on each path over a match's records,
grouped into frames, with figures and buildings added and removed inside a record's events, and compares every call the
character layer and the feed's interfaces get, in order, every float by its bits, and the state after every frame. A change
of such a shortcut comes with a mutation that the test must fail.

### 3.6 Pieces and rules on the simulation's hot paths

A piece or rule that mods may layer ([mods.md](mods.md) §14) costs an interface call and a chain of virtual steps, each
testing for the piece below. Where it runs for every entity every tick (an animal's update, a soldier's state, a fight's
assignment), the base game alone does not pay for it:

- **A direct path while only the base game's class is there.** When the piece is resolved, the exact class is tested
  (`piece.GetType() == typeof(WildAnimal)`; a mod's layer derives from it or replaces it, so a subclass is never taken for
  the base), and the per-entity loop decides once per tick, not per entity. The direct path calls the same base steps the
  virtual handlers run at the bottom of the stack (shared static steps), so the results are the same by construction; a
  mod's piece is asked through the contract and gets every call. A test layers a piece that counts its calls and compares
  its ticks with the direct path's (`AnimalBehaviourTests`). In the base game: `military.fight` (`FightAssigner.Assign`),
  `military.soldierJobs` (`SoldierJobs.StateTable` null), `animal.wild` (`WildAnimal.UpdateAlone`),
  `military.regeneration` (`SoldierJobs.UpdateRegeneration`), `transport.goodsOrders` (the need dispatcher's
  `goodsOrdersAlone`: `GoodsOrderService`'s static steps), `net.streetUpgrade` (`StreetTraffic.UpdateAlone`: the rule's
  answers over the parts of `StreetUpgradeQuery` they read, so the query is not built), `ai.task` (`AiPlayer.RunBaseAlone`:
  while every task and step of a computer player is the base game's class and its profile adds none, decided once per
  schedule, their static steps in the schedule's order; `AiTaskTests` layers a counting step and compares every part of the
  state hash).
- **A search's predicate called per cell is a value type.** The flood fill (`FloodFill.Run<TPredicate>`) is compiled for a
  predicate struct, so the computer players' flag search (`AiFlagSearch.Direct` over the sealed class) calls its tests
  directly; a predicate of any other class goes through the interface as before (`FloodFill.Run(GridCell,
  IFloodFillPredicate)`).
- **A system or a configuration asked every tick is held.** `World.System<T>()` checks the thread and looks the type up
  in a dictionary on every call: a step run for every street, builder or need holds what it asks (the player table, the
  placement classes), as the systems hold their configuration; the village holds the street net for the order system's
  target flags, its entrance flags and its path costs (`VillageSystem.StreetNet`), asked per order and per supplier
  candidate every tick.
- **A definition read per entity tests its exact class.** An `as` or `is` to a class that is not sealed calls the
  runtime's cast helper; a read asked for every animal of every tick (`ResourceSystem.DefOf`) tests the definition's exact
  class first and keeps the cast for any other.
- **A hot method stays inlinable.** The JIT does not inline a method with a `stackalloc` (`TaggedWriter.Section`, called
  per element by the checksum's writers, keeps its untagged test and leaves the tag to `WriteTag`), a `try`, or a
  lambda's closure, and it stops at its size budget: a lazily resolved field keeps its first resolve out of line
  (`config ?? ResolveConfig()`, the resolve `NoInlining`), and the small steps a direct path calls are
  `AggressiveInlining` where the budget stopped at them. Checked with `DOTNET_JitDisasm` (the method's Tier1 listing
  holds no call to the step).

How it is measured: `perf stat -e instructions:u,cycles:u` of a headless world run of `MP_6P_megagrid` (12,000 ticks, six
computer players, seed 12345) minus a run with `--ticks=0` (the start-up), builds alternating in one series; per method
`perf record -e instructions:u` with `DOTNET_PerfMapEnabled=1` and `DOTNET_EnableWriteXorExecute=0` (the double mapping
hides the JIT's code from the map). On a machine shared with other jobs the instructions repeat within half a percent,
the cycles do not. The 0.4.0 mod API refactor against the build before it (1d3667f9), [measured] 2026-12-20, the tick
loop's user instructions, median of three:

| Build | Megagrid, 12,000 ticks | |
|---|---|---|
| before the refactor (1d3667f9) | 95.6 G | |
| the refactor (b88baaed; the benchmark's series of the same day) | 104.1 G | +9.0 % (cycles +4.5 %) |
| with `Section` inlined again (6a1ba4de; measured on 9c9b6539) | 97.8 G | +2.2 % |
| with the wild animal's direct path | 94.9 G | −0.7 % |
| with the direct paths of the goods orders, the street upgrade and the regeneration, the lookups held, the animal's type without the cast helper (cd48e6d0; a series of its own against the before's 95.3 G) | 94.0 G | −1.4 % |

core.game's render inputs on the generated change streams (mod-api.md §5.3, the direct path) against the build before them
(900c3d5d), alternating, median of three, `--stream --events --gc`, [measured] 2026-12-21: the megagrid 92.92 G to 92.98 G
(+0.06 %, cycles 57.6 G to 57.4 G), the same events (130,773), 3.6 KB allocated a tick and a mean tick of 0.97 ms in both.
On `MP_6P_ship_ahoi` the run took 0.95 % more user instructions, all of it in the JIT's compiling (`libclrjit` 42.0 % to 42.4 %
of the samples; the game's managed code took 2 % fewer); the same events (303,849), 3.0 KB a tick and a mean tick of
0.36 ms in both.

On `MP_6P_ship_ahoi` (the same set-up) the simulation thread's instructions by method, `perf record -e instructions:u -c
500009`, the samples of the game's managed code (the headless runner's report left out; the JIT's and the runtime's native
code is not counted, it is mostly the start-up's compiling), median of three runs per build, the builds of a round run side
by side, [measured] 2026-12-20:

| Build | Game code | Cast helpers | Dispatch stubs |
|---|---|---|---|
| before the refactor (1d3667f9) | 35,705 | 656 | 1,751 |
| with the direct paths of the goods orders, the street upgrade and the regeneration, the lookups held, the animal's type without the cast helper (cd48e6d0) | 35,082 (−1.7 %) | 632 | 1,895 |
| the base of the computer players' direct path (2aff358e; a series of its own) | 35,701 | 597 | 1,849 |
| with the computer players' direct path and the flag search's value-type predicate | 34,287 | 611 | 1,673 |
| the base of the village's held street net (e9500f70; a series of its own) | 34,047 | 569 | 1,581 |
| with the street net held for the order system's target and entrance flags and path costs | 33,479 | 633 | 1,645 |

The held street net moves the order system's own lookups: `VillageSystem.EntranceFlagOf` 322 to 47 samples,
`TargetFlag` 239 to 109, the soldier supplier search (`FindSoldierSupplier`, one path cost and one entrance flag per
barracks) 1,209 to 663 (medians of three); `UpdateOrders` and `Nodes`, which gained the unserved marks in 0.4.0, stay at
about 220 each (a byte test per order; the marks are the moments' state, not a dispatch).

Single runs of one build vary by about 1,000 samples of game code and by 100 to 250 of the cast helpers (most of them
reference stores into the settlers' lists).

A per-method comparison has to add up what moved: the JIT inlines by profile, so a method's samples move into its caller
in one build and out of it in the other (the settlers' update sat inside `World.UpdateSystems` in the before's runs), and a
first call compiles under whichever caller runs it.

### 3.7 Reusing buffers and keeping snapshots

- The statistics panel fills one point buffer for both graphs. Each curve compares the active slice with its own points
  before copying, smoothing and rebuilding. Smoothing needs only the previous point from the start of each pass. The graph
  keeps the mesh arrays and draw colours while the vertex count stays the same. Axis text follows changes of minute, range or maximum.
  The player list is a snapshot published when the selection changes. Inventory histories are checked in place.
- Audio walks emitters and channels by sorted index. Fades take ordered snapshots into lists kept by their players because
  stopping a channel removes it. The mixer collects ended handles before callbacks run. The minimap keeps its four
  corners. The editor checks the overlay group again on tree or membership changes and checks parent visibility each frame.
- Temporary doodads are visited in id order from a reusable snapshot. Nested removals get a separate list. Garrison
  queries walk slots in order and skip missing soldiers.
- A net session encodes outgoing events into a reusable writer and reads a package through a window bounded by its
  written length. Public byte snapshots remain independent. A frame receiving one handover uses its record array directly.
  Published records and event arrays can outlive the frame. A settler can reuse its immutable path notice without cells
  because it carries only its id. Each emission still occupies its own position in the record. The headless event census
  counts occurrences, including repeated references. Use the tick thread's allocation counter for bytes allocated.

## 4. Decisions taken on 2026-10-15 [draft]

From the maintainer's judgement during the viewer work, each recorded where it applies:

| Decision | Where |
|---|---|
| heavy shadow settings improve the picture very little: light shadows by default, heavier presets as options | [renderer.md](renderer.md) §8.4 |
| the visible upgrade is smoother terrain: the Terrain detail setting (Faithful, Smooth, Smoother, Smoothest) | [renderer.md](renderer.md) §10.2 |
| distance LOD per terrain block | [renderer.md](renderer.md) §10.3 |
| fog follows the zoom | [renderer.md](renderer.md) §11.1 |
| foliage as opaque cutouts with alpha to coverage by default; the original's blending as a switch | [renderer.md](renderer.md) §12 |
| the mirror: planar, made cheaper first (the original's detail levels, fog range, resolution, update rate); pixel-projected reflections as a later Forward+ option; a flipped screen picture does not work from above | [renderer.md](renderer.md) §8.3 |

## 5. Open

1. The reader of the original's second fog-of-war texture (R §10 Q10).
2. The original's terrain vertex counts per LOD level (R §10 Q9) and the size of its post-effect targets.
3. The simulation benchmark's exact target, once a headless simulation exists.
