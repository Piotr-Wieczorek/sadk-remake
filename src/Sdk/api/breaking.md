# Breaking changes of the marked surface

The marked surface (`[ModApi]`, the SDK guide's "The supported surface") is written line by line in `modapi.txt` beside this
file. A line that leaves it (a member or type removed, renamed, or given another signature) is a break: it is named here,
under the version that makes it, before the baseline is written again (`ModApiBaselineTests`, mod-surface.md §3.1 P4).
Each entry gives the removed line as `modapi.txt` wrote it, what to use instead, and the release note. A break raises the
minor while the game is 0.x (`docs/development.md` "Versions"); a member to be removed first carries
`[Obsolete("…", DiagnosticId = "SADKnnnn")]` for one released version.

## 0.4.0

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
