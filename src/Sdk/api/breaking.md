# Breaking changes of the marked surface

The marked surface (`[ModApi]`, the SDK guide's "The supported surface") is written line by line in `modapi.txt` beside this
file. A line that leaves it (a member or type removed, renamed, or given another signature) is a break: it is named here,
under the version that makes it, before the baseline is written again (`ModApiBaselineTests`, mod-surface.md §3.1 P4).
Each entry gives the removed line as `modapi.txt` wrote it, what to use instead, and the release note. A break raises the
minor while the game is 0.x (`docs/development.md` "Versions"); a member to be removed first carries
`[Obsolete("…", DiagnosticId = "SADKnnnn")]` for one released version.

## 0.4.0

What a mod written for 0.3 changes, ordered by what the author sees (the game refuses the mod, the build warns, the
build fails, it behaves differently): [migrating-0.4.md](migrating-0.4.md). Every break of 0.4.0 in full:

**The match identity records the slots beyond the base game** (`Sadk.Engine.Simulation`, docs/remake/mod-api.md U4 and
decision 12; no line of `modapi.txt` leaves it, the marked members keep their signatures and say less).

- `RuleSet.Record` and `NamedImplementations.Record` list a rule or a named piece only while a layer of an owner beyond the
  engine and the built-in mods, or a layer a match setting decides, is in its chain; `MatchIdentity.Rules` and `.Named` are
  those records, `MatchIdentity.Rules` empty (not null) for the base game alone. `RuleSet.Resolve` and
  `NamedImplementations.Resolve` gain overloads with the base game's owners (`SimulationCatalog.BaseOwners`); the overloads
  without them record every slot. `RuleSet.Fingerprint`, `NamedImplementations.Fingerprint` and the checksum are unchanged.

Release note: saves and replays of 0.3 and of earlier 0.4 builds load as before, with the warnings they had; saved again,
they no longer list the base game's rules and pieces, and a base game's save is about 3.5 KB smaller.

**Settings: the chosen ones stored, a mod's own sections** (`Sadk.Engine.Settings`, `Sadk.Engine`, `Sadk.Presentation.Settings`,
docs/remake/mods.md §6.2 "What is stored", mod-api.md M10; the maintainer's decision of 2026-12-21).

- `settings.xml` keeps the settings the player chose and no untouched one: `SettingsSchema.Write` writes the attribute of each
  chosen setting and takes the others' out (it wrote every setting). Added: `SettingsSection.IsChosen`, `SettingsSection.Choose`,
  `SettingInfo.Reset`; `SettingInfo.Set` marks the setting chosen, `SettingsSchema.Read` marks every valid value the file has
  (a file of before holds every value: all kept), `SettingsSchema.Reset` makes every setting untouched. A wrong value of the file
  runs at its default and leaves the file at the next save (it was written back as the default).
- The key bindings likewise: `InputSettings` keeps the actions the player bound (`IsBound`; `Set` is the player's binding,
  `SetDefault` an action's declared defaults, which `InputActions.Declare` and `InputActions.ResetToDefault` use); the file no
  longer lists every declared action.
- A mod's own settings section: `ModContext.AddSettingsSection(section, controlPrefix?)` (marked) registers it for the mod and
  takes it away when the mod unloads; `ModHost.SettingsSections` is where (the game's `EngineOptions.Sections`);
  `SettingsSectionAttribute.Tab` (marked) places it, `OptionsRegistry.AddSections` adds it to the options,
  `GameFolderSettings.Follow`, `.Bind(section, owner)` and `.Unbind` keep it under `<Mod id>`.
- `SettingsSectionEntry.Key` (marked): an engine section's type name as before, another owner's `<owner>/<element>`; its items
  are `entry.Item(property)`, its descriptors `entry.Descriptor(setting)` (owned by the owner). `SettingsSections.Register`
  refuses a second section of one key (it refused one of one type name), `Named` takes a key, `SettingOf` reads the key before
  the last dot; `Remove`, `Registered`, `Removed` added. The default control prefix of a mod's section is
  `sec<owner>_<element>_`.

Release note: the settings file now keeps only what you chose in the options; a setting you never changed follows the
game's default, also when a later version changes it. Your settings file of before keeps every value it has.

**The match's host a part sees, the match's driver service** (`Sadk.Session`, `Core.Game.Rendering`, docs/remake/mod-api.md
§5.2, api-20; the maintainer's decision of 2026-12-21 on §5.8 q1; source compatible: a caller that passes the host keeps
compiling, an `ISimHost` converts to the new type).

- A match part sees the tick driver as `IMatchHost` (marked): `Clock`, `World` (the shown world), `Local`, `Net`, `Commands`,
  `Named`, `Threaded`, `Submit(command)`, `Watch`, `TryAnswer`, `Ask`. `ISimHost` (off the marked surface) is the driver's: it
  adds `Advance`, `SetPaused`, `SetHeld`, the forced `Submit(command, force)` and the driver's timings, and only the driver's
  code holds it (the match's view and session, `SimDriver`). `MatchContext.Host` is an `IMatchHost` (it was the concrete
  `SimHost`, unmarked), and the context has `Submit`, `Watch` and `Clock` beside `Ask`, so a part needs no host of its own.
  `SimClock`, `HangState`, `HangReason`, `CommandRegistry`, `SaveTicket`, `HostRequest` and `FrameTicks` (what a frame
  consumer of `MatchEvents.OnFrame` gets) are marked.
- What a part needs beyond it is the match's service `IMatchDriver` (`c.Services.Get<IMatchDriver>()`, offered by the session
  part): `Save` (now or with a network autosave's gate), `SaveDue`, `SaveExtension`, `WriteLog`, the local time scale
  (`SetLocalTimeScale`, `ClearLocalTimeScale`, `LocalTimeScale`), `Owed`, `TickTotalMs`. core.game's save handler, autosave,
  quick save, cinematic and performance rows use it.
- The marked members that named `ISimHost` take an `IMatchHost`:
  - `System.Void Core.Game.Rendering.PlayerRoster.Take(Sadk.Session.ISimHost? host, Sadk.Engine.Simulation.IWorldView world)`
  - `Sadk.Presentation.Audio.MatchAudio.ctor(Sadk.Presentation.Audio.AudioService? audio, Sadk.Session.ISimHost host, Godot.Camera3D camera, System.Func<System.Single, System.Single, System.Single> ground, System.Int32 local)`
  - `System.Boolean Sadk.Session.AskedAnswer<TQuery, TResult>.Ask(Sadk.Session.ISimHost? host, Sadk.Engine.Simulation.IWorldView world, TQuery question)`
  - `Sadk.Session.Questions.ctor(System.Func<Sadk.Session.ISimHost?> host, System.Func<Sadk.Engine.Simulation.IWorldView> world)`
  - `Sadk.Session.ISimHost? Sadk.Session.StandingAnswers.Host { get; }`
  - `Sadk.Session.StandingAnswers.ctor(System.Func<Sadk.Session.ISimHost?> host, System.Func<Sadk.Engine.Simulation.IWorldView> world)`
  - `System.Boolean Sadk.Session.WatchedAnswer<TQuery, TResult>.TryAnswer(Sadk.Session.ISimHost? host, Sadk.Engine.Simulation.IWorldView world, TQuery question, out TResult? answer)`
  - `TResult? Sadk.Session.WatchedAnswer<TQuery, TResult>.Answer(Sadk.Session.ISimHost? host, Sadk.Engine.Simulation.IWorldView world, TQuery question)`

Release note: a mod's match part reads the clock, sends commands and watches questions through its context
(`c.Clock`, `c.Submit`, `c.Watch`) and saves or sets the local time scale through `c.Services.Get<IMatchDriver>()`; finding
the driver's node and its host (`SimDriver.Host`) is the driver's code alone.

**The read model's wiring leaves the marked surface** (`Sadk.Engine.Simulation.ReadModel`, docs/remake/mod-api.md §5.2, api-20;
the maintainer's decision of 2026-12-21 on §5.8 q2: removed outright, without a deprecation; a mod reads the shown world and
the grid mirror as before).

- `ShownWorld`'s wiring is the tick driver's alone, through the `ShownWorldControl` made with the facade (unmarked; the
  driver's `SimHost.ShownControl`): a reader given the facade cannot unseal it or change what it shows. Its readable members
  (`Sealed`, `Frame`, `Grids`, `Map`, `Tick`, `Session`, the fixed values, `TryAnswer`, `Answer`, `View`, `TryGet`, `Query`)
  are unchanged.
  - `Sadk.Engine.Simulation.ReadModel.ShownWorld.ctor(Sadk.Engine.Simulation.IWorldView live)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.ShownWorld.Seal(System.Boolean closed, System.Int32 tick, Sadk.Engine.Simulation.ISessionView session)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.ShownWorld.Show(Sadk.Engine.Simulation.ReadModel.WorldFrame? shown)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.ShownWorld.ShowGrids(Sadk.Engine.Simulation.ReadModel.GridMirror? mirror)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.ShownWorld.ShowTick(System.Int32 tick, Sadk.Engine.Simulation.ISessionView values)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.ShownWorld.ShowTick(System.Int32 tick, System.Int32 gameSpeed, System.Int32 netTickLength)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.ShownWorld.SwitchBack(System.Type view)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.ShownWorld.SwitchOver(Sadk.Engine.Simulation.EntityKind kind)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.ShownWorld.SwitchOver(System.Type view)`
- `FramePublication`, `PublisherSet` and `GridPatcher` are the driver's wiring: no longer marked (`FramePublication` and
  `GridPatcher` public and reachable; `PublisherSet` removed with the view publication, below). A part asks questions through
  its context (`MatchContext.Ask`, `MatchContext.Watch`) and reads the grids from the mirror
  (`MatchContext.Grids`, `ShownWorld.Map`).
  - `type sealed class Sadk.Engine.Simulation.ReadModel.FramePublication`
  - `Sadk.Engine.Simulation.ReadModel.FramePublication.ctor(Sadk.Engine.Simulation.World world, Sadk.Engine.Simulation.ReadModel.PublisherSet publishers, System.Boolean fenced)`
  - `Sadk.Engine.Simulation.ReadModel.PublisherSet Sadk.Engine.Simulation.ReadModel.FramePublication.Publishers { get; }`
  - `Sadk.Engine.Simulation.ReadModel.QueryTicket<TResult?> Sadk.Engine.Simulation.ReadModel.FramePublication.Ask<TResult>(Sadk.Engine.Simulation.ReadModel.IWorldQuery<TResult?> query, System.Boolean now)`
  - `Sadk.Engine.Simulation.ReadModel.StandingQuery<TResult?> Sadk.Engine.Simulation.ReadModel.FramePublication.Watch<TResult>(Sadk.Engine.Simulation.ReadModel.IWorldQuery<TResult?> query)`
  - `Sadk.Engine.Simulation.ReadModel.WorldFrame? Sadk.Engine.Simulation.ReadModel.FramePublication.Front { get; }`
  - `Sadk.Engine.Simulation.ReadModel.WorldFrame? Sadk.Engine.Simulation.ReadModel.FramePublication.TakeFrame()`
  - `System.Boolean Sadk.Engine.Simulation.ReadModel.FramePublication.AskedWaiting { get; }`
  - `System.Boolean Sadk.Engine.Simulation.ReadModel.FramePublication.Wanted { get; }`
  - `System.Boolean Sadk.Engine.Simulation.ReadModel.FramePublication.Watched { get; }`
  - `System.Boolean Sadk.Engine.Simulation.ReadModel.FramePublication.WatchedChanged { get; }`
  - `System.Double Sadk.Engine.Simulation.ReadModel.FramePublication.PublishTotalMs { get; }`
  - `System.Int64 Sadk.Engine.Simulation.ReadModel.FramePublication.Count { get; }`
  - `System.Void Sadk.Engine.Simulation.ReadModel.FramePublication.DropFront()`
  - `System.Void Sadk.Engine.Simulation.ReadModel.FramePublication.Publish()`
  - `System.Void Sadk.Engine.Simulation.ReadModel.FramePublication.Publish(Sadk.Engine.Simulation.ReadModel.ShownWorld? readers)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.FramePublication.ServeAsked()`
  - `const System.Int32 Sadk.Engine.Simulation.ReadModel.FramePublication.FrameCount = 3`
  - `type sealed class Sadk.Engine.Simulation.ReadModel.GridPatcher`
  - `Sadk.Engine.Simulation.ReadModel.GridPatcher.ctor(System.Collections.Generic.IEnumerable<Sadk.Engine.Simulation.ReadModel.PublishedGrid> grids)`
  - `System.Byte[][] Sadk.Engine.Simulation.ReadModel.GridPatcher.TakeRented()`
  - `System.Collections.Generic.IReadOnlyDictionary<Sadk.Engine.Simulation.MapLayer, Sadk.Engine.Simulation.ReadModel.PublishedGrid> Sadk.Engine.Simulation.ReadModel.GridPatcher.Grids { get; }`
  - `System.ReadOnlyMemory<Sadk.Engine.Simulation.ReadModel.GridPatch> Sadk.Engine.Simulation.ReadModel.GridPatcher.Collect(Sadk.Engine.Simulation.IWorldView live, System.ReadOnlySpan<Sadk.Engine.Simulation.SimEvent> events)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.GridPatcher.Drain(Sadk.Engine.Simulation.IWorldView live)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.GridPatcher.Recycle()`
  - `type sealed class Sadk.Engine.Simulation.ReadModel.PublisherSet`
  - `Sadk.Engine.Simulation.ReadModel.PublisherSet.ctor(System.Collections.Generic.IEnumerable<Sadk.Engine.Simulation.ReadModel.ViewPublisher> publishers)`
  - `System.Collections.Generic.IReadOnlyList<Sadk.Engine.Simulation.EntityKind> Sadk.Engine.Simulation.ReadModel.PublisherSet.Kinds { get; }`
  - `System.Collections.Generic.IReadOnlyList<Sadk.Engine.Simulation.ReadModel.ViewPublisher> Sadk.Engine.Simulation.ReadModel.PublisherSet.Entities { get; }`
  - `System.Collections.Generic.IReadOnlyList<Sadk.Engine.Simulation.ReadModel.ViewPublisher> Sadk.Engine.Simulation.ReadModel.PublisherSet.Systems { get; }`
  - `static Sadk.Engine.Simulation.ReadModel.PublisherSet Sadk.Engine.Simulation.ReadModel.PublisherSet.Of(Sadk.Engine.Simulation.SimulationCatalog catalog)`
- `GridMirror`'s writing side is the driver's too: its constructor and `Apply` are internal, reached through the
  `GridMirrorControl` made with the copy (unmarked; the driver's `SimHost.MirrorGrids`). The type and its reading members
  (`Layer<T>`, `Values<T>`, `Mirrors`, `SizeOf`, the `IMapView` members, `Applied`, `PlaneBytes`) stay marked, and
  `MatchContext.Grids` stays an `IMapView`.
  - `Sadk.Engine.Simulation.ReadModel.GridMirror.ctor(Sadk.Engine.Simulation.IWorldView live, System.Collections.Generic.IEnumerable<Sadk.Engine.Simulation.ReadModel.PublishedGrid> grids)`
  - `System.Void Sadk.Engine.Simulation.ReadModel.GridMirror.Apply(System.ReadOnlySpan<Sadk.Engine.Simulation.ReadModel.GridPatch> patches)`

Release note: the read model's frames, publishers and grid patches and the grid mirror's writing are the tick driver's; a mod
that switched a view over, published a frame or patched the mirror by hand asks a question instead.

**Every marked view names its route** (`[Streamed]`, `[Asked]`, `[SimulationOnly]` in `Sadk.Engine.Simulation.ReadModel`;
docs/remake/mod-api.md §5.3, api-21; additions: no line removed, the view types' lines gained their route).

- Each marked view and query interface of the simulation says how the main thread reads it: streamed (its values come with
  the tick records: the events, motion samples or grid patches it names), asked (a question reads it on the simulation's
  thread) or simulation-only. `Repository/ViewRouteTests` fails on a marked view without a route.
- `modapi.txt` writes an attribute's type and array arguments as `typeof(…)` and a bracketed list (they read as the name of a
  collection type before). Three lines changed by that alone:
  - `type sealed class Core.MapEditor.EditorSettings [UserSetting("core.mapeditor.deposits.anyland", Default = true, Description = "Trees and stones on any land", Order = 7, Unlisted = true), UserSetting("core.mapeditor.leftpanel.width", Default = 0, Description = "The object list's width", Order = 9, Unlisted = true), UserSetting("core.mapeditor.look", Default = "game", Choices = System.Collections.ObjectModel.ReadOnlyCollection`1[System.Reflection.CustomAttributeTypedArgument], Description = "The editor's look", Order = 8, Unlisted = true), UserSetting("core.mapeditor.recent", Default = "", Description = "The maps opened last", Order = 1, Unlisted = true), UserSetting("core.mapeditor.render.file", Default = "", Description = "Render map: the picture's file", Order = 3, Unlisted = true), UserSetting("core.mapeditor.render.height", Default = 2048, Description = "Render map: height", Order = 5, Unlisted = true), UserSetting("core.mapeditor.render.width", Default = 2048, Description = "Render map: width", Order = 4, Unlisted = true), UserSetting("core.mapeditor.statusfields", Default = "", Description = "The status bar's fields", Order = 2, Unlisted = true), UserSetting("core.mapeditor.toolbar", Default = "horizontal", Description = "Where the icon bar stands", Order = 6, Unlisted = true), UserSetting("core.mapeditor.tools", Default = "", Description = "The editor's view and tool choices", Order = 10, Unlisted = true)]`
  - `type interface Sadk.Engine.Simulation.IPlayerContactsView [Published(System.Collections.ObjectModel.ReadOnlyCollection`1[System.Reflection.CustomAttributeTypedArgument])]`
  - `type interface Sadk.Engine.Simulation.ISessionView [Published(System.Collections.ObjectModel.ReadOnlyCollection`1[System.Reflection.CustomAttributeTypedArgument], Publisher = false)]`

Release note: none for a mod; a mod's view of its own may carry a route, the rule covers the game's views.

**Change streams from the read model's generator** (`[Stream]`, `IStreamValues<T>`, `IStreamSource<T>`, `StreamAnnouncer<T>`,
`StreamSlot<T>`, `StreamStore<T>`, `StreamDifferential`, `World.Streams`, `World.Stream<T>()`; docs/remake/mod-api.md §5.3,
api-21; additions, no line removed or changed).

- A `readonly partial record struct` marked `[Stream("name", Kind = …)]` gets its stream members and its change event from
  the generator; the system that implements `IStreamSource<T>` is its source, which the world binds when it is built and
  drives after every tick, at the end of its build and after a gap's commands. `StreamStore<T>` keeps the values by id on
  the main thread from the tick records.

Release note: a mod streams what its interface shows of an entity every frame instead of emitting and mirroring its own
events by hand (the SDK guide, "Streaming your values").

**core.game's render inputs are change streams** (`SettlerRenderInputs`, `BuildingRenderInputs`, `ShipRenderInputs`,
docs/remake/mod-api.md §5.3, api-21; source compatible: the events keep their names, parameters and marks).

- The three values are `[Stream]` structs (`settler.renderInputs`, `building.renderInputs`, `ship.renderInputs`) and implement
  `IStreamValues<T>`; their events `SettlerRenderInputsChanged`, `BuildingRenderInputsChanged` and `ShipRenderInputsChanged`
  are the generated ones, line for line as before. The settler, village and navy systems are their sources
  (`IStreamSource<T>`). Six type lines changed by the added interfaces alone:
  - `type sealed class Core.Game.Navy.NavySystem : Sadk.Engine.Simulation.SimSystem, Core.Game.Editing.IEditorSetUp, Core.Game.Military.IMilitaryNavy, Core.Game.Navy.IVillageNavy, Core.Game.Net.IStreetNetHooks, Core.Game.Sacrifices.ISacrificeNavy, Core.Game.Settlers.ISettlerShips, Sadk.Engine.Simulation.IEntityProvider, Sadk.Engine.Simulation.IMapPartSource, Sadk.Engine.Simulation.IMapSectionSource, Sadk.Engine.Simulation.IMotionSource, Sadk.Engine.Simulation.INavyQueries, Sadk.Engine.Simulation.IRenderInputSource, Sadk.Engine.Simulation.ISaveSection [BuildOrder(2, Before = "core.game.settlers"), SaveSection(1), SimSystem("core.game.navy", After = "core.game.military")]`
  - `type sealed class Core.Game.Settlers.SettlerSystem : Sadk.Engine.Simulation.SimSystem, Sadk.Engine.Simulation.IEntityProvider, Sadk.Engine.Simulation.IMotionSource, Sadk.Engine.Simulation.ISaveSection, Sadk.Engine.Simulation.ISettlerWorkView [SaveSection(0, After = "core.game.village"), SimSystem("core.game.settlers", After = "core.game.mapbatch.end")]`
  - `type sealed class Core.Game.Village.VillageSystem : Sadk.Engine.Simulation.SimSystem, Core.Game.Editing.IEditorSetUp, Core.Game.Entities.IResourceLinkHandler, Core.Game.INewPlayerHandler, Core.Game.Net.IStreetNetHooks, Core.Game.Settlers.IConstructorJobs, Core.Game.Settlers.ISettlerBuildings, Core.Game.Settlers.ISettlerHomes, Core.Game.Settlers.ISettlerWorkplaces, Core.Game.Settlers.ISpecialistJobs, Core.Game.Settlers.IWorkerJobs, Core.Game.Transport.ITransportVillage, Sadk.Engine.Simulation.IBuildingBuffsView, Sadk.Engine.Simulation.IComponentView, Sadk.Engine.Simulation.IEntityProvider, Sadk.Engine.Simulation.IMapSectionSource, Sadk.Engine.Simulation.IPlayerBuildingsView, Sadk.Engine.Simulation.IPlayerStockView, Sadk.Engine.Simulation.IRenderInputSource, Sadk.Engine.Simulation.ISaveSection, Sadk.Engine.Simulation.IUpgradeQueries, Sadk.Engine.Simulation.IWorkBehaviourView [SaveSection(0, After = "core.game.players"), SimSystem("core.game.village", After = "core.game.mapbatch.begin")]`
  - `type record struct Sadk.Engine.Simulation.BuildingRenderInputs : System.IEquatable<Sadk.Engine.Simulation.BuildingRenderInputs>`
  - `type record struct Sadk.Engine.Simulation.SettlerRenderInputs : System.IEquatable<Sadk.Engine.Simulation.SettlerRenderInputs>`
  - `type record struct Sadk.Engine.Simulation.ShipRenderInputs : System.IEquatable<Sadk.Engine.Simulation.ShipRenderInputs>`

Release note: none for a mod that reads the events; a mod keeps the values by id with a `StreamStore<T>` instead of its own
copy.

**The builder's finish is a piece; the attack query by id and view; the work views as members** (`Core.Game.Settlers`,
`Core.Game.AI.Military`, docs/remake/mod-api.md §5.3, §5.8 q5, api-21; source compatible but for `with { Target = … }` on an
attack query; the old shapes deprecated).

- What becomes of a finished builder is the piece `construction.builder` (`IConstructionBuilder`, `ConstructionBuilderContext`,
  `CoreGameConstructionBuilder`, `ConstructionNames`). The rule `construction.builderFinished` is deprecated (SADK0006,
  `BuilderFinishedDeprecation`); a mod's layer of it is asked at the bottom of the piece's stack in its place. Three lines
  changed by the deprecation alone:
  - `type abstract class Core.Game.Settlers.BuilderFinishedLayer : Sadk.Engine.Simulation.StackedRule<Core.Game.Settlers.IBuilderFinishedRule>, Core.Game.Settlers.IBuilderFinishedRule`
  - `type record struct Core.Game.Settlers.BuilderFinishedQuery : System.IEquatable<Core.Game.Settlers.BuilderFinishedQuery>`
  - `type interface Core.Game.Settlers.IBuilderFinishedRule [Slot("construction.builderFinished")]`
- `AiAttackQuery` is `(Player, TargetId, TargetView, Profile, Ratio)`: the enemy building by its id and `IBuildingView`. The
  0.3 constructor, `Target` (get-only now) and the four-part deconstruction are deprecated (SADK0007, `AiAttackDeprecation`):
  - `Core.Game.AI.Military.AiAttackQuery.ctor(System.Int32 Player, Core.Game.Village.Building Target, Sadk.Engine.Content.AiProfileDef Profile, System.Single Ratio)`
  - `Core.Game.Village.Building Core.Game.AI.Military.AiAttackQuery.Target { get; init; }`
- `Settler.WorkTarget`, `WorkDeposit`, `WorksAtDeposit`, `WorkAnimSpeed`, `SiteTarget`, `CarrierStreet`, `OpponentPosition`,
  `PresentInBuilding`, `RenderInputsFollowMovement` and `MarkRenderInputs()` are added: every settler class answers the work
  views, a mod's `NamedSettler` too (additions).

Release note: a mod derives from `CoreGameConstructionBuilder` for the builder's end, reads `TargetId` and `TargetView` of an
attack query, and overrides a settler's work views in its own class (migrating-0.4.md, the SADK0006 and SADK0007 warnings).

**The view publication is retired** (`Sadk.Engine.Simulation.ReadModel`, docs/remake/mod-api.md §5.3, §5.8 q4, api-21; the
maintainer's decision of 2026-12-21; source compatible: what is left of it is deprecated and does nothing).

- A frame carries the standing questions' answers and the session values of its tick, and no view: the snapshots, their
  publishers and the facade's routes are gone. `[Published]` and `[PublishedOver]` stay for this version without effect
  (SADK0008, `PublicationDeprecation`); the generator writes nothing for them. Two lines changed by the attribute leaving the
  engine's two published views:
  - `type interface Sadk.Engine.Simulation.IPlayerContactsView [Asked(), Published([])]`
  - `type interface Sadk.Engine.Simulation.ISessionView [Published([], Publisher = false), Streamed([typeof(Sadk.Engine.Simulation.SpeedChanged), typeof(Sadk.Engine.Simulation.NetTickLengthChanged)])]`
- The generated snapshot and publisher of `IPlayerContactsView` are removed (the classes themselves were never marked; ask
  the view in a question, as the match's music does):
  - `override System.Void Sadk.Engine.Simulation.PlayerContactsViewPublisher.Copy(Sadk.Engine.Simulation.IPlayerContactsView live, Sadk.Engine.Simulation.PlayerContactsViewSnapshot into)`
  - `Sadk.Engine.Registry.RegistryEntry? Sadk.Engine.Simulation.PlayerContactsViewSnapshot.TribeOf(System.Int32 slot)`
  - `System.Boolean Sadk.Engine.Simulation.PlayerContactsViewSnapshot.HasSpotted(System.Int32 slot, System.Int32 other)`
  - `System.Boolean Sadk.Engine.Simulation.PlayerContactsViewSnapshot.IsActive(System.Int32 slot)`
- Deprecated without effect (SADK0008): `FrameSnapshot` (`CheckFrame` does nothing), `ViewPublisher`,
  `ViewPublisher<TView, TSnapshot>` and `[ViewPublisher]` (the catalog no longer collects publishers),
  `IWorldFrame.Publishes` (a default member now) and `WorldFrame.Publishes`, `PublishesKind` (false), `ShownWorld.Routes`,
  `RoutesAny` (false), `RoutedViews`, `RoutedKinds` (empty). Lines changed by the deprecation alone:
  - `type abstract class Sadk.Engine.Simulation.ReadModel.FrameSnapshot`
  - `System.Boolean Sadk.Engine.Simulation.ReadModel.IWorldFrame.Publishes(System.Type view)`
  - `type sealed class Sadk.Engine.Simulation.ReadModel.PublishedAttribute : System.Attribute`
  - `type sealed class Sadk.Engine.Simulation.ReadModel.PublishedOverAttribute : System.Attribute`
  - `System.Boolean Sadk.Engine.Simulation.ReadModel.ShownWorld.Routes(System.Type view)`
  - `System.Boolean Sadk.Engine.Simulation.ReadModel.ShownWorld.RoutesAny { get; }`
  - `System.Collections.Generic.IReadOnlyList<Sadk.Engine.Simulation.EntityKind> Sadk.Engine.Simulation.ReadModel.ShownWorld.RoutedKinds { get; }`
  - `System.Collections.Generic.IReadOnlyList<System.Type> Sadk.Engine.Simulation.ReadModel.ShownWorld.RoutedViews { get; }`
  - `type abstract class Sadk.Engine.Simulation.ReadModel.ViewPublisher`
  - `type sealed class Sadk.Engine.Simulation.ReadModel.ViewPublisherAttribute : System.Attribute`
  - `type abstract class Sadk.Engine.Simulation.ReadModel.ViewPublisher<TView, TSnapshot> : Sadk.Engine.Simulation.ReadModel.ViewPublisher`
  - `System.Boolean Sadk.Engine.Simulation.ReadModel.WorldFrame.Publishes(System.Type view)`
  - `System.Boolean Sadk.Engine.Simulation.ReadModel.WorldFrame.PublishesKind(Sadk.Engine.Simulation.EntityKind kind)`

Release note: views are no longer published to the main thread's frames. What a mod draws of its state comes with the
records (its events, a change stream, `[Stream]`), what its interface reads is asked (`IWorldQuery<T>`); take `[Published]`
and `[PublishedOver]` off its view interfaces (migrating-0.4.md, the SADK0008 warning).

**A system is told when its world is dropped** (`SimSystem.OnWorldDropped`, `World.Drop`, `World.Dropped`; docs/remake/mod-api.md
M4, api-8; additions, no line removed or changed).

- The owner of a world lets it go once: the tick driver when it is disposed (the match's close, a world replaced by a resync
  or a load, the debug world, replays and the headless commands), after its simulation thread stopped; a world whose build
  fails drops the systems it made. Each system's `OnWorldDropped` runs once per world, on the thread that drops it, in the
  reverse of the tick order; a world that is kept is never told. No tick runs on a dropped world.
- The map editor drops its worlds too (`Core.MapEditor.EditorWorldDrops`, `Core.MapEditor.IHoldsWorlds`, new): a world is
  kept while an open view's session, the session put aside for the next view or a step of their history holds it, and dropped
  when none does; Collect's copy is dropped when an edit overtakes it and when the editor closes.
- Changed, no break: `type sealed class Core.MapEditor.Resize.ResizeStep : Core.MapEditor.IHistoryStep` implements
  `Core.MapEditor.IHoldsWorlds` (its worlds before and after the resize).

Release note: a mod's system that holds something outside the world (a native buffer, a subscription to something that
outlives the match) lets go of it in `OnWorldDropped`, in a match and in the map editor alike. A mod's own history step
that keeps a session of its own (as a resize does) names its worlds through `IHoldsWorlds`, so the editor keeps them while
the step can be undone or redone.

**The computer player's profile by the rule `ai.profile`** (`Core.Game`, `Core.Game.AI`, docs/remake/mod-api.md api-32; source
compatible but for a named argument).

- `System.Void Core.Game.AI.ComputerPlayerSystem.ActivateComputer(Core.Game.Player player, Sadk.Engine.Simulation.MapPos start, System.Int32 level)`
  and `default System.Void Core.Game.INewPlayerHandler.ActivateComputer(Core.Game.Player player, Sadk.Engine.Simulation.MapPos start, System.Int32 level)`:
  the last parameter is `profile` now, the id of the AI profile the player starts with (the original's `level` was that id:
  1..3 for the set-up's levels 0..2). A call by position and an implementation keep compiling; a call that names the argument
  `level:` writes `profile:`.
- Added: the rule `ai.profile` (`IAiProfileRule`, `AiProfileQuery`, `CoreGameAiProfile`, `AiProfileLayer`) and
  `ComputerPlayerSystem.ProfileFor`, which a new match asks for each computer slot.

Release note: a mod chooses which AI profile a computer slot plays (by slot, tribe, map type or a slot setting of its own).

**The computer players' producer map asks the building roles** (`Core.Game.AI.Needs`, docs/remake/mod-api.md api-32; source
compatible).

- `Core.Game.AI.Needs.AiProducerQuery.ctor(Sadk.Engine.Content.TribeDef Tribe, System.Int32 Good, System.Boolean Special)` takes a
  fourth parameter `Roles` (`IAiBuildingRoleRule?`, default null: the original's size test): the match's `ai.buildingRole`,
  which the base game's `ai.producer` asks for the role `mine` where the original tests `size` 8
  (`OriginalAiProducer.IsNormal(BuildingDef, IAiBuildingRoleRule?)`). A query made with three arguments compiles as before.
- Added: `AiData.BuildingRoles`.

Release note: a mod's building that is the computer players' mine is built as a mine for its goods, not as a normal producer.

**Services between systems by name** (`Sadk.Engine.Simulation`, `Core.Game.Settlers`, `Core.Game.Village`, `Core.Game.Military`,
`Core.Game.Navy`, `Core.Game.Sacrifices`, `Core.Game.Transport`; docs/remake/mod-api.md M2; source compatible, a change of
which system serves a side).

- The sides one system offers the others carry `[Service("area.side")]`, and every system asks `World.Service<T>()` once at
  its start. A side was the first system in tick order that implemented it; it is now the implementer of the mod loaded
  last, core.game's first. A mod's system that implements a side therefore serves it wherever it stands in the tick (before:
  only one ordered before core.game's), and reaches core.game's with `World.ServiceBelow<T>(this)`. The two marked lines that
  gained the attribute: `type interface Core.Game.Military.IMilitarySacrifices` and
  `type interface Core.Game.Settlers.ISettlerHomes`; the other service interfaces are marked from 0.4 (added).
- `PlaceBuilding` asks the one service `village.animalRemover` per footprint cell instead of every system that implements
  `IAnimalRemover`.

Release note: a mod's system that implements one of the base game's service interfaces now takes that service over, and can
pass on to the base game's.

**A mod's grid layers in the map file** (`Sadk.Engine.Simulation`, docs/remake/mod-api.md api-15; no line removed or changed).

- Added: `IMapMove.SourceCell` and `SourceVertex` (default members: none), which the map editor's Resize answers;
  `GridLayerStore.MapSectionOf`, `MapSectionPrefix`, `MapSectionVersion`. A map of the remake's format keeps each declared
  layer's held planes in a section `world.grids.<layer>` owned by the declaring mod; a world built from the map starts with them.
  An `IMapMove` of a mod's own needs nothing new: a layer then moves each old value to where its cell goes.

Release note: a mod's map layer is saved with the map in the editor and moves with Resize.

**The base game's per-player grids sized to the match** (`Core.Game.Map`, docs/remake/mod-api.md api-15; source compatible).

- Behaviour, no line changed: `MapSystem` holds a plane of exploration for a player slot once a cell is explored for it and a
  plane of construction flags once they are computed for it (an active player); `IsExplored` and `ConstructionFlagsAt` of a
  slot without one, a slot beyond eight included, give false and 0 (before: the all-zero plane of slots 0 to 7, an exception
  beyond); `RevealHexArea` and `SetConstructionFlags` take any slot from 0. `IMapView.Layer<byte>(MapLayer.Exploration,
  player)` of a slot without a plane is empty.
- Marked from 0.4.0 on: `MapSystem.ExplorationSlots`, `ConstructionSlots` (the slots that hold a plane).
- Saves: the remake writes the exploration as `Map Exploration` v2 (the planes held, a byte a cell, any slot); earlier builds
  do not read a 0.4.0 save; a 0.4.0 build reads every earlier save and the original's (v1). A map file keeps v1.

Release note: a big map's match holds less memory and its saves are smaller (the player slots nobody sits in keep no grids).

**The god mode through the cheat pieces** (`Core.Game.Debug`, docs/remake/mod-api.md api-33; source compatible).

- `type class Core.Game.Debug.CoreGameJackpotCheat : Core.Game.Debug.ICheat [SlotImplementation("debug.cheat.jackpot")]`
  implements `Core.Game.Debug.IGoodsCheat` now (new in 0.4.0: a cheat that hands out goods, `Goods(world, player)`; the base
  one gives `Cheats.JackpotGoods` of the player's tribe); nothing else of it changed.
- Behaviour, no line changed: the god mode's sight is the mod set's cheat `CheatNames.Explore` (at the start and when the mode
  is switched on, when it accepts the player) and its depots are topped up with the goods of the cheat `CheatNames.Jackpot`
  (an `IGoodsCheat`; a piece of that name that is none tops up nothing). With the base game's pieces it does what it did.

Release note: a mod's replaced `WhatCanEyeSee` and `ItsLikeAJackpot` apply to the god mode too.

**The players and the match opened** (`Core.Game`, `Core.Game.MapScript`, docs/remake/mod-api.md api-33; source compatible).

- `type sealed class Core.Game.Chests.ChestSystem : Sadk.Engine.Simulation.SimSystem, Sadk.Engine.Simulation.IEntityProvider, Sadk.Engine.Simulation.IMapSectionSource, Sadk.Engine.Simulation.ISaveSection [BuildOrder(2, Before = "core.game.spawns"), SaveSection(0, After = "core.game.sacrifices"), SimSystem("core.game.chests", After = "core.game.spawns")]`
  and `type sealed class Core.Game.Sacrifices.SacrificeSystem : Sadk.Engine.Simulation.SimSystem, Core.Game.Military.IMilitarySacrifices, Core.Game.Village.IVillageSacrifices, Sadk.Engine.Simulation.ISacrificesView, Sadk.Engine.Simulation.ISaveSection [SaveSection(0, After = "core.game.mapscript"), SimSystem("core.game.sacrifices", After = "core.game.ai")]`
  implement `Core.Game.MapScript.ICinematicPause` (the cinematic capability, which `GameCinematic.Begin` and `End` call
  for every system of the match in tick order); `ChestSystem` also implements `Core.Game.Editing.IEditorSetUp` (the map
  editor's set-up capability, which `EditorWorlds.Build` and `ExportMap` call in tick order).
- `type sealed class Core.Game.Navy.NavySystem : Sadk.Engine.Simulation.SimSystem, Core.Game.Military.IMilitaryNavy, Core.Game.Navy.IVillageNavy, Core.Game.Net.IStreetNetHooks, Core.Game.Sacrifices.ISacrificeNavy, Core.Game.Settlers.ISettlerShips, Sadk.Engine.Simulation.IEntityProvider, Sadk.Engine.Simulation.IMapPartSource, Sadk.Engine.Simulation.IMapSectionSource, Sadk.Engine.Simulation.IMotionSource, Sadk.Engine.Simulation.INavyQueries, Sadk.Engine.Simulation.IRenderInputSource, Sadk.Engine.Simulation.ISaveSection [BuildOrder(2, Before = "core.game.settlers"), SaveSection(1), SimSystem("core.game.navy", After = "core.game.military")]`
  and `type sealed class Core.Game.Village.VillageSystem : Sadk.Engine.Simulation.SimSystem, Core.Game.Entities.IResourceLinkHandler, Core.Game.INewPlayerHandler, Core.Game.Net.IStreetNetHooks, Core.Game.Settlers.IConstructorJobs, Core.Game.Settlers.ISettlerBuildings, Core.Game.Settlers.ISettlerHomes, Core.Game.Settlers.ISettlerWorkplaces, Core.Game.Settlers.ISpecialistJobs, Core.Game.Settlers.IWorkerJobs, Core.Game.Transport.ITransportVillage, Sadk.Engine.Simulation.IBuildingBuffsView, Sadk.Engine.Simulation.IComponentView, Sadk.Engine.Simulation.IEntityProvider, Sadk.Engine.Simulation.IMapSectionSource, Sadk.Engine.Simulation.IPlayerBuildingsView, Sadk.Engine.Simulation.IPlayerStockView, Sadk.Engine.Simulation.IRenderInputSource, Sadk.Engine.Simulation.ISaveSection, Sadk.Engine.Simulation.IUpgradeQueries, Sadk.Engine.Simulation.IWorkBehaviourView [SaveSection(0, After = "core.game.players"), SimSystem("core.game.village", After = "core.game.mapbatch.begin")]`
  implement `Core.Game.Editing.IEditorSetUp`; nothing else of these types changed.
- Behaviour, no line changed: `Player.IsEnemyOf` asks `players.hostility` while a mod layers it or a relation is set;
  `Player.GetsStartBonus` and `MinesNeedFood` ask `players.startLevel` while a mod layers it; a new game's start is
  `match.playerStart`'s plan; the low-stock warnings are `players.lowStock`'s. With the base game alone each computes what it
  computed before.
- Marked from 0.4.0 on: `IHostilityRule`, `HostilityQuery`, `CoreGameHostility`, `PlayerRelation`,
  `PlayerRelationChanged`, `PlayerTeamChanged`, `PlayerTable.SetRelation`, `RelationOf`, `IsEnemy`, `SharesSight`,
  `RevealAllies`, `Player.SharesSightWith`, `RelationTo`, `PlayerRow.Enemies`, `IsEnemyOf`; `IStartLevelRule`,
  `StartLevelQuery`, `CoreGameStartLevel`, `IPlayerStartRule`, `PlayerStartQuery`, `StartPlan`, `CoreGamePlayerStart`,
  `PlayerStarted`; `ILowStockRule`, `LowStockQuery`, `CoreGameLowStock`, `PlayerTable.LowStockOf`;
  `PlayerTable.TransferAssets`, `PlayerAssetsTransferred`, `StreetNetSystem.SpawnCarrier`; `ICinematicPause`,
  `GameCinematic`; `IEditorSetUp`; `ICheat`, `CheatNames`, `CoreGameExploreCheat`, `CoreGameJackpotCheat`, `CheatCommand`, `Cheats`
  (`JackpotAmount` a property now, no longer a constant).

Release note: a mod makes alliances, truces and vassals between players, gives a slot its own handicap and start, changes
what a player is warned of running short of, hands a realm over, keeps its own systems still during a cinematic,
brings or replaces a cheat and shows its own section's objects in the map editor.

**Declared grid layers** (docs/remake/mod-api.md M7, api-15; no line removed or changed).

- Behaviour, no line changed: the tick driver publishes the world's grid list (`World.GridLayers.Published`: one of each
  `[PublishedGrid]` class, then the declared layers) instead of making the catalog's grids itself; a match without a declared
  layer publishes, saves, hashes and checks what it did. `IMapView` gains `Layer<T>` with a default body (empty), so a mod's own
  map view compiles unchanged; core.game's dirty tracking of the grid states and object layers is the engine's `DirtyTiles`.
- Marked from 0.4.0 on: `IGridLayerType`, `GridLayerType<T>`, `GridLayerTypes`, `GridExtent`, `GridLayer`, `GridLayer<T>`,
  `GridLayerStore`, `World.GridLayers`, `IMapView.Layer<T>`, `MapSystem.Layer<T>`, `GridMirror.Layer<T>`,
  `PublishedGrid.ElementType`, `PublishedGrid.Plane`, `DirtyTiles`; the object layers by entity kind `MapLayer.ObjectsOf`,
  `MapLayer.ObjectsPrefix`, `MapLayer.CellLayerOf`, `IMapView.ObjectAt(MapPos, EntityKind)` (a default body),
  `MapSystem.ObjectAt(MapPos, EntityKind)`, `GridMirror.ObjectAt(MapPos, EntityKind)`, `GridLayerStore.ObjectsOf`.

Release note: a mod keeps per-cell state of the map in a grid layer it declares by name; the game saves it, keeps it in
lockstep, sends its changes to the interface and lets the interface read it by name, as the map's own grids.

**The profile, the host and the main menu opened** (docs/remake/mod-api.md M11, M13, api-38; source compatible for a mod
that declares its panels in `intents.xml`, which all of the shipped mods do).

- `Core.MainMenu.MenuPanel.ctor(System.String Id, System.String Back = "PanelMain", System.Int32 Preset = -1, System.String Limit = "LogoSettlers", System.Boolean Rows = true)`
  takes a sixth parameter, `string? Controller = null`: the panel's controller by name (`MenuPanelControllers.Registry`). A
  mod that builds the record in C# compiles unchanged and is built again; a declaration in `intents.xml` sets
  `<Set name="controller" value="…"/>` or leaves it out.
- Behaviour, no line changed: the campaign panel's behaviour is core.mainmenu's controller `core.mainmenu.campaign`
  (`CampaignPanelController`), no longer code of the menu by the panel's name; the game's host provides the player's
  `UserProfile` as a service of the set and walks its consumers of a set (`ModSetConsumers`) in the order it called them
  before, except that the mouse cursors are released before the sounds; the lobby camera takes a preset the registry has
  (`LobbyCameraPresets`) beside the exe's three.
- Marked from 0.4.0 on: `UserProfile.Section`, `HasSection`, `RemoveSection`, `OwnElements`; `ModSetConsumer`,
  `ModSetConsumers`; `IMenuPanelController`, `MenuPanelContext`, `MenuPanelControllers`, `CampaignPanelController`,
  `MainMenuButton`; `LobbyCameraPresets`, `LobbyCameraPreset`, `LobbyLodClasses`, `LobbyRenderCategory`, `LobbyGfxClasses`,
  `LobbyGfxClass`.

Release note: a mod keeps per-player data in its section of the profile, takes the loaded set in the host's order, gives its
main menu panel a controller and a camera preset of its own, and names how the lobby village draws a class of its own.

**One layout interpreter: every widget kind global, the widgets open, fonts and button styles as theme data**
(`Sadk.Presentation/Ui`, docs/remake/mod-api.md M12, api-26; a break in source for a mod that registered the avatar kind or
filled a builder's own kinds).

- `static System.Void Core.Game.Rendering.Avatars.AvatarView.Register(Sadk.Presentation.Ui.UiBuilder ui, Sadk.Presentation.Rendering.RenderContext rc)`
  `AvatarView.Register(Registrar to, RenderContext rc)`: the kind is an entry of `UiWidgetKinds.Registry` in a match's
  scope, which core.game registers when the match opens; a mod's layout in a match builds `avatar` elements without it.
- Unmarked, removed: `UiBuilder.Kinds` (the kinds of one builder). Every kind is an entry of `UiWidgetKinds.Registry`
  (`ctx.Register(UiWidgetKinds.Registry, "mykind", () => new MyWidget())`) and reaches every layout of its scope; the kinds the interpreter builds itself are `UiWidgetKinds.Base` (also `comboboxnew`, `listbox2`,
  `editex`, `dropdownmenu`, `overlaybutton`, `flash`, which screens added to their own builders before).
- Unmarked, changed: `UiSlider`, `UiTabs`, `UiProgress` and `UiGoodButton` are no longer sealed, and the `Setup` of the
  first three is `public virtual` (it was internal); `UiNode`, `UiButton`, `UiSlider`, `UiTabs`, `UiProgress` implement
  `IUiWidget`, which the builder calls for every kind.
- Marked from 0.4.0 on: `UiBuilder` (with `Intents`, `SetupPlain`, `Emit`, `ActionMeta`: an element's `action="intent"`
  emits the intent when the control is pressed), `UiElement`, `UiTemplates`, `UiText`, `UiPicture`, `UiTipLayout`,
  `IUiWidget`, `IUiTipOwner`, `UiNode`, `UiButton`, `UiGoodButton`, `UiGoodList`, `CountColour`; the theme data
  `UiButtonStyles` with `UiButtonStyle` (`engine.buttonStyles`) and `UiLayoutFonts` with `UiLayoutFont`
  (`engine.layoutFonts`); the kinds' constants (`MainMenuButton.Kind`, `MenuScroller.Kind`, `KeyBindingBox.Kind`,
  `UiClockSymbol.Kind`, `ChatPanel.Kind`) and `MainMenuMod.RegisterEntries`.
- Behaviour, no line changed: `UiFonts` and `TextPlacement.CaptionPoint(Vector2, int, Vector2, Vector2I)` read the theme
  data; with no entry of a mod's they give what they gave before.

Release note: a mod adds a widget kind once and every layout of its scope builds it, binds a button to an intent in its
layout (`action="mymod.go"`), and adds or replaces a button style or a font the layouts name.
**The selection's decisions as presentation rules; the hover tips, the placement classes' looks, the message kinds and the
map scripts' interface handlers as registries** (`Core.Game.Rendering.Selection`, `.BuildMode`, `.Messages`,
docs/remake/mod-api.md api-34, api-36).

- `static readonly Sadk.Engine.Mods.RegistryKey<System.Func<Sadk.Engine.Simulation.IWorldView, System.Int32, Core.Game.Rendering.Selection.SelectionTarget, System.String?>> Core.Game.Rendering.Selection.InfoBoxes.Choices`
- `static System.String? Core.Game.Rendering.Selection.InfoBoxes.Choose(Sadk.Engine.Simulation.IWorldView world, System.Int32 local, Core.Game.Rendering.Selection.SelectionTarget target) [ReadsWorld()]`
  a layer of the presentation rule `selection.box` (`[SlotImplementation] class MyBox(ISelectionBoxRule below) :
  SelectionBoxLayer(below)`, returning the box's name or `base.Box(q)`); the box a selection opens is
  `menuSelection.Decisions.Box.Box(new SelectionBoxQuery(world, local, target))`, the base game's alone
  `SelectionDecisions.Base`.
- Added: `ISelectionBoxRule` (`selection.box`), `ISelectionActionsRule` (`selection.actions`), their queries and core.game's
  `CoreGameSelectionBox` and `CoreGameSelectionActions`, `SelectionDecisions`; `HoverTips`, `HoverTipSource`,
  `HoverTipQuery`; `PlotLooks`, `PlotLook`, `PlotLift`, `PlotLookSet`; `IBuildOverlay.Looks` (a default member: an overlay
  of a mod compiles unchanged); `MessageKinds`, `MessageKind`; `ScriptUiPresenter`, `ScriptUiHandler`, `ScriptUiHandlers`;
  `MinimapSymbols` and `MapSymbolDef`.
- Unmarked, changed: `MenuSelection` takes the set's decisions as its last constructor argument (null: the base game's);
  `MessageTypes` is `MessageKinds` (`MessageKinds.Of(type)`, `MessageKinds.TypeOfFilterEntry(entry)`), and
  `MessageListModel.Filter` is gone (`Shows(type)`, `SetFilter(type, on)`); `BuildMenuModel.For`, `.Tab`, `.FirstTab`,
  `.HelpKey`, `ConstructionIcons.IconIndex`, `InfoMapRules.Lift` and `BuildingRules.DemolitionDust` take the looks of the
  world's placement classes as a last argument (null: the base game's classes); `StreetPreview.OnWater` is the kind's.
- Behaviour, no line changed: the world hover tooltip's tests, the build menu's tabs and help, the construction overlay's
  icons, the info overlay's lift, the demolition's dust and the selection's pick of a large building read the registries;
  core.game's entries are the original's tests, so the base game shows the same.

Release note: a mod picks the info box of a selection and the actions of the base game's boxes as presentation rules
(`selection.box`, `selection.actions`), adds hover tips, gives a placement class of its own a tab, an icon and a look,
and adds message kinds and map script interface handlers by name.

**The audio's decisions as presentation rules, its sounds as a typed event** (`Sadk.Presentation/Audio`, docs/remake/mod-api.md
M2, api-37; the audio was not marked before 0.4.0, so a mod built against 0.3 that used it compiles against the lines below).

- Changed within 0.4.0 (the line was never released): `Sadk.Presentation.Audio.AudioRules.ctor(Sadk.Presentation.Audio.IAudibleRule audible)`
  takes all five rules, `AudioRules(IAudibleRule, IEmitterTargetRule, IDuckingRule, ITrackPickRule, IBattleMusicRule)`; a mod
  does not build one, it asks `SoundSystem.Rules` or `AudioRules.From`.
- Changed within 0.4.0 (the line was never released):
  `static System.Collections.Generic.Dictionary<Sadk.Engine.Content.SoundType, System.String> Sadk.Presentation.Audio.AudioBuses.ByType { get; }`
  is the registry `AudioBuses.Routes` (an entry by the type's name, the bus's name its value, gone with its registration)
  over the original's table `AudioBuses.Base`; a mod of 0.3 that wrote into `ByType` registers its route instead
  (`ctx.Register(AudioBuses.Routes, nameof(SoundType.Gui), "MyMod.Interface")`).
- Unmarked, changed: `SoundSystem(SoundLibrary, ISoundOutput, Random?)` takes the set's rules,
  `SoundSystem(SoundLibrary, ISoundOutput, AudioRules, Random?)` (`AudioRules.None` without a set); the event
  `SoundSystem.Started` (`player, id, entry` as strings and ids) is `SoundSystem.OnStarted(Action<SoundStarted>)`, and a mod
  registers a consumer of `SoundEvents.Started` instead; `AudioMath.Duck`, `.EffectGain`, `.EmitterGain` and `.MusicTarget`
  are core.game's `CoreGameDucking`.
- Behaviour, no line changed: the audibility of an effect, an emitter channel's target, the ducking, the playlist's next
  track and the battle music are the mod set's presentation rules (`audio.audible`, `audio.emitterTarget`, `audio.ducking`,
  `audio.pickTrack`, `audio.battleMusic`), core.game's the original's as before; a set without core.game stands silent.
- Unmarked, changed: the constants of `UiSounds` are roles (`UiSounds.Click` is `"click"`, no longer `"uiClick0"`), whose
  sounds core.game's `audio/ui.xml` names; `UiSounds.Play` and `AudioService.PlayUi` take a role or, as before, a sound's
  name, so a mod built against 0.3 that played `UiSounds.Click` (compiled in as `"uiClick0"`) still sounds the same.
  The message kinds' sounds (`MessageKind.Sound`) are the roles `message1` / `message0`.
- Marked from 0.4.0 on: the whole audio system (`AudioService`, `MenuMusic`, `UiSounds`, `SoundSystem` and its players,
  `SoundLibrary`, `SoundEntry`, `AudioBuses`, `AudioMath`, `ISoundOutput`, `GodotSoundOutput`, `MatchAudio`,
  `GameMusicState`, …); `AudioService` is a service of the set (the host's `ModHost.ProvideServices`) and of a running
  match beside `MatchAudio`.

Release note: a mod changes how the game sounds by name (a presentation rule over `audio.pickTrack`, `audio.audible`, …) and
hears every sound that starts (`SoundEvents.Started`).
**The slot scope of settings** (`[SlotSetting]`, `SettingScope.Slot`, `MatchSlot.Values`, docs/remake/mods.md §6.2; no line of
the marked surface removed, a mod built against 0.3 compiles unchanged).

- Added: `SettingScope.Slot` (appended after `User`), `SlotSettingAttribute`, `MatchSlot.Values` and `MatchSlot.WithValue`,
  `MatchSettings.SlotDeclarations`, `.SlotValue`, `.SlotValues`, `.SlotRecord`.
- Behaviour, no line changed: two `MatchSlot`s are equal when their `Values` hold the same entries too (a record's equality
  compared the dictionary by reference); `MatchSetup.FormatVersion` is 8, and a set-up whose slots hold a value writes form 8
  (one without writes the form and bytes it wrote before).
- Behaviour, no line changed: `ModSettings.Get`, `Value` and `Set` refuse a slot setting, as `Get` refuses a match setting
  (its values are each set-up's); `SetValues` leaves a stored value of one out.
- Behaviour, no line changed: a `ComponentState` class's `[StartupSetting]`, `[MatchSetting]` and `[SlotSetting]` properties
  take the match's values on every state its type makes; a mod whose state class names a setting nobody declares no longer
  loads (before, the attribute was ignored there).

Release note: a setting may have a value per player slot (`[SlotSetting]`): its values are the match set-up's, a property
takes them as an `IReadOnlyList<T>` by slot, and a set-up without them keeps its bytes.

**A catalog's own settings, a slot setting of a registry kind's entries, core.game's AI profile per slot, the slot column's
opener** (`SimulationCatalog.Build`, `SlotSettingAttribute.Entries`, `.ComputerOnly`, `ISetupChoice`, `SetupChoices`,
`core.game.aiProfile`, docs/remake/mods.md §6.2; a match at the defaults keeps its identity, set-up bytes and checksum).

- Changed within 0.4.0 (the line was never released):
  `Core.Game.Rendering.FreeGame.SlotColumn.ctor(Sadk.Engine.Mods.ModSettings settings, System.Func<System.String, System.Boolean> hasText)`,
  `static Core.Game.Rendering.Options.OptionsItem Core.Game.Rendering.FreeGame.SlotColumn.ItemOf(Sadk.Engine.Settings.SettingDescriptor d, System.Func<System.String, System.Boolean> hasText)`
  and `static System.Func<System.String, System.String, System.Boolean> Core.Game.Rendering.FreeGame.SlotColumn.Accepts(Sadk.Engine.Mods.ModSettings settings)`
  take an optional `Sadk.Engine.Registry.Registry? registry = null` last (a setting of a registry kind's entries lists them
  and is checked against them);
  `System.Void Core.Game.Rendering.FreeGame.SlotColumnRow.Show(System.Boolean visible, System.Boolean editable)` takes
  `System.Boolean computer = false` last (a setting for computers only stands in a computer's row alone).
- Changed, no break: `type class Sadk.Engine.Content.AiProfileDef : Sadk.Engine.Registry.Def` implements
  `Sadk.Engine.Registry.ISetupChoice` (new in 0.4.0) and has `Title` and `Offered` (new, presentation fields).
- Added: `SlotSettingAttribute.Entries`, `.ComputerOnly`, `SettingDescriptor.Entries`, `.ComputerOnly`, `ISetupChoice`,
  `SetupChoices`, `AiProfileQuery.Chosen`, `ComputerPlayerSystem.ChosenProfiles`, `SlotColumn.Places`, `.Shows`,
  `.InColumn`, `.MoreName`, `.PanelName`, `.MoreText`, `SlotColumnPlace.MoreTemplate`, `.PanelTemplate`,
  `SlotColumnRow.Items`, `.Places`, `.Spacing`, `.PopupLayer`, `.Rest`, `.Open`, `.ToggleRest`, `SettingDescriptor.AppliesTo`,
  `MatchSlot.Applicable`, `MatchSettings.SlotDeclaration`; unmarked: `NetSessionOptions.SlotSetting`, `FreeGameSetup.SlotSetting`.
- Behaviour, no line changed: a slot holds only the values whose setting applies to its kind (`SettingDescriptor.AppliesTo`:
  a setting for computers only a computer's slot alone). The free game drops the others where a row's kind changes, a room's
  host before its description goes out, a room's set-up and a world's set-up hold none; a world leaves a stale one of an
  older room or save out without a warning, so its set-up, its saves and its identity are the plain set-up's.
- Behaviour, no line changed: `SimulationCatalog.Build` declares the attribute settings of its sources into the settings it
  is given, or into new ones (`ModSettings.DeclareMod`, each class once per mod): a catalog built without a mod set's
  settings takes them at their defaults where it refused a setting property before, and a setting a source declares twice is
  its error. `ModSettings.DeclareMod` over classes passes over a class it declared for the mod before.
- Behaviour, no line changed: `CoreGameAiProfile` plays the set-up's choice for the slot (`AiProfileQuery.Chosen`), else the
  level's profile as before.
- Changed within 0.4.0 (the line was never released):
  `System.Collections.Generic.IReadOnlyList<System.String> Core.Game.AI.ComputerPlayerSystem.ChosenProfiles { get; set; } [SlotSetting("aiProfile", Entries = "aiProfile", ComputerOnly = true, Default = "", Description = "AI profile")]`
  is `Unlisted = true`: the setting stands in no slot column; the set-ups' difficulty list sets it (the levels, then every
  offered AI profile that is no level, `AiProfileDef.Offered`; the campaign's three are not offered, core.game's
  `defs/ai-levels.xml`). The world plays a stored value as before, a map script any profile.
- Behaviour, no line changed: the rows' type combo chooses who sits there (`FreeGameSetup.AiEntry`, `!core.game.ai`) and a
  computer's row its difficulty in a list of its own (`PlayerDifficulty`, core.game's `patches/ai-difficulty.xml`; unmarked:
  `AiDifficulties`, `FreeGameSetup.Difficulties`, `.SetDifficulty`, `.DifficultyEntry`, `.ShowsDifficulty`); the slot column
  stands below it with two places (`patches/slot-settings.xml`). The free game's team button reaches a team per row that
  plays, as a room's does, and a team without an emblem shows its number in both set-ups (unmarked: `TeamEmblems`, core.game's
  `visuals/team-emblems.xml`; `FreeGameSetup.MaxTeam` and `RoomRows.TeamIcons`, `.TeamLook` removed). A room's host refuses a
  computer's level or AI profile the set-ups do not offer (unmarked: `NetSessionOptions.AcceptAiLevel`,
  `.AcceptComputerValue`).

Release note: a computer seat's difficulty is chosen in the free game's and a room's rows, one list of the levels and every AI
profile a mod adds (a mod withdraws its own with `Offered="false"`); a slot setting may offer a registry kind's entries and be
for computers only; the free game's teams reach a team per player.

**The game's analyzers in the SDK** (`sdk/analyzers/Sadk.Analyzers.dll`, docs/remake/mods.md §6.2; no line of the marked
surface changed).

- Behaviour, no line changed: a mod built with the SDK's `Mod.props` gets the analyzers: a simulation assembly that reads a
  setting by its name (`ModSettings.Get`, `Value`, `GetMatchDefault`, `MatchDefault`, `NextValue`, `MatchSettings.Get`,
  `Value`) no longer builds (error SADK1003); take the setting as a `[StartupSetting]`, `[MatchSetting]` or `[SlotSetting]`
  property. The game runs the same analyzers over a source mod's simulation part, which then no longer loads. Client code
  is not checked. The open-by-default rule (SADK1001) checks only core.game's own projects.

Release note: a mod's simulation code that reads a setting by its name is now an error (SADK1003) when built with the SDK
and when loaded as source.

**The base game's settings by attribute, the settings sections as a registry, typed options items** (`[OptionsTab]`,
`ModSettingAttribute.Unlisted`, `SettingsSections`, `OptionsItem`, `OptionsControlKinds`, docs/remake/mods.md §6.2; the
options plan and every declaration as before, `SettingsDumpTests`).

- Removed: `System.Void Core.Game.Rendering.CoreGameSettings.Declare(Sadk.Engine.Mods.ModSettings s)`,
  `System.Void Core.MainMenu.MainMenuSettings.Declare(Sadk.Engine.Mods.ModSettings s)`,
  `System.Void Core.MapEditor.EditorSettings.Declare(Sadk.Engine.Mods.ModSettings s)`, and the interface of
  `type sealed class Core.MapEditor.EditorSettings : Sadk.Engine.Mods.ISettingsStage`: the three classes declare their settings
  by attributes (core.game's, core.mainmenu's and core.mapeditor's code is read as any mod's), so they are no settings stage.
  Replacement: nothing to call; a tool or a test without a mod set declares them with `CoreGameSettings.DeclareAll(s)` and
  `EditorSettings.DeclareAll(s)` (core.game's, core.mapeditor's), or `s.DeclareMod("core.mainmenu", new[] { typeof(MainMenuSettings) })`.
  `MainMenuSettings` is a static class.
- Added: `OptionsTabAttribute` (a tab by attribute), `ModSettingAttribute.Unlisted`; `SettingsSections`, `SettingsSectionEntry`
  and `EngineOptions.Sections` (the registered sections with their owner and control prefix); the section model
  `SettingsSection`, `SettingsSectionAttribute`, `SettingAttribute`, `SettingsSchema`, `SettingInfo` marked (unchanged);
  core.game's `OptionsItem`, `OptionsValue`, `OptionsControlKind`, `OptionsControlKinds` (`Registry`, `Base`, `Of`).
- Unmarked, changed: `EngineOptions.Sections` was the list of section types and is the registry; `OptionsLayout.Generic`,
  `.ModElement`, `.ModSlider` and `.ControlPrefixes` are gone (`OptionsLayout.Element(item)`, `OptionsItem.OfEngine`, `.OfMod`,
  `SettingsSectionEntry.ControlPrefix`), and `OptionsLayout.SliderOf`, `.SliderValue`, `.SettingValue` take a
  `SettingDescriptor`.
- Behaviour, no line changed: `ModSettings.DeclareMod` declares every class's `[OptionsTab]` before the sections.

Release note: a mod adds an options tab by attribute and shows its settings by a control kind of its own
(`OptionsControlKinds.Registry`).

**The HUD's services, the in-game menu and the typed commands as registries** (`HudFrame.Services`, `GameMenu`,
`TypedCommands`, docs/remake/mods.md §14.5; no line of the marked surface removed, a mod built against 0.3 compiles
unchanged unless it used the unmarked classes below).

- Behaviour, no line changed: the base HUD widgets offer what the others reach as interfaces in `HudFrame.Services`
  (`IMinimapHud`, `IMessagesHud`, `IStatisticsHud`, `ISelectionPictureHud`, `IGoodsBarHud`, `IMessageFilterHud`,
  `IGameMenuHud`, `IQuestLogHud`, `IQuestLinesHud`, `ISacrificeTargetsHud`, `ISacrificeBarHud`, `ISacrificeEffectHud`,
  `IChatHud`, `ITutorialHud`); the frame's accessors (`HudFrame.Minimap`, `.Messages`, `.Menu`, …) read them there. A
  widget registered under a base element's name that does not offer the base one's interface leaves out what the others
  showed through it, with one line in the log per widget that needs it.
- Behaviour, no line changed: the base widgets name what they need built first as `after:` anchors (their orders stay).
- Unmarked, removed: `HudFrame.Widget<T>(element)` (ask the frame's services for the interface), `GameMenuWidget.Choose`,
  `.OfferLoad`, `.OffersLoad` (the menu's entries are `GameMenu.Registry`, each emitting its intent
  `core.game.gamemenu.save` .. `.quit`; `IGameMenuHud.Refresh` asks the entries again), the class `TypedCheats` and
  `ChatPanel.Cheats` (`TypedCommands.Registry`; `ChatPanel.TypedLine`). The intents that click a widget's parts for
  unattended runs (`core.game.topbar`, `core.game.requester`, `core.game.loadpanel`, …) are handled by `HudTestHandlers`;
  their ids and parameters did not change. `MatchView.ToggleFreeFlight` is public (`IMatchCamera`).
- Behaviour, no line changed: the match part `core.game.camera` offers `IMatchCamera` in the match's services, so it is
  named among the parts the close undoes.

Release note: the in-game menu and the chat's typed commands are registries a mod adds to (`GameMenu.Registry`,
`TypedCommands.Registry`); the HUD's widgets reach one another through interfaces in `HudFrame.Services`.

**The match's parts and record consumers through the open registries** (`BaseMatchParts`, `BaseRecordConsumers`,
docs/remake/mods.md §14.5; no line of the marked surface removed, a mod built against 0.3 compiles unchanged).

- Behaviour, no line changed: `MatchParts.Registry` holds the base game's parts too, under `core.game.<name>` with the
  orders 100 to 800 (`BaseMatchParts`); `core.game.environment` moved from the order 0 to 800, so it is still installed
  after the end-of-game dialogs. A mod's part registered with an order below 1000 is now installed between the base game's
  parts of that order (before: after all of them); without an order (1000) it comes after them as before.
- Behaviour, no line changed: `MatchServices` entries are put over the match's services once the parts below 1000 are
  installed (before: once the base game's hand-wired parts were), still before a mod's part of the default order.
- Behaviour, no line changed: `MatchEvents.OnRecord(handler)` is an entry of `MatchEvents.Records` at the order 1000, so it
  still gets each record after the base game's consumers; the base game's consumers are named entries below it
  (`BaseRecordConsumers`) that a mod's part replaces, wraps, leaves out or goes between.

Release note: the match's base parts and the consumers of its tick records are named, ordered registry entries; a mod
replaces one, leaves it out or puts its own between two (`BaseMatchParts`, `BaseRecordConsumers`).

**The renderer's feeds as record consumers of their own, what they keep as services** (`BaseFeeds`, `WorldFeeds`,
docs/remake/mod-api.md §5.5, api-23; a mod built against 0.3 compiles unchanged unless it set a layer's `Source`).

- Changed within 0.4.0 (the line was never released): `const System.String Core.Game.Rendering.BaseRecordConsumers.Feeds = "core.game.feeds"`
  and `const System.Int32 Core.Game.Rendering.BaseRecordConsumers+Order.Feeds = 600`: the one consumer of the feeds is one
  per feed (`BaseFeeds`, `core.game.feeds.objects` 600 to `core.game.feeds.buoyFires` 665); name the feed to go before or
  after (`after: BaseFeeds.Buildings`).
- Unmarked, changed: `BuildingLayer.Source` and `StreetLayer.Source` are `AddSource(source)`, a list of sources each
  disposed to take it away; `WorldFeeds.InstallEffects` returns the effects' consumer (`FeedEntry`) for the part to register,
  `WorldFeeds.Apply` runs the feeds in their order outside a match, `WorldFeeds.Offer` registers them in a match.
- Marked from 0.4.0 on: the layers' sources (`IBuildingSource`, `IBuildingSink`, `BuildingSpawn`, `RemainsSpawn`,
  `BuildingState`, `BuildingUpgrade`, `BuildingExit`, `IStreetSource`, `IStreetSink`, `StreetSpawn`, `DoorPathSpawn`),
  `BuildingLayer.AddSource`, `StreetLayer.AddSource`.
- Added: `BaseFeeds`, `IBuildingInputs`, `ISettlerInputs`, `IShipInputs` (the match's services), `MatchStreams`, the engine's
  `IStreamStore<T>`.
- Changed, no break: `type sealed class Sadk.Engine.Simulation.ReadModel.StreamStore<T>` implements
  `Sadk.Engine.Simulation.ReadModel.IStreamStore<T>` (new in 0.4.0, the line was never released).
- Behaviour, no line changed: a record's events reach the feeds feed by feed where one consumer handed each event to every
  feed in turn (each layer's calls keep their order); the frame profile names the feeds `core.game.feeds.<name>` (they were
  `feeds.<name>` inside `core.game.feeds`); the building and street layers take their sources once the mods' match services
  are put over the match's, so a service over `IBuildingSource` is what they draw from.

Release note: each of the renderer's feeds is a named record consumer a mod goes between, wraps or replaces; what they keep
of the records (a building's, settler's or ship's render inputs) is the match's service, and the building and street layers
draw from sources a mod adds or wraps.

**Looks as documents keyed by kind** (docs/remake/mod-api.md api-35, M12; a mod that names no class below builds
unchanged).

- Added: `StreetLook`, `StreetLooks` (`visuals/streets.xml`: a street kind's look by its name, `<Default>`; the original's
  four as `StreetLooks.Original`), `StreetLookTable` (a street number's look through the match's kinds);
  `BorderPostLook`, `BorderLooks` (`visuals/borders.xml`: the land and water posts' model, shader and height).
- Unmarked, changed: `MapObjectVisuals.BorderLand` and `.BorderWater` are gone with `<Border land water>` of
  `visuals/map-objects.xml` (the posts' models are `<Post kind model>` in `visuals/borders.xml`), and the constants
  `BorderLayer.OriginalLand`, `.OriginalWater`, `.LandShader`, `.WaterShader` with them (`BorderLooks.Original`);
  `FlagNodes.Add` takes whether the street is paved instead of its number; `TerrainTypes.Get` gives the default type for a
  number the table lacks (`Has` tells an entry of its own); `MapData.StreetKinds`, `SimulationStreets.Kinds`,
  `CharacterEvasion.StreetLooks` and `CarrierBoats.StreetLooks` added.
- Behaviour: a building or remains type without a descriptor is drawn with the same tribe's descriptor of
  `visuals/buildings.xml <Default building ruin>` (the depot, the small ruin) and reported, where it was left out; a
  ground pattern whose type the table lacks is drawn with `shaders/terrain/types.xml <Default type>` (plain), where it
  was left out; a street of a mod's kind draws by its look (a land street without one, as before).

Release note: how a street kind and a border post look is a presentation document a mod patches; a building, a street or
a texture whose look is missing is drawn with a default look and named in the report instead of left out.

**The minimap's parts, the exploration source and the flag by soldier kind** (docs/remake/mod-api.md api-35, M12; a mod
that makes no military flag state builds unchanged).

- `Core.Game.Rendering.Buildings.MilitaryFlagState.ctor(System.Boolean Active, System.Int32 Soldiers, System.Boolean Bow, System.Boolean Military, System.Int32 Zone)`
  Now `MilitaryFlagState(bool Active, int Soldiers, int SoldierKind, bool Military, int Zone)`: the flag names the soldier
  kind (0 sword, 1 bow, a mod's further kinds) instead of whether it is not the sword.
- `System.Boolean Core.Game.Rendering.Buildings.MilitaryFlagState.Bow { get; init; }`
  Now `SoldierKind { get; init; }`: `Bow: true` is `SoldierKind: 1`.
- Added: `MinimapContributors` (the registry `core.game.minimapContributors` of the minimap's parts by name and order, the
  base game's seven), `IMinimapContributor`, `MinimapContext`; `MinimapSource` marked; `MinimapSymbols.TypeOf`, `Add` and
  `Remove` by name; `IExplorationSource` (the map's exploration source, a service of the map) with the base game's
  `ViewerExploration`; `IFogOfWar.Suspend` (a default that does nothing; `FogOfWarLayer` implements it).
- Unmarked, changed: `BuildingRules.FlagMesh` takes the building looks (`visuals/buildings.xml`, whose
  `<MilitaryFlags>` gives each soldier kind its meshes, `<Kind number>` a further one's, `<Default kind>` the flag of a kind
  without meshes: `BuildingLooks.FlagKinds`, `.DefaultFlagKind`, `.FlagKind`); `MinimapPixels.PaintTerritory` takes the
  exploration as a function; `MinimapView` builds its pictures and symbols from the registry (`Parts`, `Context`; its
  `Overview` is the picture part's, `MinimapPicture.Overview`); `MapChangeRelay.Copies`.
- Behaviour: a soldier kind past the base game's two shows the default kind's flag (the swords') instead of the bowmen's; a
  mod's `<symbol>` in `mapSymbols.xml` without a `type` is numbered after the document's largest; what the fog, the
  minimap, the hover tip and the harbour's effect show explored is the map's exploration source, which a mod wraps.

Release note: the minimap's pictures and symbols are parts a mod adds to, replaces or wraps by name; what the local player
is shown explored is one source the fog, the minimap and the hover tip read, which a mod wraps; a soldier kind's flag comes
from the building looks.

**Shader globals, the map layers' order and the map's environment through the registries** (docs/remake/mod-api.md
api-35, M11, M12; a mod that declared no shader global and implements no `IMapEnvironment` builds unchanged).

- `static System.IDisposable Sadk.Presentation.Rendering.RenderGlobals.Declare(System.String name, Godot.RenderingServer+GlobalShaderParameterType type, Godot.Variant value)`
  Removed (decision 6 of 0.4.0: a static registration breaks without a shim): a global is an entry of
  `RenderGlobals.Registry` (`engine.shaderGlobals`: a `ShaderGlobal(type, default)` by name) that goes with its owner.
  Instead of `ctx.Own(RenderGlobals.Declare(name, type, value))` write
  `ctx.Register(RenderGlobals.Registry, name, new ShaderGlobal(type, value))`, or `RenderGlobals.Register(ctx.Registrar,
  globals)` for a list of `RenderGlobals.Global`; `RenderGlobals.Set` is unchanged.
- `System.Boolean Core.Game.Rendering.IMapEnvironment.ShowAll { get; }`
  Now `{ get; set; }`: the map editor sets it on the map's environment, whoever serves it. A class implementing
  `IMapEnvironment` adds the setter.
- `Core.Game.Rendering.MapEnvironmentLayer? Core.MapEditor.EnvironmentView.EnvironmentLayer { get; }`
  Now `IMapEnvironment? Environment { get; }`: the map view's environment service (core.game's layer, a mod's, or a wrap
  of either), not core.game's class.
- Added: `RenderGlobals.Registry`, `ShaderGlobal`, `RenderGlobals.Global`, `RenderGlobals.Register`,
  `OriginalLobbyMaterials.Globals` (the lobby village's), `RenderGlobals.Set` marked (unmarked: `ShaderGlobalServer`, what
  keeps Godot's rendering server to the declarations of the scopes the game hands it, the process's and the mod set's);
  `RegistryKey.Conflict` (a registration the key refuses beside the one below, left out and reported with both
  owners: a second declaration of a global with another type), `Registry.Problems`, `RegistrySet.Problems()`;
  `RegistryAnchors` and `RegistryKey.Anchors` (`Constraints`: an entry's `after:` and `before:` are constraints of the
  order, the world layers' registries use them); `WorldLayerAttribute.After` and `.Before`, an optional
  `RegistryEntryAttribute.Order` (`GivenOrder`); `MapLayers.Fog` … `MapLayers.BuildOverlay` (the names of core.game's
  fifteen layers), `RendererMod.RegisterGlobals`, `RendererMod.RegisterLayers`; `IMapEnvironment.Current`, `.Hour`, `.Probe`,
  `.NoFog`, `.Preview`, `.HourShown` and `.Refresh()` (defaults that read nothing and ignore what is set), `EnvValues` marked.
- Behaviour: a world layer's `after:` or `before:` is a constraint of the order. A layer without an order of its own stands
  right beside the layer it names, as before; one with an order stays at it when that keeps the constraint (it was moved
  beside the named layer whatever its order) and else moves just past the named layer. A constraint naming a layer nobody
  registers, and the constraints of a cycle, are left out and reported with the owners (the renderer's report, the game's
  log `mods: registry …`); the layer stands at its order. The base game's order is unchanged. In every registry an anchor
  nobody registers is reported the same way.

Release note: a mod's shader globals are registrations that go with it, and two mods that declare a global with different
types are both named; a mod's map layer is placed after or before a named layer instead of by a guessed number; the map
editor's environment controls steer whatever serves the map's environment, a mod's too.

**Render classes and clip event kinds by registration** (docs/remake/mod-api.md api-35; a mod that registered a character
family resolver builds again with a class).

- `static readonly Sadk.Engine.Mods.RegistryKey<System.Func<Core.Game.Rendering.Characters.CharacterLibrary, System.String, Core.Game.Rendering.Characters.CharacterVisual?>> Core.Game.Rendering.Characters.CharacterFamilies.Registry`
  Now `RegistryKey<CharacterClass>`: a family's entry is its render class, which resolves a type's visual (`Resolve`) and
  gives the flags the renderer and the interface read instead of the family's name (`FollowsGround`, `ProfessionOf`,
  `Pick`, `RadiusShare`, `Prepared`). The base game's four are `CoreGameSettlerClass`, `CoreGameOxClass`,
  `CoreGameAnimalClass` and `CoreGameShipClass`; derive from one to change a flag. `CharacterFamilies.ClassOf(family)`
  reads the class in the current scope.
- Added: `ClipEventKinds` (the registry `core.game.clipEventKinds` of the clip event kinds by element name, the base game's
  `Sound` and `Particle`), `ClipEventKind`, `ClipEventContext`, `CoreGameSoundEvent`, `CoreGameParticleEvent`; `ClipEvent`,
  `ClipEventRunner`, `ClipPlace`, `IClipPlaces`, `ClipParticleEvent`, `ClipSoundEvent`, `WorldSounds` marked; `AnimationEvent` marked with
  `Attributes` (every attribute of the event's element); `BuildingClip` marked, with its `Name` and `Door`, and
  `IBuildingPlaces.PlayClip` (a type's clip by its name); `CharacterClass`, `CharacterPick`, `CharacterFamily`,
  `CharacterSpec`, `CharacterPose`, `CharacterRecord.Class`, `.Profession`, `.FollowsGround`; `MapRenderer` and the effect
  and model classes (`PfxFile`, `PfxJson`, `PfxCurve`, `PfxRenderer`, `SadkModel` and its parts, `ModelAsset`,
  `ModelLoader`).
- Changed within 0.4.0 (the lines were never released): an event's place is an `IClipPlaces` with the model's `owner` and
  `slot` key in place of a function (`Make(context, e, places, owner, slot)`; `places.PlaceOf(owner, slot)` is its place now),
  and `ClipEventRunner.Of` always takes a `ClipEventContext`:
  `Core.Game.Rendering.Audio.ClipSoundEvent.ctor(Core.Game.Rendering.Audio.WorldSounds sounds, System.Single start, System.Single duration, System.Int32 sound, System.Func<Godot.Vector3?> where)`,
  `Core.Game.Rendering.Clips.ClipParticleEvent.ctor(Core.Game.Rendering.Particles.IParticles particles, Sadk.Formats.Settings.AnimationEvent e, System.Func<Core.Game.Rendering.Clips.ClipPlace?> place)`,
  `abstract Core.Game.Rendering.Clips.ClipEvent? Core.Game.Rendering.Clips.ClipEventKind.Make(Core.Game.Rendering.Clips.ClipEventContext context, Sadk.Formats.Settings.AnimationEvent e, System.Func<Core.Game.Rendering.Clips.ClipPlace?> place)`,
  `override Core.Game.Rendering.Clips.ClipEvent? Core.Game.Rendering.Clips.CoreGameParticleEvent.Make(Core.Game.Rendering.Clips.ClipEventContext context, Sadk.Formats.Settings.AnimationEvent e, System.Func<Core.Game.Rendering.Clips.ClipPlace?> place)`,
  `override Core.Game.Rendering.Clips.ClipEvent? Core.Game.Rendering.Clips.CoreGameSoundEvent.Make(Core.Game.Rendering.Clips.ClipEventContext context, Sadk.Formats.Settings.AnimationEvent e, System.Func<Core.Game.Rendering.Clips.ClipPlace?> place)`,
  `static Core.Game.Rendering.Clips.ClipEventRunner? Core.Game.Rendering.Clips.ClipEventRunner.Of(System.Collections.Generic.IEnumerable<Sadk.Formats.Settings.AnimationEvent> list, Core.Game.Rendering.Audio.WorldSounds? sounds, Core.Game.Rendering.Particles.IParticles? particles, System.Func<System.String?, System.Func<Core.Game.Rendering.Clips.ClipPlace?>> placeOf)`
- Unmarked, changed: `CharacterSpec.Profession` and `.FollowGround` are null unless set (the family's class gives them;
  `CharacterRecord` holds the ones in use); `ClipEventRunner.Of` takes a `ClipEventContext`; `BuildingDescriptor` holds its
  clips by name (`Clips`, `Clip(name)`; `DoorOpen`, `DoorClose` and `Working` read from it).

Release note: a mod adds a kind of clip event (an element of a clip in `buildings.xml` or an animation list, made into an
event by its kind), a character family with its own render class, and clips of a building type by any name, which it plays
through `IBuildingPlaces.PlayClip`; the base game's entries are replaced or wrapped by their names.

**Components on screen: a component's command names its holder** (`ComponentAction` version 2, the row kinds, the player's
and the world's panels, docs/remake/mod-api.md §5.6; a mod built against 0.3 compiles and runs unchanged).

- `type sealed record Core.Game.Village.ComponentAction : Sadk.Engine.Simulation.IGameCommand, System.IEquatable<Core.Game.Village.ComponentAction> [GameCommand("core.game.componentaction")]`
  Now `[GameCommand("core.game.componentaction", Version = 2)]` with a fourth field `Kind` (the holder's kind, `""` for
  an entity whose kind the world knows). The three-field constructor stays and means what it meant (an entity's
  component); `ComponentAction.Of(holder, component, action)` names a player's or the world's holder, `Holder` reads it
  back. A command log or replay of version 1 reads as before (its commands with `Kind` `""`).
- Added: `ComponentRows` (the registry `core.game.componentRows` of the row kinds by record type), `ComponentRowKind`,
  `ComponentRowPlace`; `ComponentPanelModel`, `ComponentSectionsQuery`, `ComponentPresenceQuery`; the HUD's
  `IComponentPanelHud` and `ComponentPanelBody`; `InfoBoxPart.Holder` (the info box's sections are any selected
  entity's, not only a building's).
- Unmarked, changed: `ComponentSectionsView.Build` takes the holder and a good's picture instead of the info box view;
  `Refresh` takes the sections alone.

Release note: a component's section shows wherever its holder is shown: an entity's in its info box (a building's, a
ship's, a flag's, a street's), a player's in the panel of the top bar's new button, the world's beside the quest log; its
buttons send the component's command for that holder, and a mod draws rows of its own kinds.

**One event dispatcher, delivery to base types** (`EventDispatcher`, design-principles §4.5; source compatible unless a
handler of a base event relied on not seeing the derived ones; a mod built against 0.3 is built again).

- `System.Void Sadk.Engine.Simulation.World.On<T>(Sadk.Engine.Simulation.SimSystem owner, System.Action<T> handler)`
  Now returns `IEventSubscription` (dispose it to stop). Nothing to change in a mod's source.
- `protected System.Void Sadk.Engine.Simulation.SimSystem.On<T>(System.Action<T> handler)`
  Now returns `IEventSubscription`. Nothing to change in a mod's source.
- Behaviour, no line changed: `World.On<T>`, `SimSystem.On<T>`, `MatchEvents.On<T>` and a C# map script's `On<T>` hand a
  handler the events of `T` **and of every type derived from it**; before, only events of exactly `T`. The base events with
  derived types are `EntityAdded` (`BuildingAdded`, `StreetAdded`, `RemainsAdded`, `ProjectileAdded`, `ShipRouteAdded`,
  `DepositShown`) and `EntityRemoved` (`BuildingRemoved`). A handler of `EntityAdded` or `EntityRemoved` that means one
  kind tests `e.Kind` (a `GameSystem`'s `OnSettlerSpawned` and `OnSettlerRemoved` do); one that kept state per entity id
  and assumed it saw no buildings checks the kind before it acts.

Release note: events reach the handlers of their base types too (`On<EntityRemoved>` now also gets `BuildingRemoved`);
`On<T>` returns a subscription that can be disposed.

**Components on everything: the engine's store** (`ComponentStore`, `World.Components`; a mod that only lists components
on building types and reads them with `building.Component<T>(name)` compiles unchanged).

- `type sealed record Core.Game.Village.BuildingComponent : System.IEquatable<Core.Game.Village.BuildingComponent>`
  and its members:
  `Core.Game.Village.BuildingComponent.ctor(Sadk.Engine.Content.SlotUse Use, Sadk.Engine.Simulation.IComponentType Type, Sadk.Engine.Simulation.ComponentState State)`,
  `Sadk.Engine.Content.SlotUse Core.Game.Village.BuildingComponent.Use { get; init; }`,
  `Sadk.Engine.Simulation.IComponentType Core.Game.Village.BuildingComponent.Type { get; init; }`,
  `Sadk.Engine.Simulation.ComponentState Core.Game.Village.BuildingComponent.State { get; init; }`,
  `System.String Core.Game.Village.BuildingComponent.Name { get; }`.
  Replaced by the engine's `ComponentInstance` (`Sadk.Engine.Simulation`), with the same `Use`, `Type`, `State` and
  `Name`, and `Holder`, `Origin`, `Live`, `Context`; the store makes it, so it has no public constructor.
- `System.Collections.Generic.IReadOnlyList<Core.Game.Village.BuildingComponent> Core.Game.Village.Building.ComponentStates { get; }`
  Now `IReadOnlyList<ComponentInstance>`: the listed components in the type's order, then those of the building's kind
  and of operations, by name.
- `Core.Game.Village.BuildingComponent? Core.Game.Village.Building.Component(System.String name)`
  Now returns `ComponentInstance?`.
- Behaviour, no line changed: `ComponentTypes.Check` accepts components on any definition (before: an error outside
  building types); `ComponentAction` reaches the component of any entity; a saved building component whose name the
  building's type does not list is kept as attached by an operation when its type is registered (before: skipped with a
  warning).
- The shipped mods' saves: their per-entity and per-player tables are components now. A save of 0.3 is read into them
  (`ISaveUpgrade`, a class of each mod's): Archery's wounds (the system `archery.wounds` is gone), Guild's planks per
  sawmill (`GuildLedger.Planks`), WarehouseBan's bans (the section of `warehouseban.bans`), NavalCombatFix's lent ships,
  defence holds and waits (`CombatBook.LentShips`, `Holds`, `WaitSince`, `InvasionSystem.WaitStarts`: read-only views
  now), Hill's held ticks (the system `hill.state` is gone; `Held.Of(world, player)`). Only a builder promised by
  BuilderProfession before the save walks home as a plain builder: his promise was his look, which a save does not hold.
  The base game's saves are unchanged. Your own mod's section of a system you removed or turned into components is
  dropped, and the player told of it, unless an `ISaveUpgrade` of yours reads it.
- The shipped mods' behaviour: Archery's wounds stay with a settler through a change of profession (before: a settler's
  type change healed them). The others behave as before.

Release note: mods keep state on any entity, a player or the match as components (`World.Components`); what the shipped
mods kept in a save made under 0.3 is read into them.

**Mod states by name** (`ModState`, `ModStates`; mods.md §14.2): a state of a mod's own in a base game's state machine is
declared by name and numbered by it, the same in every load order; the numbered constants go (a clean break).

- `const System.Int32 Core.Game.Navy.MilitaryMission.FirstModState = 256`
- `const System.Int32 Core.Game.Navy.ShipExpedition.FirstModState = 256`
- `const System.Int32 Core.Game.Navy.ShipFerry.FirstModState = 256`
- `const System.Int32 Core.Game.Settlers.NamedSettler.FirstModState = 256`
- `const System.Int32 Core.Game.Transport.StreetCarrier.FirstModState = 256`

  Declare each state as `public static readonly ModState Docked = new("mymod.docked");` (the mod's id first). It converts
  to its number, so a comparison with a state and `Enter(Docked)` compile as before; a `case Docked:` becomes an `if` or a
  `when` (a `ModState` is no constant). `ModStates.First` (0x100) is the lowest number of a mod state,
  `ModStates.IsModState(state)` tells one. The load refuses one state name in two mods.
- The shipped mods' saves: a save of 0.3 with a ship or settler in a mod's state (Fleet's docked ship, NavalCombatFix's
  pickup and invasion, a herald walking or calling) holds the old number (0x100 and up), which an `ISaveUpgrade` of the
  mod turns into the named state. A mod of yours with numbered states does the same, or its ships and settlers stand in
  a state nothing drives. The base game's saves are unchanged.

Release note: a mod's own states are named (`ModState`) and keep their meaning whatever the load order; ships and settlers
in a shipped mod's state in a save made under 0.3 go on in it.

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

**The open registries** (docs/remake/mods.md §14.5; a clean break: the static `Register` methods are gone without a
forwarding member, a mod that registers is changed and built again). Every registry is a `Registry<T>` behind a
`RegistryKey<T>`; a mod registers with `ctx.Register(key, name, value, order)`, wraps with `ctx.Wrap(key, name, …)`, and
its entries go with it by its id: no handle, no `ctx.Own`, no `OnUnload` for them.

- `static System.IDisposable Sadk.Presentation.Rendering.WorldLayers.Register(System.String world, System.String name, System.Int32 order, System.Func<Sadk.Presentation.Rendering.IWorldLayer> create)`
  `ctx.Register(WorldLayers.Of(world), name, create, order)` or `[WorldLayer(world, name, Order = …)]` on the layer class.
- `static System.IDisposable Core.Game.Rendering.MapLayers.Register(System.String name, System.Int32 order, System.Func<Core.Game.Rendering.IMapLayer> create)`
  `ctx.Register(MapLayers.Registry, name, create, order)` or `[MapLayer(name, Order = …)]`.
- `static System.IDisposable Sadk.Presentation.Rendering.WorldServices.Register<T>(System.String world, System.Func<Sadk.Presentation.Rendering.WorldRenderer, T?, T?> create)`
  `ctx.Register(WorldServices.Of(world), name, ScopeService<WorldRenderer>.Of<T>(create))`.
- `static System.IDisposable Core.Game.Rendering.MapServices.Register<T>(System.Func<Core.Game.Rendering.MapRenderer, T?, T?> create)`
  `ctx.Register(MapServices.Registry, name, MapServices.Of<T>(create))`.
- `type sealed class Sadk.Presentation.Rendering.RenderServices`
- `System.Collections.Generic.IReadOnlyList<System.ValueTuple<System.Type, System.Type>> Sadk.Presentation.Rendering.RenderServices.Offered { get; }`
- `System.IDisposable Sadk.Presentation.Rendering.RenderServices.Provide<T>(T service)`
- `System.Void Sadk.Presentation.Rendering.RenderServices.Clear()`
- `T? Sadk.Presentation.Rendering.RenderServices.Get<T>()`
  Now `RenderServices : ServiceContainer`; the members are inherited (`Get`, `Provide`, `Wrap`, `Offered`, `Clear`). Nothing to change in a mod's source.
- `static System.IDisposable Core.Game.Rendering.Hud.HudWidgets.Register(System.String element, System.Int32 order, System.Func<Core.Game.Rendering.Hud.IHudWidget> create)`
  `ctx.Register(HudWidgets.Registry, element, create, order)` or `[HudWidget(element, Order = …)]`.
- `static System.IDisposable Core.Game.Rendering.MatchParts.Register(System.String name, System.Func<Core.Game.Rendering.MatchContext, System.IDisposable?> install)`
- `static System.IDisposable Core.Game.Rendering.MatchParts.Register(System.String name, System.Int32 order, System.Func<Core.Game.Rendering.MatchContext, System.IDisposable?> install)`
  `ctx.Register(MatchParts.Registry, name, install)` (order 1000, after the base game's, when none is given) or `ctx.Register(MatchParts.Registry, name, install, order)`.
- `static System.IDisposable Core.Game.Rendering.Selection.InfoBoxes.Register(Core.Game.Rendering.Selection.IInfoBox box)`
  `ctx.Register<IInfoBox>(InfoBoxes.Registry, box.Name, box)`.
- `static System.IDisposable Core.Game.Rendering.Selection.InfoBoxes.RegisterChoice(System.Func<Sadk.Engine.Simulation.IWorldView, System.Int32, Core.Game.Rendering.Selection.SelectionTarget, System.String?> choose)`
  `ctx.Register(InfoBoxes.Choices, name, rule)` (the last registered is asked first).
- `static System.IDisposable Core.Game.Rendering.Selection.InfoBoxes.Extend(System.String box, System.Func<Core.Game.Rendering.Selection.InfoBoxPart, Core.Game.Rendering.Selection.InfoBoxExtension?> make)`
- `static System.IDisposable Core.Game.Rendering.Selection.InfoBoxes.ExtendContent(System.String box, Core.Game.Rendering.Selection.BoxContentReader read)`
- `static System.IDisposable Core.Game.Rendering.Selection.InfoBoxes.ExtendWithContent(System.String box, Core.Game.Rendering.Selection.BoxContentReader read, System.Func<Core.Game.Rendering.Selection.InfoBoxPart, Core.Game.Rendering.Selection.InfoBoxExtension?> make)`
  `ctx.Register(InfoBoxes.Extensions, name, new BoxExtension(box, make, read))`, `make` or `read` left out as needed.
- `static System.IDisposable Core.Game.Rendering.Selection.SelectionActions.Register(Core.Game.Rendering.Selection.SelectionAction action)`
  `ctx.Register(SelectionActions.Registry, action.Name, action)`.
- `static System.IDisposable Core.Game.Rendering.Selection.SelectionActions.Add(Core.Game.Rendering.Selection.SelectionAction action, params System.String[] boxes)`
  `SelectionActions.Add(ctx.Registrar, action, boxes…)`, which registers the action and its places.
- `static System.IDisposable Core.Game.Rendering.Selection.SelectionActions.AddToBox(System.String box, System.String action)`
  `ctx.Register(SelectionActions.BoxActions, SelectionActions.BoxActionName(box, action), new BoxAction(box, action))`.
- `static System.IDisposable[] Core.Game.Rendering.Selection.GameActions.Register()`
  `GameActions.Register(registrar)`; `RendererMod.RegisterEntries(registrar)` registers all of core.game's entries for a tool or a test without a client mod set.
- `static System.IDisposable Core.Game.Rendering.Characters.CharacterFamilies.Register(System.String family, System.Func<Core.Game.Rendering.Characters.CharacterLibrary, System.String, Core.Game.Rendering.Characters.CharacterVisual?> resolve)`
  `ctx.Register(CharacterFamilies.Registry, family, resolve)`.
- `static System.IDisposable Core.Game.Rendering.Buildings.BuildingFlags.Register(Core.Game.Rendering.Buildings.IMilitaryFlagProvider provider)`
  `ctx.Register(BuildingFlags.Providers, name, provider)` (the last registered is asked first).
- `static System.IDisposable Sadk.Presentation.Ui.UiTips.RegisterProvider(System.String kind, System.Func<Godot.Control, System.Object?, Godot.Control?> make)`
  `ctx.Register(UiTips.Providers, kind, make)`.
- `static System.IDisposable Sadk.Presentation.Lobby.LobbyMaterialProviders.Register(Sadk.Presentation.Lobby.ILobbyMaterials provider)`
  `ctx.Register(LobbyMaterialProviders.Registry, name, provider)` (the last registered is used).
- `static System.IDisposable Core.MainMenu.MainMenuConditions.Register(System.String name, System.Func<System.Boolean> holds)`
  `ctx.Register(MainMenuConditions.Registry, name, holds)`.
- `System.Void Core.MainMenu.MainMenuMod.OnUnload(Sadk.Engine.Mods.ModContext ctx)`
  core.mainmenu's entry point has nothing to undo: its condition goes with it. Nothing to change in a mod's source.
- `static System.IDisposable Core.Game.Editing.EditObjectKinds.Register(Core.Game.Editing.IEditObjectKind kind)`
  `EditObjectKinds.Register(ctx.Registrar, kind)` (an entry of `EditObjectKinds.Registry`).
- `type sealed class Core.MapEditor.EditorRegistry<T>`
- `Core.MapEditor.EditorRegistry<T>.ctor()`
- `System.Collections.Generic.IReadOnlyList<T> Core.MapEditor.EditorRegistry<T>.All { get; }`
- `System.IDisposable Core.MapEditor.EditorRegistry<T>.Register(T entry)`
- `T? Core.MapEditor.EditorRegistry<T>.Get(System.String id)`
- `event System.Action? Core.MapEditor.EditorRegistry<T>.Changed`
  Each editor registry is a `RegistryKey<T>`: `ctx.Register(key, entry)` (`EditorEntries`: under the entry's `Id` with its `Order`), `key.All()`, `key.Get(id)`, `key.Current.Changed`.
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.EditorDialogType> Core.MapEditor.MapEditorParts.Dialogs { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.EditorModeType> Core.MapEditor.MapEditorParts.Modes { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.EditorOverlay> Core.MapEditor.MapEditorParts.Overlays { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.EditorRegion> Core.MapEditor.MapEditorParts.Regions { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.EditorTab> Core.MapEditor.MapEditorParts.Tabs { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.SidecarPart> Core.MapEditor.MapEditorParts.Sidecar { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.StatusField> Core.MapEditor.MapEditorParts.StatusFields { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.Logic.LogicConditionType> Core.MapEditor.Logic.LogicParts.Conditions { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.Logic.LogicObjectKind> Core.MapEditor.Logic.LogicParts.ObjectKinds { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.Logic.LogicOperationType> Core.MapEditor.Logic.LogicParts.Operations { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.MapCheck> Core.MapEditor.MapChecks.Registry { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.Generate.MapGeneratorType> Core.MapEditor.Generate.MapGenerators.Registry { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.MapSectionPart> Core.MapEditor.MapSectionParts.Registry { get; }`
- `static Core.MapEditor.EditorRegistry<Core.MapEditor.Objects.ObjectSection> Core.MapEditor.Objects.ObjectParts.Sections { get; }`
  The same members as `RegistryKey<T>` fields of the same names (`core.mapeditor.modes`, `.tabs`, … in mods.md §14.5): `ctx.Register(MapEditorParts.Modes, entry)`.
- `static event System.Action<Core.MapEditor.EditorContext>? Core.MapEditor.MapEditorParts.Closing`
- `static event System.Action<Core.MapEditor.EditorContext>? Core.MapEditor.MapEditorParts.Opened`
  `ctx.Register(MapEditorParts.Hooks, name, new EditorHook(Opened: …, Closing: …))`.
- `static System.IDisposable Core.MapEditor.EditorOverlays.RegisterKind(System.String id, System.String text, System.Int32 order, System.Func<Core.MapEditor.EditorContext, System.Func<Core.Game.Rendering.Objects.MapObjectRecord, System.Boolean>> which)`
  `EditorOverlays.RegisterKind(ctx.Registrar, id, text, order, which)`.
- `static System.IDisposable Core.MapEditor.Dialogs.EditorPresets.RegisterReader(System.String kind, System.String extension, System.Func<System.Byte[], System.Xml.Linq.XElement?> read)`
  `ctx.Register(EditorPresets.Readers, EditorPresets.ReaderName(kind, extension), read)`.
- `static System.Collections.Generic.IReadOnlyList<System.ValueTuple<System.String, System.String, Core.MapEditor.MapDataDraw>> Core.MapEditor.MapDataLayers.All { get; }`
  `MapDataLayers.All` lists `MapDataLayer` records, the entries of `MapDataLayers.Registry`; a mod's layer: `MapDataLayers.Register(ctx.Registrar, layer, order)`, which adds its overlay too.
- `static System.Collections.Generic.List<Core.MapEditor.Logic.GridFlag> Core.MapEditor.Logic.LogicBase.GridFlags { get; }`
  Now an `IReadOnlyList<GridFlag>`; a mod's flag: `ctx.Register(LogicBase.GridFlagEntries, flag.Name, flag)`.

Not marked before, changed the same way: `AssetKinds.Register(kind)` (`ctx.Register(AssetKinds.Registry, kind.Name, kind)`),
`PerformanceHud.Register(source)` (`ctx.Register(PerformanceHud.Sources, name, source)`; for one match
`c.Registries.Register(PerformanceHud.Sources, name, source, owner)`), `RemakeOnly.ObjectKinds.Add(…)`
(`ctx.Register(MapContentKinds.Registry, new MapContentKind(id, order, kind, entities))`, below), and the helpers that returned handles
(`OriginalInfoBoxes.Register()`, `BaseHudWidgets.Register()`, `RichTips.Register()`,
`CharacterLibrary.RegisterOriginalFamilies()`), which take a `Registrar` now.

Release note: every registry of the presentation is one shape with entries by name, owner and order; mods register
with `ctx.Register` and keep no handle. The static `Register` methods are gone; the SDK guide's "The open registries"
shows the new calls.

**The map editor's content by kind and by section** (docs/remake/map-editor.md §4.3, §6.4; a clean break: a mod that reads a
copy's fields or lists the survey's kinds is changed and built again).

- `static System.Collections.Generic.List<System.ValueTuple<System.String, Sadk.Engine.Simulation.EntityKind?>> Core.MapEditor.RemakeOnly.ObjectKinds { get; }`
  `MapContentKinds.All()`: the kinds of a map's content (`MapContentKind`, its `RegistryKind` and `Entities`).
- `static readonly Sadk.Engine.Mods.RegistryKey<Core.MapEditor.RemakeOnlyKind> Core.MapEditor.RemakeOnly.Kinds`
- `type sealed record Core.MapEditor.RemakeOnlyKind : System.IEquatable<Core.MapEditor.RemakeOnlyKind>`
- `Core.MapEditor.RemakeOnlyKind.ctor(System.String Kind, Sadk.Engine.Simulation.EntityKind? Entities)`
- `Sadk.Engine.Simulation.EntityKind? Core.MapEditor.RemakeOnlyKind.Entities { get; init; }`
- `System.String Core.MapEditor.RemakeOnlyKind.Kind { get; init; }`
  `ctx.Register(MapContentKinds.Registry, new MapContentKind(id, order, kind, entities))`; the kind is asked by the survey, the
  replacement, the mod uses, Check map, the status bar, Resize and the import.
- `Core.MapEditor.Shaping.CopyCell.ctor(System.Int32 X, System.Int32 Y, System.Int32 Pattern, System.String? Deposit, System.String? Animal, Sadk.Engine.Simulation.CellResource? Resource, System.String? Ambient = null, System.String? Cave = null)`
- `Sadk.Engine.Simulation.CellResource? Core.MapEditor.Shaping.CopyCell.Resource { get; init; }`
- `System.Int32 Core.MapEditor.Shaping.CopyCell.Pattern { get; init; }`
- `System.Int32? Core.MapEditor.Shaping.CopyCell.AnimalDirection { get; init; }`
- `System.Int32? Core.MapEditor.Shaping.CopyCell.CaveDirection { get; init; }`
- `System.Int32? Core.MapEditor.Shaping.CopyCell.DepositDirection { get; init; }`
- `System.String? Core.MapEditor.Shaping.CopyCell.Ambient { get; init; }`
- `System.String? Core.MapEditor.Shaping.CopyCell.Animal { get; init; }`
- `System.String? Core.MapEditor.Shaping.CopyCell.Cave { get; init; }`
- `System.String? Core.MapEditor.Shaping.CopyCell.Deposit { get; init; }`
- `Core.MapEditor.Shaping.CopyVertex.ctor(System.Int32 X, System.Int32 Y, System.Int32 Height, System.String? Doodad, System.Int32? Direction = null)`
- `System.Int32? Core.MapEditor.Shaping.CopyVertex.Direction { get; init; }`
- `System.String? Core.MapEditor.Shaping.CopyVertex.Doodad { get; init; }`
  `CopyCell(X, Y)` and `CopyVertex(X, Y, Height)` are places only; what lies there is in the sections' parts:
  `copy.ObjectsOf(DepositSection.SectionId)` and the like (`MapCopy.Parts`, `CopyObject`: offset, key, direction, slot, amount,
  the section's own values).
- `type record struct Core.MapEditor.Shaping.CopyPlaced : System.IEquatable<Core.MapEditor.Shaping.CopyPlaced>`
- `Core.MapEditor.Shaping.CopyPlaced.ctor(Core.MapEditor.Shaping.PasteLayer Layer, System.Int32 X, System.Int32 Y, System.String Key, System.Int32 Slot = -1, System.Int32 Amount = 0)`
- `Core.MapEditor.Shaping.PasteLayer Core.MapEditor.Shaping.CopyPlaced.Layer { get; init; }`
- `System.Int32 Core.MapEditor.Shaping.CopyPlaced.Amount { get; init; }`
- `System.Int32 Core.MapEditor.Shaping.CopyPlaced.Slot { get; init; }`
- `System.Int32 Core.MapEditor.Shaping.CopyPlaced.X { get; init; }`
- `System.Int32 Core.MapEditor.Shaping.CopyPlaced.Y { get; init; }`
- `System.String Core.MapEditor.Shaping.CopyPlaced.Key { get; init; }`
- `System.Collections.Generic.List<Core.MapEditor.Shaping.CopyPlaced> Core.MapEditor.Shaping.MapCopy.Placed { get; }`
  `copy.ObjectsOf(BuildingSection.SectionId)` (and `ShipSection`, `ChestSection`): `CopyObject` with the same fields.
- `Core.MapEditor.Shaping.CopyContent.ctor(Core.MapEditor.Shaping.PasteLayer Layer, Sadk.Engine.Registry.RegistryEntry Entry, System.Int32 Count)`
- `Core.MapEditor.Shaping.PasteLayer Core.MapEditor.Shaping.CopyContent.Layer { get; init; }`
  `CopyContent(string Section, RegistryEntry Entry, int Count)`: the section's id in place of the layer.
- `static Core.MapEditor.Shaping.MapCopy Core.MapEditor.Shaping.MapCopy.FromXml(System.Xml.Linq.XElement root)`
  `MapCopy.FromXml(root, registry = null)`; it reads the files of version 1 too (a registry tells their blocking doodads).
- `type enum Core.MapEditor.Shaping.PasteLayer : System.Int32`
- `enum Core.MapEditor.Shaping.PasteLayer.Ambients = 6`
- `enum Core.MapEditor.Shaping.PasteLayer.Animals = 2`
- `enum Core.MapEditor.Shaping.PasteLayer.BlockingDoodads = 4`
- `enum Core.MapEditor.Shaping.PasteLayer.Buildings = 8`
- `enum Core.MapEditor.Shaping.PasteLayer.Caves = 7`
- `enum Core.MapEditor.Shaping.PasteLayer.Chests = 10`
- `enum Core.MapEditor.Shaping.PasteLayer.Deposits = 1`
- `enum Core.MapEditor.Shaping.PasteLayer.Doodads = 3`
- `enum Core.MapEditor.Shaping.PasteLayer.Patterns = 0`
- `enum Core.MapEditor.Shaping.PasteLayer.Resources = 5`
- `enum Core.MapEditor.Shaping.PasteLayer.Ships = 9`
- `System.Boolean Core.MapEditor.Shaping.PasteOptions.Puts(Core.MapEditor.Shaping.PasteLayer layer, Sadk.Engine.Registry.RegistryEntry type)`
- `System.Boolean Core.MapEditor.Shaping.PasteOptions.Uses(Core.MapEditor.Shaping.PasteLayer layer)`
- `System.Void Core.MapEditor.Shaping.PasteOptions.Use(Core.MapEditor.Shaping.PasteLayer layer, System.Boolean on)`
  A layer is a section of the object list that copies (`ObjectSection.CopyText`): `Puts(section, type)`, `Uses(section)`,
  `Use(section, on)` by the section's id (`DepositSection.SectionId`, …); the bool properties (`Deposits`, `Buildings`, …) stay.
  The kept choices of Copy, Rotate and Mirror are kept under the section's id (`copy.paste.core.mapeditor.objects.deposits`
  in place of `copy.paste.deposits`): a choice kept before starts at its default once.

Release note: the map editor's Copy, Rotate and Mirror carry what each section of the object list holds, a mod's included;
a map's content goes by registered kinds (`MapContentKinds`) everywhere the editor lists it; kept copies are written as
version 2 and the old files still read.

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

Release note: a frame of the read model no longer holds the buildings; switching `IBuildingView` over finds no publisher. A
mod reads them through a question or keeps them from the tick records.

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
  `TryGet<T>` and `Query` throw an `InvalidOperationException` naming the replacement;
  at the handoff of 0.3 they read the live world. Use `MatchContext.Players` (the roster), `MatchContext.MapInfo`,
  `MatchContext.Events`, or ask: `MatchContext.Ask(world => …, answer => …)`, `MatchContext.Ask(query, answer => …)`,
  `MenuSelection.Ask` in a selection action, a standing `MatchContext.Watch` / `WatchedAnswer<TQuery, TResult>`. Without a
  simulation thread (`thread=false`, the map editor, a test's host) the reads are live as before and a question is
  answered at once.
  `IMatchHost.World` (the context's `Host`) is the same facade, with the same rule.

Release note: a match part, a HUD widget or a tool of a mod that read the world's views on the main thread asks a question
instead (the SDK guide, "What a part reads of the world"); a read that is left throws and names what to use. Code of a mod
that runs in the simulation (systems, rule layers, commands, component states, an info box's `BoxContent.Read`) is not
affected.

**The simulation runs on its own clock** (pattern 3 step 2, docs/remake/sim-boundary.md §4.3; a change of behaviour, no
line of the marked surface changed).

- `System.Boolean Sadk.Presentation.Simulation.SimDriver.Hold { get; set; }`
  Unchanged in form. The hold is a request to the simulation thread now: the ticks stop at that thread's next service
  point, so a tick that runs when the hold is set still ends, and one that became due meanwhile may run.

A command submitted from the main thread (`MatchContext.Submit`, `IMatchHost.Submit`) no longer runs inside the call while
the simulation thread runs: it is posted and runs between two ticks; its result comes as `CommandResolved` with a later
frame, or from `SimHost.Post`'s ticket. `ISimHost.BeginDraw` and `EndDraw` (off the marked surface) are gone, with the
handoff they marked; `ISimHost.SetPaused` and `SetHeld` (the driver's) are the pause and the hold.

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

**Slots in one spelling** (decision 1 of the mod API review, docs/remake/mods.md §14.1; source compatible: a mod written
with the old attribute names compiles with the warning SADK0005, loads and runs, and the game names it at its start; a mod
built against 0.3 is built again). `[Slot("name")]` on the contract interface and `[SlotImplementation]` on the class replace
`[GameRule]` and `[Rule]`; `[Slot("registry", Pieces = true)]` and `[SlotImplementation("name")]` replace `[NamedContract]`,
`[Named]` and the attributes derived from it.

The attributes, now obsolete (SADK0005). Write `[Slot]` for `[GameRule]`, `[Slot(…, Pieces = true)]` for
`[NamedContract]`, `[SlotImplementation]` for `[Rule]`, `[SlotImplementation("name")]` for `[Named]` and for each derived
attribute; `[AiTask("n", After = "x")]` is `[SlotImplementation("n"), AiTaskAfter("x")]`, `[VictoryCondition("n", Title = "t")]`
is `[SlotImplementation("n"), VictoryConditionTitle("t")]`:

- `type sealed class Core.Game.AI.AiTaskAttribute : Sadk.Engine.Simulation.NamedAttribute, Sadk.Engine.Content.IAiTaskOrder`
- `type sealed class Core.Game.Military.GarrisonPolicyAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Military.SeaLinkAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Navy.ExpeditionAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Navy.FerryAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Navy.MilitaryMissionAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Sacrifices.SacrificeEffectAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Settlers.NoHomeAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Settlers.SettlerClassAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Transport.CarrierBehaviourAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Transport.FlagAdmissionAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Transport.NextHopAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Transport.PackageChooserAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Transport.ReturnDepotAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Victory.VictoryConditionAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Village.ProductionCycleAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Village.SettlerOrdersAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Work.JobStepKindAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Core.Game.Work.WorkBehaviourAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Sadk.Engine.Simulation.CommandHandlerAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Sadk.Engine.Simulation.ComponentTypeAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Sadk.Engine.Simulation.GameRuleAttribute : System.Attribute`
- `type class Sadk.Engine.Simulation.NamedAttribute : System.Attribute`
- `type sealed class Sadk.Engine.Simulation.NamedContractAttribute : System.Attribute`
- `type sealed class Sadk.Engine.Simulation.PlacementRuleAttribute : Sadk.Engine.Simulation.NamedAttribute`
- `type sealed class Sadk.Engine.Simulation.RuleAttribute : System.Attribute`

The contracts, declared in the new spelling (the name and the interface are the same). Nothing to change in a mod's source:

- `type interface Core.Game.AI.IAiTask : Sadk.Engine.Simulation.ISlotUseCheck [NamedContract("aiTask")]`
- `type interface Core.Game.AI.Military.IAiAttackRule [GameRule("ai.attack")]`
- `type interface Core.Game.AI.Military.IAiStrengthRule [GameRule("ai.strength")]`
- `type interface Core.Game.AI.Needs.IAiGoodPriorityRule [GameRule("ai.goodPriority")]`
- `type interface Core.Game.AI.Needs.IAiProducerRule [GameRule("ai.producer")]`
- `type interface Core.Game.Chests.IChestOpenedRule [GameRule("chests.opened")]`
- `type interface Core.Game.Entities.IPatternFlushRule [GameRule("map.patternFlush")]`
- `type interface Core.Game.Military.Barracks.IPromotionOrderRule [GameRule("military.promotionOrder")]`
- `type interface Core.Game.Military.Barracks.ISoldierUpgradeRule [GameRule("military.soldierUpgrade")]`
- `type interface Core.Game.Military.IAttackReachRule [GameRule("military.attackReach")]`
- `type interface Core.Game.Military.IGarrisonPolicy [NamedContract("garrisonPolicy")]`
- `type interface Core.Game.Military.IGroupSuperiorityRule [GameRule("military.groupSuperiority")]`
- `type interface Core.Game.Military.ISeaLink [NamedContract("seaLink")]`
- `type interface Core.Game.Military.IStrikeRule [GameRule("military.strike")]`
- `type interface Core.Game.Navy.IMilitaryMission [NamedContract("militaryMission")]`
- `type interface Core.Game.Navy.IRouteCapacityRule [GameRule("navy.routeCapacity")]`
- `type interface Core.Game.Navy.IShipExpedition [NamedContract("shipExpedition")]`
- `type interface Core.Game.Navy.IShipFerry [NamedContract("shipFerry")]`
- `type interface Core.Game.Net.IStreetSplitRule [GameRule("net.streetSplit")]`
- `type interface Core.Game.Net.IStreetUpgradeRule [GameRule("net.streetUpgrade")]`
- `type interface Core.Game.Net.IWaterStreetRule [GameRule("net.waterStreet")]`
- `type interface Core.Game.Sacrifices.ISacrificeEffect : Sadk.Engine.Simulation.ISlotUseCheck [NamedContract("sacrificeEffect")]`
- `type interface Core.Game.Settlers.IBuilderFinishedRule [GameRule("construction.builderFinished")]`
- `type interface Core.Game.Settlers.IHomelessSettler [NamedContract("homelessSettler")]`
- `type interface Core.Game.Settlers.ISettlerClass [NamedContract("settlerClass")]`
- `type interface Core.Game.Settlers.IStepSpeedRule [GameRule("movement.stepSpeed")]`
- `type interface Core.Game.Transport.ICarrierBehaviour [NamedContract("carrierBehaviour")]`
- `type interface Core.Game.Transport.IFlagAdmission [NamedContract("flagAdmission")]`
- `type interface Core.Game.Transport.IFlagOverflowRule [GameRule("transport.flagOverflow")]`
- `type interface Core.Game.Transport.INextHop [NamedContract("nextHop")]`
- `type interface Core.Game.Transport.IPackageChooser [NamedContract("packageChooser")]`
- `type interface Core.Game.Transport.IReturnDepot [NamedContract("returnDepot")]`
- `type interface Core.Game.Victory.IVictoryCondition [NamedContract("victoryCondition")]`
- `type interface Core.Game.Victory.IVictoryConditionRule [GameRule("victory.condition")]`
- `type interface Core.Game.Village.ILevelPlotRule [GameRule("village.levelPlot")]`
- `type interface Core.Game.Village.IPlaceBuildingRule [GameRule("village.placeBuilding")]`
- `type interface Core.Game.Village.IProductionCycle [NamedContract("productionCycle")]`
- `type interface Core.Game.Village.ISettlerOrders [NamedContract("settlerOrders")]`
- `type interface Core.Game.Work.IJobStepKind : Sadk.Engine.Simulation.ISlotUseCheck [NamedContract("jobStep")]`
- `type interface Core.Game.Work.IWorkBehaviour : Sadk.Engine.Simulation.ISlotUseCheck [NamedContract("workBehaviour")]`
- `type interface Sadk.Engine.Simulation.ICommandHandler [NamedContract("commandHandler")]`
- `type interface Sadk.Engine.Simulation.IComponentType : Sadk.Engine.Simulation.ISlotUseCheck [NamedContract("component")]`
- `type interface Sadk.Engine.Simulation.IGroupMembershipRule [GameRule("transport.groupMembership")]`
- `type interface Sadk.Engine.Simulation.IPlacementRule [NamedContract("placement")]`
- `type interface Sadk.Engine.Simulation.IProductAmountRule [GameRule("production.productAmount")]`

The base game's implementations, marked in the new spelling. Nothing to change in a mod's source:

- `type class Core.Game.Entities.CoreGamePatternFlush : Core.Game.Entities.IPatternFlushRule [Rule()]`
- `type class Core.Game.Military.Barracks.CoreGameSoldierUpgrade : Core.Game.Military.Barracks.ISoldierUpgradeRule [Rule()]`
- `type class Core.Game.Military.Barracks.OriginalPromotionOrder : Core.Game.Military.Barracks.IPromotionOrderRule [Rule()]`
- `type class Core.Game.Military.GarrisonPolicy : Sadk.Engine.Simulation.StackedPiece<Core.Game.Military.GarrisonPolicy, Core.Game.Military.IGarrisonPolicy>, Core.Game.Military.IGarrisonPolicy [GarrisonPolicy("garrison.original")]`
- `type class Core.Game.Military.OriginalAttackReach : Core.Game.Military.IAttackReachRule [Rule()]`
- `type class Core.Game.Navy.MilitaryMission : Sadk.Engine.Simulation.StackedPiece<Core.Game.Navy.MilitaryMission, Core.Game.Navy.IMilitaryMission>, Core.Game.Navy.IMilitaryMission [MilitaryMission("navy.militaryMission")]`
- `type class Core.Game.Navy.SeaLink : Sadk.Engine.Simulation.StackedPiece<Core.Game.Navy.SeaLink, Core.Game.Military.ISeaLink>, Core.Game.Military.ISeaLink [SeaLink("military.seaLink")]`
- `type class Core.Game.Navy.ShipExpedition : Sadk.Engine.Simulation.StackedPiece<Core.Game.Navy.ShipExpedition, Core.Game.Navy.IShipExpedition>, Core.Game.Navy.IShipExpedition [Expedition("navy.expedition")]`
- `type class Core.Game.Navy.ShipFerry : Sadk.Engine.Simulation.StackedPiece<Core.Game.Navy.ShipFerry, Core.Game.Navy.IShipFerry>, Core.Game.Navy.IShipFerry [Ferry("navy.ferry")]`
- `type class Core.Game.Net.CoreGameStreetSplit : Core.Game.Net.IStreetSplitRule [Rule()]`
- `type class Core.Game.Net.CoreGameStreetUpgrade : Core.Game.Net.IStreetUpgradeRule [Rule()]`
- `type class Core.Game.Net.OriginalWaterStreet : Core.Game.Net.IWaterStreetRule [Rule()]`
- `type class Core.Game.Sacrifices.ArcherAttackSpeedEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.archerAttackSpeed")]`
- `type class Core.Game.Sacrifices.ArcherHitChanceEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.archerHitChance")]`
- `type class Core.Game.Sacrifices.BuildingArmorEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.buildingArmor")]`
- `type class Core.Game.Sacrifices.CarrierSpeedEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.carrierSpeed")]`
- `type class Core.Game.Sacrifices.CornDoubleProductionEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.cornDoubleProduction")]`
- `type class Core.Game.Sacrifices.DestroyShipsEffect : Core.Game.Sacrifices.NamedSacrificeEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.functionDestroyShips")]`
- `type class Core.Game.Sacrifices.ExpandTerritoryEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.expandTerritory")]`
- `type class Core.Game.Sacrifices.ExploreEnemyEffect : Core.Game.Sacrifices.NamedSacrificeEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.functionExploreEnemy")]`
- `type class Core.Game.Sacrifices.ExploreHarborsEffect : Core.Game.Sacrifices.NamedSacrificeEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.functionExploreHarbors")]`
- `type class Core.Game.Sacrifices.ExploreMapEffect : Core.Game.Sacrifices.NamedSacrificeEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.functionExploreMap")]`
- `type class Core.Game.Sacrifices.GoodExchangeEffect : Core.Game.Sacrifices.NamedSacrificeEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.functionGoodExchange")]`
- `type class Core.Game.Sacrifices.MinerNeedNoFoodEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.minerNeedNoFood")]`
- `type class Core.Game.Sacrifices.NoEffectModifier : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.noEffect")]`
- `type class Core.Game.Sacrifices.PeaceTimeEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.peaceTime")]`
- `type class Core.Game.Sacrifices.ProductionSpeedEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.productionSpeed")]`
- `type class Core.Game.Sacrifices.RunScriptEffect : Core.Game.Sacrifices.NamedSacrificeEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.functionRunScript")]`
- `type class Core.Game.Sacrifices.ShipSpeedEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.shipSpeed")]`
- `type class Core.Game.Sacrifices.SoldierArmorEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.soldierArmor")]`
- `type class Core.Game.Sacrifices.SoldierDamageEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.soldierDamage")]`
- `type class Core.Game.Sacrifices.SoldierHealEffect : Core.Game.Sacrifices.NamedSacrificeEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.functionSoldierHeal")]`
- `type class Core.Game.Sacrifices.SoldierSpeedEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.soldierSpeed")]`
- `type class Core.Game.Sacrifices.SpawnSoldierEffect : Core.Game.Sacrifices.NamedSacrificeEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.functionSpawnSoldier")]`
- `type class Core.Game.Sacrifices.WorkerPauseEffect : Core.Game.Sacrifices.ModifierEffect, Core.Game.Sacrifices.ISacrificeEffect, Sadk.Engine.Simulation.ISlotUseCheck [SacrificeEffect("sacrifice.workerPause")]`
- `type class Core.Game.Settlers.HomelessSettler : Sadk.Engine.Simulation.StackedPiece<Core.Game.Settlers.HomelessSettler, Core.Game.Settlers.IHomelessSettler>, Core.Game.Settlers.IHomelessSettler [NoHome("settlers.noHome")]`
- `type class Core.Game.Transport.FlagAdmission : Sadk.Engine.Simulation.StackedPiece<Core.Game.Transport.FlagAdmission, Core.Game.Transport.IFlagAdmission>, Core.Game.Transport.IFlagAdmission [FlagAdmission("transport.flagAdmission")]`
- `type class Core.Game.Transport.NetNextHop : Sadk.Engine.Simulation.StackedPiece<Core.Game.Transport.NetNextHop, Core.Game.Transport.INextHop>, Core.Game.Transport.INextHop [NextHop("transport.nextHop")]`
- `type class Core.Game.Transport.PackageChooser : Sadk.Engine.Simulation.StackedPiece<Core.Game.Transport.PackageChooser, Core.Game.Transport.IPackageChooser>, Core.Game.Transport.IPackageChooser [PackageChooser("transport.choosePackage")]`
- `type class Core.Game.Transport.ReturnDepotChooser : Sadk.Engine.Simulation.StackedPiece<Core.Game.Transport.ReturnDepotChooser, Core.Game.Transport.IReturnDepot>, Core.Game.Transport.IReturnDepot [ReturnDepot("transport.returnDepot")]`
- `type class Core.Game.Transport.StreetCarrier : Sadk.Engine.Simulation.StackedPiece<Core.Game.Transport.StreetCarrier, Core.Game.Transport.ICarrierBehaviour>, Core.Game.Transport.ICarrierBehaviour [CarrierBehaviour("carrier.street")]`
- `type class Core.Game.Victory.CoinVictory : Core.Game.Victory.SideSumVictory, Core.Game.Victory.IVictoryCondition [VictoryCondition("victory.coin")]`
- `type class Core.Game.Victory.ConquerVictory : Core.Game.Victory.SideSumVictory, Core.Game.Victory.IVictoryCondition [VictoryCondition("victory.conquer")]`
- `type class Core.Game.Victory.DestroyAllEnemiesVictory : Core.Game.Victory.VictoryCondition, Core.Game.Victory.IVictoryCondition [VictoryCondition("victory.destroyAllEnemies")]`
- `type class Core.Game.Victory.EndlessVictory : Core.Game.Victory.VictoryCondition, Core.Game.Victory.IVictoryCondition [VictoryCondition("victory.endless")]`
- `type class Core.Game.Victory.ScenarioVictory : Core.Game.Victory.VictoryCondition, Core.Game.Victory.IVictoryCondition [VictoryCondition("victory.scenario")]`
- `type class Core.Game.Village.CoreGameLevelPlot : Core.Game.Village.ILevelPlotRule [Rule()]`
- `type class Core.Game.Village.CoreGamePlaceBuilding : Core.Game.Village.IPlaceBuildingRule [Rule()]`
- `type class Core.Game.Village.ProductionCycle : Sadk.Engine.Simulation.StackedPiece<Core.Game.Village.ProductionCycle, Core.Game.Village.IProductionCycle>, Core.Game.Village.IProductionCycle [ProductionCycle("village.production")]`
- `type class Core.Game.Village.SettlerOrderService : Sadk.Engine.Simulation.StackedPiece<Core.Game.Village.SettlerOrderService, Core.Game.Village.ISettlerOrders>, Core.Game.Village.ISettlerOrders [SettlerOrders("village.orders")]`

Release note: slots have one spelling, `[Slot]` and `[SlotImplementation]`; the old attribute names still work in 0.4, warn in
a mod's build (SADK0005) and at the game's start, and will not work in a future version.

**The base game's piece names are core.game's** (api-7 of the mod API review; a break in source: the four name classes moved
from the engine's namespace `Sadk.Engine.Content` to core.game's, and the engine knows no base-game name). `WorkBehaviourNames`
is `Core.Game.Work.WorkBehaviourNames`, `SettlerClassNames` is `Core.Game.Settlers.SettlerClassNames`, `AiTaskNames` and
`IAiTaskOrder` are `Core.Game.AI.…`, `SacrificeEffectNames` is `Core.Game.Sacrifices.SacrificeEffectNames`: change the
`using`. A mod without a reference to core.game writes the registry names as `Sadk.Engine.Content.SlotRegistries.…`. The
constants, `Of` and `BaseName` are the same; core.game's data stage now writes a building's base behaviour and a good's base
settler class into the definition (`CoreGameDataStage.FinalFixes`), so the registry holds the name a reader sees.

- `type static class Sadk.Engine.Content.AiTaskNames`
- `const System.String Sadk.Engine.Content.AiTaskNames.Arrangement = "ai.arrangement"`
- `const System.String Sadk.Engine.Content.AiTaskNames.Cells = "ai.cells"`
- `const System.String Sadk.Engine.Content.AiTaskNames.Conquered = "ai.conquered"`
- `const System.String Sadk.Engine.Content.AiTaskNames.Construction = "ai.construction"`
- `const System.String Sadk.Engine.Content.AiTaskNames.Destruction = "ai.destruction"`
- `const System.String Sadk.Engine.Content.AiTaskNames.Economy = "ai.economy"`
- `const System.String Sadk.Engine.Content.AiTaskNames.Expansion = "ai.expansion"`
- `const System.String Sadk.Engine.Content.AiTaskNames.Military = "ai.military"`
- `const System.String Sadk.Engine.Content.AiTaskNames.NeedCreation = "ai.needCreation"`
- `const System.String Sadk.Engine.Content.AiTaskNames.Registry = "aiTask"`
- `const System.String Sadk.Engine.Content.AiTaskNames.Sacrifices = "ai.sacrifices"`
- `const System.String Sadk.Engine.Content.AiTaskNames.Selection = "ai.selection"`
- `static System.Collections.Generic.IReadOnlyList<System.String> Sadk.Engine.Content.AiTaskNames.Base { get; }`
- `static System.Void Sadk.Engine.Content.AiTaskNames.Check(Sadk.Engine.Registry.Registry registry, Sadk.Engine.Simulation.NamedImplementations named, Sadk.Engine.Diagnostics diagnostics)`
- `type interface Sadk.Engine.Content.IAiTaskOrder`
- `System.String? Sadk.Engine.Content.IAiTaskOrder.After { get; }`
- `type static class Sadk.Engine.Content.SacrificeEffectNames`
- `const System.String Sadk.Engine.Content.SacrificeEffectNames.Registry = "sacrificeEffect"`
- `static System.String? Sadk.Engine.Content.SacrificeEffectNames.Of(Sadk.Engine.Content.SacrificeEffectType type)`
- `type static class Sadk.Engine.Content.SettlerClassNames`
- `const System.String Sadk.Engine.Content.SettlerClassNames.Carrier = "settler.carrier"`
- `const System.String Sadk.Engine.Content.SettlerClassNames.Constructor = "settler.constructor"`
- `const System.String Sadk.Engine.Content.SettlerClassNames.Npc = "settler.npc"`
- `const System.String Sadk.Engine.Content.SettlerClassNames.Registry = "settlerClass"`
- `const System.String Sadk.Engine.Content.SettlerClassNames.Soldier = "settler.soldier"`
- `const System.String Sadk.Engine.Content.SettlerClassNames.Specialist = "settler.specialist"`
- `const System.String Sadk.Engine.Content.SettlerClassNames.Worker = "settler.worker"`
- `static System.String? Sadk.Engine.Content.SettlerClassNames.Of(Sadk.Engine.Content.GoodDef good)`
- `static System.String? Sadk.Engine.Content.SettlerClassNames.Of(Sadk.Engine.Content.SettlerType type)`
- `type static class Sadk.Engine.Content.WorkBehaviourNames`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.AnimalBreeding = "work.animalBreeding"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.Catapult = "work.catapult"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.Farming = "work.farming"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.Fishing = "work.fishing"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.Foresting = "work.foresting"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.Hunting = "work.hunting"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.Idling = "work.idling"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.Mining = "work.mining"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.Producing = "work.producing"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.Registry = "workBehaviour"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.Sacrifice = "work.sacrifice"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.Scholar = "work.scholar"`
- `const System.String Sadk.Engine.Content.WorkBehaviourNames.SettlerBreeding = "work.settlerBreeding"`
- `static System.String Sadk.Engine.Content.WorkBehaviourNames.BaseName(Sadk.Engine.Content.BuildingWorkingMode mode)`
- `static System.String Sadk.Engine.Content.WorkBehaviourNames.Of(Sadk.Engine.Content.BuildingDef type)`

Removed with no successor of the same name: one check of every definition's uses, `SlotUses.Check(registry, named,
diagnostics)` (`[SlotOf]` on the definition's member names the registry), replaces the checks per kind; a mod's own check at
the load is an `ILoadCheck` (`ModContext.AddLoadCheck`):

- `static System.Void Sadk.Engine.Content.SacrificeEffectNames.Check(Sadk.Engine.Registry.Registry registry, Sadk.Engine.Simulation.NamedImplementations named, Sadk.Engine.Diagnostics diagnostics)`
- `static System.Void Sadk.Engine.Content.SettlerClassNames.Check(Sadk.Engine.Registry.Registry registry, Sadk.Engine.Simulation.NamedImplementations named, Sadk.Engine.Diagnostics diagnostics)`
- `static System.Collections.Generic.IEnumerable<Sadk.Engine.Diagnostic> Sadk.Engine.Content.WorkBehaviourNames.Unresolved(Sadk.Engine.Registry.Registry registry, Sadk.Engine.Simulation.NamedImplementations named)`
- `static System.Void Sadk.Engine.Content.WorkBehaviourNames.Check(Sadk.Engine.Registry.Registry registry, Sadk.Engine.Simulation.NamedImplementations named, Sadk.Engine.Diagnostics diagnostics)`
- `static System.Void Sadk.Engine.Simulation.PlacementRules.Check(Sadk.Engine.Simulation.SimulationCatalog catalog, Sadk.Engine.Registry.Registry registry, Sadk.Engine.Diagnostics diagnostics)`

The members that name pieces, now marked with `[SlotOf]` (the same type and name). Nothing to change in a mod's source:

- `Sadk.Engine.Content.UseList Sadk.Engine.Content.AiProfileDef.Tasks { get; } [OmitWhenEmpty()]`
- `System.String Sadk.Engine.Content.GoodDef.SettlerClass { get; set; } [OmitWhenEmpty()]`
- `Sadk.Engine.Registry.DefList<Sadk.Engine.Content.SlotUse> Sadk.Engine.Content.PlacementSection.Rules { get; }`
- `Sadk.Engine.Content.SlotUse Sadk.Engine.Content.ProductionSection.Behaviour { get; set; } [OmitWhenEmpty()]`
- `Sadk.Engine.Registry.DefList<Sadk.Engine.Content.SlotUse> Sadk.Engine.Content.SacrificeDef.NamedEffects { get; } [OmitWhenEmpty()]`
- `Sadk.Engine.Registry.DefList<Sadk.Engine.Content.SlotUse> Sadk.Engine.Registry.Def.Components { get; } [OmitWhenEmpty()]`

Release note: the names of the base game's work behaviours, settler classes, computer player tasks and sacrifice effects
moved from `Sadk.Engine.Content` to core.game's namespaces; a definition's uses of pieces are checked by one check over every
definition kind, a mod's included. The registry checksum changed: a save of 0.3 loads with the warning that its mod set
differs.

**The members deprecated in 0.3** (each carried `[Obsolete]` with its id for a released version).

- `type class Core.Game.Entities.OriginalPatternFlush : Core.Game.Entities.CoreGamePatternFlush, Core.Game.Entities.IPatternFlushRule [obsolete SADK0002]`
- `Core.Game.Entities.OriginalPatternFlush.ctor()`
- `type class Core.Game.Village.OriginalPlaceBuilding : Core.Game.Village.CoreGamePlaceBuilding, Core.Game.Village.IPlaceBuildingRule [obsolete SADK0002]`
- `Core.Game.Village.OriginalPlaceBuilding.ctor()`
- `type class Core.Game.Net.OriginalStreetSplit : Core.Game.Net.CoreGameStreetSplit, Core.Game.Net.IStreetSplitRule [obsolete SADK0002]`
- `Core.Game.Net.OriginalStreetSplit.ctor()`
- `type class Core.Game.Net.OriginalStreetUpgrade : Core.Game.Net.CoreGameStreetUpgrade, Core.Game.Net.IStreetUpgradeRule [obsolete SADK0002]`
- `Core.Game.Net.OriginalStreetUpgrade.ctor()`
- `type class Core.Game.Military.Barracks.OriginalSoldierUpgrade : Core.Game.Military.Barracks.CoreGameSoldierUpgrade, Core.Game.Military.Barracks.ISoldierUpgradeRule [obsolete SADK0002]`
- `Core.Game.Military.Barracks.OriginalSoldierUpgrade.ctor()`
  SADK0002. Derive from `CoreGamePatternFlush`, `CoreGamePlaceBuilding`, `CoreGameStreetSplit`, `CoreGameStreetUpgrade`,
  `CoreGameSoldierUpgrade`: the same classes under the names they have had since 0.3.
- `System.UInt32 Sadk.Engine.Mods.ModContext.OriginalBuildChecksum { get; init; } [obsolete SADK0001]`
  SADK0001. It was always 0. A join hash is `NetSession.ContentHash(MatchIdentity.Of(ctx.Simulation, ctx.Registry))`.
- `const System.Int32 Core.Game.Editing.MapEditing.AiLevels = 3 [obsolete SADK0003]`
  SADK0003. The levels are data: `MapEditing.ComputerLevels`, `Sadk.Engine.Content.AiLevels.Of(registry)`.
- `const System.Int32 Core.MapEditor.Shaping.StartMarks.Colours = 8 [obsolete SADK0004]`
  SADK0004. The colours are the palette's: `Core.Game.Rendering.PlayerPalette.Of(render context).Count`.

Release note: the members 0.3 marked obsolete (SADK0001 to SADK0004) are removed.

**Order categories are a kind** (api-16 of the mod API review, docs/remake/mods.md §14.6; a break in source for a layer of
`village.orders` that read the category's number):

- `Core.Game.Village.OrderContext.ctor(Core.Game.Village.VillageSystem Village, System.Int32 Player, Sadk.Engine.Registry.RegistryEntry Good, System.Int32 Category)`
  and `System.Int32 Core.Game.Village.OrderContext.Category { get; init; }`
  The category is the match's `OrderCategory` (`Core.Game.Village.Orders`): read its flags (`Restock`, `PromotionZone`,
  `ReleasesUnsupplied`, `Replacement`, `EverySoldierKind`, `AlsoIndexedUnder`) or its `Name` (`OrderCategoryNames`), not its
  number: `c.Category == 0` becomes `c.Category.Name == OrderCategoryNames.Common`, `c.Category == 3` becomes
  `c.Category.Restock`. `c.Category.Id` is the original's number where a mod needs it.
- `Core.Game.Village.Building? Core.Game.Village.VillageSystem.FindSupplierBuilding(System.Int32 player, Sadk.Engine.Registry.RegistryEntry good, Sadk.Engine.Simulation.MapPos pos, System.Int32 category)`
  Takes the `OrderCategory` (`village.Categories[…]`, `village.CategoryNamed(name)`).
- `static System.Int32 Core.Game.Village.VillageSystem.OrderCategories { get; }`
  `village.Categories.Count` (the base game's seven, `OrderCategory.BaseCount`, and a mod's).

Release note: the order categories are an open kind: a mod adds one (`IOrderCategory`, `OrderCategoryKind`) and orders a
settler under it (`VillageSystem.CreateBuildingOrder(b, good, category)`); `OrderContext.Category` is the category, not its
number.

**Sacrifice modifiers are a kind** (api-16 of the mod API review, docs/remake/mods.md §14.6; a break in source for a mod that
read the table by effect type or used its named values):

- `System.Int32 Core.Game.Sacrifices.SacrificeModifiers.Flag(Sadk.Engine.Content.SacrificeEffectType type)`,
  `System.Single Core.Game.Sacrifices.SacrificeModifiers.OwnBonus(Sadk.Engine.Content.SacrificeEffectType type)`,
  `System.Single Core.Game.Sacrifices.SacrificeModifiers.HostileDivisor(Sadk.Engine.Content.SacrificeEffectType type)`,
  `System.Single Core.Game.Sacrifices.SacrificeModifiers.Effective(Sadk.Engine.Content.SacrificeEffectType type)`
  Take the modifier (`SacrificeModifier`): the base game's through the handles of `SacrificeSystem.ModifierKinds`
  (`table.Effective(sacrifices.ModifierKinds.CarrierSpeed)`), a mod's from `ModifierKinds.Named(name)`; `Flag(int)` and
  `Effective(int)` read by the modifier's place (`SacrificeModifier.Index`).
- `static System.Int32 Core.Game.Sacrifices.SacrificeModifiers.TypeCount { get; }`
  `SacrificeModifierSet.BaseCount` (the original's fifteen); `ModifierKinds.Count` with a mod's.
- `System.Single Core.Game.Sacrifices.SacrificeModifiers.Value(System.String name, System.Single neutral = 1)`,
  `System.Boolean Core.Game.Sacrifices.SacrificeModifiers.HasValue(System.String name)`,
  `System.Void Core.Game.Sacrifices.SacrificeModifiers.SetValue(System.String name, System.Single value)`,
  `System.Void Core.Game.Sacrifices.SacrificeModifiers.RaiseValue(System.String name, System.Single value)`
  A mod's value is a modifier of its own (`ISacrificeModifier`, an id of 15 or more, a combiner such as
  `RaisedPercentModifier`, whose own rule is what `RaiseValue(name, arg1 / 100)` did), set with `table.Apply(modifier, c)`
  or a `ModifierEffect(name)`, read with `table.Effective(modifier)` (1.0 unset, as `Value`'s default was).
- `protected Core.Game.Sacrifices.ModifierEffect.ctor(Sadk.Engine.Content.SacrificeEffectType type)` and
  `Sadk.Engine.Content.SacrificeEffectType Core.Game.Sacrifices.ModifierEffect.Type { get; }`
  `ModifierEffect(string modifier)` and `Modifier`: the effect names the modifier it sets (`SacrificeModifierNames.Of(type)`
  for the original's).

Release note: the sacrifice modifiers are an open kind: a mod declares one with its combiner (`ISacrificeModifier`) and
reads it as the base game reads its fifteen; the named values of a table are replaced by it.

**Building buffs are a kind** (api-16 of the mod API review, docs/remake/mods.md §14.6; a break in source for a mod or tool that
read a buff by the enum):

- `type enum Sadk.Engine.Simulation.BuildingBuff : System.Byte` and its members
  `enum Sadk.Engine.Simulation.BuildingBuff.MinersFed = 0`, `enum Sadk.Engine.Simulation.BuildingBuff.Armor = 1`,
  `enum Sadk.Engine.Simulation.BuildingBuff.Territory = 2`, `enum Sadk.Engine.Simulation.BuildingBuff.Product = 3`,
  `enum Sadk.Engine.Simulation.BuildingBuff.ProductionTime = 4`, `enum Sadk.Engine.Simulation.BuildingBuff.WorkerPause = 5`
  The buffs are core.game's kind `village.buildingBuff` (`IBuildingBuff`, `BuildingBuffNames`, the match's
  `VillageSystem.BuffKinds`); a buff's place is `BuffKinds.IndexOf(name)`, its effect `IBuildingBuff.Effect`.
- `Sadk.Engine.Simulation.BuildingBuffState.ctor(System.Byte Applies, System.Byte Holds)`,
  `System.Byte Sadk.Engine.Simulation.BuildingBuffState.Applies { get; init; }`,
  `System.Byte Sadk.Engine.Simulation.BuildingBuffState.Holds { get; init; }`,
  `System.Boolean? Sadk.Engine.Simulation.BuildingBuffState.Item[Sadk.Engine.Simulation.BuildingBuff buff] { get; }`,
  `const System.Int32 Sadk.Engine.Simulation.BuildingBuffState.Count = 6`
  The bits are a `uint` (`MaxBuffs` 32 a mod set may have), the indexer takes the buff's place (`state[index]`); the
  number of buffs is the match's `BuffKinds.Count`.

Release note: the building buffs are an open kind: a mod adds a test of a building over its owner's sacrifice modifiers and
the effect shown while it holds (`IBuildingBuff`, `BuildingBuffKind`).

**Placement classes are a kind** (api-17 of the mod API review, docs/remake/mods.md §14.6; a break in source for a mod or tool
that walked a footprint or compared a size mask with the ship site's):

- `static System.Collections.Generic.IEnumerable<Sadk.Engine.Simulation.MapPos> Core.Game.Map.Footprint.Cells(Sadk.Engine.Simulation.MapPos anchor, System.Int32 size)`
  The footprint is the placement class's: `map.PlacementClasses.Footprint(anchor, size)` (`MapSystem.PlacementClasses`, a
  `FootprintWalk` that `foreach` walks without allocating and LINQ reads as before); `PlacementClassSet.Base` holds the base
  game's five for a tool without a world.
- `static System.Int32 Core.Game.Transport.TransportSystem.ShipSiteSize { get; }`
  A ship site is a type whose class builds ships: `map.PlacementClasses.ClassOf(type).ShipSite` (`IPlacementClass.ShipSite`;
  the original's `SizeShip` 0x10).
- `static System.Collections.Generic.IReadOnlyList<Sadk.Engine.Registry.RegistryEntry> Core.Game.Editing.MapEditing.BuildingTypes(Sadk.Engine.Content.TribeDef tribe)`
  and `static Sadk.Engine.Registry.RegistryEntry? Core.Game.Editing.MapEditing.BuildingTypeFor(Sadk.Engine.Content.TribeDef tribe, Sadk.Engine.Registry.RegistryEntry type)`
  Take the map's placement classes as their last argument (`edit.Map.PlacementClasses`), which say which types have a
  class and which build ships.
- Behaviour, no line changed: `GameQuery.CanPlaceBuildingAt(size, …)` and the predicates under it test a size mask by the
  rules of its lowest placement class. For every mask of the original's data (0, 4, 6, 7, 8, 0x10, 0x44, 0x46, 0x47) and for
  every mask of the land classes (bits 1, 2, 4 with or without 0x20 and 0x40) the answers are the original's; a mask that
  mixes the mine's bit 8 or the ship site's 0x10 with another bit, which the original's data never has, is now tested as its
  lowest class (before: as a mixture of both, through the exact compares `size == 8` and `size == 0x10`). A size mask's bits
  above 0x40 are a mod's classes: the construction flags, `PlacementClassSet.FitsFlags` (the computer players' site test,
  the build menu's, `logic.map_searchConstructionPlace`) and the footprints read them.

Release note: the placement classes are an open kind: a mod adds a plot of its own, its footprint, ground, slopes and
clearance (`IPlacementClass`, `PlacementClassKind`), and a building of it carries its bit in its size mask.

**Street kinds are a kind** (api-17 of the mod API review, docs/remake/mods.md §14.6; no line of the marked surface changed,
`StreetType` keeps its four numbers and a street saves its type as before):

- Behaviour: `StreetTraffic.Update` asks `IStreetUpgradeRule.Upgrades` only for a street whose kind has an upgrade
  (`StreetKind.UpgradesTo`: the land street) and makes the street that kind; before, a rule's yes made any street the
  upgraded street. `CoreGameStreetUpgrade` reads the query's kind (`StreetUpgradeQuery.Kind`): `Upgrades` for a kind with an
  upgrade, `Order` by `UsesCarriers` and `SecondCarrier`; `CoreGameStreetSplit.HalfType` keeps the kind of a street that
  takes flags (`StreetSplitQuery.Kind`, `StreetKind.TakesFlags`), else the land street. For the base game's four types each
  answer is the one before. A query made without its kind gets the base game's kind of its type, none for a mod's.

Release note: the street kinds are an open kind: a mod adds a street of its own, carried, rowed or a route, with its upgrade,
its carriers' speed and its search (`IStreetKind`, `StreetKindPiece`, `IStreetSearchRule`), and `StreetSearch`,
`AStarQuery` and `IAStarStepCost` are marked.
**Settings declared on the code that reads them** (docs/remake/mods.md §6.2; source compatible: an attribute as a mod
writes it compiles unchanged, a mod built against 0.3 is built again).

- `type sealed class Sadk.Engine.Simulation.StartupSettingAttribute : System.Attribute`
- `System.String Sadk.Engine.Simulation.StartupSettingAttribute.Name { get; }`
- `type sealed class Sadk.Engine.Simulation.MatchSettingAttribute : System.Attribute`
- `System.String Sadk.Engine.Simulation.MatchSettingAttribute.Name { get; }`
  Both now derive from `Sadk.Engine.Mods.ModSettingAttribute`, which has `Name`, and stand on a class too. With a `Default`
  the attribute declares the setting (bounds, choices, description, section, order beside it); without one it names a
  setting declared elsewhere, as before. Nothing to change in a mod's source; a mod that declared the setting again in a
  settings stage drops that line (a second declaration of one name is a load error).

Release note: a setting is declared once, by its attribute (`[StartupSetting("fishFactor", Default = 2, Min = 1, Max = 5)]`,
`[MatchSetting]`, `[UserSetting]`, `[OptionsSection]`); systems take `[StartupSetting]` and `[MatchSetting]` properties as
rules and pieces do. A settings stage stays for what no attribute says.

**One descriptor for every setting** (docs/remake/mods.md §6.2; a mod that names the type is changed and built again).

- `Sadk.Engine.Mods.SettingDeclaration? Sadk.Engine.Simulation.MatchSettings.Find(System.String name)`
- `System.Collections.Generic.IEnumerable<Sadk.Engine.Mods.SettingDeclaration> Sadk.Engine.Simulation.MatchSettings.Declarations { get; }`
  `SettingDeclaration` is now `Sadk.Engine.Settings.SettingDescriptor`, the descriptor of an engine section's setting
  (`SettingInfo.Descriptor`) and a mod's alike: `ModId` is `Owner`; `Step`, `Offered`, `TextKey`, `Check` and `Format` are
  new. The two members return it.

Release note: engine and mod settings share one descriptor (`SettingDescriptor`) and one codec (`SettingValue`).

**The map editor's formats and importers as registries** (`MapFormats.Registry`, `MapImporters.Registry`; docs/remake/map-editor.md
§6.4, §6.5; mods.md §14.5; api-40). The closed format enum is a registry entry with capability flags and a writer; File, Import
takes importers by id, the DnG import its first entry.

- `type enum Core.MapEditor.MapFormat : System.Int32`
  `MapFormat` is a registry entry (`sealed record MapFormat(Id, Text, Order)`, `MapFormats.Registry`): core.mapeditor's
  `MapFormat.Remake` and `MapFormat.Original` keep their names; a comparison of formats reads a capability flag (`Mods`, `Scripts`,
  `OwnContent`, `EnvironmentAdditions`, `Sections`, `ModEntries`, `OriginalClients`, `Full`) and a format by id is `MapFormats.Find(id)`.
- `enum Core.MapEditor.MapFormat.Original = 1`
- `enum Core.MapEditor.MapFormat.Remake = 0`
- `static System.String Core.MapEditor.MapFormats.Name(Core.MapEditor.MapFormat format)`
  `format.Id`.
- `Core.MapEditor.MapFormat? Core.MapEditor.MapCheck.Format { get; init; }`
  `MapCheck.RunsIn`: the formats a check runs in, `f => f.OriginalClients` for the original's rules.
- `static System.Byte[] Core.MapEditor.MapPackages.Build(System.String name, Sadk.Formats.Map.S2mMap map, System.Byte[]? preview, System.Xml.Linq.XElement? editor, System.Collections.Generic.IReadOnlyDictionary<System.String, System.Byte[]> companions, System.Xml.Linq.XElement? previous, Core.MapEditor.MapFormat format = 0, System.Xml.Linq.XElement? requiredMods = null, Sadk.Engine.Simulation.MapContent? content = null)`
  The format is `MapFormat? format = null` (null: `MapFormats.Default`).
- `static System.Xml.Linq.XElement Core.MapEditor.MapPackages.Manifest(System.String name, Sadk.Formats.Map.S2mMap map, System.Xml.Linq.XElement? previous, System.String contentHash, System.Boolean hasScript, Core.MapEditor.MapFormat format = 0, System.Xml.Linq.XElement? requiredMods = null, Sadk.Engine.Simulation.MapContent? content = null)`
  The format is `MapFormat? format = null`.
- `static System.Collections.Generic.SortedDictionary<System.String, System.Byte[]> Core.MapEditor.OriginalFiles.KeepOriginal(System.Collections.Generic.IReadOnlyDictionary<System.String, System.Byte[]> companions)`
  `MapFormats.Kept(companions, format)`, by the format's flags.
- `static System.Boolean Core.MapEditor.OriginalFiles.RemakeOnlyPath(System.String path)`
  `MapFormats.Kept` (`assets/` without own content, `mods/` without mods).
- `static Core.MapEditor.RemakeOnly Core.MapEditor.FormatDialog.Survey(Core.MapEditor.EditorContext c)`
  `FormatDialog.Survey(c, into)`: what the format `into` lacks (null: every addition).
- `static Core.MapEditor.RemakeOnly Core.MapEditor.RemakeOnly.Survey(Core.Game.Editing.MapEditing edit, Sadk.Engine.Simulation.SimulationCatalog? catalog, System.Byte[]? package, Sadk.Formats.Map.S2mMap map, Core.MapEditor.MapMods? mods = null)`
  `RemakeOnly.Survey(…, into)`: the same, by the target format's flags.
- Intent: `core.mapeditor.import.dng {file?, format?}` is `core.mapeditor.import {id, file?, format?}` with
  `id=core.mapeditor.dng` (`MapImporters.DngId`); a mod's importer is a `MapImporter` with a menu entry of its own.

Release note: a mod adds a map format (with what Save writes beside the package) and an importer of File, Import.

**The map editor's brush forms, mirror shortcuts and mirror rows as registries** (`BrushForms.Registry`,
`MirrorShortcuts.Registry`, `MirrorRowKinds.Registry`; docs/remake/map-editor.md §3.4, §4.3; mods.md §14.5; api-40).

- `type enum Core.MapEditor.Objects.BrushForm : System.Int32`
  `BrushForm` is the abstract entry of `BrushForms.Registry` (`Id`, `Text`, `Order`, `HasRadius`, `UsesSize`, `HasStrengths`,
  `WeightLeavesOut`, `Note`, `NewWeight`, `Cursor`, `Paint`); core.mapeditor's are `SpreadForm` and `ScatterForm`.
- `enum Core.MapEditor.Objects.BrushForm.Scatter = 1`
  `BrushForms.ScatterId` (`"scatter"`).
- `enum Core.MapEditor.Objects.BrushForm.Spread = 0`
  `BrushForms.SpreadId` (`"spread"`).
- `Core.MapEditor.Objects.BrushForm Core.MapEditor.Objects.Brush.Form { get; set; }`
  A `string`, the form's id; `BrushForms.Of(brush.Form)` is the form.
- `System.Boolean Core.MapEditor.Mirror.MirrorRows.Zones { get; set; }`
  `rows.IsOn(row)` / `rows.Set(MirrorRowKinds.ZonesId, on)`: the zones are a row of `MirrorRowKinds.Registry`.

Release note: a mod adds a brush form, a shortcut of "Make the map fair" and a row of what Mirror applies to.

**The Environment dialog's tabs and the parameter row kinds as registries** (`EnvironmentTabs.Registry`,
`GeneratorParameterKinds.Registry`, `LogicParamKinds.Registry`; docs/remake/map-editor.md §3, §3.3, §3.7; mods.md §14.5;
api-40). The two parameter kinds are records whose static members keep the enum members' names: a mod's source that names
`GeneratorParameterKind.Integer` or `LogicParamKind.Choice` builds again unchanged; a `switch` over them compares the members
(`kind == GeneratorParameterKind.Choice`) or their `Id`.

- `type enum Core.MapEditor.Generate.GeneratorParameterKind : System.Int32`
  `sealed record GeneratorParameterKind(Id, Order, Row)`, an entry of `GeneratorParameterKinds.Registry`; the row of a
  parameter is built by the entry registered under its kind's id (`GeneratorParameterKinds.Of`).
- `enum Core.MapEditor.Generate.GeneratorParameterKind.Choice = 2`
  The static member `Choice` of the same name (id `choice`).
- `enum Core.MapEditor.Generate.GeneratorParameterKind.File = 3`
  The static member `File` of the same name (id `file`).
- `enum Core.MapEditor.Generate.GeneratorParameterKind.Integer = 1`
  The static member `Integer` of the same name (id `integer`).
- `enum Core.MapEditor.Generate.GeneratorParameterKind.Number = 0`
  The static member `Number` of the same name (id `number`).
- `enum Core.MapEditor.Generate.GeneratorParameterKind.Seed = 4`
  The static member `Seed` of the same name (id `seed`).
- `enum Core.MapEditor.Generate.GeneratorParameterKind.Toggle = 5`
  The static member `Toggle` of the same name (id `toggle`).
- `type enum Core.MapEditor.Logic.LogicParamKind : System.Int32`
  `sealed record LogicParamKind(Id, Order, Row)`, an entry of `LogicParamKinds.Registry` (`LogicParamKinds.Of`).
- `enum Core.MapEditor.Logic.LogicParamKind.Choice = 1`
  The static member `Choice` of the same name (id `choice`).
- `enum Core.MapEditor.Logic.LogicParamKind.Entries = 2`
  The static member `Entries` of the same name (id `entries`).
- `enum Core.MapEditor.Logic.LogicParamKind.Flag = 3`
  The static member `Flag` of the same name (id `flag`).
- `enum Core.MapEditor.Logic.LogicParamKind.Number = 0`
  The static member `Number` of the same name (id `number`).

Release note: a mod adds a tab to Edit, Environment, and a kind of generator or logic parameters (or replaces the row of one
of core.mapeditor's kinds by registering its id).
**Soldier kinds are a kind** (api-18 of the mod API review, docs/remake/mods.md §14.6; a break in source for a mod that names
a soldier's kind by the enum, reads the kind count as a constant or calls the group strike by kind number):

- `type enum Sadk.Engine.Content.SoldierType : System.Int32` and its members
  `enum Sadk.Engine.Content.SoldierType.Sword = 0`, `enum Sadk.Engine.Content.SoldierType.Bow = 1`
- `Sadk.Engine.Content.SoldierType Sadk.Engine.Content.SoldierSection.SoldierType { get; set; }`
  A soldier good names its kind by number: `SoldierSection.Kind` (`int`; core.game's `SoldierKind.Sword` 0 and
  `SoldierKind.Bow` 1, a mod's kind its own number), in XML `<Soldier Kind="1"/>` (before `SoldierType="Bow"`). The
  registry checksum writes the field under its old name, so the base game's checksum is unchanged.
- `System.Boolean Sadk.Engine.Content.SoldierSection.IsRanged { get; } [RegistryIgnore()]`
  Whether a soldier fights from afar depends on its kind, which the engine no longer knows: `soldier.IsRanged` for a
  soldier, `military.KindOf(section.Kind)?.FightsFromAfar(section)` (`SoldierKind.FightsFromAfar`) for a good's data.
- `const System.Int32 Core.Game.Military.SoldierTable.Kinds = 2`
  `SoldierTable.KindCount(config)` (the military table's kinds) or `MilitarySystem.KindCount` (the match's kinds);
  `SoldierKind.BaseCount` for the base game's two.
- `static System.Single Core.Game.Military.StrikeRules.StrikeMultiplier(System.Int32 kind, System.Int32 standing, System.Int32 hitDamage, System.Int32? targetArmor, System.Boolean targetValid, System.Double superiority)`
  `StrikeRules.StrikeMultiplier(bool ranged, …)`: the original's formula asked by whether the group fights from afar
  (`kind == 1` became `ranged`); a soldier's strike asks its kind (`ISoldierKind.StrikeMultiplier`, `GroupStrikeQuery`).
- `Core.Game.Military.FightSoldierList.ctor()`
  A fight's side is sized by the match's kinds and made by the fight; a mod reads it (`fight.Sides[side]`).

Release note: the soldier kinds are an open kind: a mod adds one (`ISoldierKind`, `SoldierKindBase`) with its goods and its
table in the military config, trains it (`Garrisons.SpawnSoldier(b, kind, level)`), sets a building to it
(`Building.ChangeSoldierKind`), and the base game garrisons it, sends it to attack and fights with it; a soldier good names
its kind by number (`<Soldier Kind="…"/>`).
**The settlers' and the work's decisions open** (api-28 of the mod API review, docs/remake/mod-api.md; source compatible:
every line removed is still there for a mod's code, and no shipped mod changed).

- `protected virtual System.Void Core.Game.Settlers.NamedSettler.SaveOwn(Sadk.Engine.Simulation.SaveWriter w)`,
  `protected virtual System.Void Core.Game.Settlers.NamedSettler.LoadOwn(Sadk.Engine.Simulation.SaveReader r, Sadk.Engine.Simulation.SaveLoad load)` and
  `protected virtual System.Void Core.Game.Settlers.NamedSettler.WriteOwnChecksum(Sadk.Engine.Simulation.ChecksumWriter w)` are declared on `Settler`: a
  `NamedSettler` overrides them as before (source and binary compatible), and a class derived from one of the base game's
  classes overrides the same three.
- `type sealed class Core.Game.Settlers.Npc : Core.Game.Settlers.Settler, Core.Game.Settlers.Kernels.IListedSettler, Sadk.Engine.Simulation.IActionTimerView, Sadk.Engine.Simulation.IEntityView, Sadk.Engine.Simulation.ISettlerView`
  and `type sealed class Core.Game.Settlers.Soldier : Core.Game.Settlers.Settler, Core.Game.Settlers.Kernels.IListedSettler, Sadk.Engine.Simulation.IActionTimerView, Sadk.Engine.Simulation.IEntityView, Sadk.Engine.Simulation.ISettlerView, Sadk.Engine.Simulation.ISoldierView`
  are `type class`: no longer sealed, nor are `Worker`, `Carrier`, `Constructor` and `Specialist`, which are marked from
  0.4.0 on: each has a constructor
  `protected X(SettlerInit init)` for a mod's class under a settler class name (`ISettlerClass`); a derived class's
  `[Saved]` members and own bytes go in a block after its base class's record, which the base game's classes leave out, so
  their saves are unchanged.
- Unmarked, changed: the twelve base work behaviours (`ForestingWork` … `SacrificeWork`) are no longer sealed and are
  marked with `GatheringWork` and `ProductionWork` (their template steps `protected`); `StepBehaviour`'s `ActTicks`,
  `ProductivityEvents`, `StartWalk`, `AtHome`, `DropCarried` and `Produce` are public.
- Marked from 0.4.0 on: `WorkBehaviourLayer`; the step library's steps as step kinds (`LibrarySteps`, `LibraryStep`,
  `CoreGameFindStep` … `CoreGameProduceStep` under `JobStepKinds.Find` … `JobStepKinds.Take`, `JobStepKindSet`,
  `VillageSystem.StepKinds`); the piece registry `work.targetQuery` (`ITargetQueryKind`, `TargetQueryNames`,
  `CoreGameShoreQuery`, `TargetQueries.Named`); the rules `work.area` (`IWorkAreaRule`, `WorkAreaQuery`, `WorkArea`,
  `WorkSearch`, `CoreGameWorkArea`), `work.restTime` (`IRestTimeRule`, `RestTimeQuery`, `CoreGameRestTime`) through
  `WorkAreas` (`VillageSystem.WorkAreas`), and `settlers.home` (`ISettlerHomeRule`, `SettlerHomeQuery`, `HomeSearchSite`,
  `CoreGameSettlerHome`, `SettlerSystem.FindHome`), and `resources.depositGrowth` (`IDepositGrowthRule`,
  `DepositGrowthQuery`, `CoreGameDepositGrowth`); the piece registry `transport.goodsOrders` (`IGoodsOrders`,
  `GoodsOrderContext`, `GoodsOrderService`, `TransportNames.GoodsOrders`, `TransportSystem.GoodsOrders` and the originals
  `SelectNeedOriginal`, `HasFreePackageInNetwork`, `FindNearestFreePackage`, `PrefersPackageOriginal`) with `NeedGood` and
  `NeedBucket` as views, and `TransportSystem.AssignToNeed` (a package given to a need, both sides of the link; `Package`'s
  doc names each member's role), `ResourceSystem.RemoveDeposit` (a deposit removed by the transition, with its reason); the
  data fields `GathererLimitsSection.DepletedRemovalTicks` and
  `SettlerLimitsSection.CarrierLookPeriod`, `.CarrierRetryPeriod`, `.CarrierSwapPeriod`.
- Unmarked, removed: `WaitForPackage.LookPeriod`, `GoToPackageTarget.RetryPeriod` and `GoToPackageTarget.SwapPeriod` (the
  street carriers' periods) are data, `GameConfigDef.Settlers.CarrierLookPeriod`, `.CarrierRetryPeriod` and
  `.CarrierSwapPeriod` (the executable's 20, 10 and 200 as defaults); `ResourceSystem.RemovalTicks` stays the executable's
  20, and the world removes a depleted deposit at `GameConfigDef.Gatherers.DepletedRemovalTicks`.
- Behaviour, no line changed: a step list refuses a library step written by its piece's name (`<Use name="work.step.act"/>`);
  it is written as its element.

Release note: a mod replaces or wraps a step of the step library for every job, adds a query of `<Find/>` by its name, wraps
a base work behaviour or derives from one, moves a workplace's search area or a worker's rest, decides which building a
settler goes home to, how a deposit grows, when a depleted one is removed and how often a carrier looks again, which need
of a good the transport serves first and from where, and derives a settler class from the base game's worker, carrier, builder, scholar, figure or soldier.

**The conversion's kinds and a mod's raw files** (docs/remake/assets.md §4.2, §5.2; additions to the marked surface, no
marked line changed: `Sadk.Convert` carried no marks before 0.4).

- The conversion's closed tables are gone (unmarked): `Sadk.Convert.JobKinds` (`Versions`, `Version`) is
  `ConversionKinds.Base` with each kind's version, and `ConversionRegistry.Version(kind)`; `Converter.Factories` and
  `Converter.Ignored` are `ConversionKinds.Base` and `ConversionKinds.BaseIgnored` (`IgnoreRule`); the texture job's
  `TextureJobRules` is `Sadk.Engine.Assets.TextureRules`. `Converter.Plan`, `Converter.RunAsync` and `StartCheck.Run` take
  a `ConversionRegistry` (the engine's kinds alone without one).
- Behaviour, no line changed: a file of a mod's `assets/` in one of the original's formats is imported before it is
  loaded (`IAssetImporter`, `BaseImporters`): a raw `.tga` or `.bmp` is read as its `.png`, a `.kex` as its `.glb` (its
  textures by the original's bare-name rule, as the conversion resolves them; before, a raw `.kex` was read with its
  textures beside it only), a `.dds` with one-bit alpha as BC7 with its chain completed, an ADPCM or float `.wav` as
  PCM16, a raw `.fnt` (before: misread as a converted one) and a Windows-1252 text table as the conversion makes them, a
  `.pfx` as its `.pfx.json`. A file already in the remake's form is read as before. The texture kind accepts `.bmp` (after
  its other extensions), so a reference to `x.png` finds a mod's raw `x.bmp`. `AssetSource.Path` is the import's
  path for such a file (`x.png` for `x.tga`); a loader that reads a file beside it uses `AssetSource.ReadSibling`.

Release note: a mod's files in the original's formats (`.tga`, `.bmp`, `.kex`, `.dds`, `.wav`, `.fnt`, text tables, `.pfx`)
load as the converted game's do, through the conversion's own importers (`ctx.AddAssetImporter` adds one); a mod adds a
kind of conversion job (`ConversionKinds.Registry`) or an ignore rule (`ConversionKinds.Ignored`).

**Asset kinds open by extension, `vfs://` resources by factory, settings by section** (docs/remake/assets.md §5.2, §5.3b,
§6.1; additions, source compatible).

- `System.Collections.Generic.IReadOnlyList<System.String> Sadk.Engine.Assets.AssetKind.Extensions { get; }`
  The kind's own extensions (now also `OwnExtensions`), then those registered for it in the current scope
  (`AssetKinds.AddExtension`, registry `engine.assetExtensions`), in the order registered. A mod that read the list keeps
  working; it now sees a mod's extensions too.
- Behaviour, no line changed: what a `vfs://` load gives Godot comes from the kind's `VfsResourceFactory`
  (`VfsResourceFactories`, registry `engine.vfsResourceFactories`); the engine's own give what the closed switch gave
  (a model a `PackedScene`, a text table a `Translation`, a texture, a sound, a font the resource the cache holds, every
  other kind its asset or a `VfsAsset`).

Release note: a mod adds an extension to a kind (`AssetKinds.AddExtension`), says what Godot gets for its own kind of
asset through `ResourceLoader.Load("vfs://…")` (`VfsResourceFactories.Registry`), and reads elements of its own from the
settings files (`GameSettingsSections.Registry`, `rc.GameSettings().Section<T>(name)`).

**The executable's constants as data** (api-19 of the mod API review, docs/remake/mod-api.md M1 "defaults as data"; a break in
source for a mod that read the military's constants as `const`s or the zone by the static call):

- `const System.Int32 Core.Game.Military.Garrisons.NearLimit = 19`, `const System.Int32 Core.Game.Military.Garrisons.MediumLimit = 24`,
  `const System.Int32 Core.Game.Military.Garrisons.ReleaseCooldown = 10`, `const System.Int32 Core.Game.Military.Garrisons.UpkeepPeriod = 20`,
  `const System.Int32 Core.Game.Military.Garrisons.UnconnectedPeriod = 600`, `const System.Int32 Core.Game.Military.Garrisons.FlagSoldierCap = 10`
  The values are the military configuration's: `MilitaryConfigDef.Limits` (`MilitaryLimitsSection`: `NearZone`, `MediumZone`,
  `ReleaseCooldown`, `UpkeepPeriod`, `UnconnectedMessagePeriod`, `FlagSoldierCap`), the executable's values by default; read
  them from the match's config (`military.Config.Limits`), change them in the data stage
  (`<Update kind="config" key="military"><Limits UpkeepPeriod="10"/></Update>`).
- `static System.Int32 Core.Game.Military.Garrisons.Zone(System.Int32 distance)`
  `garrisons.Zone(distance)` (an instance method: the match's limits) or `Garrisons.Zone(limits, distance)`.
- `Core.Game.Logic.Ticker Core.Game.Village.Building.Ticker { get; }`
  The same property with an `init` accessor: a placed building's ticker takes the game configuration's
  `Buildings.WorkerTickerPeriod`.
- Unmarked, removed: `EnemyDistances.Period`, `EnemyDistances.Countdown`'s initial `Period`, `GarrisonAllocation.Period`,
  `PathLengthCache.Lifetime`, `FightAssigner.ScoreHealth`, `.ScoreDistance`, `.ScoreInBuilding`, `AttackDispatch.SeaReach`,
  `SoldierJobs.StrikePauseRandom` (`MilitaryConfigDef.Limits`); `SearchScholarDiggingPosition.Radius`,
  `DigForResources.Duration`, `GoDigging.Digs`, `GoDigging.FoundResourceMessageDistance`, `VillageGathererJobs.FellingTtlMargin`,
  the planters' search limits (`GameConfigDef.Gatherers`); `BuildingTimings.WorkerTickerPeriod`, `.SpawnCooldown`,
  `.StockKeepingPeriod`, `.NewWorkerTicker` (`GameConfigDef.Buildings`; `BuildingTimings.IsStockKeepingTick` takes the
  period); `ProductionRules.AnimalBreedingLimit` (`GameConfigDef.Animals.BreedingBlockLimit`; `ProductionRules.CanStart`
  takes the limit). `FightAssigner.Score` is public.

Release note: the military's, the gatherers', the homes', the buildings' and the animals' constants of the executable are
data a mod changes in XML (`MilitaryConfigDef.Limits`, `GameConfigDef.Gatherers`, `.Settlers`, `.Buildings`, `.Animals`,
`AnimalDef.Limits`), and so are a computer-player profile's periods of work and build-order stages (`AiProfileDef.Periods`,
`.BuildOrder`); a section at the executable's values stays out of the registry checksum (`[OmitWhenDefault]`).

**Statistics series are a kind** (api-16 of the mod API review, docs/remake/mods.md §14.6; a break in source for a mod with a
statistics category):

- `type abstract class Core.Game.Statistics.StatisticCategory : Sadk.Engine.Simulation.SimSystem` and its members
  `System.Collections.Generic.List<System.Int32>[] Core.Game.Statistics.StatisticCategory.Samples [Saved()]`,
  `System.Int32 Core.Game.Statistics.StatisticCategory.LatestValue(System.Int32 player)`,
  `override System.Void Core.Game.Statistics.StatisticCategory.Update()`, `protected Core.Game.Statistics.StatisticCategory.ctor()`,
  `protected abstract System.Int32 Core.Game.Statistics.StatisticCategory.Sample(System.Int32 player)`,
  `virtual System.Int32 Core.Game.Statistics.StatisticCategory.Phase { get; }`
  A statistics series is a kind (`statistics.series`): a class derived from `StatisticSeriesKind` with
  `[SlotImplementation("<name>")]` (not a system), an `Id` of 8 or more, its `Phase`, and
  `protected override int Sample(World world, int player)`. Its samples are kept beside the original's eight
  (`IStatisticsView.Series(player, id)`, `IStatisticsView.LatestValue(player, id)`), saved in the statistics records' tail.
- `type sealed record Core.Game.Statistics.StatisticCategorySampled : Sadk.Engine.Simulation.SimEvent, System.IEquatable<Core.Game.Statistics.StatisticCategorySampled>, System.IEquatable<Sadk.Engine.Simulation.SimEvent>`
  and its members `Core.Game.Statistics.StatisticCategorySampled.ctor(System.String Category, System.Int32 Player, System.Int32 Value)`,
  `System.Int32 Core.Game.Statistics.StatisticCategorySampled.Player { get; init; }`,
  `System.Int32 Core.Game.Statistics.StatisticCategorySampled.Value { get; init; }`,
  `System.String Core.Game.Statistics.StatisticCategorySampled.Category { get; init; }`,
  `override System.Type Core.Game.Statistics.StatisticCategorySampled.EqualityContract { protected get; }`
  A mod's sample is a `StatisticsSampled` with the series' id, as the base game's.
- `System.Collections.Generic.IEnumerable<Core.Game.Statistics.StatisticCategory> Core.Game.Statistics.StatisticsSystem.Categories { get; }`
  `StatisticsSystem.Series` (every series of the match, the base game's eight first), `StatisticsSystem.SeriesOf(id)`.
- Behaviour, no line changed: `IStatisticsView.Series` and `.LatestValue` take a series' id, a mod's from 8 (before: 0..7 only).
- Unmarked: `PlayerStatistics.SeriesCount` is the record's count of series (an instance property, before a static 8);
  `PlayerStatistics.CommitSamplePeriod` commits the histories only (the kills are appended by the statistics right after, as
  the series sampled at the commit); `PlayerStatistics.Save` and `.Load` take the player slot and the match's series.

Release note: the statistics series are an open kind: a mod adds one (`IStatisticSeries`, `StatisticSeriesKind`, an id of 8 or
more) and the statistics sample, keep, save and announce it beside the original's eight; the statistics screen draws the
eight.

**Projectile ends are a kind** (api-16 of the mod API review, docs/remake/mods.md §14.6; additions, source compatible).

- Behaviour, no line changed: a projectile lands by its target's end (`IProjectileEnd`, registry `military.projectileEnd`):
  the base game's three are the original's target kinds 0..2 and land as before; a kind no end has lands as a position.

Release note: a mod adds what a projectile does where it lands (`IProjectileEnd`, `ProjectileEndKind`, an id of 3 or more)
and shoots with it from a building at a cell (`ProjectileList.ShootAt(source, cell, damage, type, end)`).

**Chest contents are a kind** (api-16 of the mod API review, docs/remake/mods.md §14.6; additions, source compatible).

- Behaviour, no line changed: `OriginalChestOpened` (`chests.opened`) asks the chest's content to pay itself
  (`IChestContent.Open`; goods into the headquarters as before); `ChestSystem.AddChest(int, MapPos)` throws for a kind no
  content of the match has; a save whose chest names such a kind is refused.

Release note: a mod adds what a chest gives (`IChestContent`, `ChestContentKind`, an id of 2 or more) and places a chest with
it (`ChestSystem.AddChest(name, cell)`).

**The shipped mod sadk-mcp is retired** (the maintainer's decision of 2026-12-21; no line of the marked surface removed or
changed).

- The MCP server for AI players (`sadk-mcp`, `src/Mods/SadkMcp`) no longer ships with the game, and an update removes it from
  the game folder's `mods/` (`GameInstall.RetiredMods`). An unattended run of the game goes through a `--script` flow
  (`docs/development.md` "Game"); a tool that holds the match between its steps sets the driver node's `Hold`
  (`SimDriver.Hold`, marked as before).

Release note: the mod sadk-mcp is gone; unattended runs use the game's `--script` flows.

**What the shipped mods use is marked** (docs/remake/mod-api.md M14; additions to the marked surface, source compatible: no
marked line removed or changed).

- Marked whole: `GoodLists`, `GoodOrder`, `FlagLink<TFlag, TStreet>`, `AssetKinds`, `VfsEntry`, `MapPackage`, `LuaSource`,
  `TextTableAsset` and `AssetLoadException`.
- Added and marked: `IPresentationClock`, what a part reads of a presentation clock (`Game`, `GameDelta`, `Real`,
  `RealDelta`, `Paused`), the type of `WorldRenderer.Clock`; the class `PresentationClock`, which the driver advances and
  whose `SetGameSpeed` sets the game speed, stays unmarked.
- Marked members: `SettlerMovement.IsBusy`, `MilitarySettings.IgnoresDistanceTo`, `Stock.HasAll`, `Stock.AddList`,
  `Stock.RemoveList`, `FlagStacks.IsFullForGood`, `RemovalSpill.Spill`, `AiNeed.Id`, `AiNeed.GoodId`,
  `InfoBoxShips.StateKey`, `MenuSelection.SceneTarget`, `MatchContext.Render`, `RenderContext.Document`,
  `WorldRenderer.Clock`, `PresentationDocuments.Get`, the lookups of `Locale` (`Language`, `Fetch`, `Format`, `FetchMap`,
  `Localize`), the reading members of `VirtualFileSystem` (`Find`, `Resolve`, `Enumerate`, `EnumerateFiles`,
  `ReadAllBytes`, `Open`) and of `AssetCache` (`Vfs`, `Loaders`, `Load`, `TryGet`).
- Added: `StreetSearch.FindPath(from, to, path)`, the street search with the parameters set (`SetFrom`) over a search of
  its own, without a random draw; navalcombatfix's harbour takeover finds its street with it.

Release note: a mod reads a street route, a stock's good lists, a flag's room for a good, a map package and the file system,
the text lookups and the presentation's clocks through marked members.
