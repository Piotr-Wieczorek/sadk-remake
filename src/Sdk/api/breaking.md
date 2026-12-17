# Breaking changes of the marked surface

The marked surface (`[ModApi]`, the SDK guide's "The supported surface") is written line by line in `modapi.txt` beside this
file. A line that leaves it (a member or type removed, renamed, or given another signature) is a break: it is named here,
under the version that makes it, before the baseline is written again (`ModApiBaselineTests`, mod-surface.md §3.1 P4).
Each entry gives the removed line as `modapi.txt` wrote it, what to use instead, and the release note. A break raises the
minor while the game is 0.x (`docs/development.md` "Versions"); a member to be removed first carries
`[Obsolete("…", DiagnosticId = "SADKnnnn")]` for one released version.

## 0.4.0

None yet.
