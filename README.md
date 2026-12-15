# sadk-remake

A remake of *Die Siedler: Aufbruch der Kulturen* (Blue Byte, 2008; *The Settlers: Rise of Cultures*) in Godot 4.7.2 and
C#. It ships no data of the original: on its first start it converts the player's own installation into open formats.
The one exception is the English translation (see Credits).

It ports the original's rules from the game's code, and it is meant to be **better than the original**: the original's
bugs are fixed instead of kept, and the game is **open to mods** wherever it can be. Remakes play with each other, not
with the original game.

## Status

Version 0.3.1, a development build. Playable:

- **free games** against computer players on the original's maps;
- **the campaign**, all eleven missions, with briefings, cinematics and the tutorial panel;
- **sound**: music, interface sounds and the world's 3D sounds;
- **saving and loading**, and replays of a match's command log;
- **multiplayer between remakes**, on a LAN or through the online lobby (a lockstep match);
- **mods**: C# mods and source mods, switched on the Mods screen while the game runs (see Modding).

Being worked on: the gaps of the free game and the in-game UI ([docs/known-bugs.md](docs/known-bugs.md),
[docs/ui-coverage.md](docs/ui-coverage.md)), the simulation's speed. Next: multiplayer over UDP with resync, reconnect
and the sharing of maps and mods; a map editor ([docs/remake/map-editor.md](docs/remake/map-editor.md), a draft).

## Build and run

You need the original game installed, Godot 4.7.2 (.NET build) and the .NET 10 SDK.

- **In Godot** (Windows or Linux): import `src/Sadk.Game/project.godot` and run it (F5). The first start asks for the
  original game's folder and converts it once, into the user folder (`%APPDATA%\sadk-remake` on Windows,
  `~/.local/share/sadk-remake` on Linux).
- **Command line:** `dotnet build Sadk.sln` and `dotnet test tests/Sadk.Tests --filter "Category!=Heavy"` (the quick
  tests; without the filter the whole suite, best in Release).
- **Without Godot:** `src/Sadk.Headless` converts and checks an installation, runs matches and replays, and validates
  mods ([docs/development.md](docs/development.md) "Game").
- **A release:** a push to `master` with a commit whose message carries the word `BUILD` builds Windows, Linux and macOS on
  GitHub Actions and publishes them as a release ([docs/development.md](docs/development.md) "Releases"); a release
  updates itself from the later ones (it asks in the main menu; Options, Game, Updates). By hand:
  `tools/export-game.sh <folder> windows|linux|macos`, or the Godot editor's Export dialog (Project, Export): every export
  puts `engine/`, `base/`, `mods/` and `sdk/` beside the executable (on macOS beside the app bundle).

[docs/development.md](docs/development.md) has the rest: run options, debugging, tests, building on Linux.

## Modding

The mod SDK and its guide are in [`src/Sdk/`](src/Sdk/README.md) (shipped with every release in its `sdk` folder): a mod
is a C# project built against the game, or plain `.cs` files the game compiles itself. The guide starts with the mods
that already exist; look there before writing one. The rules a mod may change, the events it sees and the screens it
can extend are listed there too.

## Where things are

| Path | What |
|---|---|
| `src/Sadk.Engine/` | the engine without Godot: file system, mod loader, registry, simulation core, Lua host, intents |
| `src/Sadk.Simulation/`, `src/Sadk.Client/`, `src/Sadk.MainMenu/`, `src/Base/` | the base game, built into the engine as the mods `core.game` and `core.mainmenu`: its simulation (no Godot), its renderer and in-match UI, the main menu, and their data |
| `src/Sadk.Presentation/` | the Godot side the base game and mods share: loaders, settings, audio, layout UI, rendering |
| `src/Sadk.Session/`, `src/Sadk.Net/` | the match without Godot (tick driver, command logs, replays, lockstep), the network transport and the lobby |
| `src/Sadk.Game/` | the Godot executable |
| `src/Mods/` | the mods that ship with the game ([`src/Sdk/README.md`](src/Sdk/README.md) "Mods that already exist"): the gameplay mods `Alchemy`, `AntiStall`, `Archery`, `BalancePatch`, `BuilderProfession`, `FirstPerson`, `Fleet`, `GarrisonSlots`, `Guild`, `Heralds`, `HighestFirst`, `Hill`, `HumanWave`, `NavalCombatFix`, `Salzfeld`, `ScotsRoads`, `WarehouseBan` and `SadkMcp`, each off until ticked on the Mods screen; the tool `Tools.AssetBrowser`, on by default (maps are viewed in the built-in map editor `core.mapeditor`) |
| `src/Sdk/` | the mod SDK |
| `src/Sadk.Formats/`, `src/Sadk.Convert/`, `src/Sadk.Lua/` | readers of the original's files, the first-start conversion, the Lua runtime (a fork of MoonSharp) |
| `src/Sadk.Headless/`, `src/Sadk.Audit/`, `src/Sadk.Viewer/` | the command line, the audit of the mod surface, the model viewer |
| `tests/` | the tests and the test mods |
| `tools/` | release export, SDK check, map and terrain tools |
| `docs/` | [design principles](docs/design-principles.md) (read first), [development](docs/development.md), [known bugs](docs/known-bugs.md), [UI coverage](docs/ui-coverage.md), the design in [`docs/remake/`](docs/remake/README.md) with the binding [architecture](docs/remake-architecture.md) and [rendering](docs/remake-rendering.md) decisions |

The original's behaviour, which the game ports, is specified in the research repository
[SAdK-Resurrected](https://github.com/J4n1X/SAdK-Resurrected) (`docs/sim/`, the file formats and protocols).
Agents start at [AGENTS.md](AGENTS.md).

## Authors

**J4n1X** and **Piotr-Wieczorek**, written with **Claude** (Anthropic's AI model). The game shows the same names first in its
credits (main menu, Credits), before the original's.

## Credits

- **English translation of the original game's texts: KonradAr**, *SAdK English Fan Translation* v0.11 (October 2026),
  <https://www.moddb.com/games/the-settlers-rise-of-cultures/downloads/english-fan-translation-sadk>. Shipped with
  permission in `src/Sadk.Presentation/assets/game/language/en/` (texts, fonts, the tech tree and logo pictures); the
  translator's notes are in `src/Sadk.Presentation/assets/credits/english-translation-readme.txt`.
- Rain sound (`src/Base/core.game/assets/game/sound/weather/rain.ogg`): "Rain (loopable)" by Ylmir, CC0,
  <https://opengameart.org/content/rain-loopable> (its first loop).
- Fonts: Liberation and Instrument Serif, SIL Open Font License (`src/Sadk.Presentation/assets/fonts/`).
- BC7 partition tables (`src/Sadk.Formats/Images/Bc7Tables.cs`): from bcdec by Sergii Kudlai, <https://github.com/iOrange/bcdec>, MIT or the Unlicense (licence text in the file); the BC7 and BC5 decoder tests compare against blocks bcdec decodes. The BC7 and BC5 encoders are the remake's own, written from the formats' published layouts.
