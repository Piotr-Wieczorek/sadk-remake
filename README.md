# sadk-remake

A remake of *Die Siedler: Aufbruch der Kulturen* (2008) in Godot 4.7.2 and C#. It ships no original data: on its first
start it converts the player's own installation; the one exception is the English translation (see Credits). Design
and the original's behaviour are documented in
[sadk-resurrected](https://github.com/J4n1X/SAdK-Resurrected) (`docs/remake/`, `docs/sim/`).

**Status:** development build. A free game against computer players can be played; multiplayer, sound and the
campaign are not there yet.

## Build and run

Needs Godot 4.7.2 (.NET) and the .NET 10 SDK or newer.

- **Windows:** in Godot, import `src/Sadk.Game/project.godot` and run it (F5). The first start asks for the original
  game's folder and converts it once.
- **Command line:** `dotnet build Sadk.sln` and `dotnet test tests/Sadk.Tests`.
- **Release:** `tools/export-game.sh <folder> windows`.

## Where things are

| Path | What |
|---|---|
| `src/Sadk.Engine/` | Engine without Godot: file system, mods, registry, simulation core, Lua, intents |
| `src/Sadk.Simulation/`, `src/Sadk.Client/`, `src/Sadk.MainMenu/`, `src/Base/` | The base game, built into the engine: its simulation (no Godot), its renderer, the main menu, and their data (the built-in mods `core.game` and `core.mainmenu`) |
| `src/Sadk.Game/` | The Godot executable |
| `src/Mods/` | The mods that ship with the game: `BuilderProfession`, `NavalCombatFix`, `Salzfeld`, `SadkMcp`, `Tools.AssetBrowser`, `Tools.MapViewer`; more gameplay mods in `tests/TestMods/` (`src/Sdk/README.md` "Mods that already exist") |
| `src/Sadk.Formats/`, `src/Sadk.Convert/` | Readers for the original's files, the first-start conversion |
| `src/Sadk.Headless/` | Command line: conversion checks, replays, headless matches |
| `src/Sdk/` | The mod SDK |
| `tests/Sadk.Tests/` | Tests |

More: [docs/development.md](docs/development.md) (run options, debugging, the viewer, building on Linux) and
[docs/ui-coverage.md](docs/ui-coverage.md) (what of the original's UI is built), [docs/known-bugs.md](docs/known-bugs.md).

## Credits

- **English translation of the original game's texts: KonradAr**, *SAdK English Fan Translation* v0.11 (October 2026),
  <https://www.moddb.com/games/the-settlers-rise-of-cultures/downloads/english-fan-translation-sadk>. Shipped with
  permission in `src/Sadk.Presentation/assets/game/language/en/` (texts, fonts, the tech tree and logo pictures); the
  translator's notes are in `src/Sadk.Presentation/assets/credits/english-translation-readme.txt`.
- Fonts: Liberation and Instrument Serif, SIL Open Font License (`src/Sadk.Presentation/assets/fonts/`).
- BC7 partition tables (`src/Sadk.Formats/Images/Bc7Tables.cs`): from bcdec by Sergii Kudlai, <https://github.com/iOrange/bcdec>, MIT or the Unlicense (licence text in the file); the BC7 and BC5 decoder tests compare against blocks bcdec decodes. The BC7 and BC5 encoders are the remake's own, written from the formats' published layouts.
