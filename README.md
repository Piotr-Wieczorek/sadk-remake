# sadk-remake

A remake of *Die Siedler: Aufbruch der Kulturen* (2008) in Godot 4.7.2 and C#. It ships no original data: on its first
start it converts the player's own installation. Design and the original's behaviour are documented in
[sadk-resurrected](https://github.com/J4n1X/SAdK-Resurrected) (`docs/remake/`, `docs/sim/`).

**Status:** development build. A free game against computer players can be played; multiplayer, sound and the
campaign are not there yet.

## Build and run

Needs Godot 4.7.2 (.NET) and the .NET SDK 8 or newer.

- **Windows:** in Godot, import `src/Sadk.Game/project.godot` and run it (F5). The first start asks for the original
  game's folder and converts it once.
- **Command line:** `dotnet build Sadk.sln` and `dotnet test tests/Sadk.Tests`.
- **Release:** `tools/export-game.sh <folder> windows`.

## Where things are

| Path | What |
|---|---|
| `src/Sadk.Engine/` | Engine without Godot: file system, mods, registry, simulation core, Lua, intents |
| `src/Sadk.Game/` | The Godot executable |
| `src/Mods/` | The base game as mods: `Core.Game` (simulation and renderer), `Core.MainMenu`, `Tools.AssetBrowser` |
| `src/Sadk.Formats/`, `src/Sadk.Convert/` | Readers for the original's files, the first-start conversion |
| `src/Sadk.Headless/` | Command line: conversion checks, replays, headless matches |
| `src/Sdk/` | The mod SDK |
| `tests/Sadk.Tests/` | Tests |

More: [docs/development.md](docs/development.md) (run options, debugging, the viewer, building on Linux) and
[docs/ui-coverage.md](docs/ui-coverage.md) (what of the original's UI is built), [docs/known-bugs.md](docs/known-bugs.md).
