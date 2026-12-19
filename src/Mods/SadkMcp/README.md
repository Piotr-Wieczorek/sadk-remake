# sadk-mcp — an MCP server for AI players

A client mod that runs an [MCP](https://modelcontextprotocol.io) server inside the game, so that an AI agent (Claude Code,
or any MCP client) plays a free game as the local player against the computer players.

**The rule: the agent sees what a human player sees and does what a human player can do, nothing more.**

- **Seeing** goes through the models the game screen draws from, never through the simulation's internals:
  | Tool | Source on the game screen |
  |---|---|
  | `view_map`, `get_overview`, `list_buildings` | the map, only the cells the local player has explored (`IMapView.IsExplored`); the build icons are the local player's (the info map's) |
  | `click_cell`, `get_selection` | the info box (`InfoBoxes.Read`: the content of the box part the screen shows, read without its view), the action panel (`MenuSelection` and `SelectionActions`: the shown actions by name, their availability and failure texts, the confirmation, the attack slider), the build menu (`BuildMenuModel`) |
  | `get_stock` | the goods bar and the statistics inventory list (`IPlayerStockView`: amount and pending trend) |
  | `get_statistics` | the statistics panel: the players it lists (`StatisticsRules.Shows`: active, listed, met), its building rows (`IPlayerBuildingsView`), its inventory curves (`IStatisticsView`) |
  | `get_messages` (and every `wait`) | the message list, with the player's filter |
  | `get_quests` | the quest log, opened as the quest button opens it |
  | `get_settings` | the in-game settings panel: military sliders, transport priorities, goods distribution (`IPlayerSettingsView`) |
  | `get_status` | the screen, the clock, the speed, the diplomacy rows (`DiplomacyRules`), the end-of-game dialog |
  | `get_building_types` | the build menu's buttons and their tooltips (costs, worker, products) |
- **Acting** goes through the game screen's controls, so the screen's own rules decide what is possible and every command
  is the one the screen sends: a world click (`BuildController.Click`), an action button (`MenuSelection.Press`, with its
  confirmation), the attack slider, the build menu's button (`core.game.build`, only for an enabled entry of the menu the
  cell opens), street placement click by click, the settings panel's confirm and sliders (`SettingsRules`), the speed
  button (`core.game.cyclespeed`), the free-game panel's controls (`core.game.freegame.*`).

The mod reaches the match through core.game's public node types in the scene tree (`SimDriver`, `BuildController`,
`HudFrame`, `GameEndDialog`, `FreeGamePanel`), the match's context (a match part, `MatchParts.Register`) and its public UI
models. A tool runs on the main thread (`SceneTree.ProcessFrame`), which reads no live world while a match runs
(docs/remake/sim-boundary.md §4.4): what a tool shows it takes from what the main thread already has (the match's roster
`MatchContext.Players`, the map's facts, the grid mirror for the explored cells and the build icons, the selection's shown
buttons) or asks of the thread that holds the world as one question (`MatchContext.Ask`, the tools' `Seen`), whose answer
is plain data and comes with a later frame. A click selects with the frame after it, as a player's does, and the tools wait
for the screen to settle before they report it. Info box kinds and actions are names (`core.game.production`,
`Action_Building_Destroy`); the tools answer without the `core.game.` and `Action_` prefixes. It needs no Harmony patch.

## Setup

1. Switch the mod on (Options → Mods; it is off by default because it opens a port), or for one run start the game with
   `--enable=sadk-mcp`.
2. The game prints `sadk-mcp: MCP server at http://127.0.0.1:47800/mcp`. The server listens on the loopback address only and
   refuses requests from other web origins.
3. Connect the agent, e.g. Claude Code:
   ```bash
   claude mcp add --transport http sadk http://127.0.0.1:47800/mcp
   ```
   then ask it to start a free game (`start_free_game`) and play.

Settings (Options → Mods, user settings):

| Setting | Default | |
|---|---|---|
| `sadk-mcp.port` | 47800 | the loopback port; read when the mods are loaded |
| `sadk-mcp.clock` | `agent` | `agent`: the match holds while the agent thinks and runs only during `wait`; `realtime`: it runs as for a human |
| `sadk-mcp.maxWait` | 120 | the longest one `wait` call takes, in real seconds |

## The clock

With the agent clock the match holds between the agent's calls: the mod sets the tick driver's `SimDriver.Hold`, so for
the session neither simulation nor real time passes (no tick becomes due, and it does not hang). The agent's commands
run between two ticks, as a player's clicks do offline, the questions the screen and the tools ask are answered, and what
a command changed (a new site, a finished street) is published and drawn while the match holds, so a click finds it
without a `wait`. `wait` lets the asked ticks run at the game speed (`set_speed` 1..3) and returns the messages that came
meanwhile; the simulation runs on its own thread until it has the hold again, so the tick that runs then may come on top
(the result names the tick reached). The computer players run inside the ticks,
so holding costs them nothing either.

With the simulation on its own thread (the default in a match) the driver hands the ticks of a frame over one frame later: the
frame whose time was taken before the hold may still run its ticks while that frame is drawn, so after a `wait` the world can
stand at most one frame's ticks (a tick at speed 1) ahead of the tick the tools report. Nothing runs after that until the next
`wait`; with the match setting `thread=false` the world and the reported tick agree.

## Not covered yet

- the sacrifice bar and the sacrifice target chooser; the store's collection flags (a click on a ware in the store box);
  the info box's tabs (the castle's soldier tab); the info-map overlay layers (productivity, military)
- ship routes and their buoys (the route's actions are in the action panel once a route is selected, but selecting one by a
  click on its buoy is not offered)
- the game-end dialog's buttons, saving and loading, the message list's delete and go-to, the statistics' tech tree
- the quest texts behind the quest log's titles, the map's briefing letters
- the chat (not built in the game yet) and network matches

## Code

| File | |
|---|---|
| `McpMod.cs` | entry point, settings, the main-thread dispatch on `SceneTree.ProcessFrame` |
| `McpServer.cs` | the protocol: JSON-RPC 2.0 over Streamable HTTP (revision 2025-06-18), plain JSON answers |
| `GameScreen.cs` | finds the match's parts in the scene tree |
| `AgentClock.cs` | holds and releases the tick driver (`SimDriver.Hold`) |
| `PlayerTools*.cs` | the tools, by panel |
| `Json.cs` | argument and schema helpers; the model records as JSON |

`tests/Sadk.Tests/Mods/SadkMcpServerTests.cs` covers the protocol layer.
