# Breaking changes of the marked surface

The marked surface (`[ModApi]`, the SDK guide's "The supported surface") is written line by line in `modapi.txt` beside this
file. A line that leaves it (a member or type removed, renamed, or given another signature) is a break: it is named here,
under the version that makes it, before the baseline is written again (`ModApiBaselineTests`, mod-surface.md §3.1 P4).
Each entry gives the removed line as `modapi.txt` wrote it, what to use instead, and the release note. A break raises the
minor while the game is 0.x (`docs/development.md` "Versions"); a member to be removed first carries
`[Obsolete("…", DiagnosticId = "SADKnnnn")]` for one released version.

## 0.4.0

The breaks below are in the game since the release 0.3.3, which came out ahead of 0.4.0 (the maintainer's decision: 0.4.0
is the reworked mod API) and named them in its notes. A mod that asks for `^0.3` loads in 0.3.3 and is changed where it
uses one of them.

**The layer base** (one base class for a rule's, a piece's and a command handler's layer; source compatible: a mod's layer
class compiles unchanged, a mod built against 0.3 is built again).

- `type abstract class Sadk.Engine.Simulation.StackedRule<TRule>`
  Now `StackedRule<TRule> : Layer<TRule>`. Nothing to change in a mod's source.
- `TRule Sadk.Engine.Simulation.StackedRule<TRule>.Below { protected get; }`
  Inherited from `Layer<TContract>.Below`. Nothing to change in a mod's source.
- `type abstract class Sadk.Engine.Simulation.StackedPiece<TSelf, TContract>`
  Now `StackedPiece<TSelf, TContract> : Layer<TContract>`; its own nullable `Below` is kept. Nothing to change in a mod's source.
- `type abstract class Sadk.Engine.Simulation.CommandHandler<T> : Sadk.Engine.Simulation.ICommandHandler`
  Now `CommandHandler<T> : Layer<ICommandHandler>, ICommandHandler`. Nothing to change in a mod's source.
- `Sadk.Engine.Simulation.ICommandHandler Sadk.Engine.Simulation.CommandHandler<T>.Below { protected get; }`
  Inherited from `Layer<TContract>.Below`. Nothing to change in a mod's source.

Release note: a rule's layer class (`…Layer`) is generated from its `[GameRule]` interface; `StackedRule`, `StackedPiece`
and `CommandHandler` share the base `Layer<TContract>`. Mods built for 0.3 are built again for 0.4.

**The systems that announce what is drawn** (pattern 3, docs/remake/sim-boundary.md §4.4; source compatible: nothing a mod
calls changed, a mod built against 0.3 is built again).

- `type sealed class Core.Game.Transport.TransportSystem : Sadk.Engine.Simulation.SimSystem, Core.Game.Net.IStreetNetHooks, Core.Game.Settlers.ICarrierJobs, Core.Game.Settlers.ISettlerTransport, Core.Game.Transport.Kernels.IPackageRouting<Core.Game.Transport.Package, Sadk.Engine.Simulation.MapPos>, Sadk.Engine.Simulation.IEntityProvider, Sadk.Engine.Simulation.ISaveSection [SaveSection(0, After = "core.game.settlers"), SimSystem("core.game.transport", After = "core.game.settlers")]`
  Now also `IRenderInputSource` (the packages' holders, `PackageHolderChanged`). Nothing to change in a mod's source.
- `type sealed class Core.Game.Village.VillageSystem : Sadk.Engine.Simulation.SimSystem, Core.Game.Entities.IResourceLinkHandler, Core.Game.INewPlayerHandler, Core.Game.Net.IStreetNetHooks, Core.Game.Settlers.IConstructorJobs, Core.Game.Settlers.ISettlerBuildings, Core.Game.Settlers.ISettlerHomes, Core.Game.Settlers.ISettlerWorkplaces, Core.Game.Settlers.ISpecialistJobs, Core.Game.Settlers.IWorkerJobs, Core.Game.Transport.ITransportVillage, Sadk.Engine.Simulation.IBuildingBuffsView, Sadk.Engine.Simulation.IComponentView, Sadk.Engine.Simulation.IEntityProvider, Sadk.Engine.Simulation.IMapSectionSource, Sadk.Engine.Simulation.IPlayerBuildingsView, Sadk.Engine.Simulation.IPlayerStockView, Sadk.Engine.Simulation.ISaveSection, Sadk.Engine.Simulation.IUpgradeQueries, Sadk.Engine.Simulation.IWorkBehaviourView [SaveSection(0, After = "core.game.players"), SimSystem("core.game.village", After = "core.game.mapbatch.begin")]`
  Now also `IRenderInputSource` (the buildings' render inputs and the sites' stock). Nothing to change in a mod's source.
- `type sealed class Core.Game.Navy.NavySystem : Sadk.Engine.Simulation.SimSystem, Core.Game.Military.IMilitaryNavy, Core.Game.Navy.IVillageNavy, Core.Game.Net.IStreetNetHooks, Core.Game.Sacrifices.ISacrificeNavy, Core.Game.Settlers.ISettlerShips, Sadk.Engine.Simulation.IEntityProvider, Sadk.Engine.Simulation.IMapPartSource, Sadk.Engine.Simulation.IMapSectionSource, Sadk.Engine.Simulation.IMotionSource, Sadk.Engine.Simulation.INavyQueries, Sadk.Engine.Simulation.ISaveSection [BuildOrder(2, Before = "core.game.settlers"), SaveSection(1), SimSystem("core.game.navy", After = "core.game.military")]`
  Now also `IRenderInputSource` (the ships' render inputs, `ShipRenderInputsChanged`, and whether a route is served, `ShipRouteServedChanged`). Nothing to change in a mod's source.

**Map-sized shader globals are texture arrays** (shader source: a mod's shader that calls the functions of the base
game's includes compiles unchanged; one that samples these globals itself is changed).

- `global uniform sampler2DArray sadk_tg_heights`, `sadk_tg_normals`, `sadk_tg_layers`, `sadk_tg_scales`,
  `sadk_terrain_levels`, `sadk_terrain_normals`, `sadk_plot_cover`, `sadk_fow_tex`, `sadk_fow_blocks`,
  `sadk_ground_occlusion`, and the water material's `overlay` and `shore_field`
  Each was one `sampler2D` of the map's size and is now a `sampler2DArray` with one layer per tile along the terrain's
  chunks, so a change sends only the tiles it touches (renderer.md §10.6 "Tiles"). Read a texel through
  `sadk_tile_texel` or `sadk_tile_uv` of `shaders/tiles.gdshaderinc` with the shape global that stands beside each
  texture, or through the include that owns the texture (`fow.gdshaderinc`, `terrain/occlusion.gdshaderinc`,
  `buildings/plot_cover.gdshaderinc`, the terrain's own includes).

**Ground looks by name** (data, an addition: every file that loaded before loads unchanged; no marked line changed).

- `shaders/terrain/types.xml <Type>` may leave out `id` and have only a `name` (`<mod id>.<name>`): a look of a mod or a map,
  numbered when the table is read, after every numbered one (renderer.md §10.6 "Looks by name"). `terrain_static_data.xml
  <Pattern type>` may name a look instead of numbering it. A map whose content mod has a look of its own (the map editor's
  Edit, Ground looks) names it so: such a map needs 0.4.

Release note: a mod's or a map's ground look has a name, and the game numbers it when it loads, so the looks of two mods or
maps never meet; the base game's seven keep their numbers 0 to 6.

**A sacrifices view counts its changes** (pattern 3, docs/remake/sim-boundary.md §4.4; a mod's system that implements
`ISacrificesView` adds one member, nothing else changes).

- `System.Int32 Sadk.Engine.Simulation.ISacrificesView.ModifiersVersion { get; }`
  New and required: a number that changes whenever an answer of `Effective` or `Flag` changes. The buildings' buffs are compared
  again after a tick only when it differs, so no view is asked for every building after every tick. A view over core.game's
  tables returns `World.System<SacrificeSystem>().ModifiersVersion` plus a count of its own changes.

**A good list walks without garbage** (source compatible: `foreach` over a `GoodAmountList` compiles unchanged, a mod built
against 0.3 is built again).

- `System.Collections.Generic.IEnumerator<Sadk.Engine.Content.GoodAmount> Sadk.Engine.Content.GoodAmountList.GetEnumerator()`
  Now returns the list's struct enumerator, `List<GoodAmount>.Enumerator`; `IEnumerable<GoodAmount>.GetEnumerator()` is
  implemented explicitly. Nothing to change in a mod's source.

Release note: `foreach` over a `GoodAmountList` (a definition's costs) allocates nothing.

**The buildings are not published to the read model's frames** (docs/remake/sim-boundary.md §4.3 "Snapshots come from a
source generator": the presentation draws the buildings from the tick records and the interface asks them through
questions; the game switched the view over to no frame, so its copy had no reader).

- `type interface Sadk.Engine.Simulation.IBuildingView : Sadk.Engine.Simulation.IEntityView [Published(System.Collections.ObjectModel.ReadOnlyCollection`1[System.Reflection.CustomAttributeTypedArgument])]`
  Now without `[Published("building")]`. Read a building on the thread that holds the world (a question's `Answer`, a
  system), or keep what the records say of it (`BuildingAdded`, `BuildingRenderInputsChanged`, `MatchContext.Events`).
- `override System.Void Sadk.Engine.Simulation.BuildingViewPublisher.Copy(Sadk.Engine.Simulation.IBuildingView live, Sadk.Engine.Simulation.BuildingViewSnapshot into)`
  Removed with the generated `BuildingViewPublisher` and `BuildingViewSnapshot`; a frame holds no building.

Release note: a frame of the read model no longer holds the buildings; `ShownWorld.SwitchOver(typeof(IBuildingView))` finds
no publisher. A mod reads them through a question or keeps them from the tick records.

**The military flag from the tick records** (pattern 3, docs/remake/sim-boundary.md §4.4: the buildings are drawn from what
each tick sends, so a flag provider is asked when a building's render inputs change, not per frame with the live world).

- `Core.Game.Rendering.Buildings.MilitaryFlagState? Core.Game.Rendering.Buildings.IMilitaryFlagProvider.FlagOf(Sadk.Engine.Simulation.IWorldView world, Sadk.Engine.Simulation.EntityId building)`
  Now `FlagOf(BuildingDef type, BuildingRenderInputs inputs)`: the building's type and what the records last said of it
  (`BuildingRenderInputs`: occupied, the territory active, the flag's soldier count, the wanted kind, the zone, under
  construction). A provider that read more of the world keeps it itself from the records (`MatchContext.Events`).
- `static Core.Game.Rendering.Buildings.MilitaryFlagState? Core.Game.Rendering.Buildings.BuildingFlags.FlagOf(Sadk.Engine.Simulation.IWorldView world, Sadk.Engine.Simulation.EntityId building)`
  Now `BuildingFlags.FlagOf(BuildingDef type, BuildingRenderInputs inputs)`; the inputs of a building come with
  `BuildingRenderInputsChanged`, or from `VillageSystem.RenderInputsOf(building)` on the simulation's side.

Release note: a military flag provider (`IMilitaryFlagProvider`) answers from the building's type and its
`BuildingRenderInputs` in place of the world and the building's id.

**The main thread of a match reads no live world** (pattern 3 step 2, docs/remake/sim-boundary.md §4.4 "The interface's
reads" and "The facade"; a change of behaviour, no signature changed).

- `Sadk.Engine.Simulation.IWorldView Core.Game.Rendering.MatchContext.World { get; init; }`
  While the match's simulation thread runs, the world a part is given answers the match's fixed values (`Setup`, `Rules`,
  `MatchSettings`, `Registry`, `Config<T>`), the grid mirror (`Map`), the shown tick and session values. `View<T>()`,
  `TryGet<T>` and `Query` for anything that is not published throw an `InvalidOperationException` naming the replacement;
  at the handoff of 0.3 they read the live world. Use `MatchContext.Players` (the roster), `MatchContext.MapInfo`,
  `MatchContext.Events`, or ask: `MatchContext.Ask(world => …, answer => …)`, `MatchContext.Ask(query, answer => …)`,
  `MenuSelection.Ask` in a selection action, a standing `ISimHost.Watch` / `WatchedAnswer<TQuery, TResult>`. Without a
  simulation thread (`thread=false`, the map editor, a test's host) the reads are live as before and a question is
  answered at once.
  `ISimHost.World` (off the marked surface; a mod reaches it through `SimDriver.Host`) is the same facade, with the same
  rule.

Release note: a match part, a HUD widget or a tool of a mod that read the world's views on the main thread asks a question
instead (the SDK guide, "What a part reads of the world"); a read that is left throws and names what to use. Code of a mod
that runs in the simulation (systems, rule layers, commands, component states, an info box's `BoxContent.Read`) is not
affected.

**The simulation runs on its own clock** (pattern 3 step 2, docs/remake/sim-boundary.md §4.3; a change of behaviour, no
line of the marked surface changed).

- `System.Boolean Sadk.Presentation.Simulation.SimDriver.Hold { get; set; }`
  Unchanged in form. The hold is a request to the simulation thread now: the ticks stop at that thread's next service
  point, so a tick that runs when the hold is set still ends, and one that became due meanwhile may run.

A command submitted from the main thread (`ISimHost.Submit`, off the marked surface) no longer runs inside the call while
the simulation thread runs: it is posted and runs between two ticks; its result comes as `CommandResolved` with a later
frame, or from `SimHost.Post`'s ticket. `ISimHost.BeginDraw` and `EndDraw` (off the marked surface) are gone, with the
handoff they marked; `ISimHost.SetPaused` and `SetHeld` are the pause and the hold.

Release note: a mod's command does not take effect inside `Submit` any more; a part that read the result right after
submitting waits for the command's `CommandResolved` event instead.

**The info boxes read on the simulation's thread** (pattern 3 step 2, docs/remake/sim-boundary.md §4.4 "The interface's
reads": the main thread of a match reads no live world, so a box's content is a standing question that the thread holding
the world answers with every frame). A box is two classes now: its content (`BoxContent`, read from the world) and its shown
part (`InfoBoxPart`, which builds and writes the members from `Shown`).

- `virtual System.Void Core.Game.Rendering.Selection.InfoBoxPart.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now `BoxContent.Read(IWorldView world, SelectionTarget target, int local)` on the box's content class: move the
  override and the values it sets there, derive the part from `InfoBoxPart<TContent>` and read them from `Shown`
  (`public int Requests => Shown.Requests;`). `InfoBoxPart.Read(world, target, local)` reads the content at once where no
  simulation thread runs (tests, a still world).
- `override System.Void Core.Game.Rendering.Selection.BuildingDefaultBoxPart.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now `BuildingDefaultBoxContent.Read`; the part's properties still give the values (from `Shown`).
- `override System.Void Core.Game.Rendering.Selection.CatapultBoxPart.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now `CatapultShown.Read`; the part's properties still give the values (from `Shown`).
- `override System.Void Core.Game.Rendering.Selection.ConstructionBoxPart.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now `ConstructionBoxContent.Read`; the part's properties still give the values (from `Shown`).
- `override System.Void Core.Game.Rendering.Selection.DepotBoxPart.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now `DepotBoxContent.Read`; the part's properties still give the values (from `Shown`).
- `override System.Void Core.Game.Rendering.Selection.FightBoxPart.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now `FightShown.Read`; the part's properties still give the values (from `Shown`).
- `override System.Void Core.Game.Rendering.Selection.FlagBoxPart.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now `FlagBoxContent.Read`; the part's properties still give the values (from `Shown`).
- `override System.Void Core.Game.Rendering.Selection.MilitaryBoxPart.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now `MilitaryShown.Read`; the part's properties still give the values (from `Shown`).
- `override System.Void Core.Game.Rendering.Selection.ProductionBoxPart.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now `ProductionBoxContent.Read`; the part's properties still give the values (from `Shown`).
- `override System.Void Core.Game.Rendering.Selection.SacrificeBoxPart.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now `SacrificeShown.Read`; the part's properties still give the values (from `Shown`).
- `override System.Void Core.Game.Rendering.Selection.ShipBoxPart.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now `ShipShown.Read`; the part's properties still give the values (from `Shown`).
- `Sadk.Engine.Content.BuildingDef? Core.Game.Rendering.Selection.InfoBoxPart.Building { get; protected set; }`
  Read-only on the part (`Shown.Building`); a content class sets `BoxContent.Building` in its `Read`.
- `System.String Core.Game.Rendering.Selection.InfoBoxPart.Headline { get; protected set; }`
  Read-only on the part (`Shown.Headline`); a content class sets `BoxContent.Headline` in its `Read`.
- `System.String? Core.Game.Rendering.Selection.InfoBoxPart.Help { get; protected set; }`
  Read-only on the part (`Shown.Help`); a content class sets `BoxContent.Help` in its `Read`.
- `virtual System.Boolean Core.Game.Rendering.Selection.InfoBoxPart.HeadlineFromBuilding { get; }`
  Now `virtual bool BoxContent.HeadlineFromBuilding`: override it on the content class.
- `virtual System.Void Core.Game.Rendering.Selection.InfoBoxExtension.Update(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local)`
  Now a content reader, registered with `InfoBoxes.ExtendContent(box, (world, target, local, content) => …)` (or together
  with the extension, `InfoBoxes.ExtendWithContent`): it runs on the thread that holds the world after the box's own `Read`,
  changes the content there and fills the mod's own data (`content.Extra<T>()`), which the extension reads on the main thread
  from `Part.Shown.Extra<T>()`. What the reader needs from the main thread is set in `InfoBoxExtension.Opened()` or by a
  click, in a value both threads may read.
- `System.Void Core.Game.Rendering.Selection.DepotBoxPart.SetSlot(System.Int32 index, Sadk.Presentation.Ui.GoodSlot slot)`
  Now `DepotBoxContent.SetSlot(int index, GoodSlot slot)`, called by a content reader (`(DepotBoxContent)content`).
- `Core.Game.Rendering.Selection.MilitaryBoxContent? Core.Game.Rendering.Selection.MilitaryBoxPart.Content { get; set; }`
  Read-only on the part; a content reader sets `MilitaryShown.Content` (`(MilitaryShown)content`).
- `System.Void Core.Game.Rendering.Selection.ShipBoxPart.ShowShip(Sadk.Engine.Simulation.IWorldView world, Core.Game.Rendering.Selection.SelectionTarget target, System.Int32 local, Sadk.Engine.Simulation.EntityId ship)`
  Now `ShipShown.ShowShip(world, target, local, ship)`, called by a content reader in every reading that wants another ship
  than the box's own (a reading starts with the route's first ship).

Release note: an info box's content is read on the simulation's thread: a mod's box moves its `Update` into a content class
(`BoxContent.Read`), a mod's extension moves its `Update` into a content reader (`InfoBoxes.ExtendContent`). The parts'
value properties are unchanged.

**The selection's reading functions run on the simulation's thread** (the same step): the functions below are called with a
copy of the selection (`MenuSelection.IsReader`) whose `World` is the live world, on the thread that holds the world; their
answers reach the main thread as plain data with the next frame (`SelectionFacts`, `SelectionChoice`). Their signatures are
unchanged and they are marked `[ReadsWorld]`. Nothing to change in a mod's source that only reads `s.World` and the
selection's values there; a function that touched the main thread's state (a Godot node, a mod's unguarded field) no longer
may. `SelectionAction.Command` and `SelectionAction.Run` stay on the main thread: there `s.World` is no live world while the
simulation runs on its own thread, so a step that needs the world asks (`s.Ask(world => …, answer => …)`).

- `System.Boolean Core.Game.Rendering.Selection.IInfoBox.Keeps(Core.Game.Rendering.Selection.MenuSelection selection)`
  Now marked `[ReadsWorld]`: called on the thread that holds the world.
- `System.Collections.Generic.IReadOnlyList<System.String?> Core.Game.Rendering.Selection.IInfoBox.Actions(Core.Game.Rendering.Selection.MenuSelection selection)`
  Now marked `[ReadsWorld]`: called on the thread that holds the world.
- `System.Func<Core.Game.Rendering.Selection.MenuSelection, System.Boolean>? Core.Game.Rendering.Selection.InfoBox.KeepsWhen { get; init; }`
  Now marked `[ReadsWorld]`: called on the thread that holds the world.
- `System.Func<Core.Game.Rendering.Selection.MenuSelection, System.Collections.Generic.IReadOnlyList<System.String?>>? Core.Game.Rendering.Selection.InfoBox.ActionsOf { get; init; }`
  Now marked `[ReadsWorld]`: called on the thread that holds the world.
- `virtual System.Boolean Core.Game.Rendering.Selection.InfoBox.Keeps(Core.Game.Rendering.Selection.MenuSelection selection)`
  Now marked `[ReadsWorld]`: called on the thread that holds the world.
- `virtual System.Collections.Generic.IReadOnlyList<System.String?> Core.Game.Rendering.Selection.InfoBox.Actions(Core.Game.Rendering.Selection.MenuSelection selection)`
  Now marked `[ReadsWorld]`: called on the thread that holds the world.
- `static Sadk.Presentation.Ui.GoodSlot Core.Game.Rendering.Selection.InfoBoxMilitary.SoldierEntry(Sadk.Engine.Simulation.EntityId id, Sadk.Engine.Simulation.ISoldierView s)`
  Now marked `[ReadsWorld]`: called on the thread that holds the world.
- `System.Func<Core.Game.Rendering.Selection.MenuSelection, System.String>? Core.Game.Rendering.Selection.SelectionAction.Shown { get; init; }`
  Now marked `[ReadsWorld]`: called on the thread that holds the world.
- `System.Func<Core.Game.Rendering.Selection.MenuSelection, System.ValueTuple<System.Boolean, System.Int32>>? Core.Game.Rendering.Selection.SelectionAction.Availability { get; init; }`
  Now marked `[ReadsWorld]`: called on the thread that holds the world.
- `System.String Core.Game.Rendering.Selection.SelectionAction.ShownFor(Core.Game.Rendering.Selection.MenuSelection selection)`
  Now marked `[ReadsWorld]`: called on the thread that holds the world.
- `System.ValueTuple<System.Boolean, System.Int32> Core.Game.Rendering.Selection.SelectionAction.AvailableFor(Core.Game.Rendering.Selection.MenuSelection selection)`
  Now marked `[ReadsWorld]`: called on the thread that holds the world.

Release note: an action's `Availability` and `Shown` and a box's `Actions` and `Keeps` run on the simulation's thread; an
action's `Command` or `Run` that read the world asks it with `MenuSelection.Ask`.

**The interface's rule functions over the world's views** (the same step): a function of the interface that takes a view of
the live world is marked `[ReadsWorld]` and is called only where the world may be read (in a question's `Answer`, in another
marked function, in the match's set-up); the main thread of a match uses the form over plain data beside it.

- `static System.String Core.Game.Rendering.Avatars.AvatarNames.ForPlayer(Sadk.Engine.Simulation.IWorldView w, System.Int32 slot, Core.Game.IPlayerView p, out System.Boolean slotAvatar)`
  Now marked `[ReadsWorld]`. On the main thread use
  `AvatarNames.ForPlayer(int mapType, MatchSetup setup, in PlayerRow p, out bool slotAvatar)` with the match's roster
  (`MatchContext.Players.Of(slot)`) and `MatchContext.MapInfo.MapType`.

Release note: `AvatarNames.ForPlayer` over the world's views is for the thread that holds the world; the interface uses the
form over a `PlayerRow` of the match's roster.

**The lockstep checks one part of the world a net tick** (docs/remake/multiplayer.md §6; the original's checksum and its order
go: the remake plays only with remakes).

- `virtual System.Int32 Sadk.Engine.Simulation.SimSystem.ChecksumOrder { get; }`
  Removed. A system has no place in a transmitted checksum any more: every system's state hash (`WriteState`, which writes
  `WriteChecksum` by default, then its `[Saved]` members) goes with the net ticks in turn, the systems by their ids in ordinal
  order (`World.CheckParts`). A mod's system that overrode it drops the override.
- `override System.Int32 Core.Game.Military.MilitarySystem.ChecksumOrder { get; }`
  Removed with the base member.
- `override System.Int32 Core.Game.Navy.NavySystem.ChecksumOrder { get; }`
  Removed with the base member.
- `override System.Int32 Core.Game.Net.StreetNetSystem.ChecksumOrder { get; }`
  Removed with the base member.
- `override System.Int32 Core.Game.PlayerTable.ChecksumOrder { get; }`
  Removed with the base member.
- `override System.Int32 Core.Game.Settlers.SettlerSystem.ChecksumOrder { get; }`
  Removed with the base member.
- `override System.Int32 Core.Game.Transport.TransportSystem.ChecksumOrder { get; }`
  Removed with the base member.
- `override System.Int32 Core.Game.Village.VillageSystem.ChecksumOrder { get; }`
  Removed with the base member.
- `System.UInt32 Sadk.Engine.Simulation.World.ComputeChecksum()`
  Removed. The net tick's check is `World.ComputeNetTickCheck(netTick)` (the random generator, the unique id counter and one
  part's state hash, a `NetTickCheck`); the whole state in one value is `World.ComputeStateHash()`, per part
  `World.ComputeStateHashes()`.

Release note: the lockstep no longer transmits the original's checksum; each net tick carries the random generator, the id
counter and the state hash of one system in turn. A mod's system keeps registering its state through `WriteState` (or
`WriteChecksum`, which `WriteState` writes by default) and its `[Saved]` members; `ChecksumOrder` is gone. A system with a
large state (a grid over the map per player) may give it in pieces the check takes in turn (`StatePieces`,
`WriteStatePiece`, `PiecesByMapArea`, `PieceRange`). A tool that read
`World.ComputeChecksum()` reads `ComputeStateHash()` or `ComputeNetTickCheck(n)`. Command logs and replays of 0.3 are read
without their checksums and replay unproven.
