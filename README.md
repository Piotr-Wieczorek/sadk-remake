# sadk-remake

A remake of *Die Siedler: Aufbruch der Kulturen* (Funatics and Blue Byte, 2008; *The Settlers: Rise of Cultures*) in
Godot 4.7.2 and C#. It ships no data of the original: on its first start it converts the player's own installation into
open formats. The one exception is the English translation (see Credits).

It ports the original's rules from the game's code, and it is meant to be **better than the original**: the original's
bugs are fixed instead of kept, and the game is **open to mods** wherever it can be. Remakes play with each other, not
with the original game.

## Installation

Download the archive for your system from [Releases](https://github.com/S2-modders/sadk-remake/releases) and unpack it
anywhere: its folder `SAdK Remake` is the game, so keep what is in it together. You need the original game: the first start
asks for the folder of an installation of *Die Siedler: Aufbruch der Kulturen* and converts it once.

### Windows

Start `SAdK Remake.exe`. The game is not signed, so Windows may say it protected your PC: click "More info", then "Run
anyway".

### Linux

Start `SAdK_Remake.x86_64`.

### macOS

The game is a universal app (Apple silicon and Intel), signed but not notarized by Apple, so macOS refuses to open it after
a download ("SAdK Remake.app" cannot be opened). Take the download mark off the game's files once, in Terminal
(`READ ME FIRST - macOS.txt` in the folder says the same):

1. Open Terminal: press Cmd+Space, type `Terminal`, press Enter.
2. Type `xattr -dr com.apple.quarantine ` with a space at the end, drag the folder `SAdK Remake` from the Finder into the
   Terminal window, and press Enter.
3. Open `SAdK Remake.app` in that folder.

The command changes nothing but that mark. It is needed again only after the game is downloaded again with a browser.

### Updates

The game updates itself from the releases here: when a newer one is out, it asks in the main menu. Options, Game, Updates
decides: Ask (the default), Install when the game ends, or Off. Your settings, profiles and own mods stay.

## Status

Version 0.4.0, a development build. Playable:

- **free games** against computer players on the original's maps, or of computer players alone, watched with the whole
  map shown;
- **the campaign**, all eleven missions, with briefings, cinematics and the tutorial panel;
- **sound**: music, interface sounds and the world's 3D sounds;
- **saving and loading**, and replays of a match's command log;
- **multiplayer between remakes**, on a LAN or through the online lobby: a lockstep match over UDP that finds its way
  through routers (UPnP, hole punching, the lobby's relay), shares the maps and mods a player lacks, resyncs, lets a
  dropped player back in, carries on when the host leaves, and saves (autosaves too) so that a match is continued from
  its room later or loaded into the running match by its host;
- **the map editor** (main menu, Extras, Map editor), with its handbook: land, objects, start positions, harbours and
  ship routes, Mirror for fair maps, generated maps, scripts and mods carried by a map; it saves maps for the remake and
  in the original's format, and imports DnG maps;
- **mods**: C# mods and source mods, switched on the Mods screen while the game runs (see Modding).

Being worked on: the gaps of the free game and the in-game UI ([docs/known-bugs.md](docs/known-bugs.md),
[docs/ui-coverage.md](docs/ui-coverage.md)) and the simulation's speed. Not yet tried: multiplayer between two machines
through real routers, and on a Mac more than the game's start.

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
  GitHub Actions (the macOS app signed with rcodesign) and publishes them as a release ([docs/development.md](docs/development.md) "Releases"); a release
  updates itself from the later ones (it asks in the main menu; Options, Game, Updates). By hand:
  `tools/export-game.sh <folder> windows|linux|macos`, or the Godot editor's Export dialog (Project, Export): every export
  puts `engine/`, `base/`, `mods/`, `sdk/`, `LICENSE.txt` and `licenses/` beside the executable (on macOS beside the app
  bundle, with `READ ME FIRST - macOS.txt`).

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
| `src/Sadk.Simulation/`, `src/Sadk.Client/`, `src/Sadk.MainMenu/`, `src/Sadk.MapEditor/`, `src/Base/` | the base game, built into the engine as the mods `core.game`, `core.mainmenu` and `core.mapeditor`: its simulation (no Godot), its renderer and in-match UI, the main menu, the map editor, and their data |
| `src/Sadk.Presentation/` | the Godot side the base game and mods share: loaders, settings, audio, layout UI, rendering |
| `src/Sadk.Session/`, `src/Sadk.Net/` | the match without Godot (tick driver, command logs, replays, lockstep), the network transport and the lobby |
| `src/Sadk.Game/` | the Godot executable |
| `src/Mods/` | the mods that ship with the game ([`src/Sdk/README.md`](src/Sdk/README.md) "Mods that already exist"): the gameplay mods `Alchemy`, `AntiStall`, `Archery`, `BalancePatch`, `BuilderProfession`, `FirstPerson`, `Fleet`, `GarrisonSlots`, `Guild`, `Heralds`, `HighestFirst`, `Hill`, `HumanWave`, `NavalCombatFix`, `Salzfeld`, `ScotsRoads`, `WarehouseBan` and `SadkMcp`, each off until ticked on the Mods screen; the tool `Tools.AssetBrowser`, on by default (maps are viewed in the built-in map editor `core.mapeditor`) |
| `src/Sdk/` | the mod SDK |
| `src/Sadk.Formats/`, `src/Sadk.Convert/`, `src/Sadk.Lua/` | readers of the original's files, the first-start conversion, the Lua runtime (a fork of MoonSharp) |
| `src/Sadk.Headless/`, `src/Sadk.Audit/`, `src/Sadk.Viewer/` | the command line, the audit of the mod surface, the model viewer |
| `tests/` | the tests and the test mods |
| `tools/` | release export, SDK check, mod and map checks, the handbook's screenshots, terrain tools |
| `.github/` | the release workflow and Claude Code on new issues ([docs/development.md](docs/development.md) "Layout") |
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
- The Lua runtime is a fork of MoonSharp (`src/Sadk.Lua`, BSD 3-Clause); the libraries the game runs on (Godot, .NET,
  Roslyn, HarmonyX, LiteNetLib, Markdig) are listed with their licences in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Licence

The remake's code and its own assets: MIT ([LICENSE](LICENSE)). The parts by others above keep their own licences
([THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)); the English translation is shipped with its translator's permission
and is not under the MIT licence. *Die Siedler* and *The Settlers* are trademarks of Ubisoft; this is a fan project, not
affiliated with or endorsed by Ubisoft, Blue Byte or Funatics. A release carries the licence as `LICENSE.txt` and the
others' in `licenses/`.
