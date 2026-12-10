# AGENTS.md — entry point for every coding agent

These instructions apply to every agent, whatever tool runs it. Read, in this order, before doing anything:

1. **`.claude/CLAUDE.md`**, the project instructions for sessions on the maintainer's machine. Read it in full. It is a
   local file, not part of the repository, so a fresh clone does not have it; where it exists it applies in full, and
   where it and this file disagree, it wins.
2. **[`docs/design-principles.md`](docs/design-principles.md)**: how code here is designed and why. Read it before
   designing or changing any code, and give it to every agent you start as required reading.
3. **[`docs/development.md`](docs/development.md)** for building, running and testing, and
   **[`src/Sdk/README.md`](src/Sdk/README.md)** for the surface mods build on.
4. **[`docs/remake/README.md`](docs/remake/README.md)** for the design (with `docs/remake-architecture.md`): the
   design a piece of code follows changes in the same commit as the code.

The rules that are most costly to miss:

- **The original is the reference.** Read its whole code path (Ghidra, `/sadk_noav.exe`; never `/SADK.exe`) and the
  specification in sadk-resurrected `docs/sim/` before porting, then port it completely or mark each omission
  `[TODO] S <address>`. No behaviour "by feel".
- **The original's rules, without its bugs**: port the rule as read, fix the original's bugs in core.game with an
  `[original-bug] S <address>` note; lockstep between remakes comes first, modding right after it.
- **Simulation code is deterministic and Godot-free**: no `Dictionary`/`HashSet` iteration, no `MathF.Sin` and
  similar, no `System.Random`, no clocks, no threads in a tick, everything remembered in `[Saved]` members
  (design principles §5.4).
- **No game data in code, no special cases for one type or name**; values come from the conversion of the player's
  installation.
- **Honest status**: `[PROVEN]`, `[known]`, `[inferred]`, `[TODO]`; docs state the current model as clean fact.
- **Public repository**: no real names, e-mail addresses, IPs, host names or home paths in commits or files; the git
  identity is repo-local. Branch `master`; never force-push or rewrite pushed history.
