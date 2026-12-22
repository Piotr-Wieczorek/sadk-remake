# The marked surface, by mechanism

<!-- generated from the code by SurfaceReferenceTests: do not edit; SADK_API_WRITE=1 writes it anew -->

What a mod can name, in the order of the guide ([README.md](README.md)), generated from the game's assemblies as they
load: the mechanism's names (a rule's, a registry's, a service's, a system's id), the types behind them, and the base
game's entries. **Since** is the version that marked an entry (`[ModApi(Since = …)]`; a mark without one dates from
0.2, `-` is not marked: reachable, but it may change without a note). **Original** names the original's functions an
entry's doc comments cite (`S 00xxxxxx` in `sadk_noav.exe`), for whoever compares the two. How to use each mechanism is
the guide's; every definition field is [definitions.md](definitions.md); every marked signature `api/modapi.txt`, and
what changed between versions `api/breaking.md`.

- [Rules](#rules) and [presentation rules](#presentation-rules)
- [Pieces and kinds](#pieces-and-kinds)
- [Services and capabilities](#services-and-capabilities)
- [Systems](#systems)
- [Events](#events)
- [Commands](#commands)
- [Operations](#operations)
- [Definitions](#definitions)
- [Settings](#settings)
- [Open registries](#open-registries)
- [Everything marked, by namespace](#everything-marked-by-namespace)

## Rules

The simulation's decisions by name (`[Slot("name")]` on the contract): a mod replaces one, or wraps it by
deriving from its **layer** (generated from the contract), with a class marked `[SlotImplementation]`. **Base** is the
base game's implementation, the bottom of every stack.

| Rule | Namespace | Contract | Layer | Base | Since | Original |
|---|---|---|---|---|---|---|
| `ai.attack` | `Core.Game.AI.Military` | `IAiAttackRule` | `AiAttackLayer` | `OriginalAiAttack` | 0.2 | S 005a0dd0 |
| `ai.buildingRole` | `Core.Game.AI.Economy` | `IAiBuildingRoleRule` | `AiBuildingRoleLayer` | `CoreGameAiBuildingRole` | 0.4 |  |
| `ai.constructionScore` | `Core.Game.AI.Needs` | `IAiConstructionScoreRule` | `AiConstructionScoreLayer` | `CoreGameAiConstructionScore` | 0.4 | S 00593190 |
| `ai.goodPriority` | `Core.Game.AI.Needs` | `IAiGoodPriorityRule` | `AiGoodPriorityLayer` | `OriginalAiGoodPriority` | 0.2 | S 00554bc0, S 00593190 |
| `ai.militaryRanking` | `Core.Game.AI.Expansion` | `IAiMilitaryRankingRule` | `AiMilitaryRankingLayer` | `CoreGameAiMilitaryRanking` | 0.4 | S 005a8310 |
| `ai.producer` | `Core.Game.AI.Needs` | `IAiProducerRule` | `AiProducerLayer` | `OriginalAiProducer` | 0.2 | S 005936e0, S 00592c40 |
| `ai.profile` | `Core.Game.AI` | `IAiProfileRule` | `AiProfileLayer` | `CoreGameAiProfile` | 0.4 | S 005abb60 |
| `ai.siteRank` | `Core.Game.AI.Expansion` | `IAiSiteRankRule` | `AiSiteRankLayer` | `CoreGameAiSiteRank` | 0.4 | S 005a8040, S 005a81b8, S 005a80a7, … |
| `ai.siteScore` | `Core.Game.AI.Construction` | `IAiSiteScoreRule` | `AiSiteScoreLayer` | `CoreGameAiSiteScore` | 0.4 | S 00534830, S 005a9080, S 0058dae0 |
| `ai.soldierKind` | `Core.Game.AI.Military` | `IAiSoldierKindRule` | `AiSoldierKindLayer` | `CoreGameAiSoldierKind` | 0.4 | S 0059f370 |
| `ai.streetKind` | `Core.Game.AI.Streets` | `IAiStreetKindRule` | `AiStreetKindLayer` | `CoreGameAiStreetKind` | 0.4 | S 005a3050 |
| `ai.strength` | `Core.Game.AI.Military` | `IAiStrengthRule` | `AiStrengthLayer` | `OriginalAiStrength` | 0.2 | S 0059e6c0, S 0059f0b0 |
| `chests.opened` | `Core.Game.Chests` | `IChestOpenedRule` | `ChestOpenedLayer` | `OriginalChestOpened` | 0.2 | S 0052d660, S 005587c0 |
| `construction.builderFinished` | `Core.Game.Settlers` | `IBuilderFinishedRule` | `BuilderFinishedLayer` | `OriginalBuilderFinished` | 0.2 | S 0065e1d0, S 00656740, S 00564eb0 |
| `map.cellOwner` | `Core.Game.Map` | `ICellOwnerRule` | `CellOwnerLayer` | `CoreGameCellOwner` | 0.4 | S 00679510 |
| `map.patternFlush` | `Core.Game.Entities` | `IPatternFlushRule` | `PatternFlushLayer` | `CoreGamePatternFlush` | 0.2 | S 006730e0, S 00674470 |
| `map.resourceConsume` | `Core.Game.Entities` | `IResourceConsumeRule` | `ResourceConsumeLayer` | `CoreGameResourceConsume` | 0.4 | S 00674650 |
| `map.siteTest` | `Core.Game.Map` | `ISiteTestRule` | `SiteTestLayer` | `CoreGameSiteTest` | 0.4 | S 0052fbe0 |
| `match.playerStart` | `Core.Game` | `IPlayerStartRule` | `PlayerStartLayer` | `CoreGamePlayerStart` | 0.4 | S 005abb60, S 0055b020 |
| `military.attackReach` | `Core.Game.Military` | `IAttackReachRule` | `AttackReachLayer` | `OriginalAttackReach` | 0.2 | S 00574fe0, S 00575320, S 00575dc0, … |
| `military.groupSuperiority` | `Core.Game.Military` | `IGroupSuperiorityRule` | `GroupSuperiorityLayer` | `OriginalGroupSuperiority` | 0.2 | S 007e6d70, S 005735b0 |
| `military.promotionOrder` | `Core.Game.Military.Barracks` | `IPromotionOrderRule` | `PromotionOrderLayer` | `OriginalPromotionOrder` | 0.2 | S 00569970, S 00569b60, S 00564320, … |
| `military.regeneration` | `Core.Game.Military` | `IRegenerationRule` | `RegenerationLayer` | `CoreGameRegeneration` | 0.4 | S 0065dbc0 |
| `military.soldierUpgrade` | `Core.Game.Military.Barracks` | `ISoldierUpgradeRule` | `SoldierUpgradeLayer` | `CoreGameSoldierUpgrade` | 0.2 | S 00569970 |
| `military.strike` | `Core.Game.Military` | `IStrikeRule` | `StrikeLayer` | `CoreGameStrike` | 0.2 | S 007798d0, S 005721a0, S 00659260 |
| `movement.stepSpeed` | `Core.Game.Settlers` | `IStepSpeedRule` | `StepSpeedLayer` | `OriginalStepSpeed` | 0.2 | S 00773a40, S 00773ec0 |
| `navy.routeCapacity` | `Core.Game.Navy` | `IRouteCapacityRule` | `RouteCapacityLayer` | `OriginalRouteCapacity` | 0.2 | S 005b6d30, S 005b6bb0 |
| `navy.shipCapacity` | `Core.Game.Navy` | `IShipCapacityRule` | `ShipCapacityLayer` | `CoreGameShipCapacity` | 0.4 | S 005bcc30, S 005b9f30 |
| `net.routing` | `Core.Game.Net` | `IRoutingRule` | `RoutingLayer` | `CoreGameRouting` | 0.4 | S 0066b9e0, S 0066cc30, S 0066be20 |
| `net.streetSplit` | `Core.Game.Net` | `IStreetSplitRule` | `StreetSplitLayer` | `CoreGameStreetSplit` | 0.2 | S 00666900 |
| `net.streetUpgrade` | `Core.Game.Net` | `IStreetUpgradeRule` | `StreetUpgradeLayer` | `CoreGameStreetUpgrade` | 0.2 | S 00668e10 |
| `net.waterStreet` | `Core.Game.Net` | `IWaterStreetRule` | `WaterStreetLayer` | `OriginalWaterStreet` | 0.2 | S 0052e550, S 0052f5c0, S 00776330, … |
| `players.hostility` | `Core.Game` | `IHostilityRule` | `HostilityLayer` | `CoreGameHostility` | 0.4 | S 005be280, S 00674800, S 005bdf70 |
| `players.lowStock` | `Core.Game` | `ILowStockRule` | `LowStockLayer` | `CoreGameLowStock` | 0.4 | S 005bf8a0 |
| `players.startLevel` | `Core.Game` | `IStartLevelRule` | `StartLevelLayer` | `CoreGameStartLevel` | 0.4 | S 005be350, S 005be330, S 0055b020, … |
| `production.mustEat` | `Core.Game.Village` | `IMustEatRule` | `MustEatLayer` | `CoreGameMustEat` | 0.4 | S 00565bd0, S 005657c0, S 00565a70 |
| `production.productAmount` | `Sadk.Engine.Simulation` | `IProductAmountRule` | `ProductAmountLayer` | `Core.Game.Rules.CoreGameProductAmount` | 0.2 | S 006abcf0, S 00661c6f, S 00661c50, … |
| `resources.depositGrowth` | `Core.Game.Entities` | `IDepositGrowthRule` | `DepositGrowthLayer` | `CoreGameDepositGrowth` | 0.4 | S 005431a0 |
| `sacrifice.abort` | `Core.Game.Sacrifices` | `ISacrificeAbortRule` | `SacrificeAbortLayer` | `CoreGameSacrificeAbort` | 0.4 | S 00560ed0 |
| `sacrifice.order` | `Core.Game.Sacrifices` | `ISacrificeOrderRule` | `SacrificeOrderLayer` | `CoreGameSacrificeOrder` | 0.4 | S 00561240 |
| `sacrifice.research` | `Core.Game.Sacrifices` | `ISacrificeResearchRule` | `SacrificeResearchLayer` | `CoreGameSacrificeResearch` | 0.4 | S 005610c0 |
| `sacrifice.start` | `Core.Game.Sacrifices` | `ISacrificeStartRule` | `SacrificeStartLayer` | `CoreGameSacrificeStart` | 0.4 | S 00560f20 |
| `sacrifice.targets` | `Core.Game.Sacrifices` | `ISacrificeTargetRule` | `SacrificeTargetLayer` | `CoreGameSacrificeTargets` | 0.4 | S 005bdf30, S 00627210, S 005615e0 |
| `settlers.home` | `Core.Game.Settlers` | `ISettlerHomeRule` | `SettlerHomeLayer` | `CoreGameSettlerHome` | 0.4 | S 00557fe0 |
| `terrain.walk` | `Core.Game.Map` | `ITerrainWalkRule` | `TerrainWalkLayer` | `CoreGameTerrainWalk` | 0.4 | S 0052d9e0, S 00676840, S 007d9c3c, … |
| `transport.flagOverflow` | `Core.Game.Transport` | `IFlagOverflowRule` | `FlagOverflowLayer` | `OriginalFlagOverflow` | 0.2 | S 0066b640 |
| `transport.groupMembership` | `Sadk.Engine.Simulation` | `IGroupMembershipRule` | `GroupMembershipLayer` | `Core.Game.Rules.CoreGameGroupMembership` | 0.2 | S 005c38a0, S 005c1370, S 005c3220, … |
| `victory.condition` | `Core.Game.Victory` | `IVictoryConditionRule` | `VictoryConditionLayer` | `OriginalVictoryCondition` | 0.2 | S 0053a770, S 00535870, S 0053a9d0, … |
| `village.levelPlot` | `Core.Game.Village` | `ILevelPlotRule` | `LevelPlotLayer` | `CoreGameLevelPlot` | 0.2 | S 00567f70, S 0052d900, S 00568040 |
| `village.placeBuilding` | `Core.Game.Village` | `IPlaceBuildingRule` | `PlaceBuildingLayer` | `CoreGamePlaceBuilding` | 0.2 | S 00634db0, S 00781980 |
| `village.upgradeTarget` | `Core.Game.Village` | `IUpgradeTargetRule` | `UpgradeTargetLayer` | `CoreGameUpgradeTarget` | 0.4 | S 005670c0, S 005671a0 |
| `work.area` | `Core.Game.Work` | `IWorkAreaRule` | `WorkAreaLayer` | `CoreGameWorkArea` | 0.4 | S 00779330, S 0077f670 |
| `work.restTime` | `Core.Game.Work` | `IRestTimeRule` | `RestTimeLayer` | `CoreGameRestTime` | 0.4 | S 0077b6d0 |

## Presentation rules

The interface's decisions by name (`[Slot("name", Presentation = true)]`), resolved once per mod set from the mods'
client code, with the same layers and switches as the simulation's rules.

| Rule | Namespace | Contract | Layer | Base | Since | Original |
|---|---|---|---|---|---|---|
| `audio.audible` | `Sadk.Presentation.Audio` | `IAudibleRule` | `AudibleLayer` | `Core.Game.Rendering.Audio.CoreGameAudible` | 0.4 | S 0056a2f0 |
| `audio.battleMusic` | `Sadk.Presentation.Audio` | `IBattleMusicRule` | `BattleMusicLayer` | `Core.Game.Rendering.Audio.CoreGameBattleMusic` | 0.4 | S 0078c0e0 |
| `audio.ducking` | `Sadk.Presentation.Audio` | `IDuckingRule` | `DuckingLayer` | `Core.Game.Rendering.Audio.CoreGameDucking` | 0.4 | S 0056a0b0, S 0056d8d0, S 0056bab0, … |
| `audio.emitterTarget` | `Sadk.Presentation.Audio` | `IEmitterTargetRule` | `EmitterTargetLayer` | `Core.Game.Rendering.Audio.CoreGameEmitterTarget` | 0.4 | S 0056bab0 |
| `audio.pickTrack` | `Sadk.Presentation.Audio` | `ITrackPickRule` | `TrackPickLayer` | `Core.Game.Rendering.Audio.CoreGameTrackPick` | 0.4 | S 0056e190 |
| `selection.actions` | `Core.Game.Rendering.Selection` | `ISelectionActionsRule` | `SelectionActionsLayer` | `CoreGameSelectionActions` | 0.4 | S 00616f40 |
| `selection.box` | `Core.Game.Rendering.Selection` | `ISelectionBoxRule` | `SelectionBoxLayer` | `CoreGameSelectionBox` | 0.4 | S 006156a0 |

## Pieces and kinds

Registries of named implementations (`[Slot("registry", Pieces = true)]` on the contract): a definition names
the piece it uses (a building's work behaviour, a good's settler class), or the registry is a kind whose every piece
takes part (order categories, placement classes, street kinds). A mod adds a piece under a new name, or replaces or
wraps one by its name, with `[SlotImplementation("name")]`. Under each registry the base game's pieces.

- `ai.expansionProducer`: `Core.Game.AI.Expansion.IExpansionProducer` (since 0.4)
  - `ai.expansion.attackFallback`: `Core.Game.AI.Expansion.CoreGameAttackFallbackProducer`
  - `ai.expansion.cells`: `Core.Game.AI.Expansion.CoreGameCellsProducer`
  - `ai.expansion.needsArrangement`: `Core.Game.AI.Expansion.CoreGameNeedsArrangementProducer`
  - `ai.expansion.resources`: `Core.Game.AI.Expansion.CoreGameResourcesProducer`
- `aiAttackTargeting`: `Core.Game.AI.Military.IAiAttackTargeting` (since 0.4)
  - `ai.attackTargeting`: `Core.Game.AI.Military.AiAttackTargeting` (S 005a8750, S 005a0dd0)
- `aiBuildOrder`: `Core.Game.AI.Needs.IAiBuildOrder` (since 0.4)
  - `ai.buildOrder`: `Core.Game.AI.Needs.AiBuildOrder` (S 0058d370)
- `aiOrderOwner`: `Core.Game.AI.Construction.IAiOrderOwner` (since 0.4)
  - `ai.order.casern`: `Core.Game.AI.Construction.CoreGameCasernOrders`
  - `ai.order.catapults`: `Core.Game.AI.Construction.CoreGameCatapultOrders`
  - `ai.order.clearing`: `Core.Game.AI.Construction.CoreGameClearingOrders` (S 007ea510)
  - `ai.order.depots`: `Core.Game.AI.Construction.CoreGameDepotOrders` (S 007ea58c)
  - `ai.order.forester`: `Core.Game.AI.Construction.CoreGameForesterOrders` (S 007ea750)
  - `ai.order.hunter`: `Core.Game.AI.Construction.CoreGameHunterOrders`
  - `ai.order.militaryBuildings`: `Core.Game.AI.Construction.CoreGameMilitaryBuildingOrders`
  - `ai.order.needs`: `Core.Game.AI.Construction.CoreGameNeedsOrders`
  - `ai.order.ships`: `Core.Game.AI.Construction.CoreGameShipOrders` (S 007ea7d8)
- `aiSacrificePolicy`: `Core.Game.AI.Sacrifices.IAiSacrificePolicy` (since 0.4)
  - `ai.sacrificePolicy`: `Core.Game.AI.Sacrifices.AiSacrificePolicy` (S 0059ce50, S 0059cb10, S 0059d120, …)
- `aiTask`: `Core.Game.AI.IAiTask` (since 0.2)
  - `ai.arrangement`: `Core.Game.AI.ArrangementTask` (S 00582af0)
  - `ai.cells`: `Core.Game.AI.CellsTask` (S 00582af0, S 0058aac0)
  - `ai.cells.clearing`: `Core.Game.AI.CoreGameCellClearingStep` (S 0058aac0)
  - `ai.cells.depotCreation`: `Core.Game.AI.CoreGameCellDepotCreationStep` (S 0058aac0)
  - `ai.cells.expansion`: `Core.Game.AI.CoreGameCellExpansionStep` (S 0058aac0)
  - `ai.cells.fullMarks`: `Core.Game.AI.CoreGameCellFullMarksStep` (S 0058aac0)
  - `ai.cells.validator`: `Core.Game.AI.CoreGameCellValidatorStep` (S 0058aac0, S 0059df90)
  - `ai.conquered`: `Core.Game.AI.ConqueredTask` (S 00582af0, S 0058b600)
  - `ai.construction`: `Core.Game.AI.ConstructionTask` (S 00582af0, S 00592210)
  - `ai.construction.forester`: `Core.Game.AI.CoreGameConstructionForesterStep` (S 00592210)
  - `ai.construction.orders`: `Core.Game.AI.CoreGameConstructionOrdersStep` (S 00592210)
  - `ai.construction.routeOptimizer`: `Core.Game.AI.CoreGameConstructionRouteOptimizerStep` (S 00592210)
  - `ai.construction.sacrificeSite`: `Core.Game.AI.CoreGameConstructionSacrificeSiteStep` (S 00592210)
  - `ai.construction.ships`: `Core.Game.AI.CoreGameConstructionShipsStep` (S 00592210)
  - `ai.construction.streetOptimizer`: `Core.Game.AI.CoreGameConstructionStreetOptimizerStep` (S 00592210)
  - `ai.construction.streets`: `Core.Game.AI.CoreGameConstructionStreetsStep` (S 00592210)
  - `ai.destruction`: `Core.Game.AI.DestructionTask` (S 00582af0, S 0058de80)
  - `ai.economy`: `Core.Game.AI.EconomyTask` (S 00582af0)
  - `ai.economy.foodArrangement`: `Core.Game.AI.CoreGameFoodArrangementStep` (S 00582af0)
  - `ai.economy.goodsArrangement`: `Core.Game.AI.CoreGameGoodsArrangementStep` (S 00582af0)
  - `ai.economy.lockSmith`: `Core.Game.AI.CoreGameLockSmithStep` (S 00582af0, S 0058d130)
  - `ai.economy.productionControl`: `Core.Game.AI.CoreGameProductionControlStep` (S 00582af0)
  - `ai.expansion`: `Core.Game.AI.ExpansionTask` (S 00582af0)
  - `ai.expansion.requests`: `Core.Game.AI.CoreGameExpansionRequestsStep` (S 00582af0, S 00590fd0)
  - `ai.expansion.resourceTarget`: `Core.Game.AI.CoreGameExpansionResourceTargetStep` (S 00582af0)
  - `ai.military`: `Core.Game.AI.MilitaryTask` (S 00582af0, S 00585380)
  - `ai.military.allocation`: `Core.Game.AI.CoreGameMilitaryAllocationStep` (S 00585380)
  - `ai.military.attack`: `Core.Game.AI.CoreGameMilitaryAttackStep` (S 00585380)
  - `ai.military.attackWatches`: `Core.Game.AI.CoreGameMilitaryAttackWatchesStep` (S 00585380)
  - `ai.military.casern`: `Core.Game.AI.CoreGameMilitaryCasernStep` (S 00585380)
  - `ai.military.catapultProduction`: `Core.Game.AI.CoreGameMilitaryCatapultProductionStep` (S 00585380)
  - `ai.military.catapults`: `Core.Game.AI.CoreGameMilitaryCatapultsStep` (S 00585380)
  - `ai.military.coins`: `Core.Game.AI.CoreGameMilitaryCoinsStep` (S 00585380)
  - `ai.military.creation`: `Core.Game.AI.CoreGameMilitaryCreationStep` (S 00585380)
  - `ai.military.limiter`: `Core.Game.AI.CoreGameMilitaryLimiterStep` (S 00585380)
  - `ai.military.soldiers`: `Core.Game.AI.CoreGameMilitarySoldiersStep` (S 00585380)
  - `ai.military.upgrade`: `Core.Game.AI.CoreGameMilitaryUpgradeStep` (S 00585380)
  - `ai.military.weapons`: `Core.Game.AI.CoreGameMilitaryWeaponsStep` (S 00585380)
  - `ai.needCreation`: `Core.Game.AI.NeedCreationTask` (S 00582af0)
  - `ai.sacrifices`: `Core.Game.AI.SacrificesTask` (S 00582af0)
  - `ai.selection`: `Core.Game.AI.SelectionTask` (S 00582af0)
- `animalBehaviour`: `Core.Game.Entities.IAnimalBehaviour` (since 0.4)
  - `animal.wild`: `Core.Game.Entities.WildAnimal` (S 005420c0)
- `attack`: `Core.Game.Military.IAttackPolicy` (since 0.4)
  - `military.attack`: `Core.Game.Military.AttackPolicy` (S 0055fd90, S 005759f0, S 0055fc60, …)
- `carrierBehaviour`: `Core.Game.Transport.ICarrierBehaviour` (since 0.2)
  - `carrier.street`: `Core.Game.Transport.StreetCarrier` (S 0065b200, S 0077a0c0, S 00557fe0, …)
- `catapult`: `Core.Game.Military.ICatapultPolicy` (since 0.4)
  - `military.catapult`: `Core.Game.Military.CatapultPolicy` (S 0055fff0, S 00567be0, S 00567ac0, …)
- `chests.content`: `Core.Game.Chests.IChestContent` (since 0.4)
  - `chests.content.goods`: `Core.Game.Chests.CoreGameGoodsContent` (S 005587c0, S 005579a0)
  - `chests.content.referee`: `Core.Game.Chests.CoreGameRefereeContent` (S 00782a60)
- `commandHandler`: `Sadk.Engine.Simulation.ICommandHandler` (since 0.2)
- `component`: `Sadk.Engine.Simulation.IComponentType` (since 0.2)
- `constructionBuilder`: `Core.Game.Settlers.IConstructionBuilder` (since 0.4)
  - `construction.builder`: `Core.Game.Settlers.CoreGameConstructionBuilder` (S 0065e1d0, S 00656740, S 00564eb0)
- `debug.cheat`: `Core.Game.Debug.ICheat` (since 0.4)
  - `debug.cheat.explore`: `Core.Game.Debug.CoreGameExploreCheat`
  - `debug.cheat.jackpot`: `Core.Game.Debug.CoreGameJackpotCheat` (S 005eba50)
- `fight`: `Core.Game.Military.IFightTactics` (since 0.4)
  - `military.fight`: `Core.Game.Military.FightTactics` (S 00577ec0, S 00577340, S 00577420, …)
- `flagAdmission`: `Core.Game.Transport.IFlagAdmission` (since 0.2)
  - `transport.flagAdmission`: `Core.Game.Transport.FlagAdmission` (S 0064dae0, S 0064d750, S 0064d590, …)
- `garrisonPolicy`: `Core.Game.Military.IGarrisonPolicy` (since 0.2)
  - `garrison.original`: `Core.Game.Military.GarrisonPolicy` (S 00565020, S 00571440, S 005707d0, …)
- `goodsOrders`: `Core.Game.Transport.IGoodsOrders` (since 0.4)
  - `transport.goodsOrders`: `Core.Game.Transport.GoodsOrderService`
- `homelessSettler`: `Core.Game.Settlers.IHomelessSettler` (since 0.2)
  - `settlers.noHome`: `Core.Game.Settlers.HomelessSettler` (S 00776bd0, S 007776f0, S 007775f0, …)
- `jobStep`: `Core.Game.Work.IJobStepKind` (since 0.2)
  - `work.step.act`: `Core.Game.Work.CoreGameActStep`
  - `work.step.carry`: `Core.Game.Work.CoreGameCarryStep` (S 0064cce0)
  - `work.step.consume`: `Core.Game.Work.CoreGameConsumeStep`
  - `work.step.deliver`: `Core.Game.Work.CoreGameDeliverStep`
  - `work.step.find`: `Core.Game.Work.CoreGameFindStep`
  - `work.step.produce`: `Core.Game.Work.CoreGameProduceStep`
  - `work.step.rest`: `Core.Game.Work.CoreGameRestStep`
  - `work.step.take`: `Core.Game.Work.CoreGameTakeStep` (S 005657c0)
  - `work.step.walkTo`: `Core.Game.Work.CoreGameWalkToStep` (S 00776f40, S 00658000, S 0065c370)
- `map.gridLayer`: `Sadk.Engine.Simulation.IGridLayerType` (since 0.4)
- `military.projectileEnd`: `Core.Game.Military.IProjectileEnd` (since 0.4)
  - `military.projectileEnd.building`: `Core.Game.Military.CoreGameBuildingEnd`
  - `military.projectileEnd.position`: `Core.Game.Military.CoreGamePositionEnd`
  - `military.projectileEnd.settler`: `Core.Game.Military.CoreGameSettlerEnd`
- `military.soldierKind`: `Core.Game.Military.ISoldierKind` (since 0.4)
  - `military.soldier.bow`: `Core.Game.Military.CoreGameBowSoldiers` (S 005750e0)
  - `military.soldier.sword`: `Core.Game.Military.CoreGameSwordSoldiers` (S 00578aa0, S 005750e0)
- `militaryMission`: `Core.Game.Navy.IMilitaryMission` (since 0.2)
  - `navy.militaryMission`: `Core.Game.Navy.MilitaryMission` (S 005ba250, S 005b6970)
- `net.streetKind`: `Core.Game.Net.IStreetKind` (since 0.4)
  - `net.streetKind.land`: `Core.Game.Net.CoreGameLandStreet` (S 00668e10, S 006695a0, S 0052f980)
  - `net.streetKind.sea`: `Core.Game.Net.CoreGameSeaStreet` (S 006695a0, S 00669cd0, S 007761f0)
  - `net.streetKind.upgraded`: `Core.Game.Net.CoreGameUpgradedStreet` (S 00668e10, S 0052f980)
  - `net.streetKind.water`: `Core.Game.Net.CoreGameWaterStreet` (S 00776330)
- `net.streetSearch`: `Core.Game.Net.IStreetSearchRule` (since 0.4)
  - `net.streetSearch.land`: `Core.Game.Net.CoreGameLandStreetSearch` (S 00776180, S 00776500, S 00676840)
  - `net.streetSearch.sea`: `Core.Game.Net.CoreGameSeaStreetSearch` (S 00776180, S 00776260, S 007761f0)
  - `net.streetSearch.water`: `Core.Game.Net.CoreGameWaterStreetSearch` (S 00776180, S 00776330, S 0052e550)
- `nextHop`: `Core.Game.Transport.INextHop` (since 0.2)
  - `transport.nextHop`: `Core.Game.Transport.NetNextHop` (S 006666d0, S 0064f3a0, S 006506a0)
- `packageChooser`: `Core.Game.Transport.IPackageChooser` (since 0.2)
  - `transport.choosePackage`: `Core.Game.Transport.PackageChooser` (S 0064d7e0, S 0064d8d0, S 0064d750, …)
- `placement`: `Sadk.Engine.Simulation.IPlacementRule` (since 0.2)
  - `placement.nearWater`: `Core.Game.Rules.NearWater` (S 0077f670)
- `placement.class`: `Core.Game.Map.IPlacementClass` (since 0.4)
  - `placement.class.large`: `Core.Game.Map.CoreGameLargePlot` (S 0052d900, S 0055ac80)
  - `placement.class.medium`: `Core.Game.Map.CoreGameMediumPlot` (S 0052fbe0)
  - `placement.class.mine`: `Core.Game.Map.CoreGameMinePlot` (S 0052fbe0, S 0052fa00)
  - `placement.class.ship`: `Core.Game.Map.CoreGameShipPlot` (S 0052fa00, S 0052f460)
  - `placement.class.small`: `Core.Game.Map.CoreGameSmallPlot` (S 0052fbe0, S 00675610)
- `productionCycle`: `Core.Game.Village.IProductionCycle` (since 0.2)
  - `village.production`: `Core.Game.Village.ProductionCycle` (S 00565990, S 00565620, S 00565bd0, …)
  - `village.training`: `Core.Game.Village.TrainingCycle` (S 00565f00, S 00565bd0, S 00565ed0, …)
- `returnDepot`: `Core.Game.Transport.IReturnDepot` (since 0.2)
  - `transport.returnDepot`: `Core.Game.Transport.ReturnDepotChooser` (S 00557ef0)
- `sacrifice.modifier`: `Core.Game.Sacrifices.ISacrificeModifier` (since 0.4)
  - `sacrifice.archerAttackSpeed`: `Core.Game.Sacrifices.CoreGameArcherAttackSpeedModifier`
  - `sacrifice.archerHitChance`: `Core.Game.Sacrifices.CoreGameArcherHitChanceModifier`
  - `sacrifice.buildingArmor`: `Core.Game.Sacrifices.CoreGameBuildingArmorModifier`
  - `sacrifice.carrierSpeed`: `Core.Game.Sacrifices.CoreGameCarrierSpeedModifier`
  - `sacrifice.cornDoubleProduction`: `Core.Game.Sacrifices.CoreGameCornDoubleProductionModifier`
  - `sacrifice.expandTerritory`: `Core.Game.Sacrifices.CoreGameExpandTerritoryModifier`
  - `sacrifice.minerNeedNoFood`: `Core.Game.Sacrifices.CoreGameMinerNeedNoFoodModifier`
  - `sacrifice.noEffect`: `Core.Game.Sacrifices.CoreGameNoEffectModifier`
  - `sacrifice.peaceTime`: `Core.Game.Sacrifices.CoreGamePeaceTimeModifier`
  - `sacrifice.productionSpeed`: `Core.Game.Sacrifices.CoreGameProductionSpeedModifier`
  - `sacrifice.shipSpeed`: `Core.Game.Sacrifices.CoreGameShipSpeedModifier`
  - `sacrifice.soldierArmor`: `Core.Game.Sacrifices.CoreGameSoldierArmorModifier`
  - `sacrifice.soldierDamage`: `Core.Game.Sacrifices.CoreGameSoldierDamageModifier`
  - `sacrifice.soldierSpeed`: `Core.Game.Sacrifices.CoreGameSoldierSpeedModifier`
  - `sacrifice.workerPause`: `Core.Game.Sacrifices.CoreGameWorkerPauseModifier`
- `sacrificeEffect`: `Core.Game.Sacrifices.ISacrificeEffect` (since 0.2)
  - `sacrifice.archerAttackSpeed`: `Core.Game.Sacrifices.ArcherAttackSpeedEffect`
  - `sacrifice.archerHitChance`: `Core.Game.Sacrifices.ArcherHitChanceEffect`
  - `sacrifice.buildingArmor`: `Core.Game.Sacrifices.BuildingArmorEffect`
  - `sacrifice.carrierSpeed`: `Core.Game.Sacrifices.CarrierSpeedEffect`
  - `sacrifice.cornDoubleProduction`: `Core.Game.Sacrifices.CornDoubleProductionEffect`
  - `sacrifice.expandTerritory`: `Core.Game.Sacrifices.ExpandTerritoryEffect` (S 00661cf0, S 00661d60, S 00538d10)
  - `sacrifice.functionDestroyShips`: `Core.Game.Sacrifices.DestroyShipsEffect` (S 00660360)
  - `sacrifice.functionExploreEnemy`: `Core.Game.Sacrifices.ExploreEnemyEffect` (S 00660190)
  - `sacrifice.functionExploreHarbors`: `Core.Game.Sacrifices.ExploreHarborsEffect` (S 00660100)
  - `sacrifice.functionExploreMap`: `Core.Game.Sacrifices.ExploreMapEffect` (S 00660020)
  - `sacrifice.functionGoodExchange`: `Core.Game.Sacrifices.GoodExchangeEffect` (S 0065ffc0)
  - `sacrifice.functionRunScript`: `Core.Game.Sacrifices.RunScriptEffect` (S 005b2410)
  - `sacrifice.functionSoldierHeal`: `Core.Game.Sacrifices.SoldierHealEffect` (S 00660270)
  - `sacrifice.functionSpawnSoldier`: `Core.Game.Sacrifices.SpawnSoldierEffect` (S 00660500)
  - `sacrifice.minerNeedNoFood`: `Core.Game.Sacrifices.MinerNeedNoFoodEffect`
  - `sacrifice.noEffect`: `Core.Game.Sacrifices.NoEffectModifier`
  - `sacrifice.peaceTime`: `Core.Game.Sacrifices.PeaceTimeEffect`
  - `sacrifice.productionSpeed`: `Core.Game.Sacrifices.ProductionSpeedEffect`
  - `sacrifice.shipSpeed`: `Core.Game.Sacrifices.ShipSpeedEffect`
  - `sacrifice.soldierArmor`: `Core.Game.Sacrifices.SoldierArmorEffect`
  - `sacrifice.soldierDamage`: `Core.Game.Sacrifices.SoldierDamageEffect`
  - `sacrifice.soldierSpeed`: `Core.Game.Sacrifices.SoldierSpeedEffect`
  - `sacrifice.workerPause`: `Core.Game.Sacrifices.WorkerPauseEffect`
- `seaLink`: `Core.Game.Military.ISeaLink` (since 0.2)
  - `military.seaLink`: `Core.Game.Navy.SeaLink` (S 005b6090, S 00574f70, S 005b65d0, …)
- `seaStreet`: `Core.Game.Navy.ISeaStreet` (since 0.4)
  - `navy.seaStreet`: `Core.Game.Navy.SeaStreet` (S 005b6d80, S 005b6d30)
- `settlerClass`: `Core.Game.Settlers.ISettlerClass` (since 0.2)
  - `settler.carrier`: `Core.Game.Settlers.CarrierClass` (S 00656500)
  - `settler.constructor`: `Core.Game.Settlers.ConstructorClass` (S 00656500)
  - `settler.npc`: `Core.Game.Settlers.NpcClass` (S 00656500)
  - `settler.soldier`: `Core.Game.Settlers.SoldierClass` (S 00656500)
  - `settler.specialist`: `Core.Game.Settlers.SpecialistClass` (S 00656500)
  - `settler.worker`: `Core.Game.Settlers.WorkerClass` (S 006560d0, S 00656500)
- `settlerOrders`: `Core.Game.Village.ISettlerOrders` (since 0.2)
  - `village.orders`: `Core.Game.Village.SettlerOrderService` (S 00562440, S 00561e20, S 00562280, …)
- `shipExpedition`: `Core.Game.Navy.IShipExpedition` (since 0.2)
  - `navy.expedition`: `Core.Game.Navy.ShipExpedition` (S 005b8ac0, S 00555510, S 005b7e50, …)
- `shipFerry`: `Core.Game.Navy.IShipFerry` (since 0.2)
  - `navy.ferry`: `Core.Game.Navy.ShipFerry` (S 005bb500, S 005b6370, S 005bc060, …)
- `soldierJobs`: `Core.Game.Military.ISoldierStateMachine` (since 0.4)
  - `military.soldierJobs`: `Core.Game.Military.SoldierStateMachine` (S 006594a0)
- `statistics.series`: `Core.Game.Statistics.IStatisticSeries` (since 0.4)
  - `statistics.buildings`: `Core.Game.Statistics.CoreGameBuildingsSeries`
  - `statistics.coins`: `Core.Game.Statistics.CoreGameCoinsSeries`
  - `statistics.kills`: `Core.Game.Statistics.CoreGameKillsSeries`
  - `statistics.population`: `Core.Game.Statistics.CoreGamePopulationSeries`
  - `statistics.productivity`: `Core.Game.Statistics.CoreGameProductivitySeries`
  - `statistics.storedGoods`: `Core.Game.Statistics.CoreGameStoredGoodsSeries`
  - `statistics.strength`: `Core.Game.Statistics.CoreGameStrengthSeries`
  - `statistics.territory`: `Core.Game.Statistics.CoreGameTerritorySeries` (S 00537ba0)
- `victoryCondition`: `Core.Game.Victory.IVictoryCondition` (since 0.2)
  - `victory.coin`: `Core.Game.Victory.CoinVictory` (S 0053a770)
  - `victory.conquer`: `Core.Game.Victory.ConquerVictory` (S 0053a770)
  - `victory.destroyAllEnemies`: `Core.Game.Victory.DestroyAllEnemiesVictory` (S 00535870, S 0053a9d0, S 0053a770)
  - `victory.endless`: `Core.Game.Victory.EndlessVictory`
  - `victory.scenario`: `Core.Game.Victory.ScenarioVictory` (S 00535d70, S 0052da20, S 00535fd0, …)
- `village.buildingBuff`: `Core.Game.Village.Kernels.IBuildingBuff` (since 0.4)
  - `village.buff.armor`: `Core.Game.Village.Kernels.CoreGameArmorBuff` (S 006633f0)
  - `village.buff.minersFed`: `Core.Game.Village.Kernels.CoreGameMinersFedBuff` (S 006abcf0, S 00663430)
  - `village.buff.product`: `Core.Game.Village.Kernels.CoreGameProductBuff` (S 00661c50)
  - `village.buff.productionTime`: `Core.Game.Village.Kernels.CoreGameProductionTimeBuff` (S 00663390)
  - `village.buff.territory`: `Core.Game.Village.Kernels.CoreGameTerritoryBuff` (S 006634d0)
  - `village.buff.workerPause`: `Core.Game.Village.Kernels.CoreGameWorkerPauseBuff` (S 00663410)
- `village.orderCategory`: `Core.Game.Village.Orders.IOrderCategory` (since 0.4)
  - `village.order.common`: `Core.Game.Village.Orders.CoreGameCommonOrders`
  - `village.order.expedition`: `Core.Game.Village.Orders.CoreGameExpeditionOrders`
  - `village.order.kindExchange`: `Core.Game.Village.Orders.CoreGameKindExchangeOrders`
  - `village.order.promotionFar`: `Core.Game.Village.Orders.CoreGamePromotionFarOrders`
  - `village.order.promotionNear`: `Core.Game.Village.Orders.CoreGamePromotionNearOrders`
  - `village.order.replacement`: `Core.Game.Village.Orders.CoreGameReplacementOrders`
  - `village.order.restock`: `Core.Game.Village.Orders.CoreGameRestockOrders`
- `work.targetQuery`: `Core.Game.Work.ITargetQueryKind` (since 0.4)
  - `work.query.shore`: `Core.Game.Work.CoreGameShoreQuery` (S 0077f670)
- `workBehaviour`: `Core.Game.Work.IWorkBehaviour` (since 0.2)
  - `work.animalBreeding`: `Core.Game.Work.AnimalBreedingWork` (S 0065d7f0)
  - `work.catapult`: `Core.Game.Work.CatapultWork` (S 0065d410, S 0065d7f0)
  - `work.farming`: `Core.Game.Work.FarmingWork` (S 0065c490)
  - `work.fishing`: `Core.Game.Work.FishingWork` (S 0055c860)
  - `work.foresting`: `Core.Game.Work.ForestingWork` (S 0077bf60)
  - `work.hunting`: `Core.Game.Work.HuntingWork`
  - `work.idling`: `Core.Game.Work.IdlingWork`
  - `work.mining`: `Core.Game.Work.MiningWork` (S 006c8650)
  - `work.producing`: `Core.Game.Work.ProducingWork` (S 0065d7f0)
  - `work.sacrifice`: `Core.Game.Work.SacrificeWork`
  - `work.scholar`: `Core.Game.Work.ScholarWork`
  - `work.settlerBreeding`: `Core.Game.Work.SettlerBreedingWork` (S 0065d7f0)
  - `work.steps`: `Core.Game.Work.StepListWork` (S 00565ed0)

## Services and capabilities

A **service** is a named side one system offers the others (`[Service("name")]` on the interface), asked once at the
match's start with `World.Service<T>()`: a mod's system that implements it replaces the base game's for every
system that asks, or wraps it through `World.ServiceBelow<T>(this)`.

| Service | Interface | Offered by | Since |
|---|---|---|---|
| `military.ai` | `Core.Game.Military.IMilitaryAi` | `core.game.ai` | 0.4 |
| `military.navy` | `Core.Game.Military.IMilitaryNavy` | `core.game.navy` | 0.4 |
| `military.sacrifices` | `Core.Game.Military.IMilitarySacrifices` | `core.game.sacrifices` | 0.2 |
| `navy.ai` | `Core.Game.AI.INavyAi` | `core.game.ai` | 0.4 |
| `sacrifice.navy` | `Core.Game.Sacrifices.ISacrificeNavy` | `core.game.navy` | 0.4 |
| `sacrifice.script` | `Core.Game.Sacrifices.ISacrificeScript` | `core.game.mapscript` | 0.4 |
| `settlers.buildings` | `Core.Game.Settlers.ISettlerBuildings` | `core.game.village` | 0.4 |
| `settlers.carrierJobs` | `Core.Game.Settlers.ICarrierJobs` | `core.game.transport` | 0.4 |
| `settlers.constructorJobs` | `Core.Game.Settlers.IConstructorJobs` | `core.game.village` | 0.4 |
| `settlers.homes` | `Core.Game.Settlers.ISettlerHomes` | `core.game.village` | 0.2 |
| `settlers.ships` | `Core.Game.Settlers.ISettlerShips` | `core.game.navy` | 0.4 |
| `settlers.soldierJobs` | `Core.Game.Settlers.ISoldierJobs` | `core.game.military` | 0.4 |
| `settlers.specialistJobs` | `Core.Game.Settlers.ISpecialistJobs` | `core.game.village` | 0.4 |
| `settlers.streets` | `Core.Game.Settlers.ISettlerStreets` | `core.game.streetnet` | 0.4 |
| `settlers.transport` | `Core.Game.Settlers.ISettlerTransport` | `core.game.transport` | 0.4 |
| `settlers.workerJobs` | `Core.Game.Settlers.IWorkerJobs` | `core.game.village` | 0.4 |
| `settlers.workplaces` | `Core.Game.Settlers.ISettlerWorkplaces` | `core.game.village` | 0.4 |
| `transport.village` | `Core.Game.Transport.ITransportVillage` | `core.game.village` | 0.4 |
| `village.ai` | `Core.Game.AI.IVillageAi` | `core.game.ai` | 0.4 |
| `village.animalRemover` | `Core.Game.Village.IAnimalRemover` | `core.game.resources` | 0.4 |
| `village.batchEditing` | `Core.Game.Village.IVillageBatchEditing` | `core.game.godmode` | 0.4 |
| `village.navy` | `Core.Game.Navy.IVillageNavy` | `core.game.navy` | 0.4 |
| `village.sacrifices` | `Core.Game.Village.IVillageSacrifices` | `core.game.sacrifices` | 0.4 |

A **capability** (`[Capability]` on the interface) is offered by every system that implements it; the others ask
`World.Capabilities<T>()` for all of them in tick order.

| Capability | Offered by | Since |
|---|---|---|
| `Core.Game.Editing.IEditorSetUp` | `core.game.village`, `core.game.navy`, `core.game.chests` | 0.4 |
| `Core.Game.MapScript.ICinematicPause` | `core.game.ai`, `core.game.sacrifices`, `core.game.chests` | 0.4 |
| `Sadk.Engine.Simulation.IEntityProvider` | `core.game.village`, `core.game.streetnet`, `core.game.settlers`, `core.game.transport`, `core.game.resources`, `core.game.doodads`, `core.game.military`, `core.game.navy`, `core.game.spawns`, `core.game.chests` | - |

## Systems

The engine's and core.game's systems in their tick order (`[SimSystem("id", After = …, Before = …)]` places a mod's
between them; `Replaces` takes one's place).

<!-- base systems: kept by BaseSystemListTests -->
- `core.game.map` (`MapSystem`)
- `core.game.streetplanners` (`StreetPlannerSystem`)
- `core.game.players` (`PlayerTable`)
- `core.game.godmode` (`GodModeSystem`)
- `core.game.mapbatch.begin` (`MapBatchBeginSystem`)
- `core.game.village` (`VillageSystem`)
- `core.game.village.remakestate` (`VillageRemakeStateSystem`)
- `core.game.streetnet` (`StreetNetSystem`)
- `core.game.mapbatch.end` (`MapBatchEndSystem`)
- `core.game.settlers` (`SettlerSystem`)
- `core.game.transport` (`TransportSystem`)
- `core.game.resources` (`ResourceSystem`)
- `core.game.doodads` (`DoodadSystem`)
- `core.game.ambients` (`AmbientSystem`)
- `core.game.points` (`MapPoints`)
- `core.game.military` (`MilitarySystem`)
- `core.game.navy` (`NavySystem`)
- `core.game.statistics` (`StatisticsSystem`)
- `core.game.ai` (`ComputerPlayerSystem`)
- `core.game.ai.remakestate` (`AiRemakeStateSystem`)
- `core.game.sacrifices` (`SacrificeSystem`)
- `core.game.spawns` (`SpawnPointSystem`)
- `core.game.chests` (`ChestSystem`)
- `core.game.directions` (`MapDirections`)
- `core.game.victory` (`VictorySystem`)
- `core.game.mapscript` (`MapScriptSystem`)

## Events

The simulation's events (`SimEvent`), by namespace: a handler of a type gets the events of the types derived from it
too (**from** names the base). **Wanted**: the base game makes the event only while a handler wants it
(`World.Wants<T>()`), so it costs nothing unheard. The main thread hears them through `MatchContext.Events`.

- `Core.Game`: `PlayerAssetsTransferred` (since 0.4), `PlayerRelationChanged` (since 0.4), `PlayerStarted` (since 0.4),
  `PlayerTeamChanged` (since 0.4)
- `Core.Game.Chests`: `ChestOpened` (since 0.2)
- `Core.Game.Entities`: `AmbientAdded` (since 0.3), `AmbientRemoved` (since 0.3)
- `Core.Game.Map`: `EntityTurned` (since 0.3), `MapPointsChanged` (since 0.3)
- `Core.Game.MapScript`: `PlayerLockChanged` (since 0.4, wanted)
- `Core.Game.Navy`: `ShipCompleted` (since 0.2), `ShipRouteAdded` (from `EntityAdded`)
- `Core.Game.Village`: `BuildingOccupied` (since 0.4, wanted), `BuildingTerritoryChanged` (since 0.4, wanted),
  `ConstructionStroke` (since 0.4, wanted), `GoodsSpilled` (since 0.4, wanted),
  `OrderSupplierFound` (since 0.4, wanted), `OrderUnserved` (since 0.4, wanted), `ProductsDelivered` (since 0.2),
  `SettlerOrderCreated` (since 0.2), `SettlerOrderRemoved` (since 0.2), `SettlerOrderServed` (since 0.2)
- `Sadk.Engine.Simulation`: `ActionTimerStarted` (since 0.2), `AttackStarted` (since 0.4, wanted),
  `BuildingAdded` (since 0.2, from `EntityAdded`), `BuildingCompleted` (since 0.2),
  `BuildingConquered` (since 0.4, wanted), `BuildingHit` (since 0.4),
  `BuildingRemoved` (since 0.2, from `EntityRemoved`), `BuildingRenderInputsChanged` (since 0.3),
  `BuildingStockChanged` (since 0.2), `CarriedPackageChanged` (since 0.2), `CatapultChanged` (since 0.2),
  `CommandResolved` (since 0.2), `ComponentAttached` (since 0.4), `ComponentDetached` (since 0.4),
  `ConstructionChanged` (since 0.2), `DepositDepleted` (since 0.2), `DepositGrowthChanged` (since 0.3),
  `DepositHarvested` (since 0.4, wanted), `DepositShown` (since 0.2, from `EntityAdded`),
  `DepositSown` (since 0.4, wanted), `EntityAdded` (since 0.2), `EntityRemoved` (since 0.2),
  `EntityStateChanged` (since 0.2), `FightChanged` (since 0.2), `FightEnded` (since 0.2), `GarrisonChanged` (since 0.2),
  `GoodDelivered` (since 0.4, wanted), `GoodFlagChanged` (since 0.2), `HarbourLinked` (since 0.2),
  `HitpointsChanged` (since 0.2), `LoadRebuildBegin`, `LoadRebuildEnd`, `MapChanged` (since 0.2),
  `MatchDecided` (since 0.2), `MessagePosted` (since 0.2), `MessagesLoaded`, `NeedServed` (since 0.4, wanted),
  `NetTickLengthChanged` (since 0.2), `PackageHolderChanged` (since 0.3), `PackagePile` (since 0.2),
  `PlayerAdded` (since 0.2), `PlayerDefeated` (since 0.2), `PlayerRemoved` (since 0.2), `PlayerRenamed` (since 0.2),
  `ProductionChanged` (since 0.2), `ProjectileAdded` (since 0.2, from `EntityAdded`), `ProjectileEnded` (since 0.2),
  `QuestChanged` (since 0.2), `RemainsAdded` (since 0.2, from `EntityAdded`), `SacrificeEffectApplied` (since 0.2),
  `SacrificeState` (since 0.2), `ScriptReport` (since 0.2), `ScriptUi` (since 0.2), `SettlerLookChanged` (since 0.2),
  `SettlerPathChanged` (since 0.2), `SettlerProfessionChanged` (since 0.2), `SettlerRenderInputsChanged` (since 0.2),
  `ShipConditionChanged` (since 0.4, wanted), `ShipRenderInputsChanged` (since 0.3),
  `ShipRouteServedChanged` (since 0.3), `SiteStockChanged` (since 0.3), `SoldierFightLinkChanged` (since 0.2),
  `SoldierKilled` (since 0.4, wanted), `SoldierLifeChanged` (since 0.2), `SoldierPromoted` (since 0.2),
  `SoldierTrained` (since 0.2), `SpawnTriggered` (since 0.2), `SpeedChanged` (since 0.2),
  `StatisticsSampled` (since 0.2), `StreetAdded` (since 0.2, from `EntityAdded`), `StreetPlannerChanged` (since 0.2),
  `StreetUpgraded` (since 0.2), `StrikeLanded` (since 0.2), `TrainingChanged` (since 0.2),
  `UpgradeCancelled` (since 0.2), `UpgradeChanged` (since 0.2), `UpgradeStarted` (since 0.2),
  `VictoryProgress` (since 0.2), `WorkplaceChanged` (since 0.2), `WorldBuildBegin` (since 0.2),
  `WorldBuildEnd` (since 0.2)

## Commands

A player's actions (`[GameCommand("id")]` on an `IGameCommand`): the same form on the wire, in the command log and in
a replay. A mod adds its own under its id, or wraps one's handler (`commandHandler` above). **Original** is the original's
command number, the command's stable wire id.

| Command | Type | Original | Since |
|---|---|---|---|
| `core.game.abortexpedition` | `Core.Game.Navy.AbortExpedition` | `0x2001B` | 0.2 |
| `core.game.abortsacrifice` | `Core.Game.Sacrifices.AbortSacrifice` | `0x20025` | - |
| `core.game.abortsacrificeresearch` | `Core.Game.Sacrifices.AbortSacrificeResearch` | `0x20028` | - |
| `core.game.assignship` | `Core.Game.Navy.AssignShipToRoute` | `0x2001A` | 0.2 |
| `core.game.attack` | `Core.Game.Military.StartAttack` | `0x2000D` | - |
| `core.game.cancelstreet` | `Core.Game.Net.CancelStreet` | `0x20007` | - |
| `core.game.cancelupgrade` | `Core.Game.Village.CancelUpgrade` | `0x20010` | - |
| `core.game.cheat` | `Core.Game.Debug.CheatCommand` | - | 0.4 |
| `core.game.cheat.explore` | `Core.Game.Debug.CheatExplore` | - | - |
| `core.game.cheat.jackpot` | `Core.Game.Debug.CheatJackpot` | - | - |
| `core.game.cinematicfinished` | `Core.Game.MapScript.CinematicFinished` | - | - |
| `core.game.componentaction` | `Core.Game.Village.ComponentAction` | - | 0.2 |
| `core.game.continueconstruction` | `Core.Game.Village.ContinueConstruction` | `0x2002A` | - |
| `core.game.createflag` | `Core.Game.Net.CreateFlag` | `0x20004` | - |
| `core.game.debug.godmode` | `Core.Game.Debug.DebugGodMode` | - | - |
| `core.game.debug.spawnsettlers` | `Core.Game.Settlers.DebugSpawnSettlers` | - | - |
| `core.game.defensefactor` | `Core.Game.SetDefenseFactor` | `0x20011` | - |
| `core.game.destroybuilding` | `Core.Game.Village.DestroyBuilding` | `0x20003` | - |
| `core.game.distributionreset` | `Core.Game.ResetDistribution` | `0x20020` | - |
| `core.game.distributionweight` | `Core.Game.SetDistributionWeight` | `0x2001F` | - |
| `core.game.extendstreet` | `Core.Game.Net.ExtendStreet` | `0x20008` | - |
| `core.game.farfactor` | `Core.Game.SetFarAllocationFactor` | `0x20015` | - |
| `core.game.foundcolony` | `Core.Game.Navy.FoundColony` | `0x2001C` | 0.2 |
| `core.game.mediumfactor` | `Core.Game.SetMediumAllocationFactor` | `0x20014` | - |
| `core.game.militaryreset` | `Core.Game.ResetMilitarySettings` | `0x20016` | - |
| `core.game.nearfactor` | `Core.Game.SetNearAllocationFactor` | `0x20013` | - |
| `core.game.ordersacrifice` | `Core.Game.Sacrifices.OrderSacrifice` | `0x20024` | - |
| `core.game.orderscholar` | `Core.Game.Net.OrderScholar` | `0x2000B` | - |
| `core.game.pauseconstruction` | `Core.Game.Village.PauseConstruction` | `0x20029` | - |
| `core.game.placebuilding` | `Core.Game.Village.PlaceBuilding` | `0x20002` | - |
| `core.game.playerleft` | `Core.Game.Victory.PlayerLeft` | `0x2002B` | - |
| `core.game.removeflag` | `Core.Game.Net.RemoveFlag` | `0x20005` | - |
| `core.game.removestreet` | `Core.Game.Net.RemoveStreet` | `0x20009` | - |
| `core.game.retreat` | `Core.Game.Military.Retreat` | `0x2000E` | - |
| `core.game.scriptcallback` | `Core.Game.MapScript.ScriptCallback` | - | - |
| `core.game.speed` | `Core.Game.SetGameSpeed` | `0x20023` | - |
| `core.game.startsacrifice` | `Core.Game.Sacrifices.StartOrderedSacrifice` | `0x20026` | - |
| `core.game.startsacrificeresearch` | `Core.Game.Sacrifices.StartSacrificeResearch` | `0x20027` | - |
| `core.game.startstreet` | `Core.Game.Net.StartStreet` | `0x20006` | - |
| `core.game.startupgrade` | `Core.Game.Village.StartUpgrade` | `0x2000F` | - |
| `core.game.togglecaserntraining` | `Core.Game.Military.Barracks.ToggleCasernTraining` | `0x20018` | - |
| `core.game.togglecasernupgrade` | `Core.Game.Military.Barracks.ToggleCasernUpgrade` | `0x20019` | - |
| `core.game.togglegoodflag` | `Core.Game.Village.ToggleGoodFlag` | `0x2001E` | - |
| `core.game.toggleignoredistance` | `Core.Game.ToggleIgnoreDistance` | `0x20017` | - |
| `core.game.toggleproduction` | `Core.Game.Village.ToggleProduction` | `0x2000A` | - |
| `core.game.togglesoldierkind` | `Core.Game.Military.ToggleSoldierKind` | `0x20012` | - |
| `core.game.transportpriorities` | `Core.Game.SetTransportPriorities` | `0x20021` | - |
| `core.game.transportprioritiesreset` | `Core.Game.ResetTransportPriorities` | `0x20022` | - |
| `engine.netticklength` | `Sadk.Engine.Simulation.SetNetTickLength` | `0x3000D` | - |

## Operations

What a mod does to the world: the public methods of the system that owns the state (a transition emits its event),
by system in tick order, without what the system implements for an interface (its services, capabilities and save
section); then the friendly forms, the extension methods that call them on the object.

- `core.game.map` (`MapSystem`, 0.2): `AddTerritorySource`, `AverageHeightInRadius`, `ChangeResource`,
  `ChangeResources`, `ClearBits`, `ClearObject`, `DetectTerritoryContacts`, `ExploreArea`, `FlattenAroundCell`,
  `GridStateAt`, `HasBits`, `HasUnexploredInRadius`, `HeightsChanged`, `InVertexGrid`, `IsTerritoryBorderCell`,
  `LevelCellToAverageHeight`, `LevelCellToCellHeight`, `LevelVertexDisk`, `NotifyLostTerritory`, `ObjectsInRow`,
  `OnTerritoryChangedAt`, `PatternAt`, `RebuildContinents`, `RecalcTerritoryAll`, `RecomputeConstruction`,
  `RefreshTerritoryAll`, `RefreshTerritoryBorderBits`, `RemoveTerritorySource`, `RevealHexArea`, `SampleHeight`,
  `SetBits`, `SetConstructionFlags`, `SetGridState`, `SetHeight`, `SetObject`, `SetPattern`, `SetResource`,
  `SetTerritory`, `SlopeClassFrom`, `TerritoryAt`
- `core.game.streetplanners` (`StreetPlannerSystem`, -): `BuildPlannedStreet`
- `core.game.players` (`PlayerTable`, 0.2): `ChangeTeam`, `HasEnemyOf`, `IsEnemy`, `LowStockOf`, `RelationOf`, `Rename`,
  `RevealAllies`, `SetRelation`, `SharesSight`, `StockedSoldiers`, `TransferAssets`
- `core.game.godmode` (`GodModeSystem`, -): `IsGod`, `Set`
- `core.game.village` (`VillageSystem`, 0.2): `ActivateTerritory`, `ActivateTerritoryFromScript`, `AddToStock`,
  `AnnounceSiteStock`, `ApplyBuildingDamage`, `BuffsOf`, `BuilderCanWork`, `BuildingAt`, `ById`, `CanAcceptSettler`,
  `CanBuildingSupplyOriginal`, `CanStartProduction`, `CanStartTraining`, `CanTakeAsWorker`, `CancelAllOrders`,
  `CancelAllOrdersOf`, `CancelOrdersForGood`, `CategoryNamed`, `CategoryOf`, `ChangeType`, `CollectGoods`,
  `CollectTerritorySources`, `CompleteConstruction`, `CompleteFromScript`, `ConquerBuilding`, `ConsumeFieldResource`,
  `ContinueConstruction`, `CountPlayerBuildingsOfType`, `CountStockedSoldiersOfKind`, `CreateBuildingOrder`,
  `CreateShipOrder`, `CreateSlotOrder`, `CreateStreetOrder`, `CreateTraining`, `CycleOf`, `DestroyBuilding`,
  `EntranceFlagCell`, `EntranceFlagOf`, `FindCompletedDepotOf`, `FindNearestConnected`, `FindNearestConnectedWithGood`,
  `FindNearestSupplierWithAllGoods`, `FindSupplierBuilding`, `FindSupplierOriginal`, `FinishConstructAction`,
  `FinishTraining`, `FirstFinishedDepot`, `FlagPathCost`, `GetSupplyStatus`, `GoodFlagKey`, `HasPresentSoldier`,
  `HealBuilding`, `IsGoodFlagEnabled`, `IsOccupied`, `JobLocksOf`, `KeepStock`, `LinkBuilder`,
  `LinkSettlerToDestinationOriginal`, `LinkWorker`, `MarkBuildingsOutsideTerritoryNear`, `MineOwnerOf`,
  `NearestBuildingOfType`, `OnProductionFinished`, `OnSettlerEntered`, `OrderById`, `OwnerTribe`, `OwnerTribeDef`,
  `PauseConstruction`, `PlaceBuilding`, `PlaceExpeditionBuilding`, `PostMessage`, `PostMilitaryMessage`,
  `ProductionDuration`, `ProductionOf`, `RecountStocks`, `RefreshTerritory`, `ReleaseBuilder`, `RemoveBuilding`,
  `RemoveOrder`, `RemoveRemains`, `RenderInputsOf`, `RequestAllInputs`, `RequestTrainingInputs`, `SelectOrderOriginal`,
  `SelectPromotionOrderOriginal`, `SetGoodFlag`, `SetProductionEnabled`, `SetTrainingSlot`, `SetTrainingUpgrade`,
  `SiteShip`, `SpawnCarrier`, `SpawnSettlerForOrderOriginal`, `SpawnSettlerOfGood`, `SpawnStockedSoldier`,
  `SpawnWorker`, `StartConstructWork`, `StartProductionCycle`, `StartTraining`, `StartUpgrade`,
  `SwitchOffHeadquartersTraining`, `TakeAsWorker`, `TakeFromStock`, `TargetFlag`, `ToggleGoodFlag`,
  `ToggleTrainingSlot`, `ToggleTrainingUpgrade`, `TransferAllBuildingsOfPlayer`, `TransferBuildingOwnership`,
  `UnlinkBuilder`, `UnlinkWorker`, `UpdateConstructWork`, `UpgradeBlockReason`, `UpgradeTargetOf`, `WorkOf`
- `core.game.streetnet` (`StreetNetSystem`, 0.2): `AddHooks`, `BuildStreet`, `CanCompleteStreet`,
  `CanSplitStreetWithFlagAt`, `CanStreetPassCell`, `CanStreetStepTo`, `CreateFlag`, `CreateStreetAtFlag`, `FindFlagAt`,
  `FindNearestFlagWithLink`, `FindStreet`, `FlagAt`, `FlagById`, `FlagsOf`, `GetFlagPathCost`, `GetFlagPathCosts`,
  `GetNextHopFlagCell`, `IsCarryingPackage`, `IsWaterStreetCell`, `LinkCarrier`, `LogicPlaceFlag`, `NetworkOf`,
  `PlaceFlag`, `RegisterFlag`, `RemoveBlockReason`, `RemoveFlag`, `RemoveForeignStreetsInRadius`, `RemoveStreet`,
  `RemoveStreetsOutsideTerritory`, `SpawnCarrier`, `Streets`, `UnlinkCarrier`, `UpdateLength`
- `core.game.settlers` (`SettlerSystem`, 0.2): `ById`, `ChangeProfession`, `ClassOf`, `CreateFromScript`,
  `CreateSettler`, `FindHome`, `FindNearest`, `FindNpcAt`, `LeavesBuilding`, `Of`, `RemoveSettler`, `RenderInputsOf`,
  `SetLook`
- `core.game.transport` (`TransportSystem`, 0.2): `AddRequest`, `AddShipRequest`, `AssignToNeed`, `AttachToFlag`,
  `BeginDropAtFlag`, `CancelShipRequestForPackage`, `ChoosePackageOnStreet`, `Claim`, `ClearShipRequests`,
  `ComputeNextHop`, `CreateCarriedPackage`, `CreatePackage`, `DeliverPackage`, `DetachFromFlag`, `DiscardCargoPackage`,
  `DiscardPackage`, `EntranceFlagOf`, `FindNearestFreePackage`, `FindSwapPackageAtStreetEnd`, `GetNextWaypoint`,
  `HasFreePackageInNetwork`, `HoldsInHand`, `IsFree`, `IsNextWaypointTargetFlag`, `LinkCarried`, `LinkReserved`,
  `LoadPackageIntoCargo`, `MoviesOf`, `NearestConnectedDepot`, `NearestConnectedSupplier`, `NeedServedBy`, `NeedsOf`,
  `NextHopOf`, `OnPlacedOnFlag`, `OnPutDownFinished`, `PackageById`, `PackageOf`, `PackagesOf`, `PickupPackageFromFlag`,
  `PrefersPackageOriginal`, `PutDownCarriedPackage`, `PutPackageOnFlag`, `RankOf`, `ReleaseAssignedPackage`,
  `ReleasePackageAndRemoveNeed`, `ReleaseReturningPackages`, `RemovePackage`, `RemoveRequest`, `RemoveUnassignedNeed`,
  `ReturnDepotOf`, `SelectNeedOriginal`, `SendOut`, `SetNextHop`, `SetNextWaypoint`, `ShouldKeepWalkingToFlag`,
  `SpillGoodsOntoFlag`, `TargetFlagOf`, `TryPlacePackageOnFlag`, `TryStreetSwap`, `UnlinkCarried`, `UnlinkReserved`,
  `UnloadPackageFromCargo`
- `core.game.resources` (`ResourceSystem`, -): `AddDepositFull`, `AnimalById`, `AnimalsAt`, `AnimalsInBlock`,
  `BehaviourOf`, `BreedingAllowedAt`, `CanPlaceDepositAt`, `CanPlaceDepositWithClearance`, `CreateDeposit`,
  `CreateDepositFromScript`, `DepositAt`, `DepositById`, `DetachAnimal`, `DetachDeposit`, `EraseAnimal`,
  `ExchangePatternInRect`, `FindDigPlace`, `FindEmptyPlaces`, `FindHuntableAnimalAt`, `FindNearestFreeDeposit`,
  `FindNearestHuntableAnimal`, `HarvestDepositAt`, `IsDiggable`, `Kill`, `KillDepositAt`, `LinkHunter`, `PerTickOf`,
  `PickRandomDepositTypeForCell`, `PopStackGood`, `ReattachAnimal`, `ReattachDeposit`, `Release`, `RemoveDeposit`,
  `RemoveDepositAt`, `Reserve`, `Roam`, `SetAnimalState`, `SetCellPattern`, `SetDepositTtl`, `Sow`, `SpawnAnimal`,
  `SpawnAnimalWalking`, `StartDisappearing`, `StartWalk`, `UnlinkHunter`, `UpdateAnimal`, `UpdateMovement`
- `core.game.doodads` (`DoodadSystem`, -): `Add`, `AddAtCell`, `AddSkeletonAt`, `At`, `ById`, `FindAt`, `FindAtCell`,
  `Obstructed`, `Of`, `Reattach`, `Remove`, `RemoveObstructedAll`, `RemoveObstructedAt`, `RemoveObstructedInRect`,
  `ShouldBeRemoved`
- `core.game.ambients` (`AmbientSystem`, -): `Add`, `FindAt`, `Insert`, `RemoveAt`, `RemoveIndex`
- `core.game.points` (`MapPoints`, 0.3): `At`, `Find`
- `core.game.military` (`MilitarySystem`, 0.2): `BuildingRemoved`, `HasNoMelee`, `IsMeleeKind`, `IsPeaceTime`,
  `IsPlayerAttacking`, `IsPresentInBuilding`, `KindOf`, `LevelOf`, `ProjectileEndId`, `ProjectileEndOf`, `ShootAt`,
  `SoldierById`, `TargetKindAgainst`
- `core.game.navy` (`NavySystem`, 0.2): `ActivateMilitary`, `AllMilitarySoldiersLeftFight`,
  `AreContinentsConnectedForPlayer`, `AssignNearestIdleShip`, `AttachFlag`, `BeginSinking`, `BoardMilitarySoldiers`,
  `BoardMission`, `CanLieAt`, `CapacityOf`, `ChangeCondition`, `CreateHarbour`, `CreateRoute`, `CreateShip`,
  `CreateShipAtPlacement`, `Damage`, `DetachHarbour`, `DetachRoute`, `EndHarbourOwnedBy`, `EraseShip`,
  `EvaluateRouteToPlayer`, `FindExitConnectedTo`, `FindNearestConnectedTo`, `FindNearestIdleShipAtHarbourExit`,
  `FindNearestWithPlayerShipRoute`, `FindOwnHarbourConnectedToTargetHarbour`, `FindRouteByPathCell`,
  `FindShipAtPosition`, `FindShipPlacement`, `FinishMilitary`, `GetAssignShipBlockReason`, `GetFoundColonyBlockReason`,
  `HarbourAt`, `HarbourByExit`, `HarbourById`, `HarbourFlagOf`, `HasActivePlayerExpedition`, `HasPlayerShip`,
  `HasRouteToEnemyHarbour`, `IsPlayerExpeditionWaitingForOrders`, `IsServed`, `IsValidExit`, `LeaveService`,
  `LinkHarbourRoutes`, `LinkMilitaryFight`, `LinkMilitaryRoute`, `LinkShipUnit`, `MissionFight`, `MoveToTile`,
  `NearestHarbourWithEnemyRoute`, `OrderPlayerExpeditionFoundColony`, `PlayerShipOn`, `ReattachHarbour`,
  `ReattachRoute`, `RefreshNavyBits`, `ReleaseShipLink`, `Repair`, `ReturnToOwnHarbour`, `RouteById`, `RoutesOf`,
  `SailToHarbour`, `SailToOppositeRouteEnd`, `ScheduleSinking`, `ScheduleSinkingNoDelay`, `SetRoutePath`, `ShipById`,
  `ShipNameKey`, `StartMission`, `TakeOffRoute`, `TransferShipsOfPlayer`, `TypeBuiltBy`, `TypeNamed`,
  `UnlinkMilitaryFight`, `UnlinkMilitaryRoute`, `UpdateShipConstruction`
- `core.game.statistics` (`StatisticsSystem`, 0.4): `AddGoodAmount`, `AddKill`, `ComputeAverageProductivityPerPlayer`,
  `ComputeMilitaryStrengthPerPlayer`, `ComputeTerritoryShare`, `CountBuildingsPerPlayer`, `CountPopulationPerPlayer`,
  `SeriesOf`, `SumStoredGoodsPerPlayer`
- `core.game.ai` (`ComputerPlayerSystem`, -): `BuildStreetTo`, `FindStreetFlag`, `FlagSearch`,
  `MinDistanceToEnemyMilitary`, `Of`, `Party`, `ProducerOf`, `ProfileFor`, `RefreshPlayersAndResourceMap`, `ScoreSite`,
  `StreetKindFor`, `TribeData`
- `core.game.sacrifices` (`SacrificeSystem`, 0.2): `AbortActive`, `AbortOrCancel`, `AbortOrCancelBlockReason`,
  `ActiveOf`, `AddSacrificeOffer`, `CancelOrder`, `CancelResearch`, `CheckCanOrder`, `CheckCanStart`, `CostProgress`,
  `Definition`, `FindRunning`, `GiveGoods`, `HasTarget`, `HealOwnUnits`, `IsSacrificeBuilding`, `LockSacrifice`,
  `MayTarget`, `Modifiers`, `OfferedTo`, `Order`, `OrderProgress`, `PlayerData`, `RecalcTerritoryForPlayer`,
  `RefusalText`, `RemoveSacrifice`, `ResearchState`, `RevealHarbours`, `RevealMap`, `RevealTargetBuildings`,
  `RunScript`, `SacrificeStarted`, `SetTarget`, `SettlerSpeedFactor`, `ShipSpeedFactor`, `StartOrdered`,
  `StartResearch`, `TribeSacrifices`, `UnlockSacrifice`
- `core.game.spawns` (`SpawnPointSystem`, -): `AddSpawn`, `DetachSpawn`, `FindSpawnAt`, `ReattachSpawn`
- `core.game.chests` (`ChestSystem`, 0.2): `AddChest`, `ById`, `ContentId`, `ContentOf`, `DistributeForNetworkMatch`,
  `FindAt`
- `core.game.directions` (`MapDirections`, 0.3): `Turn`
- `core.game.victory` (`VictorySystem`, 0.4): `CheckPlayerEliminated`, `DeclareLoser`, `DeclareWinner`,
  `FindHeadquarters`
- `core.game.mapscript` (`MapScriptSystem`, -): `CallIfDefined`, `CaptureSection`, `Log`, `ReportOnce`, `RestoreSection`

Friendly forms:

- `Core.Game.AI.ComputerPlayerExtensions`: `ComputerPlayer`, `Want`
- `Core.Game.Sacrifices.SacrificeExtensions`: `OfferTo`, `SacrificeModifiers`
- `Core.Game.Settlers.SettlerExtensions`: `Kill`, `MoveTo`, `Remove`, `SendHome`, `Settler`, `SpawnAnimal`,
  `SpawnSettler`
- `Core.Game.Village.BuildingExtensions`: `Building`, `BuildingAt`, `CanPlaceAt`, `Flag`, `Good`, `PullsIn`,
  `RulesAllowAt`, `SendOut`
- `Core.MapEditor.EditorEntries`: `All`, `Get`, `Register`
- `Sadk.Engine.Simulation.SlotKinds`: `Shared`

## Definitions

The definition classes (`Def`), by namespace: a mod's `defs/*.xml`, its data stage and its C# make and change their
entries. Every kind and field, with its XML form: [definitions.md](definitions.md).

- `Sadk.Engine.Content`: `AiProfileDef` (since 0.2), `AnimalDef` (since 0.2), `BuildingDef` (since 0.2),
  `DepositDef` (since 0.2), `DoodadDef` (since 0.2), `GameConfigDef` (since 0.2), `GoodDef` (since 0.2),
  `HarbourDef` (since 0.2), `MilitaryConfigDef` (since 0.2), `PatternDef` (since 0.2), `RemainsDef` (since 0.2),
  `SacrificeDef` (since 0.2), `ShipConfigDef` (since 0.2), `ShipTypeDef` (since 0.4), `SignTableDef` (since 0.2),
  `SoundDef` (since 0.2), `SpawnPointTypeDef` (since 0.2), `TribeDef` (since 0.2)
- `Sadk.Engine.Simulation`: `ComponentSectionDef` (since 0.2)

## Settings

The settings the engine and the base game declare by attribute on the code that reads them (`[StartupSetting]`,
`[MatchSetting]`, `[SlotSetting]`, `[UserSetting]` with a `Default`); a mod's rule, piece or system reads one through
a property with the same attribute without a default. **Owner** is the built-in mod (or the engine) whose setting it is.

| Setting | Kind | Default | Owner | Declared on |
|---|---|---|---|---|
| `aiProfile` | SlotSetting | `` | core.game | `ComputerPlayerSystem.ChosenProfiles` |
| `core.game.autosave` | UserSetting | `600` | core.game | `CoreGameSettings` |
| `core.game.camera.borderScrolling` | UserSetting | `true` | core.game | `CoreGameSettings` |
| `core.game.camera.invertLook` | UserSetting | `false` | core.game | `CoreGameSettings` |
| `core.game.camera.invertScrolling` | UserSetting | `false` | core.game | `CoreGameSettings` |
| `core.game.camera.scrollSpeed` | UserSetting | `0.25` | core.game | `CoreGameSettings` |
| `core.game.camera.style` | UserSetting | `Original` | core.game | `CoreGameSettings` |
| `core.game.camera.zoom` | UserSetting | `Unlocked` | core.game | `CoreGameSettings` |
| `core.game.environment.day` | UserSetting | `true` | core.game | `CoreGameSettings` |
| `core.game.environment.weather` | UserSetting | `Full` | core.game | `CoreGameSettings` |
| `core.game.lan.address` | UserSetting | `` | core.game | `CoreGameSettings` |
| `core.game.lobby.cdKey` | UserSetting | `` | core.game | `CoreGameSettings` |
| `core.game.lobby.host` | UserSetting | `` | core.game | `CoreGameSettings` |
| `core.game.lobby.invertMouse` | UserSetting | `false` | core.game | `CoreGameSettings` |
| `core.game.lobby.port` | UserSetting | `0` | core.game | `CoreGameSettings` |
| `core.game.lobby.saveUsername` | UserSetting | `false` | core.game | `CoreGameSettings` |
| `core.game.lobby.username` | UserSetting | `` | core.game | `CoreGameSettings` |
| `core.game.multiplayer.callsign` | UserSetting | `Player` | core.game | `CoreGameSettings` |
| `core.game.multiplayer.port` | UserSetting | `5479` | core.game | `CoreGameSettings` |
| `core.game.multiplayer.public` | UserSetting | `false` | core.game | `CoreGameSettings` |
| `core.game.pauseBar` | UserSetting | `FullWidth` | core.game | `CoreGameSettings` |
| `core.game.pauseMinimised` | UserSetting | `true` | core.game | `CoreGameSettings` |
| `core.game.smartCursor` | UserSetting | `true` | core.game | `CoreGameSettings` |
| `core.mainmenu.backdrop` | UserSetting | `true` | core.mainmenu | `MainMenuSettings` |
| `core.mapeditor.deposits.anyland` | UserSetting | `true` | core.mapeditor | `EditorSettings` |
| `core.mapeditor.leftpanel.width` | UserSetting | `0` | core.mapeditor | `EditorSettings` |
| `core.mapeditor.look` | UserSetting | `game` | core.mapeditor | `EditorSettings` |
| `core.mapeditor.recent` | UserSetting | `` | core.mapeditor | `EditorSettings` |
| `core.mapeditor.render.file` | UserSetting | `` | core.mapeditor | `EditorSettings` |
| `core.mapeditor.render.height` | UserSetting | `2048` | core.mapeditor | `EditorSettings` |
| `core.mapeditor.render.width` | UserSetting | `2048` | core.mapeditor | `EditorSettings` |
| `core.mapeditor.statusfields` | UserSetting | `` | core.mapeditor | `EditorSettings` |
| `core.mapeditor.toolbar` | UserSetting | `horizontal` | core.mapeditor | `EditorSettings` |
| `core.mapeditor.tools` | UserSetting | `` | core.mapeditor | `EditorSettings` |

## Open registries

The registries of the presentation, the screens, the editor and the engine's open parts (`RegistryKey<T>` fields): a
mod registers with `ctx.Register(key, name, value, order)`, wraps with `ctx.Wrap(key, name, …)`, and its entries go
with it. Among them the UI's widget kinds, the HUD's widgets, the layout's fonts and button styles. Under each key the
base game's entries in their order (the engine's own entries of the registries whose engine part is fixed after
them).

- `core.game.boxActions` (`SelectionActions.BoxActions`: `BoxAction`, since 0.4)
- `core.game.buildingFlags` (`BuildingFlags.Providers`: `IMilitaryFlagProvider`, since 0.2)
- `core.game.cameraModes` (`CameraModes.Registry`: `CameraModeKind`, since 0.4): `core.game.camera.standard`,
  `core.game.camera.lookAround`, `core.game.camera.freeFlight`, `core.game.camera.cutscene`
- `core.game.characterFamilies` (`CharacterFamilies.Registry`: `CharacterClass`, since 0.4): `settler`, `ox`, `animal`,
  `ship`
- `core.game.clipEventKinds` (`ClipEventKinds.Registry`: `ClipEventKind`, since 0.4): `Sound`, `Particle`
- `core.game.componentRows` (`ComponentRows.Registry`: `ComponentRowKind`, since 0.4): `core.game.text`,
  `core.game.bar`, `core.game.good`, `core.game.button`
- `core.game.editObjectKinds` (`EditObjectKinds.Registry`: `IEditObjectKind`, since 0.3): `spawnPoint`, `harbour`,
  `shipRoute`
- `core.game.gameMenu` (`GameMenu.Registry`: `GameMenuEntry`, since 0.4): `core.game.gamemenu.save`,
  `core.game.gamemenu.load`, `core.game.gamemenu.options`, `core.game.gamemenu.mainmenu`, `core.game.gamemenu.quit`
- `core.game.gameSettingsSections` (`GameSettingsSections.Registry`: `GameSettingsSection`, since 0.4)
- `core.game.hoverTips` (`HoverTips.Registry`: `HoverTipSource`, since 0.4): `core.game.hover.settler`,
  `core.game.hover.flag`, `core.game.hover.building`, `core.game.hover.ship`, `core.game.hover.sign`
- `core.game.hudServices` (`HudServices.Registry`: `ScopeService<HudFrame>`, since 0.4)
- `core.game.hudWidgets` (`HudWidgets.Registry`: `Func<IHudWidget>`, since 0.4): `selectionPicBG`, `selectionPicture`,
  `selectionBorder`, `btBack`, `btForward`, `btSettings`, `btTutorial`, `miniMap`, `miniMapBorder`, `btInfoMap1`,
  `btInfoMap2`, `btInfoMap3`, `btSpeed`, `btOptions`, `messages`, `btStatistics`, `goodInfoPanel`, `cbMessages`,
  `cbMenu`, `sacrificetargetpanel`, `sacrificePanel`, `sacrificestartedeffect`, `questlog`, `btQuests`,
  `worldComponents`, `questInfo`, `chat`, `tutorial`, `playerComponents`, `btComponents`
- `core.game.infoBoxExtensions` (`InfoBoxes.Extensions`: `BoxExtension`, since 0.4)
- `core.game.infoBoxes` (`InfoBoxes.Registry`: `IInfoBox`, since 0.4): `core.game.attack`, `core.game.buildingDefault`,
  `core.game.buildingDefaultScholar`, `core.game.casern`, `core.game.catapult`, `core.game.construction`,
  `core.game.createBuilding`, `core.game.createFlag`, `core.game.depot`, `core.game.fight`, `core.game.flag`,
  `core.game.mine`, `core.game.production`, `core.game.productionPlain`, `core.game.sacrificePanelSelect`,
  `core.game.sacrificeRunning`, `core.game.sacrificeSelect`, `core.game.ship`, `core.game.shipRoute`,
  `core.game.street`, `core.game.territoryBuilding`
- `core.game.matchFrames` (`MatchEvents.Frames`: `Action<FrameTicks>`, since 0.2)
- `core.game.matchParts` (`MatchParts.Registry`: `Func<MatchContext, IDisposable>`, since 0.2): `core.game.feeds`,
  `core.game.effects`, `core.game.audio`, `core.game.scriptUi`, `core.game.debugCommands`, `core.game.camera`,
  `core.game.autosave`, `core.game.quickSave`, `core.game.session`, `core.game.build`, `core.game.settings`,
  `core.game.hud`, `core.game.netInfo`, `core.game.gameEnd`, `core.game.environment`
- `core.game.matchRecords` (`MatchEvents.Records`: `Action<TickRecord>`, since 0.2)
- `core.game.matchServices` (`MatchServices.Registry`: `ScopeService<MatchContext>`, since 0.4)
- `core.game.messageKinds` (`MessageKinds.Registry`: `MessageKind`, since 0.4): `core.game.message.chest`,
  `core.game.message.economic`, `core.game.message.letter`, `core.game.message.military`, `core.game.message.misc`,
  `core.game.message.navy`, `core.game.message.none`, `core.game.message.sacrifice`, `core.game.message.scholar`
- `core.game.minimapContributors` (`MinimapContributors.Registry`: `Func<IMinimapContributor>`, since 0.4):
  `core.game.minimap.picture`, `core.game.minimap.exploration`, `core.game.minimap.territory`,
  `core.game.minimap.buildings`, `core.game.minimap.worldSymbols`, `core.game.minimap.viewFrame`,
  `core.game.minimap.symbols`
- `core.game.optionsControls` (`OptionsControlKinds.Registry`: `OptionsControlKind`, since 0.4)
- `core.game.plotLooks` (`PlotLooks.Registry`: `PlotLook`, since 0.4): `placement.class.large`,
  `placement.class.medium`, `placement.class.mine`, `placement.class.ship`, `placement.class.small`
- `core.game.scriptUiHandlers` (`ScriptUiHandlers.Registry`: `ScriptUiHandler`, since 0.4): `menu.addCinematicPage`,
  `menu.addMinimapSymbol`, `menu.addPage`, `menu.addPicture`, `menu.createLetter`, `menu.openBookDialog`,
  `menu.removeMinimapSymbol`, `menu.startCinematic`, `menu.updateCinematic`
- `core.game.selectionActions` (`SelectionActions.Registry`: `SelectionAction`, since 0.4): `Action_Attack_Begin`,
  `Action_Building_Destroy`, `Action_Building_Upgrade`, `Action_Casern_DisableTraining_Bow`,
  `Action_Casern_DisableTraining_Sword`, `Action_Casern_DisableUpgrading`, `Action_Casern_EnableTraining_Bow`,
  `Action_Casern_EnableTraining_Sword`, `Action_Casern_EnableUpgrading`, `Action_Catapult_Pause`,
  `Action_Catapult_Resume`, `Action_Construction_Pause`, `Action_Construction_Resume`, `Action_Fight_Retreat`,
  `Action_Flag_BuildStreet`, `Action_Flag_Create`, `Action_Flag_Destroy`, `Action_Flag_SendGeologist`,
  `Action_Military_SetToBowMen`, `Action_Military_SetToSwordsMen`, `Action_Production_Pause`,
  `Action_Production_Resume`, `Action_Sacrifice_AbortResearch`, `Action_Sacrifice_AbortSacrifice`,
  `Action_Sacrifice_Start`, `Action_ShipRoute_FinishExpedition`, `Action_ShipRoute_StartExpedition`,
  `Action_ShipRoute_StopExpedition`, `Action_Street_Destroy`, `Action_Upgrade_Cancel`
- `core.game.slotControls` (`SlotControlKinds.Registry`: `SlotControlKind`, since 0.4)
- `core.game.typedCommands` (`TypedCommands.Registry`: `Action<TypedCommandContext>`, since 0.4): `WhatTheHell`,
  `WhatCanEyeSee`, `DontWantToLose`, `ThatsANiceView`, `ItsLikeAJackpot`
- `core.mainmenu.conditions` (`MainMenuConditions.Registry`: `Func<Boolean>`, since 0.2): `core.mainmenu.lastsave`
- `core.mainmenu.panelControllers` (`MenuPanelControllers.Registry`: `Func<IMenuPanelController>`, since 0.4):
  `core.mainmenu.campaign`
- `core.mapeditor.brushForms` (`BrushForms.Registry`: `BrushForm`, since 0.4): `spread`, `scatter`
- `core.mapeditor.checks` (`MapChecks.Registry`: `MapCheck`, since 0.3): `core.mapeditor.check.starts`,
  `core.mapeditor.check.mapinfo`, `core.mapeditor.check.harbours`, `core.mapeditor.check.objects`,
  `core.mapeditor.check.placed`, `core.mapeditor.check.mods`, `core.mapeditor.check.scripts`,
  `core.mapeditor.check.content`, `core.mapeditor.check.original`, `core.mapeditor.check.sections`
- `core.mapeditor.contentKinds` (`MapContentKinds.Registry`: `MapContentKind`, since 0.4):
  `core.mapeditor.content.patterns`, `core.mapeditor.content.resources`, `core.mapeditor.content.deposits`,
  `core.mapeditor.content.doodads`, `core.mapeditor.content.animals`, `core.mapeditor.content.spawns`,
  `core.mapeditor.content.ambients`, `core.mapeditor.content.harbours`
- `core.mapeditor.dataLayers` (`MapDataLayers.Registry`: `MapDataLayer`, since 0.3): `blocked`, `water`, `shore`,
  `mining`, `cliff`, `depositbit`, `buildable`, `logicobject`, `dockbit`, `harborbit`, `exitbit`, `routebit`,
  `shipground`, `resources`, `deposits`, `doodads`, `animals`, `ranges`, `spawns`, `routes`, `harbors`, `starts`,
  `chests`, `ambients`, `continents`, `patterns`
- `core.mapeditor.dialogs` (`MapEditorParts.Dialogs`: `EditorDialogType`, since 0.3): `core.mapeditor.format`,
  `core.mapeditor.generate.settings`, `core.mapeditor.generate.map`, `core.mapeditor.mods`, `core.mapeditor.heightmap`,
  `core.mapeditor.scripts`, `core.mapeditor.groundlooks`, `core.mapeditor.brusheditor`, `core.mapeditor.environment`,
  `core.mapeditor.resize`, `core.mapeditor.water`, `core.mapeditor.tribes`, `core.mapeditor.swap`,
  `core.mapeditor.logic`, `core.mapeditor.logicpreset`, `core.mapeditor.content.texture`,
  `core.mapeditor.content.sound`, `core.mapeditor.content.remove`
- `core.mapeditor.environmentTabs` (`EnvironmentTabs.Registry`: `EnvironmentTab`, since 0.4): `light`, `water`,
  `weather`, `day`
- `core.mapeditor.formats` (`MapFormats.Registry`: `MapFormat`, since 0.3): `remake`, `original`
- `core.mapeditor.generatorParameterKinds` (`GeneratorParameterKinds.Registry`: `GeneratorParameterKind`, since 0.4):
  `number`, `integer`, `choice`, `file`, `seed`, `toggle`
- `core.mapeditor.generators` (`MapGenerators.Registry`: `MapGeneratorType`, since 0.3): `core.mapeditor.noise`,
  `core.mapeditor.infomap`
- `core.mapeditor.hooks` (`MapEditorParts.Hooks`: `EditorHook`, since 0.3): `core.mapeditor.objects`,
  `core.mapeditor.shaping`, `core.mapeditor.overlay.deposits`, `core.mapeditor.overlay.doodads`,
  `core.mapeditor.overlay.blockingdoodads`, `core.mapeditor.overlay.caves`, `core.mapeditor.format`,
  `core.mapeditor.resize`, `core.mapeditor.environment`
- `core.mapeditor.importers` (`MapImporters.Registry`: `MapImporter`, since 0.4): `core.mapeditor.dng`
- `core.mapeditor.logicConditions` (`LogicParts.Conditions`: `LogicConditionType`, since 0.3):
  `core.mapeditor.logic.none`, `core.mapeditor.logic.object`, `core.mapeditor.logic.gridstate`,
  `core.mapeditor.logic.parity`, `core.mapeditor.logic.range`, `core.mapeditor.logic.probability`,
  `core.mapeditor.logic.texture`, `core.mapeditor.logic.resource`, `core.mapeditor.logic.slope`,
  `core.mapeditor.logic.abovewater`, `core.mapeditor.logic.distance`, `core.mapeditor.logic.neighbours`,
  `core.mapeditor.logic.noise`, `core.mapeditor.logic.area`, `core.mapeditor.logic.room`
- `core.mapeditor.logicGridFlags` (`LogicBase.GridFlagEntries`: `GridFlag`, since 0.3)
- `core.mapeditor.logicObjectKinds` (`LogicParts.ObjectKinds`: `LogicObjectKind`, since 0.3):
  `core.mapeditor.logic.trees`, `core.mapeditor.logic.stones`, `core.mapeditor.logic.deposits`,
  `core.mapeditor.logic.blockingdoodads`, `core.mapeditor.logic.doodads`, `core.mapeditor.logic.animals`,
  `core.mapeditor.logic.caves`, `core.mapeditor.logic.spawns`
- `core.mapeditor.logicOperations` (`LogicParts.Operations`: `LogicOperationType`, since 0.3):
  `core.mapeditor.logic.modifyheight`, `core.mapeditor.logic.setheight`, `core.mapeditor.logic.clampheight`,
  `core.mapeditor.logic.smoothheight`, `core.mapeditor.logic.noiseheight`, `core.mapeditor.logic.removeobject`,
  `core.mapeditor.logic.setobject`, `core.mapeditor.logic.replaceobject`, `core.mapeditor.logic.turnobject`,
  `core.mapeditor.logic.settexture`, `core.mapeditor.logic.setresource`, `core.mapeditor.logic.select`
- `core.mapeditor.logicParamKinds` (`LogicParamKinds.Registry`: `LogicParamKind`, since 0.4): `number`, `choice`,
  `entries`, `flag`
- `core.mapeditor.menuChecks` (`MapEditorParts.MenuChecks`: `MenuCheck`, since 0.3): `overlay`, `region`, `setting`,
  `interface`
- `core.mapeditor.mirrorRows` (`MirrorRowKinds.Registry`: `MirrorRow`, since 0.4): `zones`
- `core.mapeditor.mirrorShortcuts` (`MirrorShortcuts.Registry`: `MirrorShortcut`, since 0.4): `leftright`, `topbottom`,
  `halfturn`, `quartersmirrored`, `quartersturned`, `tilted30`, `tilted60`, `tiltedquarters`
- `core.mapeditor.modes` (`MapEditorParts.Modes`: `EditorModeType`, since 0.3): `core.mapeditor.add`,
  `core.mapeditor.remove`, `core.mapeditor.heights`, `core.mapeditor.brushes`, `core.mapeditor.copy`,
  `core.mapeditor.fill`, `core.mapeditor.select`, `core.mapeditor.starts`, `core.mapeditor.rotate`,
  `core.mapeditor.mirror`, `core.mapeditor.harbours`, `core.mapeditor.routes`, `core.mapeditor.cliffs`,
  `core.mapeditor.environment.zones`
- `core.mapeditor.objectSections` (`ObjectParts.Sections`: `ObjectSection`, since 0.3):
  `core.mapeditor.objects.deposits`, `core.mapeditor.objects.resources`, `core.mapeditor.objects.textures`,
  `core.mapeditor.objects.doodads`, `core.mapeditor.objects.blockingdoodads`, `core.mapeditor.objects.caves`,
  `core.mapeditor.objects.animals`, `core.mapeditor.objects.ambients`, `core.mapeditor.objects.buildings`,
  `core.mapeditor.objects.ships`, `core.mapeditor.objects.chests`, `core.mapeditor.objects.spawns`,
  `core.mapeditor.objects.namedpoints`
- `core.mapeditor.overlays` (`MapEditorParts.Overlays`: `EditorOverlay`, since 0.3): `core.mapeditor.overlay.cliffs`,
  `core.mapeditor.overlay.navy`, `core.mapeditor.overlay.starts`, `core.mapeditor.overlay.ambients`,
  `core.mapeditor.overlay.blockedheights`, `core.mapeditor.overlay.resources`, `core.mapeditor.overlay.buildingspots`,
  `core.mapeditor.overlay.logicalgrid`, `core.mapeditor.overlay.detailedgrid`, `core.mapeditor.overlay.deposits`,
  `core.mapeditor.overlay.doodads`, `core.mapeditor.overlay.blockingdoodads`, `core.mapeditor.overlay.caves`,
  `core.mapeditor.overlay.animals`, `core.mapeditor.overlay.ghost`, `core.mapeditor.overlay.fog`,
  `core.mapeditor.overlay.ontop`, `core.mapeditor.overlay.data.blocked`, `core.mapeditor.overlay.data.water`,
  `core.mapeditor.overlay.data.shore`, `core.mapeditor.overlay.data.mining`, `core.mapeditor.overlay.data.cliff`,
  `core.mapeditor.overlay.data.depositbit`, `core.mapeditor.overlay.data.buildable`,
  `core.mapeditor.overlay.data.logicobject`, `core.mapeditor.overlay.data.dockbit`,
  `core.mapeditor.overlay.data.harborbit`, `core.mapeditor.overlay.data.exitbit`,
  `core.mapeditor.overlay.data.routebit`, `core.mapeditor.overlay.data.shipground`,
  `core.mapeditor.overlay.data.resources`, `core.mapeditor.overlay.data.deposits`,
  `core.mapeditor.overlay.data.doodads`, `core.mapeditor.overlay.data.animals`, `core.mapeditor.overlay.data.ranges`,
  `core.mapeditor.overlay.data.spawns`, `core.mapeditor.overlay.data.routes`, `core.mapeditor.overlay.data.harbors`,
  `core.mapeditor.overlay.data.starts`, `core.mapeditor.overlay.data.chests`, `core.mapeditor.overlay.data.ambients`,
  `core.mapeditor.overlay.data.continents`, `core.mapeditor.overlay.data.patterns`
- `core.mapeditor.pictureKinds` (`ObjectPictures.Kinds`: `PictureKind`, since 0.3): `core.mapeditor.picture.deposit`,
  `core.mapeditor.picture.doodad`, `core.mapeditor.picture.spawnpoint`, `core.mapeditor.picture.animal`
- `core.mapeditor.presetReaders` (`EditorPresets.Readers`: `Func<Byte[], XElement>`, since 0.3): `environment/.bin`
- `core.mapeditor.regions` (`MapEditorParts.Regions`: `EditorRegion`, since 0.3): `core.mapeditor.menubar`,
  `core.mapeditor.iconbar`, `core.mapeditor.leftpanel`, `core.mapeditor.toolpanel`, `core.mapeditor.statusbar`,
  `core.mapeditor.minimap`
- `core.mapeditor.sectionParts` (`MapSectionParts.Registry`: `MapSectionPart`, since 0.3): `core.game.points`,
  `core.game.slots`, `core.game.directions`
- `core.mapeditor.sidecar` (`MapEditorParts.Sidecar`: `SidecarPart`, since 0.3): `core.mapeditor.namedpoints`,
  `core.mapeditor.cliffs`
- `core.mapeditor.statisticsGroups` (`MapStatistics.Groups`: `StatisticsGroup`, since 0.3): `cells`, `resources`,
  `resources.water`, `amounts`, `textures`, `deposits`, `doodads`, `blockingdoodads`, `animals`, `caves`, `ambients`,
  `buildings`, `objects`
- `core.mapeditor.statisticsSources` (`MapStatistics.Sources`: `StatisticsSource`, since 0.3):
  `core.mapeditor.statistics.cells`, `core.mapeditor.statistics.objects`, `core.mapeditor.statistics.placed`
- `core.mapeditor.statusFields` (`MapEditorParts.StatusFields`: `StatusField`, since 0.3):
  `core.mapeditor.status.coordinates`, `core.mapeditor.status.height`, `core.mapeditor.status.slope`,
  `core.mapeditor.status.ground`, `core.mapeditor.status.resource`, `core.mapeditor.status.objects`,
  `core.mapeditor.status.spot`, `core.mapeditor.status.area`, `core.mapeditor.status.zone`,
  `core.mapeditor.status.continent`, `core.mapeditor.status.tool`, `core.mapeditor.status.selection`,
  `core.mapeditor.status.map`, `core.mapeditor.status.messages`
- `core.mapeditor.swapKinds` (`Swaps.Kinds`: `SwapKind`, since 0.3): `core.mapeditor.logic.textures`,
  `core.mapeditor.logic.resources`
- `core.mapeditor.tabs` (`MapEditorParts.Tabs`: `EditorTab`, since 0.3): `core.mapeditor.objects`,
  `core.mapeditor.brushes`
- `engine.assetExtensions` (`AssetKinds.Extensions`: `AssetExtension`, since 0.4)
- `engine.assetKinds` (`AssetKinds.Registry`: `AssetKind`, since 0.4): `model`, `texture`, `sound`, `shader`,
  `shader-include`, `glsl`, `effect`, `font`, `text`, `xml`, `lua`, `map`
- `engine.audioRoutes` (`AudioBuses.Routes`: `String`, since 0.4)
- `engine.buttonStyles` (`UiButtonStyles.Registry`: `UiButtonStyle`, since 0.4): `1`, `2`, `3`, `4`, `5`, `6`, `7`, `8`,
  `9`, `10`, `11`, `12`
- `engine.commandTransports` (`CommandTransports.Registry`: `CommandTransportKind`, since 0.4)
- `engine.conversionIgnored` (`ConversionKinds.Ignored`: `IgnoreRule`, since 0.4): `*.fx`, `*.inc`, `*.psd`, `*.lep`,
  `*.ico`, `*.html`, `*.sav`, `uninstall/*`, `s2008_devnews.txt`, `lobby/web/*`, `game/language/*/info.txt`,
  `game/language/*/dialogs.txt`, `game/language/crashmsg.ini`, `game/settings/properties_filterlist.ini`,
  `game/settings/network`, `lobby/config/LobbySettings`, `game/language/*/fonts/Kopie`, `game/map/Presentation.s2m`,
  `game/map/X_MediterranDemo.s2m`
- `engine.conversionKinds` (`ConversionKinds.Registry`: `ConversionKind`, since 0.4): `map`, `font`, `texture`, `image`,
  `model`, `sound`, `text`, `effect`, `npc`, `xml`, `copy`, `lua`, `selfcheck`
- `engine.layoutFonts` (`UiLayoutFonts.Registry`: `UiLayoutFont`, since 0.4): `Head_Garamond`, `Chapter_Garamond`,
  `Subline_Garamond`, `Body_Arial`, `Mini_Silk`, `small_no_alias_white`
- `engine.lobbyCameraPresets` (`LobbyCameraPresets.Registry`: `LobbyCameraPreset`, since 0.4): `0`, `1`, `2`
- `engine.lobbyGfxClasses` (`LobbyGfxClasses.Registry`: `LobbyGfxClass`, since 0.4): `std`, `skydome`
- `engine.lobbyLodClasses` (`LobbyLodClasses.Registry`: `LobbyRenderCategory`, since 0.4): `building_major`,
  `building_minor`, `vegetation_major`, `vegetation_minor`, `terrain`, `character`
- `engine.lobbyMaterials` (`LobbyMaterialProviders.Registry`: `ILobbyMaterials`, since 0.2)
- `engine.modSetConsumers` (`ModSetConsumers.Registry`: `ModSetConsumer`, since 0.4): `engine.documents`, `engine.text`,
  `engine.theme`, `engine.audio`, `engine.cursors`, `engine.intents`, `engine.settings`
- `engine.netLinks` (`NetLinks.Registry`: `NetLinkKind`, since 0.4)
- `engine.performanceSources` (`PerformanceHud.Sources`: `IPerformanceSource`)
- `engine.sessionMessages` (`SessionMessages.Registry`: `SessionMessageType`, since 0.4)
- `engine.shaderGlobals` (`RenderGlobals.Registry`: `ShaderGlobal`): `sadk_fow_block_tiles`, `sadk_fow_blocks`,
  `sadk_fow_grid`, `sadk_fow_map`, `sadk_fow_noise`, `sadk_fow_on`, `sadk_fow_tex`, `sadk_fow_tiles`,
  `sadk_ground_occlusion`, `sadk_ground_occlusion_map`, `sadk_ground_occlusion_strength`, `sadk_ground_occlusion_tiles`,
  `sadk_impostor_eye`, `sadk_impostor_range`, `sadk_marker_0`, `sadk_marker_1`, `sadk_marker_2`, `sadk_marker_3`,
  `sadk_marker_angle`, `sadk_marker_textures`, `sadk_objects_near_fade`, `sadk_player_colors`, `sadk_plot_cover`,
  `sadk_plot_cover_map`, `sadk_plot_cover_on`, `sadk_plot_cover_tiles`, `sadk_terrain_chain`, `sadk_terrain_debug`,
  `sadk_terrain_eye`, `sadk_terrain_fine_levels`, `sadk_terrain_level_tiles`, `sadk_terrain_levels`,
  `sadk_terrain_levels_on`, `sadk_terrain_morph`, `sadk_terrain_normal_on`, `sadk_terrain_normal_rect`,
  `sadk_terrain_normal_tiles`, `sadk_terrain_normals`, `sadk_terrain_parallax`, `sadk_tg_grid`, `sadk_tg_heights`,
  `sadk_tg_layer_tiles`, `sadk_tg_layers`, `sadk_tg_normals`, `sadk_tg_patterns`, `sadk_tg_pictures0`,
  `sadk_tg_pictures1`, `sadk_tg_pictures10`, `sadk_tg_pictures11`, `sadk_tg_pictures12`, `sadk_tg_pictures13`,
  `sadk_tg_pictures14`, `sadk_tg_pictures15`, `sadk_tg_pictures2`, `sadk_tg_pictures3`, `sadk_tg_pictures4`,
  `sadk_tg_pictures5`, `sadk_tg_pictures6`, `sadk_tg_pictures7`, `sadk_tg_pictures8`, `sadk_tg_pictures9`,
  `sadk_tg_scale_tiles`, `sadk_tg_scaled`, `sadk_tg_scales`, `sadk_tg_smooth`, `sadk_tg_tiles`, `sadk_tg_tint_deep`,
  `sadk_tg_tint_shallow`, `sadk_water_tint`, `sadk_water_tint_map`, `sadk_water_tint_on`
- `engine.soundStarted` (`SoundEvents.Started`: `Action<SoundStarted>`, since 0.4)
- `engine.uiTips` (`UiTips.Providers`: `Func<Control, Object, Control>`): `tipBuilding`, `tipGood`,
  `tipInfoboxBuilding`, `tipSacrifice`, `tipSoldier`
- `engine.vfsResourceFactories` (`VfsResourceFactories.Registry`: `VfsResourceFactory`, since 0.4): `model`, `texture`,
  `sound`, `shader`, `shader-include`, `glsl`, `effect`, `font`, `text`, `xml`, `lua`, `map`
- `engine.widgetKinds` (`UiWidgetKinds.Registry`: `Func<Control>`, since 0.4): `chat`, `clocksymbol`, `keybinding`,
  `mainmenubutton`, `sacrificebutton`, `scroller`, `button`, `comboboxnew`, `container`, `dropdownmenu`, `editex`,
  `flash`, `goodbutton`, `inventorybutton`, `label`, `listbox2`, `overlaybutton`, `picture`, `picturebutton`,
  `progressbar`, `roundingamebutton`, `shapedobject`, `slider2`, `sliderex`, `tabcontrol`, `textblock`
- `engine.worldLayers.core.game.map` (`MapLayers.Registry`: `Func<IWorldLayer>`, since 0.4): `core.game.fogofwar`,
  `core.game.environment`, `core.game.weather`, `core.game.terrain`, `core.game.occlusion`, `core.game.water`,
  `core.game.objects`, `core.game.plotcover`, `core.game.streets`, `core.game.borders`, `core.game.particles`,
  `core.game.buildings`, `core.game.characters`, `core.game.items`, `core.game.buildoverlay`
- `engine.worldServices.core.game.map` (`MapServices.Registry`: `ScopeService<WorldRenderer>`, since 0.4)

## Everything marked, by namespace

Every type and member that carries `[ModApi]`, one line per namespace (a member listed alone where its type is
not marked); the signatures are `api/modapi.txt`.

<!-- ModApi list: kept by ModApiSurfaceTests -->
- `Core.Game`: `CoreGameHostility` (since 0.4), `CoreGameLowStock` (since 0.4), `CoreGamePlayerStart` (since 0.4),
  `CoreGameStartLevel` (since 0.4), `GameSystem`, `HostilityLayer` (since 0.4), `HostilityQuery` (since 0.4),
  `IHostilityRule` (since 0.4), `ILowStockRule` (since 0.4), `INewPlayerHandler`, `IPlayerStartRule` (since 0.4),
  `IStartLevelRule` (since 0.4), `LowStockLayer` (since 0.4), `LowStockQuery` (since 0.4),
  `MilitarySettings.IgnoresDistanceTo` (since 0.4), `Player`, `PlayerAssetsTransferred` (since 0.4),
  `PlayerRelation` (since 0.4), `PlayerRelationChanged` (since 0.4), `PlayerStart`, `PlayerStartLayer` (since 0.4),
  `PlayerStartQuery` (since 0.4), `PlayerStarted` (since 0.4), `PlayerTable`, `PlayerTeamChanged` (since 0.4),
  `StartLevelLayer` (since 0.4), `StartLevelQuery` (since 0.4), `StartPlan` (since 0.4)
- `Core.Game.AI`: `AiData` (since 0.4), `AiNeed.GoodId` (since 0.4), `AiNeed.Id` (since 0.4), `AiPlayer.Deactivate`,
  `AiPlayer.RunSteps` (since 0.4), `AiPlayer.TryUpgrade`, `AiPlayer.Want`, `AiProfileLayer` (since 0.4),
  `AiProfileQuery` (since 0.4), `AiTask`, `AiTaskAfterAttribute` (since 0.4), `AiTaskAttribute`, `AiTaskContext`,
  `AiTaskNames`, `ComputerPlayerExtensions`, `ComputerPlayerSystem.BaseOrderOwners` (since 0.4),
  `ComputerPlayerSystem.ChosenProfiles` (since 0.4), `ComputerPlayerSystem.ExpansionProducers` (since 0.4),
  `ComputerPlayerSystem.GoodPriorityRule`, `ComputerPlayerSystem.Of`, `ComputerPlayerSystem.ProducerRule`,
  `ComputerPlayerSystem.ProfileFor` (since 0.4), `ComputerPlayerSystem.ScoreSite` (since 0.4),
  `ComputerPlayerSystem.StreetKindFor` (since 0.4), `CoreGameAiProfile` (since 0.4), `GridPos` (since 0.4),
  `IAiProfileRule` (since 0.4), `IAiTask`, `IAiTaskOrder` (since 0.3), `INavyAi` (since 0.4), `IVillageAi` (since 0.4)
- `Core.Game.AI.Construction`: `AiOrderOwner` (since 0.4), `AiOrderOwnerNames` (since 0.4),
  `AiSiteScoreLayer` (since 0.4), `AiSiteScoreQuery` (since 0.4), `ConstructionOrder` (since 0.4),
  `CoreGameAiSiteScore` (since 0.4), `CoreGameCasernOrders` (since 0.4), `CoreGameCatapultOrders` (since 0.4),
  `CoreGameClearingOrders` (since 0.4), `CoreGameDepotOrders` (since 0.4), `CoreGameForesterOrders` (since 0.4),
  `CoreGameHunterOrders` (since 0.4), `CoreGameMilitaryBuildingOrders` (since 0.4), `CoreGameNeedsOrders` (since 0.4),
  `CoreGameShipOrders` (since 0.4), `IAiOrderOwner` (since 0.4), `IAiSiteScoreRule` (since 0.4)
- `Core.Game.AI.Economy`: `AiBuildingRoleLayer` (since 0.4), `AiBuildingRoleQuery` (since 0.4),
  `AiGoodRolesDef.Has` (since 0.4), `AiGoodRolesDef.Names` (since 0.4), `AiRoleNames` (since 0.4),
  `CoreGameAiBuildingRole` (since 0.4), `EconomyTribe.FindBuildingWithRole` (since 0.4),
  `EconomyTribe.FindPlanterOf` (since 0.4), `EconomyTribe.FindProducerOfResource` (since 0.4),
  `EconomyTribe.FirstGoodWithRole` (since 0.4), `EconomyTribe.HasRole` (since 0.4), `IAiBuildingRoleRule` (since 0.4)
- `Core.Game.AI.Expansion`: `AiMilitaryRankingLayer` (since 0.4), `AiMilitaryRankingQuery` (since 0.4),
  `AiSiteRankLayer` (since 0.4), `AiSiteRankQuery` (since 0.4), `CoreGameAiMilitaryRanking` (since 0.4),
  `CoreGameAiSiteRank` (since 0.4), `CoreGameAttackFallbackProducer` (since 0.4), `CoreGameCellsProducer` (since 0.4),
  `CoreGameNeedsArrangementProducer` (since 0.4), `CoreGameResourcesProducer` (since 0.4),
  `ExpansionProducerNames` (since 0.4), `IAiMilitaryRankingRule` (since 0.4), `IAiSiteRankRule` (since 0.4),
  `IExpansionProducer` (since 0.4)
- `Core.Game.AI.Military`: `AiAttackDeprecation` (since 0.4), `AiAttackLayer`, `AiAttackQuery`,
  `AiAttackTargeting` (since 0.4), `AiAttackTargetingNames` (since 0.4), `AiAttackWeights`,
  `AiMilitarySystem.AttackRule`, `AiMilitarySystem.StrengthOf`, `AiMilitarySystem.StrengthRule`,
  `AiSoldierKindLayer` (since 0.4), `AiSoldierKindQuery` (since 0.4), `AiSoldierStrengthQuery`, `AiStrengthLayer`,
  `AiStrengthRatioQuery`, `AttackTarget` (since 0.4), `CoreGameAiSoldierKind` (since 0.4), `IAiAttackRule`,
  `IAiAttackTargeting` (since 0.4), `IAiSoldierKindRule` (since 0.4), `IAiStrengthRule`, `StrengthTally`
- `Core.Game.AI.Needs`: `AiBuildOrder` (since 0.4), `AiBuildOrderNames` (since 0.4),
  `AiConstructionScoreLayer` (since 0.4), `AiConstructionScoreQuery` (since 0.4), `AiGoodPriorityLayer`,
  `AiGoodPriorityQuery`, `AiProducerLayer`, `AiProducerQuery`, `CoreGameAiConstructionScore` (since 0.4),
  `ExpansionTarget` (since 0.4), `IAiBuildOrder` (since 0.4), `IAiConstructionScoreRule` (since 0.4),
  `IAiGoodPriorityRule`, `IAiProducerRule`
- `Core.Game.AI.Sacrifices`: `AiSacrificeManager`, `AiSacrificePolicy` (since 0.4),
  `AiSacrificePolicyNames` (since 0.4), `AiSacrificeState`, `IAiSacrificePolicy` (since 0.4)
- `Core.Game.AI.Streets`: `AiStreetKindLayer` (since 0.4), `AiStreetKindQuery` (since 0.4),
  `CoreGameAiStreetKind` (since 0.4), `IAiStreetKindRule` (since 0.4)
- `Core.Game.Chests`: `Chest`, `ChestContentKind` (since 0.4), `ChestContentNames` (since 0.4), `ChestOpened`,
  `ChestOpenedLayer`, `ChestOpenedQuery`, `ChestSystem`, `CoreGameGoodsContent` (since 0.4),
  `CoreGameRefereeContent` (since 0.4), `IChestContent` (since 0.4), `IChestOpenedRule`, `MapChest` (since 0.3),
  `MapChests` (since 0.3)
- `Core.Game.Debug`: `CheatCommand` (since 0.4), `CheatNames` (since 0.4), `Cheats` (since 0.4),
  `CoreGameExploreCheat` (since 0.4), `CoreGameJackpotCheat` (since 0.4), `ICheat` (since 0.4),
  `IGoodsCheat` (since 0.4)
- `Core.Game.Editing`: `BuildingCheck` (since 0.3), `CliffRule` (since 0.3), `EditObjectKinds` (since 0.3),
  `EditRecord` (since 0.3), `EditorWorlds` (since 0.3), `GridBitPasses` (since 0.3), `HarbourCheck` (since 0.3),
  `IEditChange` (since 0.3), `IEditObjectKind` (since 0.3), `IEditorSetUp` (since 0.4), `MapEditing` (since 0.3),
  `RouteCosts` (since 0.3), `RouteLeg` (since 0.3), `RouteSearch` (since 0.3), `SpawnPointEditKind` (since 0.3)
- `Core.Game.Entities`: `AmbientAdded` (since 0.3), `AmbientRemoved` (since 0.3), `AmbientSystem.Add` (since 0.3),
  `AmbientSystem.FindAt` (since 0.3), `AmbientSystem.Insert` (since 0.3), `AmbientSystem.RemoveAt` (since 0.3),
  `AmbientSystem.RemoveIndex` (since 0.3), `Animal`, `AnimalBehaviourNames` (since 0.4), `AnimalContext` (since 0.4),
  `CoreGameDepositGrowth` (since 0.4), `CoreGamePatternFlush` (since 0.3), `CoreGameResourceConsume` (since 0.4),
  `DepositGrowthLayer` (since 0.4), `DepositGrowthQuery` (since 0.4), `DoodadSystem.Add`, `DoodadSystem.ById`,
  `DoodadSystem.FindAt`, `DoodadSystem.FindAtCell`, `DoodadSystem.Obstructed` (since 0.3),
  `DoodadSystem.Reattach` (since 0.3), `DoodadSystem.Remove`, `GroundResources.AddResourceAt`,
  `GroundResources.CanHoldResourceAt`, `GroundResources.Cap`, `GroundResources.ConsumeAnyResourceAt`,
  `GroundResources.ConsumeResourceAt`, `GroundResources.FindNearestResourceCell`,
  `GroundResources.OriginalConsume` (since 0.4), `GroundResources.Unlimited`, `IAnimalBehaviour` (since 0.4),
  `IDepositGrowthRule` (since 0.4), `IPatternFlushRule`, `IResourceConsumeRule` (since 0.4), `MapEntity`,
  `PatternFlushLayer`, `PatternFlushQuery`, `ResourceConsumeLayer` (since 0.4), `ResourceConsumeQuery` (since 0.4),
  `ResourceSystem.AnimalById`, `ResourceSystem.AnimalTime` (since 0.4), `ResourceSystem.AnimalsAt`,
  `ResourceSystem.BehaviourOf` (since 0.4), `ResourceSystem.CanPlaceDepositAt`,
  `ResourceSystem.CanPlaceDepositWithClearance`, `ResourceSystem.CreateDeposit`, `ResourceSystem.DepositAt`,
  `ResourceSystem.DepositById`, `ResourceSystem.DetachAnimal` (since 0.3), `ResourceSystem.DetachDeposit` (since 0.3),
  `ResourceSystem.EraseAnimal`, `ResourceSystem.FindHuntableAnimalAt`, `ResourceSystem.FindNearestFreeDeposit`,
  `ResourceSystem.FindNearestHuntableAnimal`, `ResourceSystem.HarvestDepositAt` (since 0.4),
  `ResourceSystem.IsDiggable`, `ResourceSystem.Kill`, `ResourceSystem.KillDepositAt`,
  `ResourceSystem.PerTickOf` (since 0.3), `ResourceSystem.ReattachAnimal` (since 0.3),
  `ResourceSystem.ReattachDeposit` (since 0.3), `ResourceSystem.RemoveDeposit` (since 0.4),
  `ResourceSystem.RemoveDepositAt`, `ResourceSystem.Roam` (since 0.4), `ResourceSystem.SetAnimalState` (since 0.4),
  `ResourceSystem.Sow` (since 0.4), `ResourceSystem.SpawnAnimal`, `ResourceSystem.SpawnAnimalWalking`,
  `ResourceSystem.StartWalk` (since 0.4), `ResourceSystem.UpdateAnimal` (since 0.4),
  `ResourceSystem.UpdateMovement` (since 0.4), `SpawnPointSystem.AddSpawn` (since 0.3),
  `SpawnPointSystem.DetachSpawn` (since 0.3), `SpawnPointSystem.FindSpawnAt` (since 0.3),
  `SpawnPointSystem.ReattachSpawn` (since 0.3), `WildAnimal` (since 0.4)
- `Core.Game.Logic`: `GoodLists` (since 0.4), `GoodOrder` (since 0.4), `Stock.AddList` (since 0.4),
  `Stock.HasAll` (since 0.4), `Stock.RemoveList` (since 0.4)
- `Core.Game.Map`: `CellOwnerLayer` (since 0.4), `CellOwnerQuery` (since 0.4), `CoreGameCellOwner` (since 0.4),
  `CoreGameLargePlot` (since 0.4), `CoreGameMediumPlot` (since 0.4), `CoreGameMinePlot` (since 0.4),
  `CoreGameShipPlot` (since 0.4), `CoreGameSiteTest` (since 0.4), `CoreGameSmallPlot` (since 0.4),
  `CoreGameTerrainWalk` (since 0.4), `EntityTurned` (since 0.3), `FixedTribes` (since 0.3), `FootprintWalk` (since 0.4),
  `GameQuery.AllOwnedBy` (since 0.3), `GameQuery.CanPlaceBuildingAt`, `GameQuery.CanPlaceBuildingTypeAt`,
  `GameQuery.HasNoTerritoryBuildingWithinRadius4`, `GivenDirections` (since 0.3), `ICellOwnerRule` (since 0.4),
  `IPlacementClass` (since 0.4), `ISiteTestRule` (since 0.4), `ITerrainWalkRule` (since 0.4),
  `MapDirections` (since 0.3), `MapInfoState.FixedTribeSlots` (since 0.3), `MapPoint` (since 0.3),
  `MapPoints` (since 0.3), `MapPointsChanged` (since 0.3), `MapSystem`, `PlacementClass` (since 0.4),
  `PlacementClassKind` (since 0.4), `PlacementClassNames` (since 0.4), `PlacementClassSet` (since 0.4),
  `SiteTestLayer` (since 0.4), `SiteTestQuery` (since 0.4), `SiteTests` (since 0.4), `TerrainWalkLayer` (since 0.4),
  `TerrainWalkQuery` (since 0.4), `TerrainWalks` (since 0.4)
- `Core.Game.Map.Kernels`: `AStarQuery` (since 0.4), `IAStarStepCost` (since 0.4), `TerrainWalk` (since 0.4)
- `Core.Game.MapScript`: `GameCinematic` (since 0.4), `ICinematicPause` (since 0.4), `MapComputer` (since 0.3),
  `MapQuest` (since 0.3), `MapScript` (since 0.3), `MapScriptLibrary`, `MapScriptSystem.Locks` (since 0.4),
  `PlaceSize` (since 0.3), `PlayerLockChanged` (since 0.4), `PlayerLocks` (since 0.4), `QuestSlot`, `QuestSlots`,
  `Scene` (since 0.3)
- `Core.Game.Military`: `AttackContext` (since 0.4), `AttackDispatch` (since 0.4),
  `AttackDispatch.AssignBestSoldiers` (since 0.4), `AttackDispatch.AttackTargetState` (since 0.4),
  `AttackDispatch.AttackTargetStates` (since 0.4), `AttackDispatch.Availability` (since 0.4),
  `AttackDispatch.AvailableAttackers` (since 0.4), `AttackDispatch.CachedPathLength`,
  `AttackDispatch.CountAttackersByKind` (since 0.4), `AttackDispatch.CountDefendersByKind` (since 0.4),
  `AttackDispatch.DispatchAttackers`, `AttackDispatch.DispatchDefenders`, `AttackDispatch.OverlandReach`,
  `AttackDispatch.Reach`, `AttackDispatch.SeaContext`, `AttackDispatch.StartAttack` (since 0.4),
  `AttackPolicy` (since 0.4), `AttackReachLayer`, `AttackReachQuery`, `CatapultContext` (since 0.4),
  `CatapultPolicy` (since 0.4), `CoreGameBowSoldiers` (since 0.4), `CoreGameBuildingEnd` (since 0.4),
  `CoreGamePositionEnd` (since 0.4), `CoreGameRegeneration` (since 0.4), `CoreGameSettlerEnd` (since 0.4),
  `CoreGameSwordSoldiers` (since 0.4), `DamageQuery`, `EnemyDistances.UpdateBuildingDistances`, `Fight`,
  `FightContext` (since 0.4), `FightController.LinkToFight` (since 0.4), `FightController.OutcomeOf`,
  `FightController.PhaseOf` (since 0.4), `FightController.Rebind`, `FightController.Retreat` (since 0.4),
  `FightController.TryAssignSoldierToBuilding` (since 0.4), `FightController.UnlinkFromFight`, `FightGroup`,
  `FightGroupSizePlan` (since 0.4), `FightSoldierList`, `FightTactics` (since 0.4), `GarrisonContext`, `GarrisonOrder`,
  `GarrisonPolicies`, `GarrisonPolicy`, `GarrisonPolicyAttribute`, `Garrisons`, `GroupStrikeQuery` (since 0.4),
  `GroupSuperiorityLayer`, `GroupSuperiorityQuery`, `HitThresholdQuery`, `IAttackPolicy` (since 0.4),
  `IAttackReachRule`, `ICatapultPolicy` (since 0.4), `IFightTactics` (since 0.4), `IGarrisonPolicy`,
  `IGroupSuperiorityRule`, `IMilitaryAi` (since 0.4), `IMilitaryNavy` (since 0.4), `IMilitarySacrifices`,
  `IProjectileEnd` (since 0.4), `IRegenerationRule` (since 0.4), `ISeaLink`, `ISoldierKind` (since 0.4),
  `ISoldierStateMachine` (since 0.4), `IStrikeRule`, `MilitaryComponent.EnemyDistanceA`, `MilitaryNames`,
  `MilitarySystem`, `OriginalAttackReach`, `Projectile`, `ProjectileEndKind` (since 0.4),
  `ProjectileEndNames` (since 0.4), `ProjectileOwner`, `Regeneration` (since 0.4), `RegenerationLayer` (since 0.4),
  `RegenerationQuery` (since 0.4), `SeaLinkAttribute`, `SeaLinkContext`, `SeaLinkPair`, `SoldierContext` (since 0.4),
  `SoldierKind` (since 0.4), `SoldierKindBase` (since 0.4), `SoldierKindNames` (since 0.4),
  `SoldierStateHandler` (since 0.4), `SoldierStateMachine` (since 0.4), `SoldierStateTable` (since 0.4), `SoldierTable`,
  `StrikeLayer`, `StrikeRules.ArmorOf`, `StrikeRules.DamageOf`, `StrikeRules.HitDamageOf`,
  `StrikeRules.HitSettler` (since 0.4), `StrikeRules.HitThreshold`, `StrikeRules.HitThresholdOf`,
  `StrikeRules.StrikeMultiplier`, `StrikeRules.StrikeValue`, `StrikeRules.StrikeValueOf`, `StrikeRules.SuperiorityOf`,
  `StrikeRules.TakeDamage` (since 0.4), `StrikeValueQuery`
- `Core.Game.Military.Barracks`: `CoreGameSoldierUpgrade` (since 0.3), `IPromotionOrderRule`, `ISoldierUpgradeRule`,
  `OriginalPromotionOrder`, `PromotionOrderLayer`, `PromotionOrderQuery`, `SoldierTraining.SetSlotGood`,
  `SoldierUpgrade.LevelsTried`, `SoldierUpgradeLayer`, `SoldierUpgradeQuery`
- `Core.Game.Navy`: `AbortExpedition`, `AssignShipToRoute`, `CoreGameShipCapacity` (since 0.4), `DockingPosition`,
  `ExpeditionArrival`, `ExpeditionAttribute`, `ExpeditionContext`, `ExpeditionStates`, `Expeditions`, `FerryAttribute`,
  `FerryContext`, `FoundColony`, `Harbour`, `HarbourExit`, `HarbourLinks.PlaceFlagAndRevealExitsForCellOwner`,
  `IMilitaryMission`, `IRouteCapacityRule`, `ISeaStreet` (since 0.4), `IShipCapacityRule` (since 0.4),
  `IShipExpedition`, `IShipFerry`, `IVillageNavy` (since 0.4), `MapShip` (since 0.3), `MapShips` (since 0.3),
  `MilitaryMission`, `MilitaryMissionAttribute`, `MissionContext`, `MissionStates`, `NavyNames`, `NavySystem`,
  `RouteCapacityLayer`, `RouteCapacityQuery`, `SeaLink`, `SeaRoutes.CanPlayerAssignShip`, `SeaRoutes.CountPlayerShips`,
  `SeaRoutes.HasPlayerShip`, `SeaRoutes.IsStreetValidForPlayer` (since 0.4), `SeaRoutes.LinkMovementRoute`,
  `SeaRoutes.OwnsBothEnds`, `SeaRoutes.PlayerShipOn`, `SeaRoutes.UnlinkMovementRoute`, `SeaRoutes.UpdateSeaStreet`,
  `SeaStreet` (since 0.4), `SeaStreetContext` (since 0.4), `Ship`, `ShipCapacityLayer` (since 0.4),
  `ShipCapacityQuery` (since 0.4), `ShipCargo.AssignWaitingSettlers`, `ShipCargo.DisembarkAt`,
  `ShipCargo.DisembarkOneSettler`, `ShipCargo.EnterShip`, `ShipCargo.HasPendingCargoFor`, `ShipCargo.IsAboard`,
  `ShipCargo.IsEmpty`, `ShipCargo.IsFull`, `ShipCargo.LinkCargoSettler`, `ShipCargo.LoadAtHarbour`,
  `ShipCargo.UnassignPendingSettlers`, `ShipCargo.UnlinkCargoSettler`, `ShipCargo.UnloadOnePackage`,
  `ShipCargo.UnloadStep`, `ShipCompleted`, `ShipExpedition`, `ShipFerry`, `ShipMoveStates`, `ShipMovement`,
  `ShipNavigation.MoveToTile`, `ShipRoute`, `ShipStates`, `ShipType` (since 0.4)
- `Core.Game.Net`: `CoreGameLandStreet` (since 0.4), `CoreGameLandStreetSearch` (since 0.4),
  `CoreGameRouting` (since 0.4), `CoreGameSeaStreet` (since 0.4), `CoreGameSeaStreetSearch` (since 0.4),
  `CoreGameStreetSplit` (since 0.3), `CoreGameStreetUpgrade` (since 0.3), `CoreGameUpgradedStreet` (since 0.4),
  `CoreGameWaterStreet` (since 0.4), `CoreGameWaterStreetSearch` (since 0.4), `Flag`, `IRoutingRule` (since 0.4),
  `IStreetKind` (since 0.4), `IStreetSearchRule` (since 0.4), `IStreetSplitRule`, `IStreetUpgradeRule`,
  `IWaterStreetRule`, `LinkCostQuery` (since 0.4), `LinkUsableQuery` (since 0.4), `NetLinkCosts` (since 0.4),
  `OriginalWaterStreet`, `RoutingLayer` (since 0.4), `Street`, `StreetKind` (since 0.4), `StreetKindNames` (since 0.4),
  `StreetKindPiece` (since 0.4), `StreetKindSet` (since 0.4), `StreetNetSystem`, `StreetPlanner.ctor`,
  `StreetSearch` (since 0.4), `StreetSplitLayer`, `StreetSplitQuery`, `StreetUpgradeLayer`, `StreetUpgradeQuery`,
  `WaterStreetCellQuery`, `WaterStreetLayer`, `WaterStreetLengthQuery`
- `Core.Game.Net.Kernels`: `FlagLink<TFlag, TStreet>` (since 0.4), `ILinkCosts<TFlag, TStreet>` (since 0.4),
  `StreetOrder`, `StreetStep` (since 0.4), `StreetTraffic`
- `Core.Game.ReadModel.Queries`: `AttackAvailability`, `AttackerCounts`, `AttackerCountsAnswer`,
  `FlagOwnerAt` (since 0.3), `FlagRemoveBlockReason`, `HomeBuildingCell` (since 0.3), `NearestBuilding`,
  `NearestBuildingPlace` (since 0.3), `NearestPlaceableCell` (since 0.3), `PlacementRulesRefuse`, `PlannerState`,
  `PlayerGoodBalance` (since 0.3), `PlayerRow` (since 0.3), `PlayerRows` (since 0.3), `PointsPlanner`,
  `SacrificeActionCodes`, `SacrificeActions`, `SacrificeOrderCheck`, `SeaRouteActionCodes`, `SeaRouteActions`,
  `StreetCursor`, `StreetCursorAnswer`, `StreetPlan`, `StreetPlanAnswer`, `StreetPlanStep`, `StreetPlanning`,
  `ToggleSoldierKindBlockReason`, `UpgradeBlockReason`, `UpgradeTargetOf` (since 0.4)
- `Core.Game.Rendering`: `BaseFeeds` (since 0.4), `BaseMatchParts` (since 0.4), `BaseRecordConsumers` (since 0.4),
  `EnvValues` (since 0.4), `ExtraValues` (since 0.3), `GameSettingsSections` (since 0.4), `IBuildingInputs` (since 0.4),
  `IMapChangeListener` (since 0.4), `IMapEnvironment` (since 0.3), `IMapLayer`, `IMatchCamera` (since 0.4),
  `IMatchDriver` (since 0.4), `IMatchOutcome` (since 0.4), `ISettlerInputs` (since 0.4), `IShipInputs` (since 0.4),
  `MapChange` (since 0.4), `MapFacts` (since 0.3), `MapGeometry.CellAt`, `MapGeometry.CellCenter`, `MapGeometry.Extent`,
  `MapGeometry.HeightAt`, `MapGeometry.WaterY`, `MapLayerAttribute` (since 0.4), `MapLayers` (since 0.4),
  `MapRenderer` (since 0.4), `MapServices` (since 0.4), `MatchContext.Ask` (since 0.3),
  `MatchContext.Clock` (since 0.4), `MatchContext.Events` (since 0.4), `MatchContext.Geometry`,
  `MatchContext.Grids` (since 0.3), `MatchContext.Host` (since 0.4), `MatchContext.Intents`, `MatchContext.Local`,
  `MatchContext.MapInfo` (since 0.3), `MatchContext.Players` (since 0.3), `MatchContext.Questions` (since 0.3),
  `MatchContext.Registries` (since 0.4), `MatchContext.Render` (since 0.4), `MatchContext.Renderer`,
  `MatchContext.Services` (since 0.4), `MatchContext.Submit` (since 0.4), `MatchContext.View`,
  `MatchContext.Watch` (since 0.4), `MatchContext.World`, `MatchEvents`, `MatchParts`, `MatchServices` (since 0.4),
  `MatchStreams` (since 0.4), `MatchView.CameraOwner`, `MatchView.CutscenePlaying`, `MatchView.HideHud`,
  `MatchView.HudChanged`, `MatchView.HudHiddenBy`, `MatchView.HudRevealed`, `MatchView.HudShown`,
  `MatchView.PlayCutscene`, `MatchView.StopCutscene`, `MatchView.TakeCamera`, `PlayerPalette` (since 0.3),
  `PlayerRoster` (since 0.3), `RendererMod.RegisterEntries` (since 0.4), `RendererMod.RegisterGlobals` (since 0.4),
  `RendererMod.RegisterLayers` (since 0.4), `ScriptUiHandler` (since 0.4), `ScriptUiHandlers` (since 0.4),
  `ScriptUiPresenter` (since 0.4), `WeatherMix` (since 0.3)
- `Core.Game.Rendering.Audio`: `ClipSoundEvent` (since 0.4), `CoreGameAudible` (since 0.4),
  `CoreGameBattleMusic` (since 0.4), `CoreGameDucking` (since 0.4), `CoreGameEmitterTarget` (since 0.4),
  `CoreGameTrackPick` (since 0.4), `WorldSounds` (since 0.4)
- `Core.Game.Rendering.Avatars`: `AvatarModels`, `AvatarNames`, `AvatarView`
- `Core.Game.Rendering.Borders`: `BorderLooks` (since 0.4), `BorderPostLook` (since 0.4)
- `Core.Game.Rendering.BuildMode`: `IBuildOverlay`, `LockedBuildings` (since 0.3),
  `LockedBuildingsQuestion` (since 0.3), `PlotLift` (since 0.4), `PlotLook` (since 0.4), `PlotLookSet` (since 0.4),
  `PlotLooks` (since 0.4)
- `Core.Game.Rendering.Buildings`: `BuildingClip` (since 0.4), `BuildingExit` (since 0.4), `BuildingFlags`,
  `BuildingLayer.AddSource` (since 0.4), `BuildingSpawn` (since 0.4), `BuildingState` (since 0.4),
  `BuildingUpgrade` (since 0.4), `IBuildingPlaces`, `IBuildingSink` (since 0.4), `IBuildingSource` (since 0.4),
  `IMilitaryFlagProvider`, `MilitaryFlagState`, `RemainsSpawn` (since 0.4)
- `Core.Game.Rendering.Camera`: `CameraInput` (since 0.4), `CameraModeKind` (since 0.4), `CameraModes` (since 0.4),
  `CameraRules` (since 0.4), `CoreGameCameraMode` (since 0.4), `CursorRequest` (since 0.4), `ICameraTerrain` (since 0.4)
- `Core.Game.Rendering.Characters`: `CharacterClass` (since 0.4), `CharacterFamilies` (since 0.4),
  `CharacterFamily` (since 0.4), `CharacterPick` (since 0.4), `CharacterPose` (since 0.4), `CharacterRecord`,
  `CharacterSpec` (since 0.4), `CoreGameAnimalClass` (since 0.4), `CoreGameOxClass` (since 0.4),
  `CoreGameSettlerClass` (since 0.4), `CoreGameShipClass` (since 0.4), `ICharacterPlaces`
- `Core.Game.Rendering.Cinematics`: `Cinematic`, `CinematicPage`, `CinematicScreen`, `CinematicSpeakerSlot`,
  `CutsceneFiles`, `CutscenePath`
- `Core.Game.Rendering.Clips`: `ClipEvent` (since 0.4), `ClipEventContext` (since 0.4), `ClipEventKind` (since 0.4),
  `ClipEventKinds` (since 0.4), `ClipEventRunner` (since 0.4), `ClipParticleEvent` (since 0.4), `ClipPlace` (since 0.4),
  `CoreGameParticleEvent` (since 0.4), `CoreGameSoundEvent` (since 0.4), `IClipPlaces` (since 0.4)
- `Core.Game.Rendering.FogOfWar`: `IExplorationSource` (since 0.4), `IFogOfWar`, `ViewerExploration` (since 0.4)
- `Core.Game.Rendering.FreeGame`: `SlotColumn` (since 0.4), `SlotColumnPlace` (since 0.4), `SlotColumnRow` (since 0.4),
  `SlotControlKind` (since 0.4), `SlotControlKinds` (since 0.4)
- `Core.Game.Rendering.Hud`: `BookDialog`, `ComponentPanelBody` (since 0.4), `GameMenu` (since 0.4),
  `GameMenuEntry` (since 0.4), `GameMenuItem` (since 0.4), `GameMenuState` (since 0.4), `HudFrame.Need` (since 0.4),
  `HudFrame.Services` (since 0.4), `HudServices` (since 0.4), `HudWidgetAttribute` (since 0.4),
  `HudWidgetContext.Built`, `HudWidgetContext.Disable`, `HudWidgetContext.Element`, `HudWidgetContext.Frame`,
  `HudWidgetContext.Intents`, `HudWidgetContext.KeyAction`, `HudWidgetContext.Match`, `HudWidgetContext.Name`,
  `HudWidgetContext.Offer` (since 0.4), `HudWidgetContext.Press`, `HudWidgetContext.Top`, `HudWidgetContext.Ui`,
  `HudWidgetContext.Under`, `HudWidgets` (since 0.4), `IChatHud` (since 0.4), `IComponentPanelHud` (since 0.4),
  `IGameMenuHud` (since 0.4), `IGoodsBarHud` (since 0.4), `IHudWidget`, `IMessageFilterHud` (since 0.4),
  `IMessagesHud` (since 0.4), `IMinimapHud` (since 0.4), `IQuestLinesHud` (since 0.4), `IQuestLogHud` (since 0.4),
  `ISacrificeBarHud` (since 0.4), `ISacrificeEffectHud` (since 0.4), `ISacrificeTargetsHud` (since 0.4),
  `ISelectionPictureHud` (since 0.4), `IStatisticsHud` (since 0.4), `ITutorialHud` (since 0.4),
  `StatisticsQuestion` (since 0.3), `StatisticsSeriesFilter` (since 0.4), `StatisticsShown` (since 0.3),
  `StatsBuildingRow` (since 0.3), `TutorialPages`, `TutorialPanel`, `TypedCommandContext` (since 0.4),
  `TypedCommands` (since 0.4)
- `Core.Game.Rendering.Hud.Sacrifices`: `SacrificeBarFrame` (since 0.3), `SacrificeBarLayout` (since 0.3),
  `SacrificeBarQuestion` (since 0.3), `SacrificeGauge` (since 0.3), `SacrificeSlot` (since 0.3),
  `SacrificeSlotState` (since 0.3)
- `Core.Game.Rendering.InfoMaps`: `BuildingOverlayContent` (since 0.3), `BuildingOverlayInput` (since 0.3),
  `FightOverlayContent` (since 0.3), `OverlayContent` (since 0.3), `OverlayQuestion` (since 0.3),
  `OverlaySeed` (since 0.3), `OverlaySeedQuery` (since 0.3), `OverlayWanted` (since 0.3),
  `SoldierOverlayContent` (since 0.3)
- `Core.Game.Rendering.Messages`: `MessageKind` (since 0.4), `MessageKinds` (since 0.4)
- `Core.Game.Rendering.Minimap`: `IMinimapContributor` (since 0.4), `MapSymbolDef` (since 0.4),
  `MinimapBuilding` (since 0.3), `MinimapContext` (since 0.4), `MinimapContributors` (since 0.4),
  `MinimapObjectsQuery` (since 0.3), `MinimapSource` (since 0.4), `MinimapSymbols` (since 0.4),
  `MinimapSymbolsQuestion` (since 0.3), `MinimapSymbolsShown` (since 0.3), `MinimapWorldSymbol` (since 0.3)
- `Core.Game.Rendering.Objects`: `IObjectPlaces`, `MapObjectRecord`, `ObjectLayer.Hide` (since 0.3),
  `ObjectLayer.NearFade`, `ObjectLayer.Records`, `ObjectVisual.Bounds`
- `Core.Game.Rendering.Options`: `OptionsControlKind` (since 0.4), `OptionsControlKinds` (since 0.4),
  `OptionsItem` (since 0.4), `OptionsValue` (since 0.4)
- `Core.Game.Rendering.Panels`: `ArrangementEntry` (since 0.3), `ArrangementGroup` (since 0.3),
  `PlayerSettingsQuestion` (since 0.3), `PlayerSettingsShown` (since 0.3)
- `Core.Game.Rendering.Particles`: `IEffectHandle`, `IMovieHandle`, `IParticles`
- `Core.Game.Rendering.Selection`: `ActionFact` (since 0.3), `BoxAction` (since 0.4), `BoxContent` (since 0.3),
  `BoxContentQuery` (since 0.3), `BoxContentReader` (since 0.3), `BoxExtension` (since 0.4), `BoxMember`,
  `BuildingDefaultBoxContent` (since 0.3), `CatapultBoxContent` (since 0.3), `CatapultShown` (since 0.3),
  `ComponentPanelModel` (since 0.4), `ComponentPresenceQuery` (since 0.4), `ComponentRowKind` (since 0.4),
  `ComponentRowPlace` (since 0.4), `ComponentRows` (since 0.4), `ComponentSectionsQuery` (since 0.4),
  `ConstructionBoxContent` (since 0.3), `CoreGameSelectionActions` (since 0.4), `CoreGameSelectionBox` (since 0.4),
  `DepotBoxContent` (since 0.3), `DepotBoxPart.ClickGood`, `DepotBoxPart.Flags`, `DepotBoxPart.List`,
  `FightBoxContent` (since 0.3), `FightShown` (since 0.3), `FlagBoxContent` (since 0.3), `GameActions`, `GameSelection`,
  `GoodButtonCellQuery` (since 0.3), `HoverAnswer` (since 0.3), `HoverQuestion` (since 0.3), `HoverTip` (since 0.3),
  `HoverTipQuery` (since 0.4), `HoverTipSource` (since 0.4), `HoverTips` (since 0.4), `IInfoBox`,
  `ISelectionActionsRule` (since 0.4), `ISelectionBoxRule` (since 0.4), `InfoBox`, `InfoBoxExtension`,
  `InfoBoxMilitary.OrderEntry`, `InfoBoxMilitary.SoldierEntry`, `InfoBoxPart`, `InfoBoxPart<TContent>` (since 0.3),
  `InfoBoxShips.StateKey` (since 0.4), `InfoBoxView.AddMember`, `InfoBoxView.BuildMembers`, `InfoBoxView.Keep`,
  `InfoBoxView.Look`, `InfoBoxView.Member`, `InfoBoxView.Picture`, `InfoBoxView.SetEntries`, `InfoBoxView.SetHeadline`,
  `InfoBoxView.SetWorker`, `InfoBoxes` (since 0.4), `MenuSelection.Actions`, `MenuSelection.Answer`,
  `MenuSelection.Ask` (since 0.3), `MenuSelection.Box`, `MenuSelection.Cell`, `MenuSelection.FailureText` (since 0.4),
  `MenuSelection.GameTarget`, `MenuSelection.IsReader` (since 0.3), `MenuSelection.Kind`,
  `MenuSelection.LastStreetClick`, `MenuSelection.Local`, `MenuSelection.Mode`, `MenuSelection.SceneTarget` (since 0.4),
  `MenuSelection.Send`, `MenuSelection.StreetClickPending`, `MenuSelection.Target`, `MenuSelection.World`,
  `MilitaryBoxContent`, `MilitaryBoxPart.Content`, `MilitaryShown` (since 0.3), `ProductSlot` (since 0.3),
  `ProductionBoxContent` (since 0.3), `SacrificeBoxContent` (since 0.3), `SacrificeButtonLook` (since 0.3),
  `SacrificeShown` (since 0.3), `SelectionAction`, `SelectionActions` (since 0.4), `SelectionActionsLayer` (since 0.4),
  `SelectionActionsQuery` (since 0.4), `SelectionBoxLayer` (since 0.4), `SelectionBoxQuery` (since 0.4),
  `SelectionChoice` (since 0.3), `SelectionDecisions` (since 0.4), `SelectionFacts` (since 0.3), `SelectionKind`,
  `SelectionMarks` (since 0.3), `SelectionMarksQuery` (since 0.3), `SelectionPick` (since 0.3),
  `SelectionState` (since 0.3), `SelectionTarget`, `ShipBoxContent`, `ShipBoxPart.Content`, `ShipBoxPart.ShownShip`,
  `ShipShown` (since 0.3), `SoldierTipFacts` (since 0.3), `SoldierTipQuery` (since 0.3), `WorldHits` (since 0.3)
- `Core.Game.Rendering.Streets`: `DoorPathSpawn` (since 0.4), `IStreetBuoys`, `IStreetSink` (since 0.4),
  `IStreetSource` (since 0.4), `StreetLayer.AddSource` (since 0.4), `StreetLook` (since 0.4),
  `StreetLookTable` (since 0.4), `StreetLooks` (since 0.4), `StreetSpawn` (since 0.4)
- `Core.Game.Rendering.Terrain`: `IGroundOcclusion`, `Occluder` (since 0.4), `OccluderKey`,
  `TerrainPatternMaterial` (since 0.3)
- `Core.Game.Sacrifices`: `ArcherAttackSpeedEffect`, `ArcherHitChanceEffect`, `BuildingArmorEffect`,
  `CarrierSpeedEffect`, `CoreGameArcherAttackSpeedModifier` (since 0.4), `CoreGameArcherHitChanceModifier` (since 0.4),
  `CoreGameBuildingArmorModifier` (since 0.4), `CoreGameCarrierSpeedModifier` (since 0.4),
  `CoreGameCornDoubleProductionModifier` (since 0.4), `CoreGameExpandTerritoryModifier` (since 0.4),
  `CoreGameMinerNeedNoFoodModifier` (since 0.4), `CoreGameNoEffectModifier` (since 0.4),
  `CoreGamePeaceTimeModifier` (since 0.4), `CoreGameProductionSpeedModifier` (since 0.4),
  `CoreGameSacrificeAbort` (since 0.4), `CoreGameSacrificeOrder` (since 0.4), `CoreGameSacrificeResearch` (since 0.4),
  `CoreGameSacrificeStart` (since 0.4), `CoreGameSacrificeTargets` (since 0.4), `CoreGameShipSpeedModifier` (since 0.4),
  `CoreGameSoldierArmorModifier` (since 0.4), `CoreGameSoldierDamageModifier` (since 0.4),
  `CoreGameSoldierSpeedModifier` (since 0.4), `CoreGameWorkerPauseModifier` (since 0.4), `CornDoubleProductionEffect`,
  `DestroyShipsEffect`, `ExpandTerritoryEffect`, `ExploreEnemyEffect`, `ExploreHarborsEffect`, `ExploreMapEffect`,
  `FlagValueModifier` (since 0.4), `GoodExchangeEffect`, `ISacrificeAbortRule` (since 0.4), `ISacrificeEffect`,
  `ISacrificeModifier` (since 0.4), `ISacrificeNavy` (since 0.4), `ISacrificeOrderRule` (since 0.4),
  `ISacrificeResearchRule` (since 0.4), `ISacrificeScript` (since 0.4), `ISacrificeStartRule` (since 0.4),
  `ISacrificeTargetRule` (since 0.4), `InversePercentModifier` (since 0.4), `LoweredPercentModifier` (since 0.4),
  `MinerNeedNoFoodEffect`, `ModifierEffect`, `NamedSacrificeEffect`, `NoEffectModifier`, `PeaceTimeEffect`,
  `ProductionSpeedEffect`, `RaisedPercentModifier` (since 0.4), `RaisedValueModifier` (since 0.4), `RunScriptEffect`,
  `RunningSacrifice`, `SacrificeAbortLayer` (since 0.4), `SacrificeAbortQuery` (since 0.4), `SacrificeEffectAttribute`,
  `SacrificeEffectContext`, `SacrificeEffectNames`, `SacrificeExtensions`, `SacrificeModifier` (since 0.4),
  `SacrificeModifierContext`, `SacrificeModifierKind` (since 0.4), `SacrificeModifierNames` (since 0.4),
  `SacrificeModifierSet` (since 0.4), `SacrificeModifierValue` (since 0.4), `SacrificeModifiers`,
  `SacrificeOrderLayer` (since 0.4), `SacrificeOrderQuery` (since 0.4), `SacrificeResearchLayer` (since 0.4),
  `SacrificeResearchQuery` (since 0.4), `SacrificeStartLayer` (since 0.4), `SacrificeStartQuery` (since 0.4),
  `SacrificeSystem`, `SacrificeTargetLayer` (since 0.4), `SacrificeTargetQuery` (since 0.4), `ShipSpeedEffect`,
  `SoldierArmorEffect`, `SoldierDamageEffect`, `SoldierHealEffect`, `SoldierSpeedEffect`, `SpawnSoldierEffect`,
  `SwitchModifier` (since 0.4), `WorkerPauseEffect`
- `Core.Game.Settlers`: `BuilderFinishedDeprecation` (since 0.4), `BuilderFinishedLayer`, `BuilderFinishedQuery`,
  `Carrier` (since 0.4), `ConstructionBuilderContext` (since 0.4), `ConstructionNames` (since 0.4),
  `Constructor` (since 0.4), `CoreGameConstructionBuilder` (since 0.4), `CoreGameSettlerHome` (since 0.4),
  `HomeBuilding`, `HomeList`, `HomeSearch`, `HomeSearchSite` (since 0.4), `HomelessSettler`, `IBuilderFinishedRule`,
  `ICarrierJobs` (since 0.4), `IConstructionBuilder` (since 0.4), `IConstructorJobs` (since 0.4), `IHomelessSettler`,
  `ISettlerBuildings` (since 0.4), `ISettlerClass`, `ISettlerHomeRule` (since 0.4), `ISettlerHomes`,
  `ISettlerShips` (since 0.4), `ISettlerStreets` (since 0.4), `ISettlerTransport` (since 0.4),
  `ISettlerWorkplaces` (since 0.4), `ISoldierJobs` (since 0.4), `ISpecialistJobs` (since 0.4), `IStepSpeedRule`,
  `IWorkerJobs` (since 0.4), `LeaveMap.StrayRetries`, `NamedSettler`, `NoHomeAttribute`, `NoHomeContext`, `Npc`,
  `Settler`, `SettlerClassAttribute`, `SettlerClassNames`, `SettlerExtensions`, `SettlerHomeLayer` (since 0.4),
  `SettlerHomeQuery` (since 0.4), `SettlerInit`, `SettlerNames`, `SettlerStates`, `SettlerSystem`, `Soldier`,
  `Specialist` (since 0.4), `StepSpeed`, `StepSpeedLayer`, `StepSpeedQuery`, `VillageGathererJobs.GatherersOf`,
  `VillageGathererJobs.LinkedDeposit`, `VillageGathererJobs.RegisterProductionEvent`, `VillageGathererJobs.Stamp`,
  `VillageGathererJobs.UnlinkDeposit`, `VillageScholarJobs.TryStartDigging`, `VillageScholarJobs.UpdateDigging`,
  `VillageWorkerJobs.MoviesOf`, `VillageWorkerJobs.TryStartCatapultAttack`, `Worker` (since 0.4)
- `Core.Game.Settlers.Kernels`: `ActionKinds`, `ActionTimer`, `IArgMovie<T>`, `MoveToFinePosition`, `MoveToPosition`,
  `Movie`, `MoviePackage`, `MovieSteps`, `ReturnToLogicGrid`, `SettlerCore`, `SettlerMovement.IsBusy` (since 0.4)
- `Core.Game.Statistics`: `CoreGameBuildingsSeries` (since 0.4), `CoreGameCoinsSeries` (since 0.4),
  `CoreGameKillsSeries` (since 0.4), `CoreGamePopulationSeries` (since 0.4), `CoreGameProductivitySeries` (since 0.4),
  `CoreGameStoredGoodsSeries` (since 0.4), `CoreGameStrengthSeries` (since 0.4), `CoreGameTerritorySeries` (since 0.4),
  `IStatisticSeries` (since 0.4), `PlayerStatistics` (since 0.4), `StatisticSeries` (since 0.4),
  `StatisticSeriesKind` (since 0.4), `StatisticSeriesNames` (since 0.4), `StatisticsSystem` (since 0.4)
- `Core.Game.Transport`: `CarrierBehaviourAttribute`, `CarrierContext`, `ExchangeChoiceContext`, `FlagAdmission`,
  `FlagAdmissionAttribute`, `FlagAdmissionContext`, `FlagOverflowLayer`, `FlagOverflowQuery`,
  `GoodsOrderContext` (since 0.4), `GoodsOrderService` (since 0.4), `ICarrierBehaviour`, `IFlagAdmission`,
  `IFlagOverflowRule`, `IGoodsOrders` (since 0.4), `INextHop`, `IPackageChooser`, `IReturnDepot`,
  `ITransportVillage` (since 0.4), `NeedGood` (since 0.4), `NetNextHop`, `NextHopAttribute`, `NextHopContext`,
  `NextHopPurpose`, `Package`, `PackageChooser`, `PackageChooserAttribute`, `RefusedAtFlagContext`,
  `ReturnDepotAttribute`, `ReturnDepotChooser`, `ReturnDepotContext`, `StreetCarrier`, `StreetChoiceContext`,
  `TransportNames`, `TransportSystem`
- `Core.Game.Transport.Kernels`: `FlagStacks<TPackage>.HasOverflowRoom`,
  `FlagStacks<TPackage>.IsFullForGood` (since 0.4), `FlagStacks<TPackage>.Overflow`,
  `FlagStacks<TPackage>.OverflowCapacity`, `NeedBucket<TNeed>` (since 0.4)
- `Core.Game.Victory`: `CoinVictory`, `ConquerVictory`, `DestroyAllEnemiesVictory`, `EndlessVictory`,
  `IVictoryCondition`, `IVictoryConditionRule`, `LocalOutcomeWrites`, `ScenarioVictory`, `SideSumVictory`,
  `VictoryCondition`, `VictoryConditionAttribute`, `VictoryConditionLayer`, `VictoryConditionNames`,
  `VictoryConditionQuery`, `VictoryConditionTitleAttribute` (since 0.4), `VictoryConditions` (since 0.4),
  `VictoryContext`, `VictoryEntry` (since 0.4), `VictorySystem` (since 0.4), `WinConditions`
- `Core.Game.Village`: `Building`, `BuildingExtensions`, `BuildingOccupied` (since 0.4),
  `BuildingTerritoryChanged` (since 0.4), `ComponentAction`, `ConstructionStroke` (since 0.4),
  `CoreGameLevelPlot` (since 0.3), `CoreGameMustEat` (since 0.4), `CoreGamePlaceBuilding` (since 0.3),
  `CoreGameUpgradeTarget` (since 0.4), `GoodsSpilled` (since 0.4), `IAnimalRemover` (since 0.4), `ILevelPlotRule`,
  `IMustEatRule` (since 0.4), `IPlaceBuildingRule`, `IProductionCycle`, `ISettlerOrders`,
  `IUpgradeTargetRule` (since 0.4), `IVillageBatchEditing` (since 0.4), `IVillageSacrifices` (since 0.4),
  `LevelPlotLayer`, `LevelPlotQuery`, `MapBuilding` (since 0.3), `MapBuildings` (since 0.3), `MustEatLayer` (since 0.4),
  `MustEatQuery` (since 0.4), `OrderContext`, `OrderSupplierFound` (since 0.4), `OrderUnserved` (since 0.4),
  `PlaceBuildingLayer`, `PlaceBuildingQuery`, `PlaceOptions` (since 0.4), `ProductionContext`, `ProductionCycle`,
  `ProductionCycleAttribute`, `ProductsDelivered`, `SettlerOrderCreated`, `SettlerOrderRemoved`, `SettlerOrderServed`,
  `SettlerOrderService`, `SettlerOrdersAttribute`, `TrainingCycle` (since 0.4), `UpgradeTargetLayer` (since 0.4),
  `UpgradeTargetQuery` (since 0.4), `VillageCommandChecks`, `VillageNames`, `VillageSystem`, `WareRequests`
- `Core.Game.Village.Kernels`: `BuffInputs` (since 0.4), `BuildingBuffKind` (since 0.4),
  `BuildingBuffNames` (since 0.4), `BuildingBuffSet` (since 0.4), `CoreGameArmorBuff` (since 0.4),
  `CoreGameMinersFedBuff` (since 0.4), `CoreGameProductBuff` (since 0.4), `CoreGameProductionTimeBuff` (since 0.4),
  `CoreGameTerritoryBuff` (since 0.4), `CoreGameWorkerPauseBuff` (since 0.4), `IBuildingBuff` (since 0.4),
  `IWareRequests`, `MineOwner` (since 0.4), `ProductionRules.GroupMembers`, `ProductionRules.HpScaledStockLimit`,
  `ProductionRules.RecipeOf`, `ProductionRules.RequestMissingInput`, `ProductivityTable` (since 0.4),
  `RemovalSpill.Spill` (since 0.4)
- `Core.Game.Village.Orders`: `CoreGameCommonOrders` (since 0.4), `CoreGameExpeditionOrders` (since 0.4),
  `CoreGameKindExchangeOrders` (since 0.4), `CoreGamePromotionFarOrders` (since 0.4),
  `CoreGamePromotionNearOrders` (since 0.4), `CoreGameReplacementOrders` (since 0.4),
  `CoreGameRestockOrders` (since 0.4), `IOrderCategory` (since 0.4), `OrderCategory` (since 0.4),
  `OrderCategoryKind` (since 0.4), `OrderCategoryNames` (since 0.4), `SettlerOrder`
- `Core.Game.Work`: `AnimalBreedingWork` (since 0.4), `CatapultWork` (since 0.4), `CoreGameActStep` (since 0.4),
  `CoreGameCarryStep` (since 0.4), `CoreGameConsumeStep` (since 0.4), `CoreGameDeliverStep` (since 0.4),
  `CoreGameFindStep` (since 0.4), `CoreGameProduceStep` (since 0.4), `CoreGameRestStep` (since 0.4),
  `CoreGameRestTime` (since 0.4), `CoreGameShoreQuery` (since 0.4), `CoreGameTakeStep` (since 0.4),
  `CoreGameWalkToStep` (since 0.4), `CoreGameWorkArea` (since 0.4), `FarmingWork` (since 0.4),
  `FishingWork` (since 0.4), `ForestingWork` (since 0.4), `GatheringWork` (since 0.4), `HuntingWork` (since 0.4),
  `IJobStepKind`, `IRestTimeRule` (since 0.4), `ITargetQuery`, `ITargetQueryKind` (since 0.4),
  `IWorkAreaRule` (since 0.4), `IWorkBehaviour`, `IdlingWork` (since 0.4), `Job`, `JobState`, `JobStep`, `JobStepKind`,
  `JobStepKindAttribute`, `JobStepKindSet` (since 0.4), `JobStepKinds`, `JobTarget`, `LibraryStep` (since 0.4),
  `LibrarySteps` (since 0.4), `MiningWork` (since 0.4), `ProducingWork` (since 0.4), `ProductionWork` (since 0.4),
  `RestTimeLayer` (since 0.4), `RestTimeQuery` (since 0.4), `SacrificeWork` (since 0.4), `ScholarWork` (since 0.4),
  `SettlerBreedingWork` (since 0.4), `StepBehaviour`, `StepOutcome`, `TargetQueries`, `TargetQueryNames` (since 0.4),
  `WorkArea` (since 0.4), `WorkAreaLayer` (since 0.4), `WorkAreaQuery` (since 0.4), `WorkAreas` (since 0.4),
  `WorkBehaviour`, `WorkBehaviourAttribute`, `WorkBehaviourLayer` (since 0.4), `WorkBehaviourNames`, `WorkContext`,
  `WorkSearch` (since 0.4)
- `Core.MainMenu`: `CampaignMapChosen`, `IMenuPanelController` (since 0.4), `MainMenuButton` (since 0.4),
  `MainMenuConditions`, `MainMenuMod.RegisterEntries` (since 0.4), `MenuItem`, `MenuPanel`,
  `MenuPanelContext` (since 0.4), `MenuPanelControllers` (since 0.4)
- `Core.MapEditor`: `BlockOverlay` (since 0.3), `CellSelection` (since 0.3), `EditHistory` (since 0.3),
  `EditorContext` (since 0.3), `EditorDialogAttribute` (since 0.4), `EditorDialogType` (since 0.3),
  `EditorEntries` (since 0.4), `EditorHook` (since 0.4), `EditorIcons` (since 0.3), `EditorKeyboard` (since 0.3),
  `EditorLook` (since 0.3), `EditorMaps` (since 0.3), `EditorMode` (since 0.3), `EditorModeAttribute` (since 0.4),
  `EditorModeType` (since 0.3), `EditorOverlay` (since 0.3), `EditorOverlays` (since 0.3), `EditorPick` (since 0.3),
  `EditorPoint` (since 0.3), `EditorRegion` (since 0.3), `EditorScreen` (since 0.3), `EditorSession` (since 0.3),
  `EditorSettings` (since 0.3), `EditorStatus` (since 0.3), `EditorTab` (since 0.3), `EditorVariations` (since 0.3),
  `EditorWorldDrops` (since 0.4), `EnvironmentDialog` (since 0.3), `EnvironmentFormat` (since 0.3),
  `EnvironmentPresets` (since 0.3), `EnvironmentState` (since 0.3), `EnvironmentTab` (since 0.4),
  `EnvironmentTabParts` (since 0.4), `EnvironmentTabs` (since 0.4), `EnvironmentView` (since 0.3),
  `FormatDialog` (since 0.3), `FormatSave` (since 0.4), `GroundMarks` (since 0.3), `HeightScope` (since 0.3),
  `HeightStatistics` (since 0.3), `HistoryEntry` (since 0.3), `IEditorEntry` (since 0.3), `IEditorMode` (since 0.3),
  `IEditorOverlay` (since 0.3), `IEditorReach` (since 0.3), `IHistoryStep` (since 0.3), `IHoldsWorlds` (since 0.4),
  `MapCheck` (since 0.3), `MapCheckInput` (since 0.3), `MapChecks` (since 0.3), `MapContentKind` (since 0.4),
  `MapContentKinds` (since 0.4), `MapDataLayer` (since 0.4), `MapDataLayers` (since 0.3),
  `MapEditorMod.RegisterEntries` (since 0.4), `MapEditorMod.RegisterMapContent` (since 0.4),
  `MapEditorParts` (since 0.3), `MapFileObject` (since 0.4), `MapFix` (since 0.3), `MapFormat` (since 0.4),
  `MapFormats` (since 0.3), `MapModUse` (since 0.3), `MapMods` (since 0.3), `MapPackages` (since 0.3),
  `MapPlacer` (since 0.4), `MapProblem` (since 0.3), `MapSectionPart` (since 0.3), `MapSectionParts` (since 0.3),
  `MapStatistics` (since 0.3), `MenuCheck` (since 0.4), `MinimapMarks` (since 0.3), `ModChecks` (since 0.3),
  `ModRow` (since 0.3), `ModUses` (since 0.3), `ModsDialog` (since 0.3), `ModsPlan` (since 0.3), `NewMaps` (since 0.3),
  `OptionRows` (since 0.3), `OriginalChecks` (since 0.3), `OriginalFiles` (since 0.3), `OriginalRules` (since 0.3),
  `OverlayLabels` (since 0.3), `OverlayLook` (since 0.3), `OverlayMesh` (since 0.3), `PlaceRule` (since 0.4),
  `PlacedChecks` (since 0.3), `Preview` (since 0.3), `ProblemLevel` (since 0.3), `RemakeOnly` (since 0.3),
  `RemakeOnlyUse` (since 0.3), `SacrificePresets` (since 0.3), `ScriptChecks` (since 0.3), `ScriptFiles` (since 0.3),
  `ScriptsDialog` (since 0.3), `SectionChecks` (since 0.3), `SectionUse` (since 0.3), `SidecarPart` (since 0.3),
  `SnapshotOverlay` (since 0.3), `StatisticsCount` (since 0.4), `StatisticsGroup` (since 0.4),
  `StatisticsRow` (since 0.3), `StatisticsSource` (since 0.4), `StatusField` (since 0.3), `ToolMemory` (since 0.3),
  `ToolOptions` (since 0.3), `TribeSetup` (since 0.3), `TribesDialog` (since 0.3), `WaterDialog` (since 0.3),
  `WholeDisc` (since 0.3), `ZoneSpace` (since 0.3)
- `Core.MapEditor.Brushes`: `BrushEditor` (since 0.3)
- `Core.MapEditor.Content`: `ContentChecks` (since 0.3), `ContentDialog` (since 0.3), `ContentFiles` (since 0.3),
  `GroundLooks` (since 0.3), `GroundLooksDialog` (since 0.3), `LookWrapper` (since 0.3), `OwnContent` (since 0.3),
  `OwnContentEdits` (since 0.3), `OwnEntries` (since 0.3), `OwnLook` (since 0.3), `OwnLookEdits` (since 0.3),
  `OwnSound` (since 0.3), `OwnTexture` (since 0.3), `ReliefSource` (since 0.3), `RemoveContentDialog` (since 0.3),
  `SoundDialog` (since 0.3), `SoundRequest` (since 0.3), `TestShader` (since 0.3), `TextureDialog` (since 0.3),
  `TextureImages` (since 0.3), `TextureMaking` (since 0.3), `TextureRequest` (since 0.3)
- `Core.MapEditor.Dialogs`: `DialogRows` (since 0.3), `EditDialog` (since 0.3), `EditPreview` (since 0.3),
  `EditScope` (since 0.3), `EditorPreset` (since 0.3), `EditorPresets` (since 0.3), `PresetSource` (since 0.3),
  `PreviewMarks` (since 0.3)
- `Core.MapEditor.Generate`: `ArrayHeightField` (since 0.3), `GeneratorImages` (since 0.3),
  `GeneratorParameter` (since 0.3), `GeneratorParameterKind` (since 0.4), `GeneratorParameterKinds` (since 0.4),
  `GeneratorRow` (since 0.4), `GeneratorRun` (since 0.3), `GeneratorValues` (since 0.3), `Heightmap` (since 0.3),
  `IHeightField` (since 0.3), `InfomapGenerator` (since 0.3), `MapGenerator` (since 0.3),
  `MapGeneratorType` (since 0.3), `MapGenerators` (since 0.3), `NoiseGenerator` (since 0.3),
  `NoiseParameters` (since 0.3), `OriginalNoise` (since 0.3), `PngDecoder` (since 0.3), `RasterImage` (since 0.3),
  `TerrainBuffer` (since 0.3), `TerrainGenerator` (since 0.3), `TerrainMode` (since 0.3), `TerrainSettings` (since 0.3),
  `VertexFrame` (since 0.3)
- `Core.MapEditor.Import`: `DngImport` (since 0.3), `DngImportCount` (since 0.3), `DngImportKinds` (since 0.3),
  `DngImportLeftOut` (since 0.3), `DngImportReasons` (since 0.3), `DngImportReport` (since 0.3),
  `DngImportResult` (since 0.3), `DngImportRules` (since 0.3), `DngImportSwap` (since 0.3),
  `MapImportRequest` (since 0.4), `MapImported` (since 0.4), `MapImporter` (since 0.4), `MapImporters` (since 0.4),
  `MapInfoUpgrades` (since 0.3)
- `Core.MapEditor.Logic`: `AnimalLogicKind` (since 0.3), `DepositLogicKind` (since 0.3), `DoodadLogicKind` (since 0.3),
  `GridFlag` (since 0.3), `ILogicCondition` (since 0.3), `ILogicMap` (since 0.3), `ILogicOperation` (since 0.3),
  `LogicBase` (since 0.3), `LogicCatalog` (since 0.3), `LogicCompile` (since 0.3), `LogicConditionType` (since 0.3),
  `LogicDialog` (since 0.3), `LogicEditor` (since 0.3), `LogicEngine` (since 0.3), `LogicGrid` (since 0.3),
  `LogicNoise` (since 0.3), `LogicObject` (since 0.3), `LogicObjectKind` (since 0.3), `LogicOperationType` (since 0.3),
  `LogicOption` (since 0.3), `LogicParam` (since 0.3), `LogicParamKind` (since 0.4), `LogicParamKinds` (since 0.4),
  `LogicParts` (since 0.3), `LogicPlace` (since 0.3), `LogicPresetDialog` (since 0.3), `LogicResult` (since 0.3),
  `LogicRow` (since 0.4), `LogicRule` (since 0.3), `LogicRuleList` (since 0.3), `LogicRun` (since 0.3),
  `LogicStep` (since 0.3), `ObjectFilter` (since 0.3), `SpawnLogicKind` (since 0.3), `StepEditor` (since 0.3),
  `SwapDialog` (since 0.3), `SwapKind` (since 0.4), `SwapLine` (since 0.3), `SwapResult` (since 0.3),
  `Swaps` (since 0.3)
- `Core.MapEditor.Mirror`: `FitKind` (since 0.3), `LatticeMap` (since 0.3), `MirrorApply` (since 0.3),
  `MirrorCopy` (since 0.3), `MirrorFit` (since 0.3), `MirrorFits` (since 0.3), `MirrorPlan` (since 0.3),
  `MirrorPreset` (since 0.3), `MirrorReport` (since 0.3), `MirrorRow` (since 0.4), `MirrorRowApply` (since 0.4),
  `MirrorRowKinds` (since 0.4), `MirrorRows` (since 0.3), `MirrorSeam` (since 0.3), `MirrorShortcut` (since 0.4),
  `MirrorShortcuts` (since 0.4), `MirrorSymmetry` (since 0.3), `MirrorZones` (since 0.3), `PartTurn` (since 0.3)
- `Core.MapEditor.Objects`: `AmbientSection` (since 0.3), `AnimalSection` (since 0.3), `Biome` (since 0.3),
  `Brush` (since 0.3), `BrushEntry` (since 0.3), `BrushForm` (since 0.4), `BrushForms` (since 0.4),
  `BrushGroups` (since 0.3), `BrushListing` (since 0.3), `BrushPaint` (since 0.4), `BrushSource` (since 0.3),
  `BrushStore` (since 0.3), `BrushesTab` (since 0.3), `BuildingSection` (since 0.3), `CellOutline` (since 0.3),
  `ChestSection` (since 0.3), `CopyCapture` (since 0.4), `CopyClear` (since 0.4), `CopyKeys` (since 0.4),
  `CopyObject` (since 0.4), `CopyPaste` (since 0.4), `DepositSection` (since 0.3), `DoodadSection` (since 0.3),
  `NamedPointSection` (since 0.3), `ObjectArea` (since 0.3), `ObjectChoice` (since 0.3), `ObjectData` (since 0.3),
  `ObjectEntry` (since 0.3), `ObjectParts` (since 0.3), `ObjectPictures` (since 0.3), `ObjectPlace` (since 0.3),
  `ObjectSection` (since 0.3), `ObjectTools` (since 0.3), `ObjectTurner` (since 0.3), `ObjectsTab` (since 0.3),
  `PasteOrder` (since 0.4), `PictureKind` (since 0.4), `PictureSubject` (since 0.4), `RegistrySection` (since 0.3),
  `ResourceSection` (since 0.3), `ScatterForm` (since 0.4), `ShipSection` (since 0.3), `SpawnSection` (since 0.3),
  `SpreadForm` (since 0.4), `TextureSection` (since 0.3)
- `Core.MapEditor.Resize`: `MapCarry` (since 0.4), `MapResize` (since 0.3), `ObjectRule` (since 0.3),
  `ResizeNote` (since 0.3), `ResizeOutcome` (since 0.3), `ResizePlace` (since 0.3), `ResizePlan` (since 0.3),
  `ResizeStep` (since 0.3), `ResourceRule` (since 0.3)
- `Core.MapEditor.Shaping`: `CliffChange` (since 0.3), `CliffMarks` (since 0.3), `CliffOverlay` (since 0.3),
  `CliffReach` (since 0.3), `CopyCell` (since 0.3), `CopyContent` (since 0.3), `CopyEdge` (since 0.3),
  `CopyPart` (since 0.4), `CopyVertex` (since 0.3), `DirectionTurn` (since 0.3), `HarbourRouteReport` (since 0.3),
  `HarbourRoutes` (since 0.3), `HeightPaste` (since 0.3), `KeptCopies` (since 0.3), `MapCopy` (since 0.3),
  `MapTurn` (since 0.3), `NavyMarks` (since 0.3), `NavyOverlay` (since 0.3), `PasteOptions` (since 0.3),
  `PasteOptionsPanel` (since 0.3), `PastePresets` (since 0.3), `PlacedPaste` (since 0.3), `ShapingState` (since 0.3),
  `StartMarks` (since 0.3)
- `Sadk.Convert`: `ConversionContext` (since 0.4), `ConversionJob` (since 0.4), `ConversionKind` (since 0.4),
  `ConversionKinds` (since 0.4), `ConversionRegistry` (since 0.4), `ConversionReport` (since 0.4),
  `IJobFactory` (since 0.4), `IgnoreRule` (since 0.4), `InstallIdentity` (since 0.4), `Installation` (since 0.4),
  `OutputRecord` (since 0.4), `PerFileFactory` (since 0.4), `RegisteredConversionKind` (since 0.4),
  `RegisteredIgnoreRule` (since 0.4), `SourceFile` (since 0.4)
- `Sadk.Engine`: `Diagnostic`, `DiagnosticSeverity`, `EngineIds`, `HotPathAttribute` (since 0.4), `ModApiAttribute`
- `Sadk.Engine.Assets`: `AssetCache.ImportSourceOf` (since 0.4), `AssetCache.Imports` (since 0.4),
  `AssetCache.Load` (since 0.4), `AssetCache.Loaders` (since 0.4), `AssetCache.TryGet` (since 0.4),
  `AssetCache.Vfs` (since 0.4), `AssetExtension` (since 0.4), `AssetKind`, `AssetKinds` (since 0.4),
  `AssetLoadException` (since 0.4), `AssetLoader<TDecoded>`, `AssetLoaders`, `AssetSource`, `BaseImporters` (since 0.4),
  `EffectImporter` (since 0.4), `FontImporter` (since 0.4), `IAssetImporter` (since 0.4), `IAssetLoader`,
  `ImportCache` (since 0.4), `ImportNote` (since 0.4), `ImportResult` (since 0.4), `ImportSource` (since 0.4),
  `ImportedFile` (since 0.4), `LuaImporter` (since 0.4), `LuaSource` (since 0.4), `MapPackage` (since 0.4),
  `ModelImporter` (since 0.4), `NpcImporter` (since 0.4), `PictureImporter` (since 0.4), `SoundImporter` (since 0.4),
  `TextTableAsset` (since 0.4), `TextTableImporter` (since 0.4), `TextureImporter` (since 0.4),
  `TextureRules` (since 0.4), `VfsEntry` (since 0.4), `VfsLayer.Imports` (since 0.4),
  `VirtualFileSystem.Enumerate` (since 0.4), `VirtualFileSystem.EnumerateFiles` (since 0.4),
  `VirtualFileSystem.Find` (since 0.4), `VirtualFileSystem.Open` (since 0.4),
  `VirtualFileSystem.ReadAllBytes` (since 0.4), `VirtualFileSystem.Resolve` (since 0.4)
- `Sadk.Engine.Content`: `AiAttackLimiterSection`, `AiBattleSection`, `AiBuildOrderSection` (since 0.4),
  `AiCatapultSection`, `AiLevel` (since 0.3), `AiLevels` (since 0.3), `AiLimitsSection` (since 0.4), `AiMilitaryMode`,
  `AiOrdersSection` (since 0.4), `AiPeriodsSection` (since 0.4), `AiProfileDef`, `AiSacrificeSection`,
  `AiSpecialSection`, `AnimalDef`, `AnimalLimitsSection` (since 0.4), `AnimalScheduleSection` (since 0.4), `BaseKinds`,
  `BuildingAiSection`, `BuildingDef`, `BuildingTimingsSection` (since 0.4), `BuildingWorkingMode`,
  `ConstructionSection`, `DepositDef`, `DoodadDef`, `DoodadType`, `FavoriteSacrifice`, `GameConfigDef`,
  `GathererLimitsSection` (since 0.4), `GoodAiSection`, `GoodAmount`, `GoodAmountList`, `GoodDef`, `GoodType`,
  `HarbourDef`, `MilitaryConfigDef`, `MilitaryLimitsSection` (since 0.4), `MilitarySection`, `PatternDef`,
  `PlacementSection`, `Position`, `ProductionSection`, `ProjectileType`, `RemainsDef`, `Rgba`, `SacrificeCategory`,
  `SacrificeDef`, `SacrificeEffect`, `SacrificeEffectType`, `SacrificeTarget`, `SettlerLimitsSection` (since 0.4),
  `SettlerType`, `ShipConfigDef`, `ShipTypeDef` (since 0.4), `SignDoodad`, `SignList`, `SignTableDef`,
  `SlotOfAttribute` (since 0.4), `SlotParameter`, `SlotRegistries` (since 0.4), `SlotUse`, `SoldierKindTable`,
  `SoldierLevelTable`, `SoldierReach`, `SoldierSection`, `SoundDef`, `SoundType`, `SpawnPointTypeDef`, `SpawnType`,
  `TribeDef`, `UseList`
- `Sadk.Engine.Data`: `DataStageContext`, `DataSubStage`, `IDataStage`, `ModLog`, `ModdingReference` (since 0.3),
  `XmlDefinitions`
- `Sadk.Engine.Intents`: `EventAttribute`, `HandlerAttribute`, `IIntentHost` (since 0.3), `IMapMode` (since 0.3),
  `Intent`, `IntentBus` (since 0.3), `IntentEmitter`, `IntentView`, `MapUse` (since 0.3), `Mode`, `Mode<TParams>`,
  `ModeAttribute`, `OnAttribute`, `Overlay`, `Overlay<TParams>`, `OverlayAttribute`, `RouteAttribute`
- `Sadk.Engine.Lua`: `BindingClass`, `ILuaTable`, `LuaArgs`, `LuaBindingException`, `LuaContext`,
  `LuaFunctionAttribute`, `LuaLibrary`, `LuaLibraryAttribute`, `LuaResult`
- `Sadk.Engine.Mods`: `DeprecatedMod` (since 0.4), `DeprecatedNames` (since 0.4), `IClientMod`,
  `ILoadCheck` (since 0.4), `IMod`, `ISettingsStage`, `LoadCheckContext` (since 0.4), `MapAdmission` (since 0.3),
  `MapGate` (since 0.3), `MapOutlook` (since 0.3), `MapScriptSurface` (since 0.4), `ModContentKind` (since 0.3),
  `ModContentKinds` (since 0.3), `ModContext`, `ModPack` (since 0.3), `ModReferenceCheck` (since 0.4),
  `ModSetConsumer` (since 0.4), `ModSetConsumers` (since 0.4), `ModSettingAttribute` (since 0.4), `ModSettings.Bool`,
  `ModSettings.Changed`, `ModSettings.Choice`, `ModSettings.Double`, `ModSettings.Enum`, `ModSettings.Float`,
  `ModSettings.Get`, `ModSettings.GetMatchDefault` (since 0.3), `ModSettings.Has`, `ModSettings.Int`,
  `ModSettings.IsListed` (since 0.4), `ModSettings.MatchDefault` (since 0.3), `ModSettings.Section`, `ModSettings.Set`,
  `ModSettings.String`, `ModSettings.Tab`, `ModSettings.Unlisted`, `ModSettings.Value`, `NamedRegistry<T>`,
  `OptionsSectionAttribute` (since 0.4), `OptionsTabAttribute` (since 0.4), `PresentationDocuments.Get` (since 0.4),
  `Registrar` (since 0.4), `Registry<T>` (since 0.4), `RegistryAnchors` (since 0.4), `RegistryEntry<T>` (since 0.4),
  `RegistryEntryAttribute` (since 0.4), `RegistryKey<T>` (since 0.4), `RegistrySet` (since 0.4),
  `RegistryTie` (since 0.4), `ScopeService<TScope>` (since 0.4), `ServiceContainer` (since 0.4),
  `SetHandover` (since 0.3), `SettingScope`, `UserSettingAttribute` (since 0.4)
- `Sadk.Engine.Registry`: `AttachedSection`, `CanonicalNameAttribute`, `Def`, `DefList<T>`, `DefSection`, `Freezable`,
  `IDefCollection`, `IDefMap`, `ISetupChoice` (since 0.4), `OmitWhenDefaultAttribute` (since 0.4),
  `OmitWhenEmptyAttribute`, `PresentationAttribute`, `Ref`, `Ref<T>`, `RefMap<TKey, TValue>`, `Registry`,
  `RegistryEntry`, `RegistryException`, `RegistryIgnoreAttribute`, `RegistryKind`, `SetupChoices` (since 0.4),
  `ValidationContext`
- `Sadk.Engine.Settings`: `SettingAttribute` (since 0.4), `SettingDescriptor` (since 0.4), `SettingInfo` (since 0.4),
  `SettingsSchema` (since 0.4), `SettingsSection` (since 0.4), `SettingsSectionAttribute` (since 0.4),
  `SettingsSectionEntry` (since 0.4), `SettingsSections` (since 0.4)
- `Sadk.Engine.Simulation`: `ActionTimerStarted`, `AddReason`, `AttackStarted` (since 0.4), `BuildOrderAttribute`,
  `BuildingAdded`, `BuildingBuffState`, `BuildingCompleted`, `BuildingConquered` (since 0.4), `BuildingHit` (since 0.4),
  `BuildingRemoved`, `BuildingRenderInputs` (since 0.3), `BuildingRenderInputsChanged` (since 0.3), `BuildingRequest`,
  `BuildingStockChanged`, `CapabilityAttribute` (since 0.3), `CarriedPackageChanged`, `CatapultChanged`, `CellLayer`,
  `CellResource`, `ChecksumWriter`, `CommandContext`, `CommandHandler<T>`, `CommandHandlerAttribute`, `CommandHandlers`,
  `CommandRecordHandler`, `CommandRegistry` (since 0.4), `CommandResolved`, `CommandResult`,
  `ComponentAttached` (since 0.4), `ComponentBar`, `ComponentButton`, `ComponentContext`,
  `ComponentDetached` (since 0.4), `ComponentGood`, `ComponentHolder` (since 0.4), `ComponentInstance` (since 0.4),
  `ComponentOrigin` (since 0.4), `ComponentRow`, `ComponentSection`, `ComponentSectionDef`, `ComponentSections`,
  `ComponentSet` (since 0.4), `ComponentState`, `ComponentStore` (since 0.4), `ComponentText`, `ComponentTypeAttribute`,
  `ComponentTypes`, `ConstructionBits`, `ConstructionChanged`, `DepositDepleted`, `DepositGrowthChanged` (since 0.3),
  `DepositHarvested` (since 0.4), `DepositShown`, `DepositSown` (since 0.4), `EntityAdded`, `EntityId`, `EntityKind`,
  `EntityRemoved`, `EntityStateChanged`, `EventDispatcher` (since 0.4), `EventInterest` (since 0.4), `FightChanged`,
  `FightEnded`, `FightOutcome`, `FightPhase`, `FinePos`, `FlagLinkView`, `FlagStackView`, `GameCommandAttribute`,
  `GameRuleAttribute`, `GarrisonChanged`, `GoodBalance`, `GoodDelivered` (since 0.4), `GoodFlagChanged`, `GridBits`,
  `GridExtent` (since 0.4), `GridLayer` (since 0.4), `GridLayer<T>` (since 0.4), `GridLayerStore` (since 0.4),
  `GridLayerType<T>` (since 0.4), `GridLayerTypes` (since 0.4), `GridRect`, `GroupMembershipLayer`,
  `GroupMembershipQuery`, `HarbourLinked`, `HexGrid`, `HitpointsChanged`, `IActionTimerView`, `IArrangementEntryView`,
  `IArrangementGroupView`, `IAttackQueries`, `IBuildingBuffsView`, `IBuildingPlacementQueries`, `IBuildingView`,
  `ICommandHandler`, `IComponentKindOwner` (since 0.4), `IComponentStateView<TView>`, `IComponentType`,
  `IComponentView`, `IEntityView`, `IEventSubscription` (since 0.4), `IFightListView`, `IFightView`, `IFlagView`,
  `IGameCommand`, `IGridLayerType` (since 0.4), `IGroupMembershipRule`, `IGrowthView`, `IInspectable`, `IMapInfoView`,
  `IMapMove` (since 0.3), `IMapScriptView`, `IMapSectionSource` (since 0.3), `IMapView`, `IMilitaryBuildingView`,
  `IMilitaryQueries`, `IMotionView`, `INamedSlotUseCheck`, `INavyQueries`, `IPackageCargoView`, `IPackageView`,
  `IPlacementRule`, `IPlayerBuildingsView`, `IPlayerContactsView`, `IPlayerSettingsView`, `IPlayerStockView`,
  `IProductAmountRule`, `IRenderInputSource` (since 0.3), `ISacrificesView`, `ISaveSection`, `ISaveUpgrade` (since 0.4),
  `ISessionView` (since 0.3), `ISettlerView`, `ISettlerWorkView`, `IShipRouteView`, `IShipView`, `ISlotUseCheck`,
  `ISoldierTrainingView`, `ISoldierView`, `IStatisticsView`, `IStreetNetQueries`, `IStreetNetView`, `IStreetView`,
  `IUpgradeQueries`, `IVictoryView`, `IWorkBehaviourView`, `IWorldView`, `Layer<TContract>` (since 0.3), `MapChanged`,
  `MapContent` (since 0.3), `MapContentRow` (since 0.3), `MapLayer`, `MapPos`, `MapRef` (since 0.3),
  `MapSectionType` (since 0.3), `MatchDecided`, `MatchSettingAttribute`, `MatchSettings`, `MatchSetup` (since 0.3),
  `MatchSlot` (since 0.3), `MessagePosted`, `MissingTribeException` (since 0.3), `ModState` (since 0.4),
  `ModStates` (since 0.4), `MotionSample.PathCount`, `MotionSample.PathIndex`, `MotionSample.PathStart`,
  `MotionSample.PathTarget`, `NamedAttribute`, `NamedContractAttribute`, `NamedImplementations`,
  `NeedServed` (since 0.4), `NetTickCheck` (since 0.3), `NetTickLengthChanged`, `PackageHolderChanged` (since 0.3),
  `PackagePile`, `PlacementRuleAttribute`, `PlacementRules`, `PlacementSite`, `PlayerAdded`, `PlayerDefeated`,
  `PlayerRemoved`, `PlayerRenamed`, `PresentationRules` (since 0.4), `ProductAmountLayer`, `ProductAmountQuery`,
  `ProductionChanged`, `ProjectileAdded`, `ProjectileEnded`, `QuestChanged`, `RemainsAdded`, `RemoveReason`,
  `RuleAttribute`, `RuleSet`, `RuleSlot<T>` (since 0.3), `RunningSacrificeInfo`, `SacrificeCheck` (since 0.4),
  `SacrificeEffectApplied`, `SacrificeEffectKind`, `SacrificeState`, `SacrificeStateKind`, `SaveLoad`,
  `SavePart` (since 0.3), `SaveReader`, `SaveSectionAttribute` (since 0.3), `SaveWriter`, `SavedAttribute`,
  `SavedComponentState`, `SavedFields`, `ScriptReport`, `ScriptUi`, `ServiceAttribute` (since 0.4),
  `SettlerLookChanged`, `SettlerPathChanged`, `SettlerProfessionChanged`, `SettlerRenderInputs`,
  `SettlerRenderInputsChanged`, `SettlerRoute`, `ShipConditionChanged` (since 0.4), `ShipRenderInputs` (since 0.3),
  `ShipRenderInputsChanged` (since 0.3), `ShipRouteServedChanged` (since 0.3), `SimBinaryReader` (since 0.3),
  `SimBinaryWriter` (since 0.3), `SimEvent`, `SimRandom`, `SimSystem`, `SimSystemAttribute`,
  `SiteStockChanged` (since 0.3), `SlotAttribute` (since 0.4), `SlotImplementationAttribute` (since 0.4),
  `SlotKind` (since 0.3), `SlotKinds` (since 0.3), `SlotSettingAttribute` (since 0.4), `SlotUseSite` (since 0.4),
  `SlotUses` (since 0.4), `SoldierFightLinkChanged`, `SoldierKilled` (since 0.4), `SoldierLifeChanged`,
  `SoldierPromoted`, `SoldierTrained`, `SpawnTriggered`, `SpeedChanged`, `StackedPiece<TSelf, TContract>`,
  `StackedRule<TRule>`, `StartupSettingAttribute`, `StatisticSeriesInfo` (since 0.4), `StatisticsSampled`,
  `StreetAdded`, `StreetPlannerChanged`, `StreetType`, `StreetUpgraded`, `StrikeLanded`, `TrainingChanged`, `UniqueIds`,
  `UpgradeCancelled`, `UpgradeChanged`, `UpgradeStarted`, `VictoryProgress`, `WorkBehaviourTraits`, `WorkplaceChanged`,
  `World`, `WorldBuild`, `WorldBuildBegin`, `WorldBuildEnd`, `WorldBuildPhase`
- `Sadk.Engine.Simulation.ReadModel`: `AskedAttribute` (since 0.4), `DirtyTiles` (since 0.4), `FrameSnapshot`,
  `GridChange`, `GridMirror`, `GridPatch`, `IStreamSource<T>` (since 0.4), `IStreamStore<T>` (since 0.4),
  `IStreamValues<TSelf>` (since 0.4), `IWorldFrame`, `IWorldQuery<TResult>`, `IWorldRefill` (since 0.3),
  `IWorldRefill<TResult>` (since 0.3), `MapSpanGrid<T>`, `PublicationDeprecation` (since 0.4), `PublishedAttribute`,
  `PublishedGrid`, `PublishedGridAttribute`, `PublishedOverAttribute`, `QueryTicket`, `QueryTicket<TResult>`,
  `ReadsWorldAttribute` (since 0.3), `SharedWithFramesAttribute`, `ShownWorld`, `SimulationOnlyAttribute` (since 0.4),
  `StandingQuery`, `StandingQuery<TResult>`, `StreamAnnouncer` (since 0.4), `StreamAnnouncer<T>` (since 0.4),
  `StreamAttribute` (since 0.4), `StreamDifferential` (since 0.4), `StreamSet` (since 0.4), `StreamSlot<T>` (since 0.4),
  `StreamStore<T>` (since 0.4), `StreamedAttribute` (since 0.4), `ViewList<T>`, `ViewPublisher`,
  `ViewPublisher<TView, TSnapshot>`, `ViewPublisherAttribute`, `ViewRouteAttribute` (since 0.4), `WorldFrame`,
  `WorldQuery` (since 0.3), `WorldRead<TResult>` (since 0.3)
- `Sadk.Engine.Text`: `Locale.Fetch` (since 0.4), `Locale.FetchMap` (since 0.4), `Locale.Format` (since 0.4),
  `Locale.Language` (since 0.4), `Locale.Localize` (since 0.4)
- `Sadk.Formats.Binary`: `LittleEndianReader` (since 0.3), `LittleEndianWriter` (since 0.3), `TaggedReader` (since 0.3),
  `TaggedWriter` (since 0.3)
- `Sadk.Formats.Effects`: `PfxCurve` (since 0.4), `PfxFile` (since 0.4), `PfxJson` (since 0.4),
  `PfxRenderer` (since 0.4)
- `Sadk.Formats.Gltf`: `SadkAnimation` (since 0.4), `SadkBone` (since 0.4), `SadkMaterial` (since 0.4),
  `SadkMesh` (since 0.4), `SadkModel` (since 0.4), `SadkPrimitive` (since 0.4), `SadkSkeleton` (since 0.4),
  `SadkSource` (since 0.4), `SadkTexture` (since 0.4), `SadkTextureUsage` (since 0.4), `SadkTrack` (since 0.4)
- `Sadk.Formats.Install`: `BareNameIndex` (since 0.4)
- `Sadk.Formats.Map`: `Cell` (since 0.3)
- `Sadk.Formats.Settings`: `AnimationEvent` (since 0.4), `GameSettings.Section` (since 0.4),
  `GameSettings.Sections` (since 0.4), `GameSettingsSection` (since 0.4)
- `Sadk.Presentation`: `PresentationCatalog` (since 0.4), `PresentationScope` (since 0.4)
- `Sadk.Presentation.Assets`: `ModelAsset` (since 0.4), `ModelLoader` (since 0.4), `VfsResourceFactories` (since 0.4),
  `VfsResourceFactory` (since 0.4), `VfsResourceRequest` (since 0.4)
- `Sadk.Presentation.Audio`: `AudibleLayer` (since 0.4), `AudibleQuery` (since 0.4), `AudioBuses` (since 0.4),
  `AudioMath` (since 0.4), `AudioRules` (since 0.4), `AudioService` (since 0.4), `BattleMusicLayer` (since 0.4),
  `BattleMusicQuery` (since 0.4), `BattleMusicStep` (since 0.4), `BusRecorder` (since 0.4), `DuckingLayer` (since 0.4),
  `DuckingQuery` (since 0.4), `EffectChannels` (since 0.4), `EmitterTargetLayer` (since 0.4),
  `EmitterTargetQuery` (since 0.4), `GameMusicState` (since 0.4), `GodotSoundOutput` (since 0.4),
  `IAudibleRule` (since 0.4), `IBattleMusicRule` (since 0.4), `IDuckingRule` (since 0.4), `IEffectSounds` (since 0.4),
  `IEmitterTargetRule` (since 0.4), `ISoundOutput` (since 0.4), `ISoundSource` (since 0.4),
  `ITrackPickRule` (since 0.4), `MatchAudio` (since 0.4), `MenuMusic` (since 0.4), `MixerChannels<T>` (since 0.4),
  `MusicFacts` (since 0.3), `MusicPlayer` (since 0.4), `MusicQuestion` (since 0.3), `SoundEmitterManager` (since 0.4),
  `SoundEntry` (since 0.4), `SoundEvents` (since 0.4), `SoundLibrary` (since 0.4), `SoundLoops` (since 0.4),
  `SoundPlayerKind` (since 0.4), `SoundPlaylist` (since 0.4), `SoundRecord` (since 0.4), `SoundStarted` (since 0.4),
  `SoundSystem` (since 0.4), `TrackPick` (since 0.4), `TrackPickLayer` (since 0.4), `TrackPickQuery` (since 0.4),
  `UiSoundPlayer` (since 0.4), `UiSounds` (since 0.4), `VoiceOverPlayer` (since 0.4)
- `Sadk.Presentation.Campaign`: `CampaignData`, `CampaignMap`, `CampaignRules`, `CampaignTable`, `CampaignTile`,
  `MapStateKind`, `UserMapState`, `UserMapStates`, `UserProfile`
- `Sadk.Presentation.Diagnostics`: `IPerformanceSource` (since 0.4), `MemorySweep`,
  `PerformanceHud.Sources` (since 0.4), `PerformanceRow` (since 0.4)
- `Sadk.Presentation.Lobby`: `ILobbyMaterials`, `LobbyCameraPreset` (since 0.4), `LobbyCameraPresets` (since 0.4),
  `LobbyFadePart`, `LobbyGfxClass` (since 0.4), `LobbyGfxClasses` (since 0.4), `LobbyGraphics`, `LobbyLightMapBox`,
  `LobbyLodClasses` (since 0.4), `LobbyMaterialPassSlot`, `LobbyMaterialPlan`, `LobbyMaterialProviders`,
  `LobbyMaterialVariants`, `LobbyPassMask`, `LobbyPassSlot`, `LobbyPlannedPass`, `LobbyRenderCategory` (since 0.4),
  `LobbyRenderOptions`, `LobbyTechnique`, `LobbyZoneLight`, `OriginalLobbyMaterials`
- `Sadk.Presentation.Rendering`: `IPresentationClock` (since 0.4), `IWorldLayer`, `MeshSurfaces`,
  `PipelineWarmup` (since 0.3), `RenderContext.Document` (since 0.4), `RenderGlobals` (since 0.4),
  `RenderGlobals.Global` (since 0.4), `RenderGlobals.Register` (since 0.4), `RenderGlobals.Registry` (since 0.4),
  `RenderGlobals.Set` (since 0.4), `RenderServices`, `ShaderGlobal` (since 0.4), `WorldLayerAttribute` (since 0.4),
  `WorldLayers` (since 0.4), `WorldRenderer.Camera`, `WorldRenderer.CameraProcessPriority`,
  `WorldRenderer.Clock` (since 0.4), `WorldRenderer.Focus`, `WorldRenderer.Preparing`,
  `WorldRenderer.ReferenceEyeDistance`, `WorldRenderer.Services`, `WorldRenderer.SetView`,
  `WorldRenderer.Warmup` (since 0.3), `WorldServices` (since 0.4)
- `Sadk.Presentation.Settings`: `EngineOptions.Sections` (since 0.4), `InputActions.Declare`,
  `InputActions.Name` (since 0.4), `InputActions.Remove`
- `Sadk.Presentation.Simulation`: `SimDriver.Hold` (since 0.3)
- `Sadk.Presentation.Ui`: `CountColour` (since 0.4), `CursorMode`, `CursorState`, `GaramondRole` (since 0.4),
  `GoodSlot`, `IPreparingView` (since 0.3), `IUiTipOwner` (since 0.4), `IUiWidget` (since 0.4), `UiBuilder` (since 0.4),
  `UiButton` (since 0.4), `UiButtonStyle` (since 0.4), `UiButtonStyles` (since 0.4), `UiCursor`, `UiCursorDef`,
  `UiCursors`, `UiElement` (since 0.4), `UiGoodButton` (since 0.4), `UiGoodList` (since 0.4),
  `UiLayoutFont` (since 0.4), `UiLayoutFonts` (since 0.4), `UiNode` (since 0.4), `UiPicture` (since 0.4),
  `UiRadialMenu`, `UiTemplates` (since 0.4), `UiText` (since 0.4), `UiTextBlock`, `UiTipLayout` (since 0.4),
  `UiTips.Providers` (since 0.4), `UiWidgetKinds` (since 0.4)
- `Sadk.Session`: `AskedAnswer<TQuery, TResult>`, `CommandTransportKind` (since 0.4),
  `CommandTransportRequest` (since 0.4), `CommandTransportWrapper` (since 0.4), `CommandTransports` (since 0.4),
  `FrameTicks` (since 0.4), `HangReason` (since 0.4), `HangState` (since 0.4), `HostRequest` (since 0.4),
  `ICommandTransport` (since 0.4), `IMatchHost` (since 0.4), `NetTickState` (since 0.4), `Questions` (since 0.3),
  `SaveTicket` (since 0.4), `ScheduledCommand` (since 0.4), `SimClock` (since 0.4), `StandingAnswers`,
  `SubmitResult` (since 0.4), `WatchedAnswer<TQuery, TResult>`
- `Sadk.Session.Net`: `EventSender` (since 0.4), `IHostLink` (since 0.4), `IListeningLink` (since 0.4),
  `INetLink` (since 0.4), `IRejoinLink` (since 0.4), `ISessionMessages` (since 0.4), `LinkPath` (since 0.4),
  `NetChannel` (since 0.4), `NetIds` (since 0.4), `NetLinkConnect` (since 0.4), `NetLinkEvent` (since 0.4),
  `NetLinkEventKind` (since 0.4), `NetLinkKind` (since 0.4), `NetLinkListen` (since 0.4), `NetLinks` (since 0.4),
  `SessionMessageReceived` (since 0.4), `SessionMessageType` (since 0.4), `SessionMessages` (since 0.4)
