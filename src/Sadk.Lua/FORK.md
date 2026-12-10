# Sadk.Lua: our fork of MoonSharp

MoonSharp's interpreter as source, for the remake's Lua runtime (sadk-resurrected `docs/remake/lua.md` §2.1; the
maintainer's decision of 2026-10-15). Every change against upstream is listed here with its reason; in the code each
one is marked `Sadk.Lua fork`.

## Upstream

- https://github.com/moonsharp-devs/moonsharp, tag `v2.0.0.0` (commit `3154416`, "RC for 2.0.0.0"), the release the
  MoonSharp 2.0.0 NuGet package was built from; `src/MoonSharp.Interpreter` only.
- License: the 3-clause BSD license in `LICENSE`, kept as upstream ships it (the MoonSharp NuGet page and lua.md
  §2.1 say MIT; the repository's text is BSD-3, whose conditions are: keep the copyright notice and the license text
  with the source and with binaries' documentation, and do not use the authors' names for endorsement). Parts of the
  string library come from KopiLua (MIT).
- Namespaces unchanged (`MoonSharp.Interpreter...`); the assembly is `Sadk.Lua`. The fork's own files are in `Sadk/`.

## Build

- The repository's framework (`SadkTargetFramework`, `net10.0`), built as upstream's .NET Core build (`DOTNET_CORE`
  defined; `NETFX_CORE`, the Windows Store variant, left out: .NET has the full reflection and threading API, so the
  processor's thread check works).
- `Nullable` and implicit usings off: the code predates both. It builds without warnings; no `NoWarn` list.
- `InternalsVisibleTo("Sadk.Tests")`.

## Not carried

| Left out | Why |
|---|---|
| `REPL/` | interactive console; `debug.debug` (its only user in the interpreter) now raises "not supported" |
| `Loaders/UnityAssetsScriptLoader.cs`, the Unity branch in `PlatformAutoDetector.GetDefaultScriptLoader` | Unity only |
| `Compatibility/Frameworks/FrameworkCLR.cs`, `FrameworkPCL.cs`, `FrameworkWin8.cs`, `Platforms/StandardPlatformAccessor.cs` | the .NET Framework, portable and Windows Store variants; `DOTNET_CORE` selects `FrameworkCore` and `DotNetCorePlatformAccessor` |
| `AsyncExtensions.cs` | `Task` wrappers the game does not use |
| `Properties/AssemblyInfo.cs`, `_Projects/`, the `.diagsession` file | the SDK project generates the assembly info |
| the other upstream projects (`MoonSharp.RemoteDebugger`, `MoonSharp.VsCodeDebugger`, `MoonSharp.Hardwire`, tests, tools) | never imported |

Kept although the game does not use them, because they are woven into the interpreter: the debugger hook
(`IDebugger`, `Processor_Debugger.cs`), the performance counters, the `io` / `os` / `debug` / `json` modules (no
state of the remake opens them, lua.md §2.4) and the serializer.

One build fix: `EventMemberDescriptor` names `DataStructs.ReferenceEqualityComparer`, which .NET's
`System.Collections.Generic.ReferenceEqualityComparer` made ambiguous.

## Changes

### 1. Number model (lua.md §2.5)

The original runs its scripts with the x87 precision control at 24 bits: every arithmetic result is the exact result
rounded once to a 24-bit significand, with the double's exponent range, stored as a double.

- `Sadk/NumberModel.cs`: `NumberModel { Double, Single24 }` and `LuaArithmetic` with `Add`, `Sub`, `Mul`, `Div`,
  `Mod`, `Pow` and `Round24`. Each operation computes the double result and the sign of its exact error (two-sum for
  `+` and `−`, `Math.FusedMultiplyAdd` for `*` and for the remainder of `/`); `Round24` rounds to nearest even on the
  24-bit grid and settles a double result that lies exactly on a float midpoint by that sign, so the rounding is the
  single rounding of the exact result. A plain `(float)(a * b)` rounds twice and differs there. Double subnormals are
  returned unchanged; overflow goes to infinity.
- `ScriptOptions.NumberModel` (copied from the defaults like the other options): `Double` by default, as upstream;
  the remake's states choose `Single24`.
- The VM instructions `ExecAdd`, `ExecSub`, `ExecMul`, `ExecDiv`, `ExecMod`, `ExecPower`, the numeric `for` step
  (`ExecIncr`) and `BinaryOperatorExpression.Eval` (dynamic expressions, which also lacked `^`) go through
  `LuaArithmetic`. Unary minus (`ExecNeg`) is exact and unchanged. Literals are not rounded (the original's `strtod`
  gives doubles).
- `%`: the floored modulo taken exactly (`fmod`, then `+ b` when the signs differ, rounded once), Lua 5.3's definition
  of what 5.2 computes as `a - floor(a/b)*b`. Upstream used `Math.IEEERemainder(a, b)` plus `b` when negative, which
  is wrong for a negative divisor (`5 % -3` gave −4). Lua 5.0 has no `%`; the converter rejects it, so only `remake-1`
  scripts reach it.
- `^`: `Math.Pow`, rounded once. `Math.Pow` is not correctly rounded, so no exact error term exists; a result exactly
  on a float midpoint goes to even. Whether the original's `pow` (the C runtime's, through the global `__pow`) ran on
  the x87 at 24 bits or on SSE2 at double precision is open.

### 2. Numeric `for` as Lua runs it

- New instruction `ForPrep` (Lua's FORPREP): the loop starts at `(start − step) + step`, both under the number model,
  as Lua 5.0 and 5.2 compute it; under `Single24` a fractional start comes out rounded to 24 bits, as in the original.
  Upstream started at `start` itself.
- The three expressions are evaluated in Lua's order, start, limit, step (upstream: limit, step, start); two `Swap`
  instructions give the VM its stack layout. Side effects in loop bounds happen in the original's order.

### 3. Number ↔ string without culture (lua.md §2.5)

- `Sadk/LuaNumberFormat.cs`: `Format` is `%.14g` as the original's MSVC 2005 runtime writes it: 14 significant
  digits, integers without a decimal point, three exponent digits (`1e+015`, `1e-005`), `-0`, `1.#INF`, `-1.#INF`,
  `-1.#IND` / `1.#QNAN`. The digits come from .NET's exact `"G14"`; an exact decimal tie at the 15th digit goes to even
  there, where the MSVC runtime may round it up (values of 24 significant bits never reach one).
  `TryParse` is Lua 5.0's `luaO_str2d` over the MSVC `strtod`: decimal only, white space around, nothing else.
- `DynValue.ToString` (numbers, which `tostring` and `print` use) and `DynValue.CastToString` (every `..`, string
  arguments; upstream used the **current culture**, so a German Windows printed `20,4`) format with
  `LuaNumberFormat.Format`; booleans without `ToLower()`.
- `DynValue.CastToNumber` (arithmetic on strings) and `tonumber` parse with `LuaNumberFormat.TryParse` (upstream
  `NumberStyles.Any` took `"1,000"`, `"(5)"`, `"Infinity"`).
- String comparison (`<`, `<=` in the VM and in dynamic expressions, `table.sort`'s default) by ordinal, as C's
  `strcmp` / `strcoll` in the "C" locale; upstream's `string.CompareTo` used the culture's collation, which differs
  between cultures and between Windows (NLS) and Linux (ICU), so peers could sort differently.
- `string.lower` / `string.upper` change only A–Z (`Sadk/LuaCType.cs`), as C's `tolower` in the "C" locale; upstream's
  `ToLower()` / `ToUpper()` depended on the culture (Turkish `I`).
- The serializer and the JSON converter write numbers with the invariant culture.

### 4. `tostring` of tables and functions (lua.md §2.1)

`RefIdObject` keeps a number per object, assigned from its script's counter (`Script.NextObjectNumber`) the first time
the script turns it into a string, and kept for the object's life: `table: 00000001`, in the shape of MSVC's `%p` in
Lua 5.0. `DynValue.ToPrintString(Script)` uses it; `tostring` and `print` (`CallbackArguments.AsStringUsingMeta`)
pass their script, and an object owned by a script (table, closure, coroutine) uses its owner otherwise. Upstream
printed `ReferenceID`, a process-wide counter of every object ever created, so the text depended on everything else
the process had done.

### 5. Error locations (lua.md §2.7)

- A CLR function's `ScriptExecutionContext.CallingLocation` is the calling instruction's location. Upstream took the
  instruction after the call (the return address), so `print` and the bindings saw the next line or none. Errors were
  already decorated with the right line (`FillDebugData` steps back one instruction).
- The remake's states set `ScriptOptions.UseLuaErrorLocations`, so messages read `chunk:line: message`. The
  converter keeps every line on its line (lua.md §3.2), so these are the original's line numbers. Unknown string
  escapes are the converter's job; MoonSharp's lexer still rejects them, with the token's line.

### 6. Tables

- Table constructors compile their fields in source order, which is Lua's evaluation order and becomes the table's
  insertion order; upstream compiled all named fields first, then the positional ones. Only a call in the very last
  field expands to all its values (upstream: the last positional field, even with named fields after it, so
  `{f(), x = 1}` kept all of `f`'s results).
- `Table.CollectDeadKeys` takes the next node before removing a dead one. Upstream read `node.Next` after
  `LinkedList.Remove`, which clears it, so each collection removed only the first removed key; the others kept their
  slot (a key assigned again came back at its old position) and a table with many removals grew for ever.
- Iteration order, checked: one `LinkedList<TablePair>` holds every entry of every key type in insertion order;
  `pairs` / `next` walk it. Assigning to an existing key keeps its position; a key set to nil keeps its entry (so
  traversal while clearing works) until the next insertion of a new key collects the dead entries, after which the key
  is appended at the end if it comes back. The dictionaries behind the list only find nodes, so .NET's per-process
  string hashing never shows. (Lua 5.0's own order is its hash order, which no shipped script depends on, lua.md
  §8.4.)

### 7. `setfenv` support

`Closure.DetachUpvalue(idx, value)` gives one closure its own cell for an upvalue. The `original` profile's
`setfenv(f, t)` uses it on `_ENV`: in Lua 5.0 the environment belongs to the function, while MoonSharp's functions of
one chunk share one `_ENV` cell.
