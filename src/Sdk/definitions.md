# XML definitions: every kind and field

All a mod's `defs/*.xml` can state, made from the code's own types. How the files work (a new entry with `key` and `parent`,
`<Update>`, lists with `<Add>` and `<Remove>`) is in the [mod guide](README.md#content-in-xml).

- A field that takes text, a number, `true`/`false`, a value by name or a key is an attribute (or a child with that text);
  everything else is a child element. Names are compared without case.
- What is not stated stays: the parent's or the updated entry's value, for a new entry without a parent the default here.
- "S 00552c00" and "+0x14" in a description are addresses in the original's program, for whoever compares the two.

## Kinds

| Kind | An entry is | Fields |
|---|---|---|
| `tribe` | `<Tribe key="…">`, `<Update kind="tribe" key="…">` | [TribeDef](#tribedef) |
| `good` | `<Good key="…">`, `<Update kind="good" key="…">` | [GoodDef](#gooddef) |
| `building` | `<Building key="…">`, `<Update kind="building" key="…">` | [BuildingDef](#buildingdef) |
| `deposit` | `<Deposit key="…">`, `<Update kind="deposit" key="…">` | [DepositDef](#depositdef) |
| `pattern` | `<Pattern key="…">`, `<Update kind="pattern" key="…">` | [PatternDef](#patterndef) |
| `doodad` | `<Doodad key="…">`, `<Update kind="doodad" key="…">` | [DoodadDef](#doodaddef) |
| `remains` | `<Remains key="…">`, `<Update kind="remains" key="…">` | [RemainsDef](#remainsdef) |
| `animal` | `<Animal key="…">`, `<Update kind="animal" key="…">` | [AnimalDef](#animaldef) |
| `spawnPointType` | `<SpawnPointType key="…">`, `<Update kind="spawnPointType" key="…">` | [SpawnPointTypeDef](#spawnpointtypedef) |
| `sacrifice` | `<Sacrifice key="…">`, `<Update kind="sacrifice" key="…">` | [SacrificeDef](#sacrificedef) |
| `aiProfile` | `<AiProfile key="…">`, `<Update kind="aiProfile" key="…">` | [AiProfileDef](#aiprofiledef) |
| `harbour` | `<Harbour key="…">`, `<Update kind="harbour" key="…">` | [HarbourDef](#harbourdef) |
| `sound` | `<Sound key="…">`, `<Update kind="sound" key="…">` | [SoundDef](#sounddef) |
| `config` | `<Config key="…">`, `<Update kind="config" key="…">` | [GameConfigDef](#gameconfigdef), [MilitaryConfigDef](#militaryconfigdef), [ShipConfigDef](#shipconfigdef), [ShipTypeDef](#shiptypedef), [SignTableDef](#signtabledef) |
| `componentSection` | `<ComponentSection key="…">`, `<Update kind="componentSection" key="…">` | [ComponentSectionDef](#componentsectiondef) |

<a id="tribedef"></a>
### `tribe`: TribeDef

`TribeProperty` (0xc4, ctor S 00556300; properties-data.md §2.3), `tp_*`. Three records: bavarians, egyptians, scots. Everything tribe-specific is expressed by these lists (§3.11).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `Unknown` | `tp_setName`: `"Bavarian"`, …; the lookup name of `FindTribeIdByName` S 00546050 and the computer-player name key. |
| `Goods` | list of: key of a good, or empty |  | `tp_addGood`: the tribe's wares in script order; group members are enumerated in this order (§3.4). |
| `Jobs` | list of: key of a good, or empty |  | `tp_addJob`: settler goods beyond the workers (soldier ranks, `good_oxen`). |
| `Buildings` | list of: key of a building, or empty |  | `tp_addBuilding`: the tribe's building types (build menu, AI, producer search §3.5). |
| `Sacrifices` | list of: key of a sacrifice, or empty |  | `tp_addSacrifice`: inert in the original (no reader, §2.3). |
| `MenuX` | whole number | `0` | `tp_setMenuX`: x offset in the building icon texture. |
| `BuildingsTextureName` | text | `Unknown` | `tp_setBuildingsTextureName`: `uiBuildings0..2`. |
| `StartResources` | list of: [GoodAmount](#goodamount) |  | `tp_addStartResources`: a map's initial goods for maps older than save format 14 and `MapInfo::Reset`. |
| `BonusResources` | list of: [GoodAmount](#goodamount) |  | `tp_addBonusResources`: extra headquarters stock in the default player state (`Depot::AddInitialStock` S 0055b020). |
| `AllowedSacrifices` | list of: key of a sacrifice, or empty |  | `tp_addAllowedSacrifice`: the default of a map's per-tribe sacrifice list (`MapInfo::ResetSacrificesFromTribes` S 0052bb40, map versions ≤ 12). |
| `OfferedSacrifices` | list of: key of a sacrifice, or empty |  | The sacrifices offered to the tribe's players beside the map's list (remake addition, mods.md §14.4): a mod's sacrifice becomes choosable at the temple by naming it here (`<Update kind="tribe" key="bavarians"><OfferedSacrifices> <Add>alchemy.mineralBav</Add></OfferedSacrifices></Update>`), where the original takes the list from the map file alone (`MapInfo +0x204`). |
| `SecondCarrier` | key of a good, or empty |  | `tp_setSecondCarrierId`: the second carrier of an upgraded street. |
| `ConstructionGood` | key of a good, or empty |  | `tp_setConstructionGoodId`: a ware group naming the construction materials. |
| `SoldierUpgradeGood` | key of a good, or empty |  | `tp_setSoldierUpgradeGoodId`: the coin good. |
| `WorkerToolGood` | key of a good, or empty |  | `tp_setWorkerToolGoodId`: the tool good. |
| `Constructor` | key of a good, or empty |  | `tp_setConstructor`: the builder profession. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="gooddef"></a>
### `good`: GoodDef

`GoodProperty` (0xc0, ctor S 00554da0; properties-data.md §2.4), `gp_*`. One table for wares, settler professions and soldier ranks (type `Settler`, `Jobs.lua`) and good groups; the defaults are the ctor's.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Costs` | list of: [GoodAmount](#goodamount) |  | `gp_addCost(good, input, n)`: the recipe. For a ware the inputs per produced unit, for a settler the goods consumed to create one, for a group its members; merging append (§3.2). |
| `Type` | [GoodType](#goodtype) | `Ware` | `gp_setType`; default `Ware` (59 of the 100 `Goods.lua` records never set it). |
| `Name` | text | `unknown` | `gp_setName`: debug and lookup name (`FindGoodIdByName` S 00545f50); not unique. |
| `ShortName` | text | `?` | `gp_setShortName`; never set by the shipped scripts. |
| `EnableDeposits` | `true` or `false` | `false` | `gp_enableDeposits(good, 0/1)`: harvested from map deposits. |
| `EnableFields` | `true` or `false` | `false` | `gp_enableFields(good, 0/1)`: exists as an underground / water resource field; not read by the program. |
| `Value` | number | `1` | `gp_setValue` (`GoodProperty+0x54`, ctor default 1.0): [known] written only by `SetValue` S 00554a20 (from `gp_setValue` S 0054e910), the ctor S 00554da0 and the copy-assign S 0058bdc0; no reader in the typed decompilation and no x87/SSE float access to it among the `GetGoodProperty` users; no shipped script calls it. |
| `TransportPriority` | per tribe (`key="…"`): whole number |  | `gp_setTransportPriority(good, tribe, rank)`: default rank in the transport priority list (`GetTransportPriority` S 00554b70; the key must exist for every queried pair). |
| `Plantable` | `true` or `false` | `false` | `gp_setPlantable` (`GoodProperty+0x70`): [known] no reader; written only by `gp_setPlantable` S 0054e5c0, the ctor S 00554da0 (0) and the copy-assign S 0058bdc0 (the `+0x70` byte test in `CanPlaceDepositAt_TerrainCheck` S 0052e150 is `DepositProperty.needForPlantablePattern`). |
| `GfxGood` | key of a good, or empty |  | `gp_setGfxGoodId`: the ware whose model a settler carries. |
| `ArrangementGood` | key of a good, or empty |  | `gp_setArrangementGoodId`: the group under which the good is listed in the goods distribution (`GoodArrangement::FindGroupForGood` S 005c10f0). The ctor writes -1 (null); `gp_create` then sets the good's own id (S 00549a50, S 00554a40), so a scripted good that never calls the setter is its own group. |
| `SettlerType` | [SettlerType](#settlertype) | `None` | `gp_setSettlerType` (`Settler::GetSettlerType` S 00656820). |
| `SettlerClass` | text |  | The settler class a settler of this profession is made of (docs/remake/mods.md §14.4): a name registered in the mod set's registry `SlotRegistries.SettlerClass` (core.game's `[SlotImplementation("…")]`), so a mod's profession runs a state machine of its own. Empty (the original's goods, which have no such field): the base class of `GoodDef.SettlerType` (core.game's data stage writes its name here, `SettlerClassNames.WriteBaseNames`), the class the original's creator picks by the type (`NSettlers::System::CreateSettler` S 00656500). |
| `Soldier` | [SoldierSection](#soldiersection) |  | The soldier fields (military.md). |
| `Ai` | [GoodAiSection](#goodaisection) |  | The computer player's fields. |
| `MiningGood` | key of a good, or empty |  | `gp_setMiningGood`: the tribe-neutral resource this good stands for (`stoneScots` → `stone`, §3.7). |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="buildingdef"></a>
### `building`: BuildingDef

`BuildingProperty` (0xf8, ctor S 00553cf0; properties-data.md §2.5), `bp_*`. Field use is specified in village-buildings.md §2.1 and §6; the defaults are the ctor's.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `unknown` | `bp_setName`: `"Castle"`, `"Bakery"`; not unique across tribes. |
| `GfxName` | text | `unknown` | `bp_setGfxName`: the graphics definition (`buildings.xml`). |
| `Size` | whole number | `1` | `bp_setSize`: bit mask of the plot classes the type fits (§3.6; `SizeSmall` 7, `SizeMedium` 6, `SizeLarge` 4, `SizeMine` 8, `SizeShip` 16, plus `SizeMilitary` 64); default 1. |
| `Spawn` | `true` or `false` | `false` | `bp_setSpawn(b, 0/1)`: settlers are created here (castle, storehouses, barracks). |
| `Depot` | `true` or `false` | `false` | `bp_setDepot(b, 0/1)`: stores wares and settlers. |
| `Health` | whole number | `0` | `bp_setHealth`: hit points against catapults and attacks. |
| `Remains` | key of a remains, or empty |  | `bp_setRemains`: the ruin left when destroyed. |
| `GfxBreeding` | `true` or `false` | `false` | `bp_setGfxBreeding` (`BuildingProperty+0xf3`, ctor default false): [known] presentation only; its one reader picks the render class `S2CG::FarmBuilding` (`S2CG::BuildingRenderer::AddBuilding` S 006a2bf0, test at 006a2ea6; `FarmBuilding::ctor` S 006d59e0), which shows the gfx definition's `<Production>` models: numModels skinned instances on the bone links, the idle animation at a random time offset (the shipped data puts the animals there). Working mode 9 (sacrifice) and the catapult flag are tested before it. |
| `Production` | [ProductionSection](#productionsection) |  |  |
| `Construction` | [ConstructionSection](#constructionsection) |  |  |
| `Military` | [MilitarySection](#militarysection) |  |  |
| `Ai` | [BuildingAiSection](#buildingaisection) |  |  |
| `Placement` | [PlacementSection](#placementsection) |  | The remake's placement rules (mods.md §14.1), none for the original's types: left out of the canonical form while empty, so the base records' checksum is the original data's. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="depositdef"></a>
### `deposit`: DepositDef

`DepositProperty` (0x84, ctor S 005553d0; properties-data.md §2.6), `dp_*`: trees, fields, stone piles. Use in map-resources.md §2.5, §3.8-§3.11.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `unknown` | `dp_setName`. |
| `GfxName` | text | `unknown` | `dp_setGfxName(d, name, 0)`; the binding does not read the third argument (S 0054df10). |
| `Good` | key of a good, or empty |  | `dp_setGood`: yield of a harvest. |
| `NextDeposit` | key of a deposit, or empty |  | `dp_nextDeposit`: what the deposit becomes after one harvest; null = it disappears. |
| `GrowingStartSize` | number | `0.1` | `dp_setGrowingStartSize`: growth value after planting; default 0.1. |
| `GrowingSpeed` | number | `0.0009` | `dp_setGrowingSpeed`: growth per tick; default 0.0009. |
| `RandomFinePosOffsetState` | `true` or `false` | `true` | `dp_setRandomFinePosOffsetState`: random display offset within the cell; default true. |
| `ElevationSize` | whole number | `1` | `dp_setElevationSize`; default 1; no reader in the program. |
| `Blocking` | `true` or `false` | `false` | `dp_setBlocking`: the cell is not walkable. |
| `UndergroundPatterns` | list of: key of a pattern, or empty |  | `dp_addUndergroundPattern`: patterns painted under the deposit; plain append. |
| `DoodadAfterDestruction` | key of a doodad, or empty |  | `dp_setDoodadAfterDestruction`; never set by the shipped scripts. |
| `LifeTime` | whole number | `-1` | `dp_setLifeTime`: ticks; default -1. |
| `NeedForPlantablePattern` | `true` or `false` | `false` | `dp_setNeedForPlantablePattern`: only on patterns with `ForPlanting`. |
| `TreeTypes` | list of: whole number |  | `dp_addTreeType`: landscape and map tree tags (plain numbers, §2.6); plain append. §3.8 picks by them. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="patterndef"></a>
### `pattern`: PatternDef

`PatternProperty` (0x4c, ctor S 00555c00; properties-data.md §2.6), `pa_*`: terrain patterns.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `unknown` | `pa_setName`. |
| `GfxName` | text | `?` | `pa_setGfxName`; default `"?"`. |
| `Blocked` | `true` or `false` | `false` | `pa_setBlocked`. |
| `ForMining` | `true` or `false` | `false` | `pa_setForMining`. |
| `ForBuilding` | `true` or `false` | `false` | `pa_setForBuilding`. |
| `ForShip` | `true` or `false` | `false` | `pa_setForShip`. |
| `MiniMapColor` | [Rgba](#rgba) |  | `pa_setMiniMapColor(p, r, g, b)`: r, g, b, 255; default 100, 255, 60, 255. |
| `TreeType` | whole number | `-1` | `pa_setTreeType`: one landscape tag; default -1 (`None`). |
| `ForPlanting` | `true` or `false` | `false` | `pa_setForPlanting`. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="doodaddef"></a>
### `doodad`: DoodadDef

`DoodadProperty` (0x4c, stored inline, ctor S 00555970; properties-data.md §2.6), `dd_*`.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `unknown` | `dd_setName`. |
| `GfxName` | text | `unknown` | `dd_setGfxName`. |
| `LifeTime` | whole number | `-1` | `dd_setLifeTime`: ticks; -1 = permanent. |
| `OnWater` | `true` or `false` | `false` | `dd_setOnWater`; never set by the shipped scripts. |
| `DeleteByStreet` | `true` or `false` | `true` | `dd_setDeleteByStreet`; default true, false on signs. |
| `Type` | [DoodadType](#doodadtype) | `Landscape` | `dd_setType`. |
| `Blocking` | `true` or `false` | `false` | `dd_setBlocking`. |
| `Indestructible` | `true` or `false` | `false` | `dd_setIndestructable(d)`: the binding always writes 1 (S 005501f0). |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="remainsdef"></a>
### `remains`: RemainsDef

`RemainsProperty` (0x44, inline, ctor S 005558a0; properties-data.md §2.6), `rm_*`: ruins. Readers `NVillage::Remains::ctor` / `ctor_ForLoad`.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `unknown` | `rm_setName`. The default is not given in the documents; `"unknown"` as in the sibling records. |
| `GfxName` | text | `unknown` | `rm_setGfxName` (`RuinSmall01`, …); default as `Name`. |
| `BurningTime` | whole number | `500` | `rm_setBurningTime`: ticks; default 500. |
| `DoodadAfterFinished` | key of a doodad, or empty |  | `rm_setDoodadAfterFinished`; the calls are commented out in the data. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="animaldef"></a>
### `animal`: AnimalDef

`AnimalProperty` (0x68, ctor S 00555190; properties-data.md §2.6), `an_*`.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `unknown` | `an_setName`. |
| `Behaviour` | a use of code by name: `use="…"` with its parameters |  | The behaviour an animal of the type runs (core.game's `IAnimalBehaviour`, registry `animalBehaviour`), with its parameters: `<Behaviour use="mymod.herd"/>`. Empty (the original's data) runs `animal.wild`, the original's state machine. A remake field: the original has one animal behaviour. |
| `GfxName` | text | `unknown` | `an_setGfxName`. |
| `Range` | whole number | `-1` | `an_setRange`: cells; default -1. |
| `MoveDistance` | whole number | `3` | `an_setMoveDistance`: cells; default 3. |
| `MovementSpeed` | number | `0.1` | `an_setMovementSpeed`: cells per tick; default 0.1. |
| `AvoidBuildings` | `true` or `false` | `true` | `an_setAvoidBuildings`; default true. |
| `IdleTimeFactor` | number | `3` | `an_setIdleTimeFactor`: the binding stores `max(value, 2.0)` (S 00554f20); default 3.0; never set in the data. |
| `StackGoods` | per tribe (`key="…"`): list of: key of a good, or empty |  | `an_addStackGood(a, tribe, good)`: what a hunter of that tribe gets (readers S 00554f50, S 00554fe0, S 00555070); appended per tribe. |
| `Respawn` | `true` or `false` | `true` | `an_setRespawn`; default true. |
| `DyingTime` | whole number | `55` | `an_setDyingTime`: ticks; default 55. |
| `DisappearingTime` | whole number | `20` | `an_setDisappearingTime`: ticks; default 20. |
| `Limits` | [AnimalLimitsSection](#animallimitssection) |  | The animal's constants the executable keeps in its code (its path's step costs, its roaming), its values as defaults: left out of the registry checksum while they are the executable's. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="spawnpointtypedef"></a>
### `spawnPointType`: SpawnPointTypeDef

`SpRecord`, a spawn point type (0x74, ctor S 00557530; properties-data.md §2.6), `sp_*`.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `unknown` | `sp_setName`. |
| `GfxName` | text | `unknown` | `sp_setGfxName`. |
| `ParticleName` | text |  | `sp_setParticleName`; default empty. |
| `UniqueIds` | list of: an entry as `kind:key`, or empty |  | `sp_addUniqueId`: for type `Animal` the animal types the point may spawn; for type `Resource` only the first entry is used, as the map resource type it adds (`SpawnResource::Spawn` S 005390e0). Raw references: they resolve to animals where they can, and `Validate` requires that for animal points. |
| `Range` | whole number | `3` | `sp_setRange`: hex rings of a resource spawn; default 3; never set in the data. |
| `Type` | [SpawnType](#spawntype) | `None` | `sp_setType`; default -1 (nothing is created). |
| `Rate` | whole number | `1` | `sp_setRate`; default 1; never set in the data. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="sacrificedef"></a>
### `sacrifice`: SacrificeDef

`SacrificeProperty` (0xa4, ctor S 005567e0; properties-data.md §2.7), `sf_*`.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `unknown` | `sf_setName`: text key stem, shared by tribe variants. |
| `GfxName` | text | `unknown` | `sf_setGfxName`. |
| `BuffGfxName` | text | `unknown` | `sf_setBuffGfxName`. |
| `IconTexture` | text |  | The sacrifice's own icon [the remake's own, for a sacrifice the original's `iconconfig.xml <Sacrifices>` has no entry for]: a texture as the layouts name one (`ui_buffs`, a file of `game/gfx/`; with an extension, such as a mod's `myicon.png`, the file itself), with `SacrificeDef.IconRegion`. Empty: the icon of `iconconfig.xml` by `SacrificeDef.Name`, as the original. |
| `IconRegion` | text |  | The icon's cell in `SacrificeDef.IconTexture`: `"x y width height"` in pixels, as `iconconfig.xml`'s `pos` and `size` (`"400 180 40 40"`, a cell of `ui_buffs` no original sacrifice uses). |
| `Duration` | whole number | `1` | `sf_setDuration`: ticks; default 1. |
| `Costs` | list of: [GoodAmount](#goodamount) |  | `sf_addCost`: goods to deliver to the temple; merging append, with the side effects of §3.2. |
| `Effects` | list of: [SacrificeEffect](#sacrificeeffect) |  | `sf_addEffect`: plain append, applied in list order (§3.9). |
| `NamedEffects` | list of: a use of code by name: `use="…"` with its parameters |  | The effects registered by name (remake addition, mods.md §14.4), after `SacrificeDef.Effects` and in their written order: each names an effect (`<Effect use="alchemy.restoreDeposits" scope="territory"/>`) that core.game or a mod registers under that name (core.game's `SacrificeEffectNames`), with the parameters the effect reads. The base game's effects are registered too (`sacrifice.soldierDamage`, read as `arg1`, `arg2`, `threshold`), so a definition may name one of them here as well. |
| `Target` | [SacrificeTarget](#sacrificetarget) | `Owner` | `sf_setTarget`. The original's ctor does not initialise it (S 005567e0 has no store to +0x7c); every shipped record sets it. The remake starts at `Owner` (0). |
| `TargetGroup` | text |  | The group of players a sacrifice aimed at others is aimed at [the remake's own, mod-surface.md A14]: a name a mod's `sacrifice.targets` rule reads (`"allies"`, `"everyone"`); empty, as every original sacrifice, for the original's groups of `SacrificeDef.Target`. core.game's rule does not read it. |
| `Abortable` | `true` or `false` | `true` | `sf_setAbortable`; default true. |
| `Category` | [SacrificeCategory](#sacrificecategory) | `Economic` | `sf_setCategory`: the AI's trigger class; default `Economic`. |
| `ResearchDuration` | whole number | `0` | `sf_setResearchDuration`: ticks; 0 = no research needed. |
| `RegenerationDelay` | whole number | `1` | `sf_setRegenerationDelay`: [known] simulation ticks counted from the end of the sacrifice (`RemoveSacrifice` S 006620a0 → `SacrificeRegenerations_Add` S 00662860 stores the tick, per owner and definition); while `(u32)(tick − endTick) < (u32)delay` the owner can neither order (`CheckCanOrder` S 00561240, code 7) nor start (`CheckCanStart` S 00560f20) that definition at any building; the entry goes in `SacrificeRegenerations_RemoveExpired` S 00662720 each tick. Default 1 (ctor S 005567e0). |
| `ForCampaign` | `true` or `false` | `false` | `sf_setForCampaign`. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="aiprofiledef"></a>
### `aiProfile`: AiProfileDef

`AiProperty` (0xd0, ctor S 00555e80; properties-data.md §2.8), `ai_*`: one computer-player profile. The rules that read the fields are in ai-player.md.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `unknown` | `ai_setName`. |
| `MilitaryMode` | [AiMilitaryMode](#aimilitarymode) | `Normal` | `ai_setMilitaryMode`; default `Normal`. |
| `MaximumSmithies` | whole number | `100` | `ai_setMaximumSmithies`; default 100. |
| `MaximumMints` | whole number | `100` | `ai_setMaximumMints`; default 100. |
| `StreetOptimizing` | `true` or `false` | `true` | `ai_enableStreetOptimizing`; default true. |
| `RouteOptimizing` | `true` or `false` | `true` | `ai_enableRouteOptimizing`; default true. |
| `CoinArrangement` | `true` or `false` | `true` | `ai_enableCoinArrangement`; default true. |
| `StartFrameProducerCount` | whole number | `1` | `ai_setStartFrameProducerCount`; default 1. |
| `WaterStreets` | `true` or `false` | `true` | `ai_enableWaterStreets`; default true. |
| `Allocation` | `true` or `false` | `true` | `ai_enableAllocation`; default true. |
| `ConstructionTicker` | whole number | `1` | `ai_setConstructionTicker`; default 1. |
| `Battle` | [AiBattleSection](#aibattlesection) |  |  |
| `Catapult` | [AiCatapultSection](#aicatapultsection) |  |  |
| `AttackLimiter` | [AiAttackLimiterSection](#aiattacklimitersection) |  |  |
| `Special` | [AiSpecialSection](#aispecialsection) |  |  |
| `Sacrifices` | [AiSacrificeSection](#aisacrificesection) |  |  |
| `Periods` | [AiPeriodsSection](#aiperiodssection) |  | The periods of the computer player's work in ticks (the executable's constants, docs/remake/mod-api.md M1); left out of the registry checksum while they are the executable's. |
| `BuildOrder` | [AiBuildOrderSection](#aibuildordersection) |  | The times of the needs' build-order stages in game seconds (the executable's constants); left out of the registry checksum while they are the executable's. |
| `Orders` | [AiOrdersSection](#aiorderssection) |  | The priorities and radii of the construction requests the computer player's modules make (the executable's constants); left out of the registry checksum while they are the executable's. |
| `Limits` | [AiLimitsSection](#ailimitssection) |  | The stock limits, distances, counts and search bounds inside the computer player's tasks (the executable's constants); left out of the registry checksum while they are the executable's. |
| `Tasks` | list of uses, each named by its element |  | The tasks a mod adds that this profile's computer players run beside the base ones (core.game's `AiTaskNames`), each named by its element with its parameters as the profile's preferences (`<Tasks><towers.upgrade every="31" nearEnemy="12"/></Tasks>`). A remake addition: none in the original's profiles. |
| `OrderOwners` | list of uses, each named by its element |  | The order owners a mod adds that this profile's computer players poll for construction requests after the base game's nine (core.game's `AiOrderOwnerNames`, `IAiOrderOwner`), in this order (`<OrderOwners><frontier.towers/></OrderOwners>`). A remake addition: the original registers its nine modules alone (`Player::Activate` S 00582870). |
| `Level` | whole number | `0` | The computer level the match setups offer this profile as, when `AiProfileDef.LevelText` names it: the number a player slot stores (`MatchSlot.AiLevel`, a map's computer level per slot) and the menus' order (`AiLevels`). core.game's data gives the original's three their levels 0..2 (`defs/ai-levels.xml`); a mod's profile takes the next free one (`<AiProfile key="master.master" parent="ai_strong" Level="3" LevelText="!CPU Master"/>`). A profile that is no level (no `AiProfileDef.LevelText`) and that a set-up's difficulty list offers (`AiProfileDef.Offered`) gives a seat that chooses it this level where the set-ups offer it (its computer player's name and avatar, and the level's profile should the profile be missing later; 0, the default, the lowest of core.game's); a level they do not offer leaves the seat the level it had. A remake addition: the original chooses the profile by a fixed rule (`Game_CreatePlayersFromDescriptor` S 005abb60). |
| `LevelText` | text |  | The text key (or text) the setup screens show for `AiProfileDef.Level` (core.game's `!core.game.ai.hard`); empty, the default: the profile is no level, a map script's or a mod's code alone starts it. A remake addition. |
| `Title` | text |  | The text key (or text) the set-ups show for the profile where a computer seat's difficulty is chosen (the levels, then every other offered profile: core.game's slot setting `core.game.aiProfile`, `ISetupChoice`); empty, the default: its `AiProfileDef.LevelText` where it is a level, else its `AiProfileDef.Name` (`ai_setName`). A remake addition: the original offers no such choice. |
| `Offered` | `true` or `false` | `true` | Whether the set-ups offer the profile as a computer seat's choice (`ISetupChoice.Offered`): its difficulty list and the host's check of a room's seat; true, the default: every profile the data defines. core.game withdraws the campaign's three, each started by one campaign map's script (`defs/ai-levels.xml`); a mod withdraws a helper profile its map scripts start (`<Update kind="aiProfile" key="mymod.scripted" Offered="false"/>`). A profile not offered is still a value a map script (`logic.ai_enable`) or a mod's code names, and a world plays it where a set-up holds it. A remake addition. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="harbourdef"></a>
### `harbour`: HarbourDef

`HarbourProperty` (0x9c, ctor S 00554900; properties-data.md §2.9), `hp_*`: one record per facing; the id is the orientation stored in maps.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `unknown` | `hp_setName` (`"south west"`). The default is not given in the documents; `"unknown"` as in the siblings. |
| `WaterStreetPositions` | list of: [Position](#position) |  | `hp_setWaterStreetPosition(h, index, x, y)`: four cell offsets, default (0, 0). |
| `ShipPositions` | list of: [Position](#position) |  | `hp_setShipPosition(h, row, col, x, y)` → `[row * 2 + col]`: eight cell offsets, default (0, 0). |
| `GfxName` | text | `unknown` | `hp_setGfxName` (`"dummy"`); default as `Name`. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="sounddef"></a>
### `sound`: SoundDef

`SoundProperty` (0x5c, inline, ctor S 00555a80; properties-data.md §2.9), `sn_*`. Presentation only: not part of the simulation, so not part of the checksum.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Name` | text | `unknown` | `sn_setName` (`FindSoundIdByName` S 00545f70). |
| `FileNames` | list of: text |  | `sn_addFileName`: variants; plain append. |
| `Looping` | `true` or `false` | `false` | `sn_setLooping` (the byte the Ghidra struct calls `playAtHighSpeed`, S 00550bc0). |
| `Type` | [SoundType](#soundtype) | `Sound` | `sn_setType`; default `Sound`. The setter S 00555a10 also clears `Is3D` for music and GUI. |
| `Volume` | whole number | `255` | `sn_setVolume`; default 255. |
| `Priority` | whole number | `0` | `sn_setPriority`. |
| `MinDistance3D` | number | `1` | `sn_set3DMinDistance`; default 1.0. |
| `MinDistance3DScaledSquared` | number | `1` | `+0x58`: `(v * 30)²`, stored by `sn_set3DMinDistance` (S 00555a40); the ctor sets 1.0, not what the setter would give for 1.0. |
| `MaxDistance3D` | number | `1E+09` | `sn_set3DMaxDistance`; default 1e9; never set in the data. |
| `Is3D` | `true` or `false` | `true` | `sn_set3DSound`; default true. |
| `Distance2D` | number | `10` | `sn_set2DDistance`; default 10. |
| `MusicTribe` | key of a tribe, or empty |  | `sn_setMusicTribe`. |
| `Percussion` | `true` or `false` | `false` | `sn_setPercussion`. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="gameconfigdef"></a>
### `config`: GameConfigDef

`GameConfig` (0x60, `PropertiesDb+0x24`, ctor S 00555780; properties-data.md §2.10), `cfg_*`: the game's scalar constants. The registration flag (+0x3c) and the unread +0x4c are left out.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `SettlerSpeed` | number | `0.1` | `cfg_setSettlerSpeed`: cells per tick; default 0.1 (settlers-jobs.md; scaled by sacrifices in S 00663310). |
| `GameSpeed` | number | `0.1` | `cfg_setGameSpeed`: seconds per tick; default 0.1; not set by the data (logic-core.md §3.1). |
| `BorderPattern` | key of a pattern, or empty |  | `cfg_setBorderPattern` (set by `patterns.lua`). |
| `PickupTime` | number | `10` | `cfg_setPickupTime`: ticks; default 10. |
| `DropTime` | number | `10` | `cfg_setDropTime`: ticks; default 10. |
| `BulldozeTime` | number | `10` | `cfg_setBulldozeTime`: ticks; default 10; not read by the original (village-buildings.md §3.3). |
| `ConstructTime` | number | `10` | `cfg_setConstructTime`: ticks of a builder's hammer stroke; default 10. |
| `FishingDistance` | whole number | `3` | `cfg_setFishingDistance`: cells; default 3. |
| `FlagPackageLimit` | whole number | `6` | `cfg_setFlagPackageLimit`: capacity of each stack of a flag; default 6. |
| `CatapultRotationTimeFactor` | number | `10` | `cfg_setCatapultRotationTimeFactor`: ticks per turn step; default 10. |
| `CatapultFlightTimeFactor` | number | `10` | `cfg_setCatapultFlightTimeFactor`: ticks per cell of stone flight; default 10. |
| `SettlerDyingTime` | number | `50` | `cfg_setSettlerDyingTime`: ticks; default 50. |
| `HomeSearchRadius` | whole number | `30` | `+0x30`, no setter: the home search radius, 30 (settlers-jobs.md §6). |
| `SettlerSkeletonDoodad` | key of a doodad, or empty |  | `cfg_setSettlerSkeletonDoodad`. |
| `BowFlightTimeFactor` | number | `1` | `cfg_setBowFlightTimeFactor`: ticks per cell of arrow flight; default 1. |
| `MaxWaterStreetWaterDepth` | whole number | `100` | `cfg_setMaxWaterStreetWaterDepth`; default 100. |
| `ChestDoodad` | key of a doodad, or empty |  | `cfg_setChestDoodadId`. |
| `OpenChestDoodad` | key of a doodad, or empty |  | `cfg_setOpenChestDoodadId`. |
| `SpawnPointUpdateTime` | whole number | `600` | `cfg_setSpawnPointUpdateTime`: ticks; default 600 (logic-core.md §6). |
| `SacrificeGood` | key of a good, or empty |  | `cfg_setSacrificeGoodId`: the good whose cost list `sf_addCost` extends (§3.2); its only reader is that binding. |
| `IdleOutsideDelay` | whole number | `600` | `+0x58`, no setter: the idle-outside delay, 600 ticks (settlers-jobs.md §6). |
| `ChestOwningTime` | whole number | `3000` | `cfg_setChestOwningTime`: ticks; default 3000; not set by the data (logic-core.md §6). |
| `Gatherers` | [GathererLimitsSection](#gathererlimitssection) |  | The gatherers' constants the executable keeps in its code (settlers-jobs.md), its values as defaults: left out of the registry checksum while they are the executable's. |
| `Settlers` | [SettlerLimitsSection](#settlerlimitssection) |  | The settlers' and homes' constants of the executable (settlers-jobs.md §6), its values as defaults. |
| `Buildings` | [BuildingTimingsSection](#buildingtimingssection) |  | The buildings' timings of the executable (village-buildings.md §3.2), its values as defaults. |
| `Animals` | [AnimalScheduleSection](#animalschedulesection) |  | The animals' shared constants of the executable (map-resources.md §3.10), its values as defaults; an animal type's own are `AnimalDef.Limits`. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="militaryconfigdef"></a>
### `config`: MilitaryConfigDef

`MilitaryConfig` (0x120, `PropertiesDb+0x5c`, ctor S 00554380; properties-data.md §2.10), `mi_*`; use in military.md §2.2. The unread +0x108 (20) and the registration flag are left out.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `SoldierKinds` | list of: [SoldierKindTable](#soldierkindtable) |  | The soldier tables per kind (`[0]` sword, `[1]` bow), filled by `mi_setSoldierId` (§3.3); a mod's soldier kind (core.game's `military.soldierKind`) adds its table at its number (`SoldierKinds.Add`, then `MilitaryConfigDef.SetSoldier`). |
| `RegenerationRate` | whole number | `0` | `mi_setRegenerationRate`. The original's ctor does not initialise it; `military.lua` sets 100. The remake starts at 0. Readers: `Hitpoints::Update` S 0055b910, `SettlerSpawn::Update` S 00564780, `Livepoints::UpdateRegeneration` S 0065dbc0. |
| `WaitForTacticTime` | whole number | `100` | `mi_setWaitForTacticTime`; default 100. |
| `ActionsInFightDelayTime` | whole number | `300` | `mi_setActionsInFightDelayTime`; default 300. |
| `HealthExchangeDistance` | whole number | `200` | `mi_setHealthExchangeDistance`; default 200. |
| `Limits` | [MilitaryLimitsSection](#militarylimitssection) |  | The military's constants the executable keeps in its code (military.md §3), with its values as defaults: left out of the registry checksum while they are the executable's. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="shipconfigdef"></a>
### `config`: ShipConfigDef

`ShipConfig` (0x30, `PropertiesDb+0x68`, ctor S 005556c0; properties-data.md §2.10), `sh_*`; use in navy-and-military.md. The registration flag (+0x00) is left out.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Speed` | per tribe (`key="…"`): number |  | `sh_setSpeed(tribe, v)`: [known] hex cells per simulation tick, keyed by the owner's tribe (`player+0x44`), times the owner's sacrifice ship-speed factor (`SacrificeModifiers::GetShipSpeed` S 006632d0, `effective[9]`); the step rate is `1 / (hexDistance / speed)` computed in x87 with the distance as double (`NMovement::Base::BeginStep` S 007728d0), advanced once per tick (`Interpolator::Advance` S 00774a10 via `NNavy::Ship::Update` S 005bb500). A missing key hits `_invalid_parameter_noinfo` in `GetSpeed` S 005554d0. |
| `Size` | whole number | `1` | `sh_setSize`; default 1. |
| `ConstructTime` | number | `50` | `sh_setConstructTime`; default 50. |
| `StockLimit` | whole number | `12` | `sh_setStockLimit`; default 12. |
| `WaitTime` | whole number | `40` | `sh_setWaitTime`: ticks; default 40. |
| `SinkingTime` | whole number | `30` | `sh_setSinkingTime`: ticks; default 30. |
| `ExpeditionBuilding` | per tribe (`key="…"`): key of a building, or empty |  | `sh_setExpeditionBuilding(tribe, b)`; the tribe key must exist (`GetExpeditionBuilding` S 00555510). |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="shiptypedef"></a>
### `config`: ShipTypeDef

A ship type of a mod (core.game's ship types, docs/remake/mods.md §14.6): an entry of the `config` kind of this type, whose values are a ship configuration's (`ShipConfigDef`: the speed per tribe, the cargo, the wait at a harbour, the sinking and construction times, the expedition's building), usually written from the base type's converted values (`<Config key="fleet.cog" type="ShipTypeDef" parent="ship" StockLimit="20"/>`). The base game's one type is the `ship` entry itself, so the base registry and its checksum do not change; a match's ships of a mod's type carry it (core.game's `Ship.Type`).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Shipyards` | list of: key of a building, or empty |  | The shipyards (building types) whose ships are of this type; a shipyard no type names builds the base type. One shipyard builds one type. |
| `Speed` | per tribe (`key="…"`): number |  | `sh_setSpeed(tribe, v)`: [known] hex cells per simulation tick, keyed by the owner's tribe (`player+0x44`), times the owner's sacrifice ship-speed factor (`SacrificeModifiers::GetShipSpeed` S 006632d0, `effective[9]`); the step rate is `1 / (hexDistance / speed)` computed in x87 with the distance as double (`NMovement::Base::BeginStep` S 007728d0), advanced once per tick (`Interpolator::Advance` S 00774a10 via `NNavy::Ship::Update` S 005bb500). A missing key hits `_invalid_parameter_noinfo` in `GetSpeed` S 005554d0. |
| `Size` | whole number | `1` | `sh_setSize`; default 1. |
| `ConstructTime` | number | `50` | `sh_setConstructTime`; default 50. |
| `StockLimit` | whole number | `12` | `sh_setStockLimit`; default 12. |
| `WaitTime` | whole number | `40` | `sh_setWaitTime`: ticks; default 40. |
| `SinkingTime` | whole number | `30` | `sh_setSinkingTime`: ticks; default 30. |
| `ExpeditionBuilding` | per tribe (`key="…"`): key of a building, or empty |  | `sh_setExpeditionBuilding(tribe, b)`; the tribe key must exist (`GetExpeditionBuilding` S 00555510). |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="signtabledef"></a>
### `config`: SignTableDef

The sign table (`PropertiesDb+0x4c`, `ai::properties::SignDoodadTable`; properties-data.md §2.10, §3.10), `si_addSignDoodadId(good, threshold, doodad)` S 0054cc80 → S 005574f0: per good a list of {threshold, doodad} kept sorted by threshold. The registration flag is left out.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Goods` | list of: [SignList](#signlist) |  | One list per good, in the order the goods were first named. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

<a id="componentsectiondef"></a>
### `componentSection`: ComponentSectionDef

A component's panel section written as data (mods.md §14.4, architecture §6 "Bindings"): the entry of the kind `componentSection` whose key is the component's name gives the section's title and its rows, each row an element named by its kind whose attributes bind to the component's values. It shows in place of the rows the state's `IInspectable` describes, so a component needs no code for its section, and a mod restyles or changes another mod's section with an `<Update kind="componentSection" key="…">`. Only the info box reads it: the kind is left out of the registry checksum. `<ComponentSection key="brewery.yeast" Title="!YEAST"> <Rows> <Text text="{Yeast} / {limit}"/> <Bar label="!YEAST_STOCK" value="{Yeast}" max="{limit}"/> <Good good="weissbeer" count="{Yeast}"/> <Button text="!EMPTY" action="1" if="{Yeast}"/> </Rows> </ComponentSection>` The rows (`ComponentSections` evaluates them): `Text``text`: a line (`ComponentText`); `Bar``value`, `max` and an optional `label`: a value of a maximum as a bar (`ComponentBar`); `Good``good` and `count`: a good's picture and a count (`ComponentGood`); the good is a key or a binding to a registry entry, a reference or a key; `Button``text` and `action` (a number): a button that sends the component's command with the action (`ComponentButton`, the type's `IComponentType.Validate` and `IComponentType.Execute`). Every row takes `if` and `unless`: a binding the row shows only when it is (not) true (a number other than 0, `true`, a text other than empty, `0` and `false`, any entry). `{Name}` is a binding: a public property of the state (the name as written) or else a parameter of the component's use (`<Component use="brewery.yeast" limit="6"/>`: `{limit}`, without case). A number attribute is one binding or a number; a text attribute is a text key as it is, or a text with bindings filled in. A binding that names nothing stays as written (`{Yeast}`), a number from it is 0.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Title` | text |  | The section's headline, a text key or a text with bindings; empty for none. |
| `Rows` | list of uses, each named by its element |  | The rows top to bottom, each a use named by its kind (`Text`, `Bar`, `Good`, `Button`) with its attributes as parameters. |
| `Components` | list of: a use of code by name: `use="…"` with its parameters |  | The components of the type by name (mods.md §14.2), in their written order: each a use of a component type (`IComponentType`, registered by name; `<Components><Component use="brewery.yeast" limit="6"/></Components>`) with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every type of the original, whose canonical form it leaves as it was. |
| `Attached` | list of: [attached section](#attached-sections) |  | The typed sections code attached (`AttachedSection`), in the order they were added. The canonical form writes them under the name `Components` (`CanonicalNameAttribute`), which keeps the base records' canonical form and the base game's registry checksum. |

## Attached sections

Items of any definition's `Attached` list, each with its class in `type`: `<Attached><Add type="AiGoodRolesDef" …/></Attached>`.

<a id="aigoodrolesdef"></a>
### AiGoodRolesDef

The goods the computer player's economy rules name by a literal good id in the original's code (ai-player.md §3.2, §3.9). The remake keeps no such special cases: each comparison is a role flag on the good, attached by core.game's data stage (`AiGoodRolesDef.AttachOriginalRoles`), so a mod can give a role to another good or take it away. `AiGoodRolesDef.Timber`: `wood` 0xcd6ec133 in `AiTribe_FindMode1ProducerOfResourceCD6EC133` S 0059f9d0 (CellClearing's woodcutter), `AiTribe_FindBuildingPlantingResourceCD6EC133` S 0059f6f0 (the forester) and `DestructionSystem::CanDemolishBuilding` S 0058dae0 (the last woodcutter of a cell with a forester stays). `AiGoodRolesDef.Stone`: `stone` 0x55e952d3 in `AiTribe_FindMode1ProducerOfResource55E952D3` S 0059fa60 (CellClearing's stone gatherer) and `FoodArrangement::Activate` S 0058cc60 (the stone mine). `AiGoodRolesDef.Fish`: `fish` 0x4012e5a3 in `AiTribe_FindMode3ProducerOfResource4012E5A3` S 0059fb80 (ProductionControl's controllable fisher product). `AiGoodRolesDef.Ship`: `ship` 0x1d66b4ae in `ShipConstruction::Update` S 005a5d00 and its order callback S 005a59d0 (the CellFull mark and the free-production test). The roles go by name (`AiRoleNames`, `AiGoodRolesDef.Has`): the four of the original as their flags, a mod's own in `AiGoodRolesDef.Names`.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Names` | list of: text |  | A mod's own roles of the good, by name, beside the original's four flags (empty in the base game). |
| `Timber` | `true` or `false` | `false` | The resource the AI's woodcutters gather and its foresters plant. |
| `Stone` | `true` or `false` | `false` | The resource of the AI's stone gatherers and stone mine. |
| `Fish` | `true` or `false` | `false` | The resource whose working-mode-3 producer's product the production control may switch. |
| `Ship` | `true` or `false` | `false` | The good a shipyard produces, as the ship construction counts it. |

<a id="goodrulesdef"></a>
### GoodRulesDef

The rules the original ties to single goods by comparing a literal good id in the code (tribes-content.md, the table of ids the code names). The remake has no such special cases: each rule is a flag on the good, an attached section the data stage attaches, so a mod can give the rule to another good or take it away. `GoodRulesDef.DoubledByCornSacrifice`: `corn` 0x17626a03 in `SacrificePlayerTableRef::GetEntryWithModifiers` S 00661c50 (the compare at S 00661c6f) → S 00663450; read by core.game's rule `production.productAmount` (`CoreGameProductAmount`, which doubles every farm's product as well). `GoodRulesDef.TimedWhileWorked`: `wood` 0xcd6ec133 in `NMovie::Working::Start` S 0077eda0. `GoodRulesDef.FreeDepositNeedsNoTimer`: `wood` 0xcd6ec133 and `stone` 0x55e952d3 in `FreeResourceSearch::IsTarget` S 00542a30. `GoodRulesDef.StreetCarrier`: `good_helper` 0x7bff15ce in `Street::Update` S 00668e10, S 00668be0 and `SpawnCarrierWithPackage` S 0064d020. `GoodRulesDef.GroundResourceOnWater`: `fish` 0x4012e5a3 in `CanHoldResourceAtCell` S 00674210. `GoodRulesDef.FoundOnBuildableGround`: `water` 0xa9676263 in `GoDigging::PlaceResourceSignAndNotify` S 0077b2f0. `GoodRulesDef.DrawnAsDonkey`: `good_oxen` 0xd4157c5f in `CCharacterMgr::CreateCharacter` S 00695490, `CharacterCarrier::IsDonkey` S 006c8d60 and `CharacterCarrier::GetTypeName` S 006c8db0 (the presentation's rule). core.game's data stage attaches the section to those goods right after the original's property scripts have run (`GoodRulesDef.AttachOriginalRules`), so a converted installation behaves as the original; a mod's later stage can move a rule to another good or take it away.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `DoubledByCornSacrifice` | `true` or `false` | `false` | A product slot holding this good yields twice its amount while the owner's sacrifice modifier flag 12 (`Effect_CornDoubleProduction`) is above 0 (S 00661c50, S 00663450; village-buildings.md §3.7), by core.game's rule `production.productAmount` (`CoreGameProductAmount`, wherever it is made; a mod may replace the rule). |
| `TimedWhileWorked` | `true` or `false` | `false` | A deposit of this good gets a time-to-live of `workDuration + 5` while a worker works it (`NMovie::Working::Start` S 0077eda0; map-resources.md §3.9). |
| `FreeDepositNeedsNoTimer` | `true` or `false` | `false` | The free-deposit search for this (mining) good skips deposits with a running time-to-live (`FreeResourceSearch::IsTarget` S 00542a30; map-resources.md §3.9). |
| `StreetCarrier` | `true` or `false` | `false` | The settler good a street orders for its first carrier and a building sends a ware out with (S 00668e10, S 00668be0, S 0064d020; streets-transport.md §3.7, §3.11). |
| `GroundResourceOnWater` | `true` or `false` | `false` | As a ground resource this good lies on water cells next to the shore and never on land (`CanHoldResourceAtCell` S 00674210; map-resources.md §3.8); every other ground resource lies on mining ground only. |
| `FoundOnBuildableGround` | `true` or `false` | `false` | A scholar digging on a cell with the buildable bit (0x200) finds this good, amount 1, whatever the cell holds (`GoDigging::PlaceResourceSignAndNotify` S 0077b2f0; map-resources.md §3.8 "Geologist"); the first such good in ascending id counts. |
| `DrawnAsDonkey` | `true` or `false` | `false` | A carrier (settler type `Carrier`) of this settler good is drawn as the pack animal, the `<Donkey>` of `settler_config.xml` (the transport ox in the shipped data), instead of a settler of its tribe (`CCharacterMgr::CreateCharacter` S 00695490 → `CreateDonkeyCharacter` S 00694a70; its bounding radius × 0.66, `CCharacter::Init` S 00690760). The Bavarians' second carrier of an upgraded street (streets-transport.md §3.7). |

## Parts

What the fields above are made of.

<a id="goodamount"></a>
### GoodAmount

`{good, amount}` of the original's cost and resource lists and of a building's product slots (properties-data.md §2.3-§2.7). `Good` null is the original's -1, "no record".

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Good` | key of a good, or empty |  |  |
| `Amount` | whole number |  |  |

<a id="goodtype"></a>
### GoodType

`GoodProperty.type` (`Goods.lua`; properties-data.md §2.4).

Values: `Invalid` (-1), `Ware` (0), `Settler` (1), `WareGroup` (2), `EitherGroup` (3).

<a id="settlertype"></a>
### SettlerType

`GoodProperty.settlerType`, Ghidra `ESettlerType` (`Jobs.lua`; properties-data.md §2.4); -1 for goods that are not settlers.

Values: `None` (-1), `Worker` (0), `Constructor` (1), `Carrier` (2), `Soldier` (3), `Specialist` (4), `Npc` (5).

<a id="soldiersection"></a>
### SoldierSection

The soldier fields of a good (properties-data.md §2.4; rules in military.md).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Kind` | whole number | `0` | `gp_setSoldierType`: the number of the soldier's kind (core.game's `military.soldierKind`: the original's 0 sword, 1 bow, a mod's kind from 2 on); default 0. It is the soldier's place in the military table (`MilitaryConfig`, `MilitaryConfigDef.SoldierKinds`), a military building's garrison kind and the fight's counts by kind. The registry checksum keeps its original name. |
| `Reach` | [SoldierReach](#soldierreach) | `OfKind` | How the soldier fights (docs/remake/mods.md §14.6): `Reach="Ranged"` from afar (it shoots projectiles over its `SoldierSection.BowRange`), `Reach="Melee"` at its opponent's side; `SoldierReach.OfKind`, as every good of the original, as its kind does (the bow from afar, the sword at close quarters; a mod's kind by its own flag). It is left out of the registry checksum while it is `SoldierReach.OfKind`. |
| `HitDamage` | whole number | `0` | `gp_setHitDamage`: base damage per strike. |
| `Health` | whole number | `0` | `gp_setHealth`: maximum life points; cached by `mi_setSoldierId` at its call (§3.3). |
| `Armor` | whole number | `0` | `gp_setArmor`: subtracted from every hit taken. |
| `AttackWaitTime` | whole number | `0` | `gp_setAttackWaitTime`: ticks of pause after a strike. |
| `BlockingChance` | whole number | `0` | `gp_setBlockingChance`: percent (military.md §3.7). |
| `AttackTime` | whole number | `17` | `gp_setAttackTime`: ticks of a strike; default 17. |
| `BowRange` | whole number | `6` | `gp_setBowRange`: cells; default 6. |
| `HitTimes` | list of: whole number |  | `gp_addHitTime`: ticks within the strike at which a hit lands (`HasHitTimeInRange` S 00554ae0); plain append. |
| `ProjectileType` | [ProjectileType](#projectiletype) | `None` | `gp_setProjectileType` (`Bow::Shoot` S 0065f270); default none. |

<a id="goodaisection"></a>
### GoodAiSection

The computer player's fields of a good (properties-data.md §2.4; ai-player.md).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Priority` | per tribe (`key="…"`): whole number |  | `gp_setAiPriority(good, tribe, weight)`: build-score multiplier (`GetAiPriority` S 00554bc0). |
| `RandomValue` | whole number | `0` | `gp_setAiRandomValue`: weight when the AI instantiates one member of a group need (S 005943c0). |
| `NeedsCosts` | `true` or `false` | `true` | `aiNeedsCosts`: cleared by `gp_setAINoNeedForCosts(good)`; when false the AI does not plan the good's inputs. |

<a id="productionsection"></a>
### ProductionSection

What the building's worker does (properties-data.md §2.5; village-buildings.md §3.7).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Product` | [GoodAmount](#goodamount) |  | `bp_setGoods(b, good, n)`: product slot 0 and the units per cycle; its good's `Costs` is the building's recipe. Default `{-1, 0}` (S 00552c00). |
| `SecondProduct` | [GoodAmount](#goodamount) |  | `bp_setSecondGoods(b, good, n)`: product slot 1 (only `goatBreeder`: goat 1 + milk 1). |
| `WorkingMode` | [BuildingWorkingMode](#buildingworkingmode) | `Producing` | `bp_setWorkingMode`; default `Producing` (6). |
| `Behaviour` | a use of code by name: `use="…"` with its parameters |  | The work behaviour the worker runs, by its registered name and with the parameters and children it reads (docs/remake/mods.md §14.1; core.game's `IWorkBehaviour`): `<Behaviour use="mymod.saltWork" workTicks="3500"/>`, or core.game's step list `<Behaviour use="work.steps"><Find shore="radius"/>…</Behaviour>`. An empty use: the base behaviour of `ProductionSection.WorkingMode` (core.game's data stage writes its name here, `WorkBehaviourNames.WriteBaseNames`). Not in the original's data: left out of the registry checksum while empty. |
| `Cycle` | a use of code by name: `use="…"` with its parameters |  | The production cycle the building runs, by its registered name (core.game's `IProductionCycle`, registry `SlotRegistries.ProductionCycle`): whether its worker can start a cycle, what the start takes, how long it runs and what its end delivers (`<Cycle use="mymod.brewery"/>`). An empty use (the original's data) runs the base game's choice: the soldier training (`village.training`) for a type that trains soldiers (`MilitarySection.Casern`), the production (`village.production`) for every other. A remake field: left out of the registry checksum while empty. |
| `Recipe` | list of: [GoodAmount](#goodamount) |  | The building's own recipe, in place of its product's costs (`<Recipe><Item Good="water" Amount="1"/></Recipe>`): the goods its input stock asks the carriers for and its panel shows. The original has none (every building's recipe is its product's `gp_addCost` list): empty, and then left out of the registry checksum. Read it through `ProductionSection.Inputs`. |
| `WorkingRadius` | whole number | `4` | `bp_setWorkingRadius`: the worker's search radius in cells (the binding truncates a float); default 4. |
| `Worker` | key of a good, or empty |  | `bp_setWorker`: the profession employed. |
| `WorkerLimit` | whole number | `1` | `bp_setWorkerLimit`: workers employed; default 1. |
| `StockLimit` | whole number | `-1` | `bp_setStockLimit`: units per input / output good kept; default -1. |
| `ProductionTime` | number | `0` | `bp_setProductionTime`: work ticks per cycle (single precision). |
| `RestTime` | whole number | `0` | `bp_setRestTime`: base of the pause between cycles, ticks. |
| `PlantingDeposit` | key of a deposit, or empty |  | `bp_setPlantingDeposit`: what a forester or farmer plants. |
| `ProducedSettler` | an entry as `kind:key`, or empty |  | `bp_setProducedSettler`: a good (mode 4) or an animal (mode 10); a tagged reference. |
| `IgnoreGoodCosts` | `true` or `false` | `false` | `bp_setIgnoreGoodCosts`: the product's recipe is not requested as input. |
| `Productivity` | `true` or `false` | `true` | `productivity`: cleared by `bp_setNoProductivity(b)`; no productivity statistic when false. |
| `ArrangementValue` | number | `-1` | `bp_setArrangementValue`: default goods-distribution weight; -1 = not in the distribution. |
| `ArrangementLocked` | `true` or `false` | `false` | `bp_setArrangementLocked` (`BuildingProperty+0xf2`, ctor default false): [known] UI only. A locked building type gets no row (icon and slider) in the goods-distribution panel (`GoodArrangementGroup::IsEntryUnlocked` S 005c0fd0 ← `GoodArrangementPanel::ShowGoodDistribution` S 006413c0) and does not count towards the "more than one adjustable consumer" rule that shows a ware-group button (`CountUnlockedEntries` S 005c1000 ← `RefreshWaregroupButtons` S 006410e0). Its weight stays in the distribution; no simulation code reads it. |

<a id="constructionsection"></a>
### ConstructionSection

Construction and the settlers' standing points (properties-data.md §2.5).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `FrameCost` | list of: [GoodAmount](#goodamount) |  | `bp_addFrameCost`: materials of construction phase 1 (scaffold); merging append. |
| `Cost` | list of: [GoodAmount](#goodamount) |  | `bp_addCost`: materials of phase 2; merging append. `GetAllCosts` S 00553460 = frame cost + cost. |
| `ConstructionTime` | whole number | `500` | `bp_setConstructionTime`; default 500; -1 = cannot be built by the player (`> 0` = constructible, S 00534f40). |
| `ConstructionPositions` | per tribe (`key="…"`): list of: [Position](#position) |  | `bp_setConstructionPosition(b, tribe, i, x, y)`: builder standing points per tribe; the vector grows to `i + 1` (S 00553a50), coordinates are whole numbers. |
| `IdlePositions` | per tribe (`key="…"`): list of: [Position](#position) |  | `bp_setIdlePosition(b, tribe, i, x, y)`: idle spots per tribe (S 00553af0). |
| `DoorOffsetDirection` | per tribe (`key="…"`): whole number |  | `bp_setDoorOffsetDirection(b, tribe, dir)`: extra step direction to the door per tribe (`DoorOffsetWest` 3, `NorthWest` 4, `NorthEast` 5; readers S 0055cdd0, S 0055ce20). |

<a id="militarysection"></a>
### MilitarySection

Territory, garrison and catapult fields (properties-data.md §2.5; military.md).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `TerritoryRange` | whole number | `0` | `bp_setTerritoryRange`: cells of territory (9 / 10 / 11 guard house / tower / fortress). |
| `SoldierLimit` | whole number | `0` | `bp_setSoldierLimit`: garrison size. |
| `ExploreRadius` | whole number | `0` | `bp_setExploreRadius`: fog-of-war radius in cells. |
| `Catapult` | `true` or `false` | `false` | `bp_setCatapult`. |
| `CatapultDamage` | whole number | `0` | `bp_setCatapultDamage`: copied into the projectile (`SetSourceCatapult` S 00572de0). |
| `Casern` | `true` or `false` | `false` | `bp_setCasern`: trains soldiers (castle, barracks). |
| `TerritoryBuilding` | `true` or `false` | `false` | `bp_setTerritoryBuilding`: owns territory; listed with the military buildings. |
| `Upgrade` | key of a building, or empty |  | `bp_setUpgrade`: guard house → tower → fortress. |
| `Garrison` | a use of code by name: `use="…"` with its parameters |  | The garrison policy the type runs (core.game's `IGarrisonPolicy`, registry `garrisonPolicy`), with its parameters: `<Garrison use="garrisonslots.slots"/>`. Empty (the original's data) runs `garrison.original`. A remake field: the original has one garrison model. |

<a id="buildingaisection"></a>
### BuildingAiSection

The computer player's fields of a building (properties-data.md §2.5).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Threat` | whole number | `0` | `bp_setAiThreat`: military threat value. |
| `Score` | whole number | `20` | `bp_setAiScore`: value of owning one; default 20. |

<a id="placementsection"></a>
### PlacementSection

Where a type may be placed beyond the original's site check (mods.md §14.1): rules by name with parameters, each an `IPlacementRule` registered under `SlotUse.Use`, run by the site check after the original's tests (`GameQuery.CanPlaceBuildingTypeAt`) and shown by build mode. The original has none.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Rules` | list of: a use of code by name: `use="…"` with its parameters |  | The rules, all of which must allow a site: `<Rule use="placement.nearWater" distance="6"/>`. |

<a id="rgba"></a>
### Rgba

A colour of four bytes (`pa_setMiniMapColor`: r, g, b, 255).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `R` | whole number |  |  |
| `G` | whole number |  |  |
| `B` | whole number |  |  |
| `A` | whole number |  |  |

<a id="doodadtype"></a>
### DoodadType

`DoodadProperty.type` (`doodad_Type_*`; properties-data.md §2.6).

Values: `Landscape` (0), `Sign` (1).

<a id="animallimitssection"></a>
### AnimalLimitsSection

An animal type's constants of the executable (map-resources.md §3.10; docs/remake/mod-api.md M1, "defaults as data"): the step costs its path search adds to a free walk's (`NResources::Path::GetStepCost` S 00543490) and its roaming (S 005439b0, S 005420c0), each field's initial value the original's. A mod's animal starts from them (`<Animal key="boar" parent="deer"><Limits StreetStepCost="0"/></Animal>`).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `MiningStepCost` | whole number | `4` | Added for a cell with the mining bit (S 00543490); default 4. |
| `StreetStepCost` | whole number | `2` | Added for a cell with a street (S 00543490); default 2. |
| `OccupiedStepCost` | whole number | `2` | Added for a cell another animal stands on (S 00543490); default 2. |
| `FlagStepCost` | whole number | `2` | For an animal that avoids buildings (`AnimalDef.AvoidBuildings`): added for a cell with a flag (S 00543490); default 2. |
| `BareStreetStepCost` | whole number | `4` | For an animal that avoids buildings: added for a street cell without a flag (S 00543490); default 4. |
| `BuildingStepCost` | whole number | `10` | For an animal that avoids buildings: added per building within `AnimalLimitsSection.BuildingStepRadius` of the cell (S 00543490); default 10. |
| `BuildingStepRadius` | whole number | `1` | The radius of the spiral `AnimalLimitsSection.BuildingStepCost` counts buildings in (S 00543490); default 1. |
| `RoamBuildingRadius` | whole number | `2` | For an animal that avoids buildings: a roam target needs no building within this radius (`VisitCell` S 005439b0); default 2. |
| `RoamRetryTicks` | whole number | `100` | The idle ticks of an animal whose roam search found no target before it tries again (`Animal::Update` S 005420c0); default 100. |

<a id="spawntype"></a>
### SpawnType

`SpRecord.type` (`SpawnType_*`; properties-data.md §2.6): -1 creates nothing.

Values: `None` (-1), `Resource` (0), `Animal` (1).

<a id="sacrificeeffect"></a>
### SacrificeEffect

One effect of a sacrifice, `sf_addEffect(id, type, arg1, arg2, value)` (properties-data.md §2.7, §3.9): the original's 16 bytes `{type, arg1, arg2, threshold}`, the threshold being the fifth argument read as a float and truncated (S 0054f670). For `FunctionGoodExchange` (1001) `arg1` is a good id; `Good` holds it as a reference, so it resolves like every other one and a mod can name a good by key.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Type` | [SacrificeEffectType](#sacrificeeffecttype) |  |  |
| `Arg1` | whole number |  |  |
| `Arg2` | whole number |  |  |
| `Threshold` | whole number |  |  |
| `Good` | key of a good, or empty |  |  |

<a id="sacrificetarget"></a>
### SacrificeTarget

`SacrificeProperty.target` (`Target_*`; properties-data.md §2.7).

Values: `Owner` (0), `Enemies` (1).

<a id="sacrificecategory"></a>
### SacrificeCategory

`SacrificeProperty.category` (`SacrificeCategory_*`; properties-data.md §2.7): the AI's trigger class.

Values: `Economic` (0), `Military` (1), `Navy` (2), `Fight` (3), `Exchange` (4).

<a id="aimilitarymode"></a>
### AiMilitaryMode

`AiProperty.militaryMode` (`AI_MilitaryMode_*`; properties-data.md §2.8).

Values: `Safe` (0), `Normal` (1), `Aggressive` (2).

<a id="aibattlesection"></a>
### AiBattleSection

The battle evaluation of an AI profile (properties-data.md §2.8).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Factors` | list of: number |  | `ai_setFactor(ai, battleMode, valueOf, v)` → `[battleMode * 2 + valueOf]` (`AI_BattleMode_Attack` 0 / `Defense` 1; `AI_BattleValueOf_Own` 0 / `Enemy` 1; reader S 00555d10); default 0. |
| `BattleCalcRatio` | list of: number |  | `ai_setBattleCalcRatio(ai, a, b, c)`; default 0.5, 0.3, 0.2; never set in the data. |
| `RetreatChance` | whole number | `50` | `ai_setRetreatChance`: percent; default 50. |
| `DestroyLostBuildingChance` | whole number | `50` | `ai_setDestroyLostBuildingChance`: percent; default 50. |
| `SwordBowRatio` | number | `0.5` | `ai_setSwordBowRatio`; default 0.5; never set in the data. |

<a id="aicatapultsection"></a>
### AiCatapultSection

The catapult rules of an AI profile (properties-data.md §2.8).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Enabled` | `true` or `false` | `true` | `ai_enableCatapults`; default true. |
| `ConstructRating` | number | `600` | `ai_setConstructCatapultRating`; default 600. |
| `EnemyThreatFactor` | number | `2` | `ai_setCatapultEnemyThreatFactor`; default 2. |
| `FriendThreatFactor` | number | `2` | `ai_setCatapultFriendThreatFactor`; default 2. |
| `AttackFailedFactor` | number | `10` | `ai_setCatapultAttackFailedFactor`; default 10. |
| `BuildDecreaseFactor` | number | `1` | `ai_setBuildCatapultDecreaseFactor`; default 1. |
| `ConstructionTime` | whole number | `3000` | `ai_setCatapultConstructionTime`: ticks; default 3000. |

<a id="aiattacklimitersection"></a>
### AiAttackLimiterSection

The attack limiter of an AI profile (properties-data.md §2.8): all 0 by default.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Delay` | whole number | `0` | `ai_setAttackLimiterDelay`: ticks. |
| `DelayRandom` | whole number | `0` | `ai_setAttackLimiterDelayRandom`: ticks. |
| `AttackCount` | whole number | `0` | `ai_setAttackLimiterAttackCount`. |
| `AttackCountRandom` | whole number | `0` | `ai_setAttackLimiterAttackCountRandom`. |

<a id="aispecialsection"></a>
### AiSpecialSection

The five `ai_setSpecial*` keys (properties-data.md §2.8): registered but never called by the shipped scripts.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `AttackMinFactor` | number | `0.1` | `ai_setSpecialAttackMinFactor`; default 0.1. |
| `AttackRandomValue` | whole number | `90` | `ai_setSpecialAttackRandomValue`; default 90. |
| `AttackBestChance` | number | `0.1` | `ai_setSpecialAttackBestChance`; default 0.1. |
| `DefenseFactor` | number | `0.1` | `ai_setSpecialDefenseFactor`; default 0.1. |
| `DefenseRandomValue` | whole number | `50` | `ai_setSpecialDefenseRandomValue`; default 50. |

<a id="aisacrificesection"></a>
### AiSacrificeSection

The sacrifice planning of an AI profile (properties-data.md §2.8).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `StartTime` | number | `3.4028235E+38` | `ai_setSacrificesStartTime`; default FLT_MAX (never). |
| `Limit` | whole number | `1` | `ai_setSacrificesLimit`; default 1. |
| `Favorites` | list of: [FavoriteSacrifice](#favoritesacrifice) |  | `ai_addFavoritSacrifice(ai, sacrifice, weight)`: plain append; `GetFavoriteSacrificeWeight` S 00555d60 returns the weight of the first match or 0. |

<a id="aiperiodssection"></a>
### AiPeriodsSection

The periods of a computer player's work in ticks (docs/remake/mod-api.md M1, "defaults as data"): each runs on the player's ticks `t` with `t % period == 0` (`t` the match tick plus five per slot, as the original staggers the players), each default the executable's constant at the address its field names. 0 turns the work off.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Arrangement` | whole number | `13` | The needs' arrangement (`NeedsArrangement`), a row of `Player::Update` S 00582af0; default 13. |
| `Selection` | whole number | `17` | The selection of the next construction (`NeedsConstruction`), S 00582af0; default 17. |
| `NeedCreation` | whole number | `47` | The needs' creation (the build order, `AiBuildOrderSection`), S 00582af0; default 47. |
| `Sacrifices` | whole number | `647` | The sacrifice manager, S 00582af0; default 647. |
| `ExpansionTarget` | whole number | `23` | The resource system's expansion target, S 00582af0; default 23. |
| `Conquered` | whole number | `1323` | The conquered continents' rebuild (`ConqueredContinents::Rebuild` S 0058b600), S 00582af0; default 1323. |
| `LockSmith` | whole number | `337` | The lock smith, S 00582af0; default 337. |
| `Arrangements` | whole number | `643` | The food and goods arrangements, S 00582af0; default 643. |
| `ProductionControl` | whole number | `67` | The production control, S 00582af0; default 67. |
| `CellFullMarks` | whole number | `37` | The cells' full marks expiring, `CellSystem::Update` S 0058aac0; default 37. |
| `CellExpansion` | whole number | `19` | The cells' expansion, S 0058aac0; default 19. |
| `DepotCreation` | whole number | `1423` | The cells' depot creation, S 0058aac0; default 1423. |
| `Validator` | whole number | `5` | The cells' validator, S 0058aac0; default 5. |
| `Clearing` | whole number | `53` | The cells' clearing, S 0058aac0; default 53. |
| `MilitaryCreation` | whole number | `311` | The military building creation, the military system's update S 00585380; default 311. |
| `Allocation` | whole number | `53` | The military settings (allocation), S 00585380; default 53. |
| `AttackSystem` | whole number | `141` | The attack system, S 00585380; default 141. |
| `Soldiers` | whole number | `409` | The soldier management, S 00585380; default 409. |
| `Catapults` | whole number | `5` | The catapults, S 00585380; default 5. |
| `CatapultProduction` | whole number | `141` | The catapult production switch, S 00585380; default 141. |
| `Weapons` | whole number | `631` | The weapon production, S 00585380; default 631. |
| `Coins` | whole number | `647` | The coin production, S 00585380; default 647. |
| `Upgrade` | whole number | `37` | The military upgrade, S 00585380; default 37. |
| `Casern` | whole number | `3` | The casern, S 00585380; default 3. |
| `AttackWatches` | whole number | `127` | The attack watches, S 00585380; default 127. |
| `Limiter` | whole number | `53` | The military limiter, S 00585380; default 53. |
| `Construction` | whole number | `50` | The construction system's building step, its update S 00592210; default 50. |
| `ConstructionBackoffReset` | whole number | `600` | The construction system's back-off reset, S 00592210; default 600. |
| `Streets` | whole number | `7` | The street construction, S 00592210; default 7. |
| `StreetOptimizer` | whole number | `67` | The street optimiser, S 00592210; default 67. |
| `RouteOptimizer` | whole number | `37` | The route optimiser, S 00592210; default 37. |
| `Forester` | whole number | `3` | The forester construction, S 00592210; default 3. |
| `Ships` | whole number | `673` | The ship construction, S 00592210; default 673. |
| `SacrificeSite` | whole number | `389` | The sacrifice site construction, S 00592210; default 389. |
| `Expansion` | whole number | `29` | The expansion system, its update S 00590fd0; default 29. |
| `ShipRoutes` | whole number | `211` | The expedition's ship routes, S 00590fd0; default 211. |
| `Demolition` | whole number | `41` | The destruction system's demolition of one building, its update S 0058de80; default 41. |
| `CellDemolition` | whole number | `59` | The destruction system's pass over the cells (on a tick the demolition did not take), S 0058de80; default 59. |

<a id="aibuildordersection"></a>
### AiBuildOrderSection

The needs' build-order stages of a computer player (`NeedCreation::Update` S 0058d370, docs/remake/mod-api.md M1): the game seconds after which a stage's needs are added. Stage 1 (the construction goods) comes at the first update after the start; stage 2 (the soldiers' inputs and the casern) after `AiBuildOrderSection.SecondStageAfter` once every construction good is produced; stage 3 (the second carrier's inputs) at `AiBuildOrderSection.ThirdStageAfter`; stage 4 (the coins) after `AiBuildOrderSection.FourthStageAfter`; the construction goods are restocked after `AiBuildOrderSection.RestockPeriod`, then after each doubling of it.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `SecondStageAfter` | number | `300` | Stage 2 comes when the game time is above this (S 0058d370); default 300. |
| `ThirdStageAfter` | number | `800` | Stage 3 comes when the game time reaches this (S 0058d370); default 800. |
| `FourthStageAfter` | number | `1200` | Stage 4 comes when the game time is above this (S 0058d370); default 1200. |
| `RestockPeriod` | number | `600` | The first restock of the construction goods comes when the game time is above this, each next one above twice the last (S 0058d370: `PeriodMultiplier · 600 < now`); default 600, 0 or more. |

<a id="aiorderssection"></a>
### AiOrdersSection

The construction requests of a computer player's order owners (docs/remake/mod-api.md M1, "defaults as data"): the priority each module's request carries (a request scores `(now − timestamp) · priority`, `ConsiderNeedRequest` S 00592070: 0 never wins) and the radius of a request by position; each default the executable's constant at the address its field names.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `DepotPriority` | whole number | `15` | A cell's depot (`CellDepotCreation::Update` S 0059e4c0); default 15. |
| `ClearingPriority` | whole number | `10` | A cell's woodcutter or stone gatherer (`CellClearing::Update` S 0059d500); default 10. |
| `ForesterPriority` | whole number | `50` | A cell's forester (`ForesterConstruction::Update` S 005a41d0); default 50. |
| `ShipyardPriority` | whole number | `10` | A shipyard at a harbour (`ShipConstruction` S 005a5d00); default 10. |
| `ShipyardRadius` | whole number | `16` | The radius around the harbour flag a shipyard is sought in (S 005a5d00, constant 0x10); default 16. |
| `NeedsPriority` | whole number | `10` | The producer of a need in its cell (`NeedsConstruction::TryStartRequest` S 00593070); default 10. |
| `CatapultPriority` | whole number | `20` | The catapult building (`InitAtPos(…, 8, type, 0x14)` at S 00599220); default 20. |
| `CatapultRadius` | whole number | `8` | The radius around the best low-res cell the catapult building is sought in (S 00599220); default 8. |
| `CasernPriority` | whole number | `30` | The casern (`InitAtCell(…, 0x1e)` at `NAI::Casern::UpdateBestPosition` S 00598110); default 30. |
| `MilitaryPriority` | whole number | `20` | A military building of the expansion (`MilitaryBuildingCreation`, `PUSH 0x14` at S 0059ad37, S 0059a0fd, S 0059a129); default 20. |
| `MilitaryTargetRadius` | whole number | `12` | The radius of a military site found towards the expansion's target (`MilitaryBuildingCreation::Update` S 0059abb0, `PUSH 0xc` at S 0059ad64); default 12. A radius of 16 makes the request a cell order (`IssueConstructionOrder` S 0059a0b0 compares with 16). |
| `MilitaryFreeRadius` | whole number | `20` | The radius of a military site found without a target (S 0059abb0, `PUSH 0x14` at S 0059acfd); default 20; 16 makes a cell order as for `AiOrdersSection.MilitaryTargetRadius`. |

<a id="ailimitssection"></a>
### AiLimitsSection

The limits inside a computer player's tasks (docs/remake/mod-api.md M1, "defaults as data"): the stocks its modules wait for, the counts and distances they compare with and the bounds of its searches; each default the executable's constant at the address its field names. The weights of its scoring formulas stay in the formulas' code.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `ToolStock` | whole number | `10` | The worker tools in stock the cells' clearing, the catapults and the casern need before they order anything (`NAI_IsCountBelow10` S 00582f00, from S 0059d500, S 00599220, S 00598110); default 10. |
| `StockMargin` | whole number | `40` | What a good's stock must reach above a caller's margin to count as stocked (`Player::IsGoodStockBelowMargin` S 005824d0: `margin + 0x28`, halved while a cell holds a producer of the good); default 40. |
| `FreeToolStock` | whole number | `20` | The tool stock below which the lock smith makes its tool need and keeps the tool producer on (S 0058d130, constant 0x14); default 20. |
| `CellNeeds` | whole number | `19` | The needs a cell takes beyond which only needs with fields join it (`Cell::CanAcceptNeed` S 00594a20: more than 19 refused); default 19. |
| `ClearingProducers` | whole number | `2` | The producers of a resource a cell may have before the clearing orders no more (`CellClearing::Update` S 0059d500: `n < 2`); default 2. |
| `ClearingAmountPerProducer` | whole number | `5` | The resource amount each producer in the cell takes before the clearing orders another (S 0059d500: `A > 5n`); default 5. |
| `ClearingTimberExtra` | whole number | `5` | The amount beyond that a woodcutter needs, the stone gatherer coming first (S 0059d500: `A > 5n + 5`); default 5. |
| `ForesterStock` | whole number | `40` | The stock of the forester's frame good and its input together from which the foresters' amount is low (`ForesterConstruction::Update` S 005a41d0: `39 < sum`); default 40. |
| `ForesterLowAmount` | whole number | `10` | The cell's amount of wood below which a forester is ordered and above which its foresters stop, while the stock reaches `AiLimitsSection.ForesterStock` (S 005a41d0); default 10. |
| `ForesterHighAmount` | whole number | `40` | The same amount while the stock is below `AiLimitsSection.ForesterStock` (S 005a41d0); default 40. |
| `TrainingMargin` | whole number | `20` | The margin a switched-off training slot's inputs need beyond `AiLimitsSection.StockMargin` before the slot trains again (`NAI::SoldierCreation::ShouldEnableSlot` S 00599780; a slot that is on needs none); default 20. |
| `CasernSpacing` | whole number | `25` | The distance from the player's other caserns within which a cell gets no casern (`NAI::Casern::ScorePosition` S 00597ea0); default 25. |
| `CasernEnemyDistance` | whole number | `48` | The distance of the enemy military beyond which a cell's casern score is halved (S 00597ea0); default 48. |
| `SiteSearchDistance` | whole number | `8` | How far from its cell's centre a cell order's site may be (`SearchConstructionPlace` S 005a9010); default 8. |
| `SiteSearchSteps` | whole number | `10` | The candidates the site search looks at per step (S 005a91e0); default 10, at least 1. |
| `FlagSearchRadius` | whole number | `10` | How far a street's search for a flag to connect to walks (`AiFlagSearchQuery::CanExpandCell` S 005a94e0); default 10. |
| `StreetRetries` | whole number | `5` | The retries of a street before its construction moves on (`StreetConstruction::RetryOrAdvanceStep` S 005a2950: past 5); default 5. |
| `InputStock` | whole number | `6` | The stock of an input no cell produces that counts as supplied (`NeedsArrangement::AreInputsSupplied` S 00593aa0, `TryQueueMissingInput` S 00593b50); default 6. |
| `StoneMineStock` | whole number | `5` | The stock of the stone mine's product below which the food goes to it first (`FoodArrangement::Update` S 0058ced0); default 5. |
| `MineStock` | whole number | `4` | The stock of a mine's good above which its food weight is lowest (`FoodArrangement::UpdateProducerPriority` S 0058ccd0); default 4. |
| `FrontLineDistance` | whole number | `36` | The enemy distance within which a depot is on the front line (`GoodsArrangement` S 0058c7e0, constant 0x24); default 36. |
| `BalanceSpread` | whole number | `40` | The stock spread between depots above which a good is balanced (S 0058c600, constant 0x28); default 40. |
| `ProductionLimit` | whole number | `40` | The production control's stock limit without territory (`ProductionControl::IsStockBelowLimit` S 0058b9e0: `territory · 60 / 9216 + 40`, constant 0x28); default 40. |
| `ProductionLimitPerTerritory` | whole number | `60` | What each `AiLimitsSection.ProductionTerritoryUnit` of territory adds to the limit (S 0058b9e0, constant 0x3c); default 60. |
| `ProductionTerritoryUnit` | whole number | `9216` | The territory in cells that adds `AiLimitsSection.ProductionLimitPerTerritory` (S 0058b9e0, constant 0x2400); default 9216, above 0. |
| `MilitaryCooldown` | whole number | `3` | The military building creation's pause after a placement, in its updates (`MilitaryBuildingCreation::OnPlaced` S 0059a1b0); default 3. |
| `MilitaryThreatLimit` | number | `40` | The enemy-minus-allied threat from which a low-res cell is no military site (`LowResSiteQuery::ScoreCell` S 005a8cc0, the float at S 007e2a4c); default 40. |
| `FullMarkSeconds` | number | `600` | The game seconds a cell's "full" mark for a good lasts per time it expired before (`CellFull` expiry S 005a6430: `expireCount · 600`); default 600. |
| `AllocationPause` | whole number | `50` | The military allocation's pause after a change, in its calls (`MOV [ESI+0xc], 0x32` at S 00599df1, S 00599ebd); default 50. |
| `AttackNearDistance` | whole number | `16` | The hex distance below which a position is near an attack slot's target (`AttackExecution::IsNearAnySlotCell` S 005a07b0: `CMP EAX,0x10; JL` at S 005a07ce); default 16. |
| `ProductionStepSeconds` | number | `600` | The game seconds per added need before the weapon and coin productions add the next (`FMUL [0x007ea018]`, S 00598950, S 00598640); default 600. |
| `SoldierQuotaTerritory` | whole number | `48` | The territory cells per stocked soldier the weapon production wants before it adds a weapon need with less than full productivity (`trunc(territory / 48)`, `NAI::WeaponProduction::Update` S 00598950); default 48, at least 1. |
| `ProductivityPercent` | whole number | `90` | The mean productivity, in percent, at which the weapon and coin productions add their second need (the double 0.9 of S 00598950 and S 00598640); default 90. |
| `FarmSpacing` | whole number | `4` | The site score's spacing from the nearest farm of the tribe's first farm type (`ScoreSite` S 00534830 step 11: within 4, 3 for a planter; a site closer than half of it scores 0, a farther one a fifth); default 4. |
| `SupplierDistance` | whole number | `15` | The distance from the nearest supplier at which an input's part of a site's score falls to its floor of 1 (`ScoreSupplierProximity` S 00532640: `max(1, 15 − distance)`); default 15. |
| `TerritorySpacing` | whole number | `5` | The distance from an own territory building below which a territory site scores 0 (`ScoreTerritoryGain` S 005345d0); default 5. |
| `TerritoryNoGainDistance` | whole number | `6` | The distance from an own territory building below which a territory site that gains no cell scores 0 (S 005345d0); default 6. |
| `DepotSiteSpacing` | whole number | `11` | The distance from an own depot below which a depot site scores 0 (`ScoreSpacingFromOwnStockBuildings` S 00533760); default 11. |
| `CasernSiteSpacing` | whole number | `11` | The distance from an own casern-list building (no depot) below which a casern site scores 0 (`ScoreEnemyMilitaryDistance` S 00534230); default 11. |
| `AttackWeakRatio` | number | `0.25` | The strength ratio below which a candidate is too weak to attack (`AttackExecution::Update` S 005a0dd0, the base game's `ai.attack`); default 0.25. |
| `SafeAttackWeakRatio` | number | `0.5` | The same in the Safe military mode (S 005a0dd0); default 0.5. |
| `RetreatRatio` | number | `0.5` | The live strength ratio of the computer player's side in a watched fight below which it draws for a retreat or for the lost building's destruction (`AiAttackWatch_Evaluate` S 0059b2f0); default 0.5. |
| `ExchangeStock` | number | `5` | The stock of the good an exchange sacrifice gives below which the exchange pays (`AiSacrificeState::ScoreSacrifice` S 0059cbc0: `5 − stock` plus the smallest stock per cost, chosen when above 0); default 5. |

<a id="position"></a>
### Position

A cell offset as the original stores it (`{float x, float y}`).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `X` | number |  |  |
| `Y` | number |  |  |

<a id="soundtype"></a>
### SoundType

`SoundProperty.type` (`SoundType_*`; properties-data.md §2.9).

Values: `Ambient` (0), `Music` (1), `Gui` (2), `Sound` (3).

<a id="gathererlimitssection"></a>
### GathererLimitsSection

The gatherers' constants of the executable (settlers-jobs.md; docs/remake/mod-api.md M1, "defaults as data"): each field's initial value is the original's, with the address that holds it. A mod changes them in the data stage (`<Update kind="config" key="game"><Gatherers DigsPerStart="5"/></Update>`).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `DigSearchRadius` | whole number | `5` | The radius in which a geologist looks for a place to dig (`SearchScholarDiggingPosition`, the constant S 007794b0 passes); default 5. |
| `DigDuration` | number | `80` | The ticks of one dig (`DigForResources`, `80.0f` at S 0077e840); default 80. |
| `DigsPerStart` | whole number | `10` | The digs a geologist's start allows before he walks home (`GoDigging::Start` S 0077b170); default 10. |
| `FoundResourceMessageDistance` | whole number | `7` | The distance below which a find refreshes a listed `!Found Resource` message of the same good instead of adding one (the `maxDist` 7 that `PlaceResourceSignAndNotify` S 0077b2f0 pushes at 0077b430 for `PlayerMessages_FindNearWithArgForPlayer` S 005c01f0); default 7. |
| `FellingTtlMargin` | whole number | `5` | The ticks a felled tree's time-to-live runs beyond the work's duration (`Working::Start` S 0077eda0: `trunc(duration) + 5`); default 5. |
| `PlantingCandidates` | whole number | `11` | The candidate cells a planter's search collects before it stops (S 0077e660); default 11, at least 1. |
| `PlantingOverreach` | whole number | `4` | How far beyond the working radius a planter's search runs before it stops (S 0077e660); default 4. |
| `DepletedRemovalTicks` | whole number | `20` | The resource system's update of a depleted deposit (a felled forest, a used-up stone) at which it is removed (`NResources::System::Update` S 00540340 compares `depletedTicks` with 20); default 20, at least 1. |

<a id="settlerlimitssection"></a>
### SettlerLimitsSection

The settlers' and homes' constants of the executable (settlers-jobs.md §6; docs/remake/mod-api.md M1, "defaults as data"), each field's initial value the original's.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `StrayRetries` | whole number | `26` | The strays a settler without a home makes before it gives up (`LeaveMap` S 00776bd0, step 0x19: `CMP 0x1a`); default 26. |
| `StrayDamage` | whole number | `1` | The life points a homeless soldier loses per stray (S 00776bd0); default 1. |
| `CarrierLookPeriod` | whole number | `20` | The phase period of a waiting street carrier's look for a package at his working position (`WaitForPackage::Update` S 0077ac50: `(tick + id) mod 20`, `PhaseSchedule`); default 20, at least 1. |
| `CarrierRetryPeriod` | whole number | `10` | The phase period of a carrier's flag test again when the flag he carries to was full (`GoToPackageTarget::Update` S 0077a2f0, step 0x14: every 10th tick of his phase); default 10, at least 1. |
| `CarrierSwapPeriod` | whole number | `200` | The phase period of the street swap after a failed flag test (`GoToPackageTarget::Update` S 0077a2f0: every 200th tick of his phase); default 200, at least 1. |

<a id="buildingtimingssection"></a>
### BuildingTimingsSection

The buildings' timings of the executable (village-buildings.md §3.2; docs/remake/mod-api.md M1, "defaults as data"), each field's initial value the original's.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `WorkerTickerPeriod` | whole number | `100` | The period of a new building's worker-request ticker (`Building` ctor, `Ticker(100)`; S 0055d980, S 0055c8b0, S 0055d4e0): it fires on every `n + 1`th update; a building keeps the period it was made with (the ticker saves it). Default 100. |
| `SpawnCooldown` | whole number | `10` | The ticks after a settler leaves a building before the next may (`ConsumeSettlerGood` S 00564360); default 10. |
| `StockKeepingPeriod` | whole number | `30` | The period of a finished store's or barracks' stock keeping (S 00563f40: `(tick + unique) mod 30`); default 30, at least 1. |

<a id="animalschedulesection"></a>
### AnimalScheduleSection

The animals' shared constants of the executable (map-resources.md §3.10; docs/remake/mod-api.md M1, "defaults as data"), each field's initial value the original's (but `AnimalScheduleSection.BreedingFallbackLimit`, core.game's own).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `BreedingBlockLimit` | whole number | `19` | An animal-breeding building (working mode 10) starts a cycle only while at most this many animals have their home in the 16 × 16 block of its anchor (`NVillage::Production::CanStartProduction` S 00565bd0: `0x13 < count`); default 19. When this test refuses, `AnimalScheduleSection.BreedingFallbackLimit` is asked. |
| `BreedingFallbackLimit` | whole number | `5` | core.game's fallback of the breeding test, not the original's: when `AnimalScheduleSection.BreedingBlockLimit` refuses, an animal-breeding building still starts a cycle while fewer than this many animals of the type it breeds have their home in its anchor's block ([original-bug] S 00565bd0: the original counts every animal of the block, so wild animals stop a sheep farm for good); default 5, 0 switches the fallback off. |
| `SpawnBlockLimit` | whole number | `4` | A spawn point makes an animal only while at most this many animals have their home in its 16 × 16 block (`AnimalAreas::IsCrowdedAt` S 00542440, from `SpawnAnimal::Spawn` S 00538f40); default 4. |
| `RoamSearchesPerTick` | whole number | `2` | The roam searches the animals may start in one tick (`Animal::Update` S 005420c0: a search is started only while fewer than 2 ran this tick); default 2. |

<a id="soldierkindtable"></a>
### SoldierKindTable

The soldier table of one kind (properties-data.md §2.10, §3.3): five levels, and the highest level per tribe.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Levels` | list of: [SoldierLevelTable](#soldierleveltable) |  | Levels 0..4 (five map slots per kind). |
| `MaxLevel` | per tribe (`key="…"`): whole number |  | `maxLevel[kind]`: per tribe, the highest level `mi_setSoldierId` named (derived). |

<a id="militarylimitssection"></a>
### MilitaryLimitsSection

The military's constants of the executable (military.md §3; docs/remake/mod-api.md M1, "defaults as data"): each field's initial value is the original's, with the address that holds it. A mod changes them in the data stage (`<Update kind="config" key="military"><Limits UpkeepPeriod="10"/></Update>`); the section enters the registry checksum only then.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `NearZone` | whole number | `19` | The enemy distance below which a building is in the near zone 2 (`ClassifyIndex_0_1_2` S 00553f20: `CMP 0x13`); default 19. |
| `MediumZone` | whole number | `24` | The enemy distance up to which a building is in the medium zone 1, farther the far zone 0 (S 00553f20: `CMP 0x18`); default 24. |
| `ReleaseCooldown` | whole number | `10` | The ticks between two soldiers leaving a building (`Military::ReleaseSoldier` S 0055fc40, `StartSoldierLeaveCooldown` S 0055fc30); default 10. |
| `UpkeepPeriod` | whole number | `20` | The period of a military building's promotion and replacement upkeep (`Military::Update` S 005609b0: `(tick + unique) mod 0x14`); default 20, at least 1. |
| `UnconnectedMessagePeriod` | whole number | `600` | The period of the "not connected" message of a building without garrison and with open orders (S 005609b0); default 600, at least 1. |
| `FlagSoldierCap` | whole number | `10` | The soldiers a headquarters shows and sends at its flag at most (S 0055fd40); default 10. |
| `ReplacementHealthDivisor` | whole number | `2` | A garrison soldier is replaced at or below its health divided by this (`Military::ReplaceSoldiers` S 00560110 over `max / 2`, S 0065da50); default 2, at least 1. |
| `EnemyDistancePeriod` | whole number | `10` | The countdown of the buildings' enemy distances: a pass every `n + 1`th update (`Distances::UpdateBuildingEnemyDistances` S 00574e40); default 10. |
| `GarrisonAllocationPeriod` | whole number | `20` | The countdown of the garrisons' allocation: a pass every `n + 1`th update (`Allocation::Update` S 00574a00: `0x14`); default 20. |
| `PathLengthLifetime` | whole number | `111` | The ticks a cached path length of an attack lives (`MilitaryAttack_GetCachedPathLength` S 00575b70: `0x6f`); default 111. |
| `TargetScoreHealth` | whole number | `100` | The weight of a candidate's life ratio in a fight's target score (`MilitaryFightAssign_PickBestTargetInGroup` S 00577340: `life × 100 / health`); default 100. |
| `TargetScoreDistance` | whole number | `50` | The weight of a candidate's distance in the target score (S 00577340, S 00577420); default 50. |
| `TargetScoreInBuilding` | whole number | `100` | The distance a candidate inside a building counts beyond its own in the target score (S 00577340); default 100. |
| `SeaReach` | whole number | `24` | An attack by sea reaches a building when the attacker's harbour lies closer than this to it (`CMP EAX,0x18; JL` at S 00575dab); default 24. |
| `StrikePauseRandom` | whole number | `10` | The random part of a soldier's pause after a strike, `rand % n` on the good's attack wait time (`MOV ECX,0xa; IDIV` at S 0065a1e1); default 10, at least 1. |

<a id="signlist"></a>
### SignList

The signs of one good (null = the original's key -1, the "nothing found" sign), sorted by threshold.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Good` | key of a good, or empty |  |  |
| `Signs` | list of: [SignDoodad](#signdoodad) |  |  |

<a id="soldierreach"></a>
### SoldierReach

How a soldier fights (`SoldierSection.Reach`).

| Value | Number | Meaning |
|---|---|---|
| `OfKind` | 0 | By its kind, as the original: a bow from afar, a sword at its opponent's side, a mod's kind by its flag. |
| `Melee` | 1 | At its opponent's side (the sword's way). |
| `Ranged` | 2 | From afar, shooting projectiles (the bow's way). |

<a id="projectiletype"></a>
### ProjectileType

`GoodProperty.projectileType` (properties-data.md §2.4): 1 is not set by any script (the catapult stone, set in code, military.md §2.1).

Values: `None` (-1), `Arrow` (0), `CatapultStone` (1), `Bolt` (2), `SlingStone` (3).

<a id="buildingworkingmode"></a>
### BuildingWorkingMode

`BuildingProperty.workingMode` (`buildings.lua``BuildingWorkingMode_*`; properties-data.md §2.5).

Values: `Foresting` (0), `Mining` (1), `Farming` (2), `Fishing` (3), `SettlerBreeding` (4), `Catapult` (5), `Producing` (6), `Hunting` (7), `Idling` (8), `Sacrifice` (9), `AnimalBreeding` (10), `Scholar` (11).

<a id="sacrificeeffecttype"></a>
### SacrificeEffectType

The effect types of a sacrifice (`Effect_*`; properties-data.md §2.7, §3.9): below 15 modifiers while it runs, above 15 one-shot actions.

Values: `NoEffect` (0), `CarrierSpeed` (1), `SoldierArmor` (2), `SoldierDamage` (3), `ProductionSpeed` (4), `ArcherAttackSpeed` (5), `ArcherHitChance` (6), `MinerNeedNoFood` (7), `SoldierSpeed` (8), `ShipSpeed` (9), `PeaceTime` (10), `BuildingArmor` (11), `CornDoubleProduction` (12), `WorkerPause` (13), `ExpandTerritory` (14), `FunctionSpawnSoldier` (1000), `FunctionGoodExchange` (1001), `FunctionSoldierHeal` (1003), `FunctionExploreEnemy` (1004), `FunctionExploreHarbors` (1005), `FunctionRunScript` (1006), `FunctionExploreMap` (1007), `FunctionDestroyShips` (1008).

<a id="favoritesacrifice"></a>
### FavoriteSacrifice

A favourite sacrifice of an AI profile with its weight (`ai_addFavoritSacrifice`, parallel vectors in the original; properties-data.md §2.8).

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Sacrifice` | key of a sacrifice, or empty |  |  |
| `Weight` | whole number |  |  |

<a id="soldierleveltable"></a>
### SoldierLevelTable

One level of a soldier kind: per tribe the soldier good and its health cached at `mi_setSoldierId`.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Soldier` | per tribe (`key="…"`): key of a good, or empty |  | `soldierId[kind][level]`: tribe → soldier good. |
| `Health` | per tribe (`key="…"`): whole number |  | `health[kind][level]`: tribe → the good's `health` at the call (derived). |

<a id="signdoodad"></a>
### SignDoodad

A geologist's sign for a resource amount: the doodad shown from `Threshold` on.

| Field | Takes | Default | Meaning |
|---|---|---|---|
| `Threshold` | whole number |  |  |
| `Doodad` | key of a doodad, or empty |  |  |
