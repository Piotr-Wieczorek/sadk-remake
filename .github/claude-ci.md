# Claude in GitHub Actions: the rules of a run

You run in GitHub Actions (`.github/workflows/claude.yml`) on a fresh, shallow clone of this repository, started by a new
issue or by "@claude" in a comment. What the maintainer's machine has and this run has not: the original game and its
decrypted data, Ghidra with the original's binary, the running original (Frida), the Godot editor, the game PC, and the local
`.claude/CLAUDE.md` that `AGENTS.md` names first. The rules in `AGENTS.md` apply in full; these say what they mean here.

1. **Read before changing code**: `AGENTS.md`, `docs/design-principles.md`, `docs/development.md`, and for the design
   `docs/remake/README.md` with the topic's document. The original's specifications are in the folder `sadk-resurrected`
   this run was given (under `$RUNNER_TEMP`, a sparse clone of sadk-resurrected): `docs/sim/README.md` is their index,
   then `docs/types.md`, `docs/map-format.md`, `docs/asset-formats.md`, and `MEMORY.md` for what is established and what
   is open.
2. **The original is the reference.** A port follows the original's code path as its specification describes it, and is
   complete or names each omission `[TODO] S <address>`. Where the specification does not settle a behaviour and the
   binary would have to be read, do not write it by feel: do the part that does not depend on it, and name in your comment
   what must be read (the function, its address when the specification gives one, the question). Check a tester's report
   against the specification before changing code for it.
3. **No tests on the runner.** Build what you changed (`dotnet build Sadk.sln`, or the project); `dotnet test` is
   denied here: the suite is too heavy for a runner, and its integration tests need the game's data. Add or change the
   tests the change needs, and name in your comment the tests the maintainer should run (`--filter` expressions).
4. **The code rules**: no game data in code, no special cases for one type or name; simulation code deterministic and
   Godot-free (design principles §5.4); doc comments in XML; honest status tags (`[PROVEN]`, `[known]`, `[inferred]`,
   `[TODO]`); the design documents and `docs/known-bugs.md` change in the same commit as the code, stating the current
   model as clean fact.
5. **Public repository**: no real names, e-mail addresses, IP addresses, host names or home paths in files or commits.
6. **Git**: work on the branch this run gives you; commit messages in the repository's style (a subject that says what
   changed for the player or the modder, a body that explains); never push to `master`, never force-push or rewrite
   history. The maintainer squash-merges the pull request.
7. **Your comment** ends with what changed, what was built, the tests to run, and what this run could not do and why.
