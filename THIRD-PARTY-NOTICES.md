# Third-party notices

The SAdK Remake's own code and assets are under the MIT licence ([LICENSE](LICENSE)). It includes, and its releases
ship, the following parts by others, each under its own licence. A release carries this file, the remake's licence and the
licence texts named below in its `licenses/` folder.

## Code

| Part | Where | Licence | Copyright |
|---|---|---|---|
| [Godot Engine](https://godotengine.org) 4.7.2 and its C# bindings (GodotSharp) | the game's executable and `GodotSharp.dll` | MIT | Godot Engine contributors; Juan Linietsky, Ariel Manzur. The engine's own third-party components are listed with their licences in a release's `licenses/Godot.txt` |
| [.NET](https://github.com/dotnet/runtime) runtime and libraries (among them System.IO.Hashing) | the runtime in the game's `data_` folder | MIT | .NET Foundation and Contributors; its third-party notices: <https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT> |
| [Roslyn](https://github.com/dotnet/roslyn) (Microsoft.CodeAnalysis, Microsoft.CodeAnalysis.CSharp), which compiles source mods | `data_` | MIT | Microsoft Corporation, .NET Foundation and Contributors |
| [MoonSharp](https://github.com/moonsharp-devs/moonsharp), forked as `src/Sadk.Lua` | `Sadk.Lua.dll` | BSD 3-Clause, text in [`src/Sadk.Lua/LICENSE`](src/Sadk.Lua/LICENSE) (a release's `licenses/MoonSharp.txt`) | Marco Mastropaolo; parts LoDC (KopiLua), Microsoft Corporation, The Eclipse Foundation, as that file lists |
| [HarmonyX](https://github.com/BepInEx/HarmonyX) 2.16 | `0Harmony.dll` | MIT | BepInEx |
| [MonoMod](https://github.com/MonoMod/MonoMod) (Core, Utils, RuntimeDetour, Backports, ILHelpers), used by HarmonyX | `MonoMod.*.dll` | MIT | 0x0ade, DaNike |
| [Iced](https://github.com/icedland/iced), inside MonoMod | `MonoMod.Iced.dll` | MIT | iced project and contributors |
| [Mono.Cecil](https://github.com/jbevain/cecil) 0.11, used by MonoMod | `Mono.Cecil*.dll` | MIT | Jb Evain; Novell, Inc. |
| [LiteNetLib](https://github.com/RevenantX/LiteNetLib) 2.1, the multiplayer's UDP link | `LiteNetLib.dll` | MIT | Ruslan Pyrch |
| [Markdig](https://github.com/xoofx/markdig) 1.6, which shows the map editor's handbook | `Markdig.dll` | BSD 2-Clause (text below) | Alexandre Mutel |
| BC7 partition tables from [bcdec](https://github.com/iOrange/bcdec) | `src/Sadk.Formats/Images/Bc7Tables.cs` | MIT or the Unlicense (text in the file) | Sergii Kudlai |

## Assets

| Part | Where | Licence |
|---|---|---|
| English translation of the original game's texts, its fonts, tech tree and logo pictures: *SAdK English Fan Translation* v0.11 by **KonradAr** ([ModDB](https://www.moddb.com/games/the-settlers-rise-of-cultures/downloads/english-fan-translation-sadk)) | `src/Sadk.Presentation/assets/game/language/en/` (a release's `engine/game/language/en/`) | shipped with the translator's permission; **not** under the remake's MIT licence. The translator's notes: `src/Sadk.Presentation/assets/credits/english-translation-readme.txt` |
| Fonts Liberation and Instrument Serif | `src/Sadk.Presentation/assets/fonts/` (a release's `engine/fonts/`) | SIL Open Font License 1.1, the text beside each font (`OFL.txt`) |
| Rain sound, "Rain (loopable)" by Ylmir ([OpenGameArt](https://opengameart.org/content/rain-loopable)), its first loop | `src/Base/core.game/assets/game/sound/weather/rain.ogg` | CC0 |

## The original game

*Die Siedler: Aufbruch der Kulturen* (Funatics and Blue Byte, 2008) is not part of this project, and none of its data is
in the repository or a release: the remake converts the player's own installation on its first start, and what it converts
stays the original's. *Die Siedler* and *The Settlers* are trademarks of Ubisoft; the SAdK Remake is a fan project, not
affiliated with or endorsed by Ubisoft, Blue Byte or Funatics.

## Licence texts

### MIT

The parts marked MIT above are each under this text, with their own copyright line in place of the first one:

```
Copyright (c) <year> <copyright holders>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### BSD 2-Clause (Markdig)

```
Copyright (c) Alexandre Mutel
All rights reserved.

Redistribution and use in source and binary forms, with or without modification,
are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR
ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON
ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```
