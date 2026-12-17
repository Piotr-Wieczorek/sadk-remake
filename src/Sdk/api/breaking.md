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
