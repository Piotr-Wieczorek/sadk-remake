# UI coverage: the original's layouts in the remake

Which element of the original's UI layout files the remake builds, and how far. The original builds every screen, panel
and dialog from layout XML (sadk-resurrected `docs/sim/ingame-ui.md` §3.1); the remake reads the same files at runtime
(`Sadk.Presentation/Ui/UiElement.cs`, `Sadk.Presentation/Ui/UiWidgets.cs`, `Hud/HudFrame.cs`, `BuildMode/BuildMenuLayout.cs`, `Selection/SelectionLayout.cs`
and the panels). This inventory lists every element of every layout file the installation ships, down to the single
widgets, with what the remake does with it. `tests/Sadk.Tests/Renderer/UiCoverageTests.cs` keeps it true: it fails when a
layout element has no entry, when an entry names an element that no longer exists, and when this document and its machine
form `tests/Sadk.Tests/Data/ui-coverage.tsv` disagree.

State of master 5a349d3 (2026-10-16). Elements that agents were building at that time carry `(in progress: <agent>)`;
their status is still the one master had.

## How to read it

**Statuses.**

| Status | Meaning |
|---|---|
| built | the remake creates the widget from this element (through `UiBuilder` or by reading its attributes), and the original's code that creates, fills, updates and handles it is ported completely: every branch and effect (state, events, messages, sounds, animations, tooltips), checked against the decompile |
| partial | created, but a child, a branch or an effect is missing, or the code marks a part `[inferred]`; the notes name what, with addresses |
| missing | not created (a comment or a constant naming it is not creation) |
| dev-only | a developer element the original never shows players; the notes give the evidence |
| unused | the original never reads it: the image does not load the file, or no class reads the name, it has no `controltype` and no other element uses it as a template; the notes give the evidence |

**Which elements are listed.** An element path is the element names below the file's root joined by `/`; same-named
siblings are one path. Every element is listed except the properties every widget reads (`deployment`, `shape`, `tip`,
`focus`, `description`) and, below the root's children, the parts a toolkit widget loads by name (a widget's `text`, a
button's `background` and highlights, a combo box's or list box's `button`, `item`, `container`, `slider`, the sliders'
`throttle`, `leftUp`, `rightDown`, `Throttle`, `Increase`, `Decrease`, `VScroll`, a progress bar's `bar`, the chat's
`ChatOutput`, `ChatInput`, `ChatScrollbar`, `ChatMinimize`, `ChatMaximize`; ingame-ui.md §3.1.2, §3.1.9), unless such a
part carries `controltype` or `template`. A part belongs to its owner's entry. A path ending in `/*` covers the element and
everything below it: used for data tables (`actionfailurecodes`), for each template of `templates.xml`, for the UI data
files and for the lobby, which is listed at its top level only; `*` covers a whole file.

**Columns.** *Remake*: the files that build the element; a path without `src/` is under `src/Sadk.Client/`.
*Original*: the code that builds or fills it, as `S <address>` in `sadk_noav.exe` (from the remake's comments and the
sadk-resurrected docs `docs/sim/ingame-ui.md`, `hud-panels.md`, `ui-toolkit.md`, `frontend-screens.md`,
`camera-input-cutscenes.md`).

**Keeping it true.** When you build or change an element, change its status here and in `ui-coverage.tsv` in the same
commit. An element of the converted layouts without an entry (another installation, a changed element name) fails the
test with its path.

## Summary

| File | Built | Partial | Missing | Dev-only | Unused |
|---|---|---|---|---|---|
| `menuingame.xml` | 192 | 101 | 1 | 1 | 12 |
| `menuIngameSettings.xml` | 53 | 1 | 0 | 0 | 1 |
| `menuStatistics.xml` | 33 | 10 | 0 | 0 | 0 |
| `menugameend.xml` | 2 | 4 | 1 | 0 | 2 |
| `menuLoading.xml` | 9 | 2 | 0 | 0 | 0 |
| `menuLoadSave.xml` | 4 | 4 | 0 | 0 | 0 |
| `menurequester.xml` | 4 | 3 | 2 | 0 | 0 |
| `menucinematic.xml` | 12 | 0 | 0 | 0 | 0 |
| `menunetinfo.xml` | 45 | 0 | 2 | 0 | 1 |
| `menumain.xml` | 66 | 4 | 0 | 0 | 1 |
| `menufreegame.xml` | 42 | 16 | 0 | 0 | 0 |
| `menuselectmapdialog.xml` | 4 | 4 | 0 | 0 | 0 |
| `menuoptions.xml` | 43 | 3 | 42 | 0 | 0 |
| `menusplash_dev.xml` | 0 | 0 | 16 | 0 | 0 |
| `menusplash.xml` | 0 | 0 | 0 | 0 | 8 |
| `menucampaign.xml` | 0 | 0 | 0 | 0 | 1 |
| `templates.xml` | 100 | 8 | 65 | 0 | 115 |
| `iconconfig.xml` | 2 | 6 | 0 | 0 | 3 |
| `goodinfosets.xml` | 1 | 0 | 0 | 0 | 0 |
| `mapSymbols.xml` | 1 | 0 | 0 | 0 | 0 |
| `cursors.xml` | 4 | 0 | 0 | 0 | 0 |
| `campaigns.xml` | 1 | 0 | 0 | 0 | 0 |
| the 32 lobby files | 7 | 7 | 110 | 0 | 3 |
| **all** | **604** | **189** | **244** | **1** | **147** |

### Missing, in the order a player meets them

Most visible first: what every player sees in every session, then every match, then some matches, then special modes.
`(in progress: <agent>)` marks what an agent was building on 2026-10-16.

1. **The statistics curves' stencil**, which draws overlapping segments once (`Graph::Draw` S 004c7f90).
2. **The selection picture's back / forward cycling** (`btBack`, `btForward` drawn disabled; partial).
3. **Campaign screens**: the book's story / quest toggle (scope: campaign).
4. **The logo sequence** (`menusplash_dev.xml`, 16).
5. **Multiplayer**: a network human's own avatar in the player rows
    (`slot_<n>`, the lobby's `.avo` files, `InGameAvatar::LoadAvatar` S 0068bf30) (scope: multiplayer).
6. **Invisible in the original too**: `overlayPanel/alphaPlane` (no shape), the overlay members `exclamation0..2` (empty
    atlas cells), `templates.xml` `overlaySettler` (no settler overlay is ever made), `menugameend.xml` `close` (hidden by
    the layout).
7. **The lobby** (32 files, scope: lobby): the remake builds the login, the game list (the remakes' rooms only), the game
    password and the pre-game room with its map and password dialogs (`src/Sadk.Client/Lobby/`); the account and avatar
    screens, the 3D village, the mail, friends, shop, hall of fame and the mini games are missing.
8. **Not shown by decision** (the maintainer, 2026-10-19: the options show every setting once): `menuoptions.xml`'s
    graphics combo boxes whose values the remake's finer controls show (`cDisplayMode`, `cGroundDetail`, `cShadowQuality`,
    `cShadowDetail`, `cMirrorStrength`, `cMirrorQuality`, `cObjectDetails`), the options that do nothing yet (`cDetail`,
    `cTextureQuality`, `barNetwork`, `barVideoLobby`) and the four local combo templates only they use.

### Partial, by what is missing

`built` means the original's code that creates, fills, updates and handles the element was decompiled and compared
branch by branch with the remake (2026-10-16); anything left out makes it `partial`, with the missing branches and effects
and their addresses. Gaps that run through many elements:

- **Interface sounds** (since the audio foundation, `Sadk.Presentation/Audio/`): every layout button clicks `uiClick0`
  (`Button::OnClicked` S 004b12d0, `UiButton` and the hand-made buttons of the boxes and the build menu), the edit field
  on taking the focus (S 0049b7b0), the message rows `uiClick1` (`Icon::OnMouseButton0Up` S 004ce980), the message list
  `uiMessage0/1` and `uiRemove`, the selection and the priority slots `uiCancel`, the requester and the end dialogs
  `uiDialog0` (`Overlapped::OnShow` S 0062e750), and the pause stops the effects, emitters and voice. Not built: `uiKey0` of the
  `nUi::Edit` text input (S 004c07e0, S 004c0a40), which no built element uses.
- **Tab fades, few dialog fades**: the tab control's `fadetime` page fade (`ApplyTabState` S 004b9f60) is ported in `UiTabs`
  (not in the build menu's own tab control); the dialogs'
  0.2 s fades (show S 0060e350, close S 0060e390) are ported for the settings panel, the quest log, the load and save
  panels and the statistics panel (S 005eb780, S 006217f0).
- **Tooltips**: the tip host (`Sadk.Presentation/Ui/UiTip.cs`) shows every widget's tip as the original's popups (`tipDefault` and the rich
  `tipGood`, `tipBuilding`, `tipInfoboxBuilding`, `tipSoldier`, `tipSacrifice`); a text block in a rich tip is laid out by a
  Godot rich text [inferred].
- **Key hints in tips**: the original's tip texts end in the key of the element's hotkey (`Statistiken (S)`). The remake's keys are
  rebindable input actions, so an element of the layout with a `hotkey` attribute has that trailing parenthesis replaced when its
  tip opens (`UiBuilder.KeyHint`, `Sadk.Engine.Text.KeyHints`): by the keys bound to the action its widget names with
  `HudWidgetContext.KeyAction` (named as the Options' key page names them), and removed when the action has no key or the
  element has no action (`btBack`, `btForward`). It follows a rebinding without a restart. At the default keys:
  `btInfoMap1` (Space), `btInfoMap2` (E), `btInfoMap3` (M), `btSpeed` (V), `btSettings` (L), `btTutorial` (T); `btStatistics`
  and `btQuests` show no hint (their actions have no default key: S and Q are the camera's). In a match the free camera leaves
  the game screen's keys to it, so E there shows the productivity overlays and does not turn the view.
- **Text placement** (`Sadk.Presentation/Ui/TextPlacement.cs`, `UiBuilder.Anchor`): every layout text, button caption,
  list and drop-down row, combo box header, info box and build menu headline, build menu tab caption and the pause text
  stands where the original draws it in either interface font: the point in the original's arithmetic from the real
  screen size (`Text::Draw` S 004b43c0, `Button::LayoutCaption` S 004afa10 with its 0.001 and 0.002 of the screen height),
  the line centred vertically on it by the font's line box (`BuildGlyphQuads` S 004e2c60: top = point − lineHeight ÷ 2,
  truncated; baseline `base` below); the edit field's line and the rich text blocks (quest lines, tips) are top-aligned
  as `EditEx::DrawLine` S 0049a750 and `RichTextLayout::Render` S 004e3d20 draw them.
- **Inferred placement**: members the original creates through virtual `Create` calls take their parent from their
  deployment, and the good list's item grid is `[inferred]` (`GoodList::LayoutItems` S 00649370 not read).
- **Godot stand-ins**: the quest log's list, the map chooser's scroll bar, the combo boxes
  (`Sadk.Presentation/Ui/UiChoices.cs`) approximate the toolkit widgets.

**menuingame.xml**

- `chat`: nUi::ChatSystem made in code (Game +0xcc88) and configured by this node over LobbyChat (Hud/ChatPanel.cs, Hud/ChatLog.cs): frame, ChatOutput (small_no_alias_white, ChatLog::Draw S 004ac430, String_WordWrap S 004b69c0, 1024 lines), ChatInput (EditEx), ChatScrollbar (synced by Update S 004ae670), ChatMinimize/ChatMaximize, the channel tab Chat (AddChannel S 004ae450, UpdateLayout S 004acdd0); Enter opens it and sends (Shift: team) through the session's chat seam (Sadk.Session/ChatTransport.cs; offline the line comes back as name (!ALL): text, S 005ef320, S 005ef530); the 15 s fade (S 0049fe70); the start line !START; offline the typed cheats as the registry core.game.typedCommands (Hud/TypedCommands.cs, S 005ec340; a mod adds or replaces a line); missing: the tutorial gate of the opening (no tutorial panel), the line-click listeners (the lobby's), the profile name (S 0041f4e0: the literal default); in a network match the lines travel through the session (`Sadk.Session/Net/NetSession.Leave.cs` `NetChat`, S 00410410, S 00409f60)
- `t_sacrificebutton`: local template of the temple box sacrifice buttons (selection/infoboxSacrificeSelect/cont0..1/sacrifice_*_*, infoboxSacrificeRunning/sacrifice), applied by UiSacrificeButton there; not used by the sacrifice bar. SetSacrifice S 0062f4e0 with its tooltip kind 1 (SacrificeTip) built; the state frames (mapping_cursorover, mapping_cursoroverandpressed) drawn over the icon are [inferred]: how ApplyGoodIcon S 0060f3f0 and the button's state mappings combine was not read; the remake's own: a sacrifice a mod's layer refuses with a code of its own and its text (`ISacrificesView.RefusalText`) has that text in its tooltip, after the description, the costs, times and frame moved down by its lines (the plain popup: after the name)
- `t_sacrificebutton/alphafanResearch`: research fan with its timed texture at the button's questionmarkalpha, drawn with a white vertex colour (no disabled colour, BuildFanVertices S 004cd4a0); shown while the research of this sacrifice runs at this building (S 00561210 / S 0065fb80); the progress branch of SetSacrifice is register-garbled in the decompile and was not compared instruction by instruction
- `t_sacrificebutton/alphafan`: the constructor (S 0062f9c0: AlphaFanPicture::ctor S 004ce490) sets no texture, so the code default timedGoodButton (AlphaFanPicture::Create S 004cdc00) is drawn; the cool-down / running-sacrifice branches of SetSacrifice are register-garbled in the decompile and were not compared instruction by instruction
- `sacrificePanel/*`: the sacrifice bar top right (own and incoming sacrifices), the click selecting the site (OnItemClicked S 00624bd0); missing: the incoming row's TooltipSacrifice (kind 1, S 006269b0 / S 00647740: the definition's name stands in); [inferred]: a fresh button's bar and fans start hidden, and in placement modes 2/3 the click only resets the menu selection (the remake keeps no game selection apart from it); the remake's own: an ordered site whose start a mod's layer refuses with a code of its own and its text has that text as the tooltip
- `sacrificestartedeffect`: full-screen frame shown at alpha 1 and faded out linearly over 1.1 s when a sacrifice of or against the local player starts (Game::OnSacrificeStarted S 005eae20) or Lua menu.showSacrificeEffect (S 005d9550); [inferred]: it does not play for the sacrifices a load starts again
- `selectionPicture` (in progress: selection3): render of the selected building or flag, else noSelectionTexture; when the original redraws it is [inferred] (no writer of MenuSelection +0x2c / +0x49 found); SetupHud S 005ed700 sets its canReceiveFocus, so the picture takes the hover and clicks over it do not reach the world, while UiBuilder makes it mouse-transparent
- `btBack`: drawn disabled; cycling the selection to the previous / next object of the type and re-centring (enabled only while a building is selected) is missing
- `btForward`: drawn disabled; cycling the selection to the previous / next object of the type and re-centring (enabled only while a building is selected) is missing
- `btSettings`: read in Game::Update S 005efea0 (not while paused, only with the cursor shown); OpenIngameSettingsPanel S 005eaf00 closes an open panel through Dialog Close S 0060e390 (fade out 0.2 s; the remake hides it at once) and otherwise creates a new panel, which Game::Update deletes once hidden (so each opening starts fresh: default tab, no group chosen; the remake keeps one panel)
- `btStatistics`: ToggleStatisticPanel S 005eb780: fades out when visible and no fade runs, else fades in over 0.2 s (StatisticsPanel.Toggle); missing: the hotkey s is not bound in the remake (S moves the camera there)
- `miniMap`: the map picture is the scene rendered from above once, on the first update (RefreshMapTexture S 005f1070, Scene::RenderOverviewTexture S 00680d90: an orthographic camera over the corner cells' box, MapCamera::ctor S 0067f9a0; RenderWaterPass S 00688f70: the terrain, the map objects of priority 0 that are not transparent (MapObjLayer::RenderEntries S 0068d360 at detail 0), the water without mirror, every cell revealed, no fog: MinimapOverview, the render layer Overview), masked with the local player's exploration at every capture (CaptureMapTexture S 005f3dd0, MiniMap_ApplyExplorationMask S 005f16d0: unexplored opaque black); a capture follows any player's exploration step (S 005f11a0), a building coming or going and a sacrifice starting or ending (MarkDirty S 005f1190) and rebuilds both overlays (Render S 005f49e0); it sets the source rectangle back to the whole picture (Shape::BindTexture S 004a86d0), which nearly every frame of a running match undoes the player's zoom: the remake keeps the player's zoom and pan (a harmful UI bug, fixed outright); missing: the re-render after a device reset (OnDeviceReset S 005f1170; a Godot viewport keeps its texture), the device flag that lets every priority through ([TODO] S 0068d360), SetNearPlaneOffset and the pass's cull mode not compared ([TODO] S 00680d90), the water drawn by the remake's water layer (a quad per block) rather than AddWaterTileQuad per cell ([TODO] S 006a7de0), the developer CVars ui.MiniMapRender and ui.MiniMapRenderSymbols not read ([TODO] S 005f49e0, S 005f5bb0). Built: the pictures at 512 x 512 (map) and 256 x 256 (overlays) sampled linearly, the 2 x 2 building dots (S 005f4390), the wheel zoom about the cursor (S 005f2390, S 005f1af0: (15 - notches) / 15, not closer than a tenth), the middle-button pan (S 005f1890, S 005f2130), the click and drag mapping through the source rectangle (S 005f1520), the ship and fight symbols (S 005f5bb0 items 1-3) and the list symbols' fade, all through the round mask (S 005f55a0)
- `miniMapBorder/btQuests`: shows or hides the quest log; the hotkey q is the action core.game.quests without a default key (Q turns the engine's camera)
- `btOptions`: Game::Update reads its click (not while paused) and shows the options panel (SetOptionsPanelVisible S 005eac90: engine.options, routed to the ported OptionsPanel); key O; drawn under btQuests at the same place
- `questInfo/*`: the seven lines bound in start order (quests filled more than 10 ticks ago), right-aligned Body_Arial, the progress coloured around its slash, the fade-in on binding and the fade to inactiveOpacity after inactiveDelay s, all while not paused; [inferred] the fades linear, the XML numbers read by their numeric prefix ("0.4f"); an eighth quest is left out (the original's checked line index ends the program); each line's text top-aligned in its 380 × 16 block (RichTextLayout::Render S 004e3d20)
- `cbMessages`: nUi::DropDownMenu: the seven filters (user data 1..7, all marked), rows at the box's x 0, a row click notifies and closes, a key-down closes, a click beside closes; missing: the "opened" observers (S 004b38b0); [inferred] the click beside the list is taken
- `cbMenu`: OnMenuComboSelected S 005eb310: Save and Load toggle the save and the load panel (each made at its first opening, the other one hidden at once), Options hides both panels and toggles the options panel (core.game.options.toggle), Save, Load, Main Menu and Quit fade a shown options panel out, Main Menu and Quit hide both panels and open the requester (types 2 / 1); a DropDownMenu as cbMessages; in a network match Save stays (each game writes its own copy) and Load only on the host, which loads the save into the running match (core.game.net.load, docs/remake/multiplayer.md §9); the entries are the registry core.game.gameMenu (Hud/GameMenu.cs: the layout's string0..4 as the five base entries, each emitting its intent core.game.gamemenu.save .. .quit, handled in Hud/HudHandlers.cs; a mod adds, replaces or leaves out an entry)
- `selection`: noSelectionTexture/Mapping and the box elements read; the boxes' ResetAndRefresh S 00617db0 (construction finished, territory upgrade begun, catapult and production type checks) ported in MenuSelection; missing: S 006164f0 renderMarker not read (ring always drawn); S 00616f40 the menu.allowActions override (HasActionOverride / GetActionOverride) not built, kind 0xe action 27 when the catapult target is outside the map not built (always 26); kind 6 binds the attack slider (Selection/AttackSlider.cs); a remake addition for mods: an own building whose type has an upgrade gets action 5 on the first free button of its menu when the original's menu has none (SelectionRules.OffersUpgrade; the archery mod's watchtower)
- `selection/actionbuttonpanel`: PositionAtCursor S 005f0880, LayoutVisibleButtons S 005f0df0, Open S 005f04e0 (0.2 s linear fade-in), CloseUnlessConfirming S 005f0510 (0.2 s linear fade-out), OnKeyDown S 005f0770 (every key), OnMouseButton2Down S 005f0720 (a middle click on it), OnMouseButton1Down S 005f06f0 (a right click on it: the confirmation's fade-out and ResetSelection S 00615d10) ported; missing: OnChildClicked S 005f0550 (a click on a button fades the panel before the button acts) not compared with the remake's order; [inferred] the right click does not reach the world behind the panel (the original returns 0); the remake's own past btAction4 (a mod's actions, SelectionActions.Add): the half circle grows by the arc rule of ActionPanelRules.Geometry (the layout's arc reproduced for four), drawn by ActionPanelArcBackground [inferred] look, hotkeys 5..0 (core.game.action5..10)
- `selection/actionbuttonpanel/messagebox`: the confirmation built from the element and its template messagebox (UiMessageBox: title, text, Yes / No by mode 1, centred under the HUD root, ShowExecuteConfirmation S 005f0c80); [inferred] the frame's border 128 on a 200 px high box
- `selection/actionbuttonpanel/btAction1`: SetAction S 00623600, SetAvailability S 00623470 (an unavailable button is disabled; the remake greys and darkens its icon with the base game's shaders/ui/unavailable.gdshader instead of the original's mapping_marked picture of roundingamebutton over it, the maintainer's decision 2026-10-28), OnClick S 006243c0 (confirmation set S 005f05c0), Update S 00624430 ported; the tip is the original's default popup; the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `selection/actionbuttonpanel/btAction2`: SetAction S 00623600, SetAvailability S 00623470 (an unavailable button is disabled; the remake greys and darkens its icon with the base game's shaders/ui/unavailable.gdshader instead of the original's mapping_marked picture of roundingamebutton over it, the maintainer's decision 2026-10-28), OnClick S 006243c0 (confirmation set S 005f05c0), Update S 00624430 ported; the tip is the original's default popup; the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `selection/actionbuttonpanel/btAction3`: SetAction S 00623600, SetAvailability S 00623470 (an unavailable button is disabled; the remake greys and darkens its icon with the base game's shaders/ui/unavailable.gdshader instead of the original's mapping_marked picture of roundingamebutton over it, the maintainer's decision 2026-10-28), OnClick S 006243c0 (confirmation set S 005f05c0), Update S 00624430 ported; the tip is the original's default popup; the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `selection/actionbuttonpanel/btAction4`: SetAction S 00623600, SetAvailability S 00623470 (an unavailable button is disabled; the remake greys and darkens its icon with the base game's shaders/ui/unavailable.gdshader instead of the original's mapping_marked picture of roundingamebutton over it, the maintainer's decision 2026-10-28), OnClick S 006243c0 (confirmation set S 005f05c0), Update S 00624430 ported; the tip is the original's default popup; the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `selection/actionbuttonpanel/attackslider`: built from the element with its subtree (UiBuilder), hidden by every SetSelectionKind and bound, labelled and shown for kind 6; LoadFromXml S 00624ac0 binds slider and updates the labels, OnSliderChanged S 00624ab0 on every change; ExecuteAttack S 00624700 sends 0x2000D with max(GetMinAttackerFraction S 00575f00, value) and ResetAndRefresh(0); [inferred]: its place before the buttons in the drawing order (the panel's creation order not read) and the count formula of Military_CountAttackersByKind S 00575fd0 (the decompile hides the expression handed to __ftol2; taken as DispatchAttackers' (int)(n × f + 0.5))
- `selection/infoboxFight`: kind 7 (enemy territory building whose active fight the local player leads, S 006156a0); ctor, binding, Show, Update and PulseSoldierCount ported; closes with ResetAndRefresh(0) once the fight is gone or inactive; missing: the frame's move-in/out and zoom (see infoboxes)
- `selection/infoboxFight/tactic`: two btTactic picture buttons, hidden by every Update S 006382e0; their parent is [inferred] (a virtual create in S 00637d60): the side's picture
- `selection/infoboxFight/soldier0`: swordsmen of each side (FightSoldierList+0x1c), the defenders "?" while the start countdown runs (S 00570700); a changed count pulses (scaler 1.4 to 1.0, 0.5 s, easing 1, S 00638180, S 004d24d0); [inferred]: the caption stays in place while the button scales
- `selection/infoboxFight/soldier1`: bowmen of each side (FightSoldierList+0x20), as soldier0
- `selection/infoboxFight/flash0`: goodFlashIcon started by PulseSoldierCount S 00638180; parent [inferred] (a virtual create in S 00637d60): its soldier button, centred on it
- `selection/infoboxFight/flash1`: as flash0
- `selection/infoboxes`: shared frame: size, offset, nine-patch, fadeInTime, focusedActionButton read; a hidden box (InfoBox::Hide S 00631bc0) fades out over fadeOutTime and ends after moveOutTime behind the next box; missing: the move-in/out mover and the zoom (zoomTime, zoomInAngle, zoomOutAngle)
- `selection/infoboxes/closeButton`: resets the selection, hotkey 27 as ui_cancel; the click sound uiClick0 (Button::OnClicked S 004b12d0); the box right click reset is [inferred] in the code
- `selection/infoboxes/helpButton`: the building boxes: the info-box building tip (kind 4, tipInfoboxBuilding) of the selected type (InfoBox::UpdateHelpText S 006316e0); the flag box and the build menu show their help texts; missing: InfoBoxCreateBuilding::UpdateHelpText S 00634a90 and InfoBoxFlag::UpdateHelpText S 00638a20 not compared with the remake's texts
- `selection/infoboxCasern`: BindChildControls S 0063a8c0 complete; Update S 0063b590 complete except SetHeadlineFromBuilding (see headline); the 4th-level overflow write of the original is guarded
- `selection/infoboxCasern/compStd0`: filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxCasern/compStd1`: filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxCasern/compStd2`: filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxCasern/compBow0`: filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxCasern/compBow1`: filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxCasern/compBow2`: filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxCasern/costStd`: icon, have/need text, tooltip filled; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxCasern/costBow`: icon, have/need text, tooltip filled; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxCasern/costBoth0`: icon, have/need text, tooltip filled; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxCasern/costBoth1`: icon, have/need text, tooltip filled; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxCasern/upgrade`: icon, have/need text, tooltip filled; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxTerritoryBuilding/headline`: text = building type name as S 0063a4b0 sets it; missing: the box own headline text attributes (pos 35 19, align) loaded over the frame by InfoBox::LoadFromXml S 00631310 are ignored: SelectionLayout takes place and font from the frame only
- `selection/infoboxTerritoryBuilding/settlerList`: 12 buttons, garrison and open orders, capacity; a mod's extension (`InfoBoxes.Extend`) replaces the content (`MilitaryBoxPart.Content`) and takes the click; item grid [inferred]: GoodList::LayoutItems S 00649370 not read
- `selection/infoboxConstruction`: kind 4 icon, tooltip, bar, text, materials (12 slots), builder ported; the progress of a ship-building site from its ship; ResetAndRefresh S 00617db0 when the effective construction has no work left and no upgrade runs; missing: the selection-kind-5 branch of S 006397e0 (a selected ship under construction; no click reaches it: a ship on its slipway selects its site, S 00615a10); the original also reads textInProgress and verticalBar, which the layout lacks
- `selection/infoboxConstruction/textProgress`: %.0f%% of the progress; the rounding of %.0f is [inferred] (half away from zero) in InfoBoxContent.Percent
- `selection/infoboxFlag/listGoods`: 12 buttons, one per package lying on the flag, no counts; the order within a stack and which stack a package in hand belongs to are [inferred] (FlagGoods)
- `selection/infoboxSacrificeSelect/cont0/sacrifice_0_0` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont0/sacrifice_0_1` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont0/sacrifice_0_2` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont0/sacrifice_0_3` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont0/sacrifice_0_4` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont0/sacrifice_0_5` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont0/sacrifice_0_6` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont0/sacrifice_0_7` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont1/sacrifice_1_0` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont1/sacrifice_1_1` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont1/sacrifice_1_2` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont1/sacrifice_1_3` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont1/sacrifice_1_4` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont1/sacrifice_1_5` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont1/sacrifice_1_6` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeSelect/cont1/sacrifice_1_7` (in progress: selection3): icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built
- `selection/infoboxSacrificeRunning/sacrifice` (in progress: selection3): button filled; parent [inferred] from its deployment: the creating call is virtual and not read; UiSacrificeButton [inferred] parts as in the select box
- `selection/infoboxSacrificeRunning/goods`: 3 buttons (InitWithItemCount(3, contGoods), S 006369e0), all shown; cost goods have/need, counts blanked while running; parent [inferred] from its deployment: the creating call is virtual and not read
- `selection/infoboxProduction`: kinds 0xa/0xb; S 00635c50 headline (every frame), percent, bar, no-entry layout switch, input slots (either-group expansion, LacksGood filter, sort), worker, product fans (Worker::GetWorkProgress S 0065ce80 while the first worker is in its cycle, else 1) and product1 (the product again for an output above 1, else the second product) ported; ResetAndRefresh S 00617db0 without product and planted deposit; missing: the products' rich tooltips (TooltipCache kind 2)
- `selection/infoboxProduction/entryGoods`: 12 buttons (S 00635710), the first stockLimit × inputs shown, refitted and centred; sorted by CompareEntries S 00648d10; entries that compare equal keep their order [inferred]: the original's qsort is not stable
- `selection/infoboxProduction/product0`: AlphaFanPicture (timedGoodButton.png, fan inverted by the constructor) with the product's icon and name or the planted deposit's good with the ForesterTree icon (fan full); progress per S 00635c50; a lone product centred; the good tip (kind 2, tipGood) through the tip host
- `selection/infoboxProduction/product1`: the product again when slot 0 makes more than one unit, else the second product, else hidden; fan progress as product0; the good tip (kind 2, tipGood) through the tip host
- `selection/infoboxCreateBuilding`: RebuildBuildingButtons S 00634db0 (enable by filter and lock, empty tabs hidden, tab by the filter highest bit, EnsureEnabledTabSelected), LayoutBuildingButtons S 006343f0 (single wrap), UpdateHelpText S 00634a90 (HelpKey matches it exactly; its [inferred] tag can go) ported; missing: the tab page fade (template tabControl fadetime 0.3, S 004bad00) and the frame move-in/zoom (see infoboxes)
- `selection/infoboxCreateBuilding/tabControl`: captions, pictures, defaultTab, packing S 004ba3f0 ported; missing: the page fade over fadetime 0.3 (template tabControl) read by TabControl::LoadFromXml S 004bad00
- `selection/infoboxDepot`: goods tab and castle soldier tab (shown for a type that is a store, a barracks and a territory building, S 00633b60) built; a click on any good button sends 0x2001E (S 00632e40), after the mods' extensions (`InfoBoxes.Extend`, `DepotBoxPart.ClickGood`); missing: goods ([inferred] +N)
- `selection/infoboxDepot/goods`: 22 buttons (InitWithItemCount(0x16), S 00633460), cleared and written from the first free one (append), the empty ones drawn empty; tribe wares with stock, +N, accept-flag arrow, the second carrier's good with the store's carriers; click sends 0x2001E; the +N (NeedGoods::CountRequestedByAssignment) is [inferred]: not read
- `selection/infoboxShipRoute`: kind 0 (a sea route whose harbour A or B is the local player's, S 006156a0; a buoy hit by the ray, S 00787b00, or a ship on the route, S 00615a10); ctor S 0063d280 (parents from its disassembly), BindChildControls S 0063c8a0 (the three widths), Update S 0063cb70 (the local player's first ship on the route: its name, state, picture and the transport, sea attack or expedition part with the box's width; !NO SHIP without one) and the help text S 0063d1f0 ported; missing: the frame's move-in/out and zoom (see infoboxes), the tab page fade (see tabControl)
- `selection/infoboxShipRoute/expGoods`: 3 buttons under expCont, no counts: the packages aboard, then the expedition's requests (served with the arrow, open "not available"; SetFromGoodRefsAndPendingGoods S 00649900); a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit)
- `selection/infoboxShipRoute/expSettler`: under expCont: the first open order's settler type "not available", else the first unit (moving while not aboard), else cleared; a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit)
- `selection/infoboxShipRoute/itemContainer`: 14 buttons on page 0, counting: the goods aboard per good (SetFromGoodObjects S 0064ab50, SetFromGoodCountMap S 00649e80); a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit)
- `selection/infoboxShipRoute/settlerContainer`: 14 buttons on page 1, counting: the cargo's settlers aboard per type (SetFromSettlers S 0064ae80 with onlyAboard); a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit)
- `selection/infoboxShipRoute/militarySoldiers`: 6 buttons under militaryCont, counting: the mission's soldiers aboard per type; a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit)
- `selection/infoboxShip`: kind 1 (the local player's ship hit by the ray, S 00787a30, S 006156a0, without a route or slipway, S 00615a10; no actions); ctor S 0063c360, BindChildControls S 0063c090, Update S 0063c100 (name, the cargo's goods and settlers, the tab control shown) and the help text S 0063c4e0 ported; missing: the frame's move-in/out and zoom (see infoboxes), the tab page fade
- `selection/infoboxShip/itemContainer`: 20 buttons on page 0, counting: the goods aboard per good; a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit)
- `selection/infoboxShip/settlerContainer`: 20 buttons on page 1, counting: the cargo's settlers aboard per type; a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit)
- `selection/infoboxCatapult`: ctor S 00632500 (parents from its disassembly), LoadFromXml S 00632060 and Update S 006329f0 ported: headline, health bar and percent, stones, worker, target picture, ResetAndRefresh S 00617db0 when the type is no catapult; missing: see target ([inferred] drawing of the bound picture) and the frame's move-in/out and zoom (see infoboxes)
- `selection/infoboxCatapult/target`: the building on the target cell (Catapult+0x08, FindBuildingAtOrNearest S 00558890) drawn once into a 128 × 128 SubViewport (RenderObjectPreview S 0068cae0, the selection picture's camera rule) when it changes; out of the map the layout's picture again; how Shape::BindTexture S 004a86d0 draws the bound picture inside the border=16 nine-slice is [inferred]
- `selection/infoboxMine`: kind 0xf (mines whose owner needs food); S 00635c50 as the production box (headline every frame, percent, bar, no-entry switch, either-group inputs, sort, worker, product fans and product1); missing: the products' rich tooltips (TooltipCache kind 2)
- `selection/infoboxMine/entryGoods`: 12 buttons (S 00635710), the first stockLimit × inputs shown (Bavarian gold: 2 entries), refitted and centred; sorted by CompareEntries S 00648d10; entries that compare equal keep their order [inferred]: the original's qsort is not stable
- `selection/infoboxMine/product0`: AlphaFanPicture (timedGoodButton.png, fan inverted) with the product's icon and name; progress per S 00635c50; a lone product centred; missing: the rich tooltip (TooltipCache kind 2)
- `selection/infoboxMine/product1`: the product again when slot 0 makes more than one unit, else the second product, else hidden; missing: the rich tooltip (TooltipCache kind 2)
- `selection/infoboxBuildingDefault/worker`: worker filled; parent [inferred] from its deployment: the creating call is virtual and not read
- `overlayPanel`: building, soldier and fight overlays, layers and fades built; [inferred] the panel's place under every HUD widget and the overlays' draw order (creation order)
- `messages`: rows made in code as in the original, filters, scroll index, alpha, clicks, expiry, pulse, the list saved with the game and restored on load (`Messages::Store` S 005c1900, `Load` S 005c2520); the sounds uiMessage1 (type 1) / uiMessage0 of a new message (PollNewMessages S 005f73e0), uiRemove of a right click, uiClick1 of a row icon's left click (Icon::OnMouseButton0Up S 004ce980); missing: the hovered flag (+0x42e9, set over a slot or a scroll button by Messages::Update S 005f86a0) that keeps the world hover tooltip off (Game::Update S 005efea0)
- `messages/last`: jumps to the newest and sticks; hidden in the shipped layout; its code tooltip !Jump to last one. (InitAndAttachToParent S 005f8fa0) is missing
- `messages/up`: one step per click: the original repeats every 0.05 s while the button is held (Messages::Update S 005f86a0); the code tooltips !Scroll up. / !Scroll down. (S 005f8fa0) are missing; whether the layout place or the code place (10, 35) / (10, 60) holds is [TODO] (ingame-ui.md §3.8.5)
- `messages/down`: one step per click: the original repeats every 0.05 s while the button is held (Messages::Update S 005f86a0); the code tooltips !Scroll up. / !Scroll down. (S 005f8fa0) are missing; whether the layout place or the code place (10, 35) / (10, 60) holds is [TODO] (ingame-ui.md §3.8.5)
- `questlog`: shown and hidden by btQuests, Esc closes; Difficulty<N> of Player +0xec; missing: the reader of questsXOffset (+0x2ec0) was not found
- `questlog/descslider`: a SliderEx (Sadk.Presentation/Ui/UiSliderEx.cs: SnapCount 1 from ChatScrollbar, disabled by the layout); its <throttle visible="false"> does not name the member Throttle (FindChild S 006e7980 is case-sensitive), so the throttle shows at the top; missing: the description's scrolling (S 005ea3b0); [inferred] whether a press on the throttle picture reaches the slider
- `questlog/questlist/slider`: a SliderEx (Sadk.Presentation/Ui/UiSliderEx.cs: SetValue S 004b92f0, SetCount S 004b9350, StepValue S 004b9270, the arrows S 004b9640, the wheel S 004b93a0, the held press S 004b9400 / S 004b9890, the throttle S 004b9a40 / S 004b9bb0) stepping the list by rows, enabled by RebuildList; [inferred] whether a press on the throttle picture reaches the slider

**menuIngameSettings.xml**

- `contGoodSpreading/container/building0/*`: the six pairs nested building0..5, filled on a group click (HandleWaregroupClick S 00641570, ShowGoodDistribution S 006413c0): the building's icon of the local tribe with its name as the tip, the slider set to the entry's weight without notifying and given the entry's index, the pairs after the last shown hidden; slider0..5 send 0x2001F at once (OnSliderValueChanged S 006412f0); static labels buildingname0 (empty: no class fills it, no string in the image), tl, tm, tr; a new panel chooses the first group at once (GoodArrangementPanel::LoadFromXml S 006415f0 → HandleWaregroupClick(waregroupButton0)); the byte +0x100 S 006413c0 sets on each shown building picture is not identified

**menuStatistics.xml**

- `contGraphPlayers/filter`: the layout's ComboBoxNew (template comboboxSettings) as `UiCombo` (`UiBuilder.Build<UiCombo>`), its header and rows click uiClick0 (the header on the release, only while enabled); the remake's own: after the layout's eight entries a match's mod series in the order of their ids, titled `!<name>` (`StatisticsPanel.Series.cs`, `StatisticsSeriesFilter`); missing: the list's keyboard handling (as every `UiCombo`)
- `graphPlayers/graph0`: the curve of player 0 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil)
- `graphPlayers/graph1`: the curve of player 1 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil)
- `graphPlayers/graph2`: the curve of player 2 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil)
- `graphPlayers/graph3`: the curve of player 3 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil)
- `graphPlayers/graph4`: the curve of player 4 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil)
- `graphPlayers/graph5`: the curve of player 5 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil)
- `graphPlayers/graph6`: the curve of player 6 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil); its switch is row 6's or 7's, which core.game's patch adds (`contPlayerInfo/*`)
- `graphPlayers/graph7`: the curve of player 7 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil); its switch is row 6's or 7's, which core.game's patch adds (`contPlayerInfo/*`)
- `graphInventory/*`: StatsGraphInventory: the layout's graph child is never read (LoadFromXml S 00642100); a curve per switched-on good from templates.xml graph (CreateGraph S 00642970: the good's colour, alpha 0.9; DestroyGraph S 00642bb0), the viewing player's cumulative histories, one maximum from index 1 (RefreshGraphs S 00642590); refreshed when a shown history changes (the original on the statistics listener, S 00642930); missing: the stencil of Graph::Draw S 004c7f90 (see graphPlayers/graph0)

**menugameend.xml**

- `t_button`: local template of btContinue and btEnd; both partial (see their rows)
- `dialog`: Victory and Defeat built (Report, a free-game win, shares Victory texts S 00600c50); opening does not hide btQuests nor close an open statistics panel (GameEnded::LoadFromXml S 006200f0); a click on any other button of the dialog fades it out (S 0061ff50); opening sounds uiDialog0 (GameEnded::OnShow S 0061ff20 → Overlapped::OnShow S 0062e750)
- `dialog/text`: wonDesc or defeatDesc; the MP key variant of a network role (S 006201f0) is not ported (no network sessions yet)
- `dialog/btContinue`: toggles the statistics and fades out; Defeat disables it (S 005fe6c0) with a 0.5 modulate, not the shape disabledColor 0.4667; the click sound uiClick0 (Button::OnClicked S 004b12d0)

**menuLoading.xml**

- `redBar`: width = full width x fraction as Update S 0062aa00, no smoothing; the fraction is the original's accumulated weight / 600 (`LoadStages`, EmitTick S 00683b50), reported by `MatchView.Load` before the work of each stage; a frame is drawn whenever the status text changes, so reports of the same text move the bar without a frame of their own (the original draws one per report); the remake's stages stand at the counterparts of the original's ([inferred]); [TODO] S 00694c00, S 006821b0: one report per child element, S 006bec70: one per 16 vertex rows (the remake reports per layer)
- `glow`: Update S 0062aa00 sets x = (laid-out glow x - redBar x) + bar width; the remake adds the bar x and subtracts half the glow width (3 px to the right); the pulse is a linear 0.8..1.0 triangle, AlphaPulse S 00763510 is 0.8 + 0.2 (0.5 + 0.5 sin(2 pi t)) at 1 Hz

**menuLoadSave.xml**

- `btLoad`: caption textLoad or textSave; Confirm S 0060d000, Enter: the load mode loads the marked save (the match mode with load=), the save mode saves under the edit line's name (GameFile_Save S 005aa260, the name made safe) or, when a listed save has that name in any case, asks !Overwrite file? under !Save; missing from GameFile_Save: the busy cursor and UserProfile::SetLastSaveName; the click sound uiClick0
- `btDelete`: the message box (action 1) !Remove this file? / !Delete file; Yes deletes the marked save and reads the list again (S 0060d5b0, Update S 0060dd7d); the click sound uiClick0 (Button::OnClicked S 004b12d0); missing: the hotkey d (D moves the engine's camera)
- `listbox`: the *.aav saves without the extension, read at every opening and after a delete (a deviation: the original reads them only when the panel is made and after a delete, Update S 0060dd7d); a row click writes its name into the edit line (OnButtonClick S 0060d4a0); the FindFirstFileA order (S 006e4310, no sort) taken as NTFS's case-insensitive name order; missing: the hotkeys 0..9 of the first ten rows
- `listbox/slider`: a SliderEx of template sliderV (Sadk.Presentation/Ui/UiSliderEx.cs) stepping the list by rows (ListBox2 S 004b8880 / S 004b8590); [inferred] whether a press on the throttle picture reaches the slider

**menurequester.xml**

- `yes`: !Yes, Enter: the buttons disabled, !Finalizing..., type 1 quits, type 2 returns to the main screen; missing: the network branches (EventUserLeave, the referee's GiveUpGame, the logouts), which do not apply offline
- `no`: !No, Esc: closes; missing: the cursor warp to the camera's cell on closing in the game screen
- `autosave`: the in-match !Autosave... box is loaded from the layout only while shown, and the layout hides it, so it never shows; not created

**menufreegame.xml**

- `MatchmakingCombobox`: local template of the combo boxes; the combos are partial (see their rows)
- `PlayerSetupTemplate`: local template of PlayerOne..PlayerSix and the remake's PlayerSeven, PlayerEight; members partial (see their rows); the remake's difficulty list `PlayerDifficulty` under the tribe, where the avatar stands (core.game's `patches/ai-difficulty.xml`, `AiDifficulties`: a computer's levels, then every offered AI profile that is no level; hidden in a human's or a closed row, its place kept); the remake's slot column below it, a `SlotSettings` container of the set's listed slot settings (a mod's) put into the row template when the set declares one (core.game's `patches/slot-settings.xml`: the templates `SlotSettingsTemplate` with two places, `SlotSettingCombo`, `SlotSettingEdit` in the room's text field look, `SlotSettingMore` and `SlotSettingsPanel`)
- `PlayerSetupTemplate/avatar`: created as an empty control: the portrait branch of PlayerRow_Refresh (hidden when the tribe is -1 or the row is out of range, else shown for kind != 0, Avatar::SetNameFromTribe with level + 1 for a computer, 2 otherwise) is not ported
- `PlayerSetupTemplate/PlayerType`: row 0 shows !Player first: the profile name (UserProfile +0x5c, S 005e8820) is not read; the remake's own: the combo says who sits there, !Player or !core.game.ai ("AI") in row 0 (a computer there makes the match watched), !Closed or !core.game.ai in the others, and a computer's level is chosen in `PlayerDifficulty` (core.game's !core.game.ai.easy .. .hard; the original lists !CPU Easy .. !CPU Hard here, S 005e8820); changes are dropped while the map chooser is open; the original drops only clicks (S 005e8050 tests the chooser, S 005e8200 does not); UiCombo approximates ComboBoxNew (S 004cc180, S 004cb9e0, S 004cb2b0): the chosen text is a label 6 px in instead of the header button caption at its text offset, fitted by the ... rule S 004b4e60; the header is not marked while open; the rows are not shifted up at the screen bottom; disabled look is a 0.5 modulate of the whole combo, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `PlayerSetupTemplate/PlayerTribe`: changes are dropped while the map chooser is open; the original drops only clicks (S 005e8050 tests the chooser, S 005e8200 does not); UiCombo approximates ComboBoxNew (S 004cc180, S 004cb9e0, S 004cb2b0): the chosen text is a label 6 px in instead of the header button caption at its text offset, fitted by the ... rule S 004b4e60; the header is not marked while open; the rows are not shifted up at the screen bottom; disabled look is a 0.5 modulate of the whole combo, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `PlayerSetupTemplate/PlayerTeam`: team cycle complete, a team per row that plays (the original's wraps at six, S 005e8050; the remake's, as the room's); a team without an emblem shows its number in the button's text (core.game's `patches/team-numbers.xml`, the room's look; `TeamEmblems`); the OverlayButton member highlight (S 004b2280, template freegamebutton) is not built; the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `PlayerSetupTemplate/PlayerColor`: colour cycle complete, through the players' palette (the original's `mod 8` S 005e8050, the remake's twelve: `PlayerPalette`); the OverlayButton member highlight (S 004b2280, template freegamebutton) is not built; the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `PlayerSetupTemplate/PlayerHQ`: start cycle and caption (start + 1 or ?, in the slot colour) complete; the OverlayButton member highlight (S 004b2280, template freegamebutton) is not built; the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `Dialog`: no 0.2 s fade-in on opening (BindWidgets S 005e8820) and no fade-out on Leave or Start (S 005e8050); SetWorldActive (S 005e8820) has no counterpart without the 3D main menu
- `Dialog/closeButton`: leaves like LeaveButton; no 0.2 s fade-out, and the start does not wait for it (S 005e8050, Main::Update S 005e3810); the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `Dialog/GameSettingsPanel/MapPreviewFrame/MapPreview`: fill as UpdateMapPreviewImage (the package picture in place of the .bmp search, frontend-screens.md §3.4); the layout clipping="true" is not honoured (UiBuilder ignores clipping)
- `Dialog/GameSettingsPanel/StartResources`: the remake's fourth entry !LOBBY_MATCHMAKING_STARTRESOURCES_HARDCORE (3, hardcore, the campaign's diamond) through core.game's patches/free-game.xml (the original's three: HIGH, MEDIUM, LOW); changes are dropped while the map chooser is open; the original drops only clicks (S 005e8050 tests the chooser, S 005e8200 does not); UiCombo approximates ComboBoxNew (S 004cc180, S 004cb9e0, S 004cb2b0): the chosen text is a label 6 px in instead of the header button caption at its text offset, fitted by the ... rule S 004b4e60; the header is not marked while open; the rows are not shifted up at the screen bottom; disabled look is a 0.5 modulate of the whole combo, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `Dialog/GameSettingsPanel/WinCondition`: changes are dropped while the map chooser is open; the original drops only clicks (S 005e8050 tests the chooser, S 005e8200 does not); UiCombo approximates ComboBoxNew (S 004cc180, S 004cb9e0, S 004cb2b0): the chosen text is a label 6 px in instead of the header button caption at its text offset, fitted by the ... rule S 004b4e60; the header is not marked while open; the rows are not shifted up at the screen bottom; disabled look is a 0.5 modulate of the whole combo, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `Dialog/GameSettingsPanel/FogOfWar`: the remake's own: disabled and shown off while row 0 is a computer's (a watched match reveals the map); changes are dropped while the map chooser is open; the original drops only clicks (S 005e8050 tests the chooser, S 005e8200 does not); UiCombo approximates ComboBoxNew (S 004cc180, S 004cb9e0, S 004cb2b0): the chosen text is a label 6 px in instead of the header button caption at its text offset, fitted by the ... rule S 004b4e60; the header is not marked while open; the rows are not shifted up at the screen bottom; disabled look is a 0.5 modulate of the whole combo, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `Dialog/LeaveButton`: hotkey Esc; no 0.2 s fade-out, and the start does not wait for it (S 005e8050, Main::Update S 005e3810); the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `Dialog/ReadyButton`: start rule complete (S 005e77c0); no 0.2 s fade-out, and the start does not wait for it (S 005e8050, Main::Update S 005e3810); disabled look is a 0.5 modulate, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0)

**menuselectmapdialog.xml**

- `Dialog/MapList`: rows, colours, selection and double click built; user maps (type 3, own colour, listed after the install maps, S 00615370) are not listed apart; a ListBox2 (Panels/UiList: rows stacked by their heights, clipped to the list by clipping="true", rows outside hidden, the slider's row steps and the wheel); the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `Dialog/MapList/slider`: a SliderEx of template sliderV (Sadk.Presentation/Ui/UiSliderEx.cs) at the layout's place, stepping the list by rows; [inferred] whether a press on the throttle picture reaches the slider
- `Dialog/OkayButton`: the remake disables it until a row is selected; the original leaves it enabled after RefreshMapList (S 00615370) and only a selection change sets it (S 00612e70); Enter (its hotkey) closes the remake dialog without a valid row where the original OK does nothing (S 00614ac0); the click sound uiClick0 (Button::OnClicked S 004b12d0)
- `Dialog/text`: built and shows nothing; the remake marks its reading [inferred] and frontend-screens.md §3.5 leaves open whether the original draws it

**templates.xml**

- `progressbarBlue/*`: applied by name in code: OverlayBuilding::InitAndAttachToParent; users: menuingame.xml `selection/infoboxProduction/productivity`; the remake applies it only through its layout users, not by name as the original does
- `graph/*`: applied by name in code: StatsGraphPlayers::LoadFromXml (through the layout's graph0..7), StatsGraphInventory::CreateGraph (UiTemplates.Template("graph")); UiGraph reads every attribute (Graph::LoadFromXml S 004c9940) and draws the mesh of BuildLineMesh S 004c8fd0 with the vertex program of ui_graphshader.fx on the CPU, alphaani and lineani included; missing: the stencil of Graph::Draw S 004c7f90; users: menuStatistics.xml (9)
- `NormalDialog_BigButton/*`: applied for menurequester.xml yes / no and the message boxes; other users not built yet
- `sliderV/*`: applied as the SliderEx of the built list boxes (menuLoadSave.xml `listbox/slider`, menuselectmapdialog.xml `Dialog/MapList/slider`); the lobby users not built; [inferred] whether a press on the throttle picture reaches the slider
- `tipDefault/*`: the default popup of every widget tip and of the world tip (TipListenerDefault::CreatePopup S 004c5e30: text wrapped at 200 px, border, minsize, the text block centred with its offset); the widget tips' Tip::Update S 004b5a70 and UiHoverTooltip_Cancel S 004b5a20 run in the tip host in place of Godot's tooltips (0.07 s still hover, 0.2 s eased fades, closed by a mouse button and by leaving); [inferred] the widget whose tip shows is the hovered control or its first ancestor with a tip (Godot's tooltip walk; nUi's hover flag was not compared); the world tip and the widget tips use two popup objects where the original shares one
- `tipGood/*`: TooltipGood::ShowFor S 00647d20 ported: lbGoodName, !Produced by: and the local tribe's producers (Economy_CollectProducerBuildings S 00534d00) in lbBuildingName, the good's costs in good0..3; users: good buttons (GoodButton::SetEntry S 00630530, kind 2), goods bar (S 00645e90), production box products (S 00635c50), the castle's company buttons; [inferred] the text block (a TextBlock) is laid out by a Godot rich text wrapped in its box; TextBlock's own line layout was not read
- `tipSacrifice/*`: TooltipSacrifice::ShowFor S 00647740 ported (name, description, costs, durations); users: the temple box's sacrifice buttons; the sacrifice bar's buttons do not use it yet (SacrificeBar, S 006269b0); [inferred] the text block (a TextBlock) is laid out by a Godot rich text wrapped in its box; TextBlock's own line layout was not read
- `messagebox/*`: applied by MessageBox2::LoadFromXml S 0062cd50 for the action panel's confirmation (UiMessageBox); [inferred] the frame's border 128 on a 200 px high box (how the original draws a border above half the size was not read); users: menuLoadSave.xml and menugameend.xml `messagebox` have their own rows

**iconconfig.xml**

- `Goods/*`: large good icons, EmptyGood, ForesterTree (texture, pos, size as UiIcon_ReadDescFromXml S 0060f4f0); the remake looks the child up ignoring case [inferred]; the original XmlDoc::FindChild S 006e7980 compares exactly (case-sensitive, same length)
- `SmallGoods/*`: goods bar icons; the remake looks the child up ignoring case [inferred]; the original XmlDoc::FindChild S 006e7980 compares exactly (case-sensitive, same length)
- `SmallRedGoods/*`: missing-goods icons of the productivity overlay; the remake looks the child up ignoring case [inferred]; the original XmlDoc::FindChild S 006e7980 compares exactly (case-sensitive, same length)
- `Sacrifices/*`: sacrifice icons (the original stores them in the large good icon map keyed by sacrifice id); the remake looks the child up ignoring case [inferred]; the original XmlDoc::FindChild S 006e7980 compares exactly (case-sensitive, same length)
- `Buildings/*`: per tribe and building, lower-case name with spaces as _, exact lookup as the original; a building without a child gets the default icon g_DefaultIconDesc (S 0088bb2c) after the print "no building config for ... found" in the original, the remake reports it and shows no icon
- `PlayerColors/*`: read into UiPlayerColours (the table S 0087f8c8, attributes blue red green yellow white black magenta grey; nUi_Xml_ReadColorAttr S 004c1530) as the interface colours of the players' palette (`PlayerPalette`, its colours after the original's eight from core.game's `visuals/player-colours.xml`) for the settings panel's diplomacy names, the statistics curves and the soldiers' overlays; the other readers of the table (Table_0087f8c8_GetEntryForPlayer S 0060ee20) were not checked; the remake's other screens take the player colours by index from the palette's world colours (menu.cfg's eight, then core.game's)

### Not in this inventory

**Remake-own elements** (the original has no such element):

- `src/Sadk.MainMenu/MainMenuView.cs`: the buttons of entries that name no layout button (`Entry_<id>`, made from
  `mainmenubutton`: core.mainmenu's "Mods & tools" on `PanelMain`, the mods screen and the way back on its panel, the mods'
  entries), the panels that `core.mainmenu.addmenupanel` declares beyond the layout's (`Panel_<id>`, made as
  `PanelSinglePlayer` is: core.mainmenu's `core.mainmenu.extras`), a rows panel's scroll when its entries do not fit above
  `LogoSettlers` (the entries above the last one scroll at the panels' spacing, with the layouts' `ChatScrollbar` inside the
  banner's right edge and the wheel), and the build line.
- `src/Base/core.game/intents.xml`: core.game's panel `core.game.multiplayer` (camera preset 1, in `PanelMain`'s rows), opened
  by the layout's `BtMultiplayer` (the entry `core.game.multiplayer`), with the layout's `BtLobby` (`core.game.lobby`), the LAN
  entry (`!LAN`, hotkey n; `core.game.lan`) and the way back (`!BACK`, Esc); core.mainmenu's own lobby entry is taken away.
- `src/Base/core.game/assets/game/ui/layout/lanBrowseGameDialog.xml` (`Lobby/LanBrowseGameDialog.cs`, `Lobby/LanOverlay.cs`):
  the LAN game list after `lobbyBrowseGameDialog.xml` (its templates, rows and buttons; columns game name, players, map, host),
  a status line, and Close, Join, Join with IP, Create and Refresh list (wider than the online list for the five); the room
  after it is `lobbySetupGameDialog.xml`'s, as after the online list. `lanJoinIpDialog.xml` (`Lobby/LanJoinIpDialog.cs`): Join
  with IP after `lobbyGetPasswordDialog.xml` (its edit field, label and buttons): `<ip>:<port>` with the format below it and
  `!Invalid IP address` for a wrong entry. The callsign, the host port and "Make LAN game public" are core.game's options
  tab Multiplayer (edit fields and a switch made as every mod setting's).
- `src/Sadk.Game/Screens/OptionsScreen.cs` (`engine.options` without core.game): the engine's fallback options screen; the
  game shell's install, conversion, differences, message and mods screens (`src/Sadk.Game/Screens/`).
- `Options/OptionsPanel.cs`, `Options/OptionsLayout.cs`: the options' tabs (`menuIngameSettings.xml`'s tab control in
  `menuoptions.xml`'s frame) and the remake's groups on them, made from the layout's templates (`t_headlinebar`, `t_combo`,
  `t_combodesc`, `t_sliderVolume`, `slider_snap`), one group per section of the options registry (`bar<Section>`):
  on the display tab `barVideo` (the original's group with its `cVideoMode`: the window, the graphics preset, scaling,
  anti-aliasing, filtering), `barEffects`, `barPerformance`; on the graphics tab `barLandscape`, `barObjects`,
  `barShadows`, `barWater`; the ambience and voice sliders and the mute switch in `audioBase`; on the keys tab core.game's
  camera style and zoom in `barInput`, then `barKeys..` (key bindings, `Options/KeyBindingBox.cs` in the combo boxes' frame,
  a group for the engine's camera keys and one per mod); on the game tab `barInterface` (language, font, cursor), `barUpdates` (a release's updates),
  core.mainmenu's `barMenu`, core.game's pause band and match settings in `barGame`; a tab button beyond the template's eight further
  along its row; a page's scroll bar (template `ChatScrollbar`) when its groups do not fit (placements on the original's row grid, the
  columns 150 apart on the 940 page instead of 160, the remake's own).
- `FreeGame/FreeGamePanel.cs`: the god-mode combo `GodMode` added under `GameSettingsPanel` (placement `[inferred]`); the line
  `MapMods` below the map's picture: the mods the map carries or needs (docs/remake/map-editor.md §6.1), red when one is missing.
- `FreeGame/AiDifficulties.cs` (the free game and the rooms): a computer row's difficulty `PlayerDifficulty` under the tribe, at y 41 of
  the row in the step of its kind and tribe combos, where the original draws the row's avatar (the remake draws none there): the
  levels, then every offered AI profile that is no level (core.game's `patches/ai-difficulty.xml`; docs/remake/mods.md §6.2); a
  human's or a closed row shows none and keeps the place empty [the placement is the remake's].
- `FreeGame/SlotColumn.cs` (the free game and the rooms): the set's listed slot settings as controls of their kinds below the
  difficulty (`SlotSettings`, core.game's `patches/slot-settings.xml`; docs/remake/mods.md §6.2), at y 60 and 79 of the row in the
  same step [the placement is the remake's]; a setting for computers only in a computer's row alone; a free text in the look of the
  room's own text fields (`NormalDialog_Button`); more than two in a row: one and the opener of the rest, a panel of the row's frame
  below it [the remake's]; nothing without slot settings.
- `FreeGame/SelectMapDialog.cs`, `Lobby/LobbySelectMapDialog.cs`: the same line behind the map's name in its row, with the whole text as
  the tooltip; the room's list also offers the player's own maps with two start positions or more. `Lobby/LanBrowseGameDialog.cs`,
  `Lobby/LobbyBrowseGameDialog.cs`: the status line says what the selected room needs.
- `MatchMode.cs`: the `Back` button at `cbMenu`'s place, shown only without `menuingame.xml`; the debug panel
  (`SimDebug.cs`, `debug=true`).
- `MatchScreen.cs`, `CurrentMatch.cs`: the HUD toggle (F10, `core.game.hud.toggle`; `hud=false` starts hidden), the
  original's developer switch `ui.Hide UI` (`nUi::Root::Render` S 00491660, its icon `!Hide Ui for screenies...` of
  `SetupHud` S 005ed700 never shown) made a player key through `MatchView.HideHud`: the HUD's layer, the world's markers
  (`RenderLayers.Overlays`), the pause panel's picture and the mouse pointer (the original's switch keeps the pointer: it is
  not drawn by `Root::Render`) hidden, the keys that open panels and the clicks on the world off; the end of the game and the
  settings panel show it again.
- `Selection/ActionPanelView.cs`: the destroy confirmation as a Godot box instead of the layout's `messagebox`.
- `Selection/ComponentSectionsView.cs`, `Selection/ComponentRows.cs`: the components' panel sections (docs/remake/mods.md
  §14.2, docs/remake/mod-api.md §5.6) in the info boxes of a building, a ship, a flag and a street, below the original's
  members, from the slot `<ComponentSections template="componentSection"/>` and the template `componentSection` that
  core.game's `patches/component-sections.xml` adds to `menuingame.xml` and `templates.xml`, each row drawn by the kind of
  its record (`core.game.componentRows`); a box without components is the original's.
- `Hud/Widgets/ComponentWidgets.cs`: the components' panels (docs/remake/mod-api.md §5.6; the original has no components
  and no such element), from core.game's `patches/component-panels.xml`: `btComponents` in the top bar, left of
  `cbMessages` in the look of the bar's combo box buttons (`ui_ingame` `8 0 124 32`), shown while the local player has a
  component with a section; `playerComponents`, the panel it opens under the top bar at the right, in the info boxes' frame
  (`ui_ingame` `8 505 512 198`, border 16) with its headline and `t_infoboxclosebutton`, growing by the player's sections;
  `worldComponents`, a panel of the same frame at the quest log's right edge (a child of `questlog`), shown with the log
  while the world has a component with a section. Their placements are the remake's.
- `Panels/IngameSettingsPanel.cs`: the reset buttons `btResetPriorities`, `btResetDistribution` (commands 0x20022,
  0x20020, which the original's interface never sends).
- `CurrentMatch.Save.cs`: the save key F5 (`core.game.save`); `cbMenu` Save writing the default save at once.
- Godot stand-ins inside built panels: the quest log's `ScrollContainer` rows; the map chooser's scroll bar.
- Dead code: `IngameSettingsPanel.HudButton` has no caller (HudFrame builds `btSettings`).
- `ScriptUiPresenter.cs`: letters posted as messages (type 8, the original's).

**Built by the original in code, without a layout element** (the inventory cannot see them; none is in the remake unless
said):

- the briefing book `Book` (S 005fc400, S 005fcd50, texture `uiBriefing`): built, `Hud/BookDialog.cs` (frame, title, picture as
  the original; the page text, page buttons and counter, which the original declares and never creates, at places of the
  remake's own; the story / quest toggle not built);
- the help popup `Info` (S 005f6110, S 005f6310; it never opens in the shipped game);
- the message box `MsgBox` (dialog slot 6; its style-8 buttons made in code, S 005ff150);
- the world hover tooltip (`UpdateWorldHoverTooltip` S 005ef740, S 005efd60) and the network hang notice (S 005ebf90,
  `Subline_Garamond` on `uiTip`);
- the game cursor's pictures on the world (`nGame::Cursor`, its `cellMarker` widget): the highlighted construction icon of
  `ui_ingame3` (`UpdateCellMarker` S 007885e0): built, `BuildMode/CursorCellMarker.cs`; in street placement the street marker
  of `ui_ingame5` on the cursor's cell (S 007885e0) and the slope markers around the street's last waypoint
  (`DrawStreetSlopeMarkers` S 00788f90): built, `BuildMode/StreetCursorMarkers.cs`;
- the chat object (`ChatSystem`, S 004ade70), configured by `menuingame.xml` `chat`: built (`Hud/ChatPanel.cs`, its row);
- the message rows: eight icon buttons and labels (`Messages::InitAndAttachToParent` S 005f8fa0; the remake makes them),
  which also makes `up`, `down`, `last` in code before the layout applies;
- the statistics tab control's pages (S 00621d20) and one inventory `Graph` per switched-on good (S 00642970; the remake
  makes both, `Hud/StatisticsPanel*.cs`);
- the splash's logo, start button, labels, text block and "video" pictures (`Splash::OnShow` S 0060bbd0, `nUi::Video`
  S 00768ab0), the main menu's title logo `uiTitle_addon` (`Main::Activate` S 005deee0; whether the menu shows it is not
  read: [TODO] S 005deee0; its banner picture and credits scroller are built from `Banner` and `creditsText`), the network info's `exit` button (configured by the layout);
- the edit field's scroll bar (`EditExVScroll`, `EditEx::Create` S 0049e4a0), applied by name; the active chat channel button
  (`ChatButtonActive`, S 004acdd0) is built;
- a hidden row of five debug icons from `uiElements3` (`Game::SetupHud` S 005ed700);
- `lobbyEmptyScreen.xml`: the image names it (S 007d7668, `EmptyScreen`), the installation lacks it.

**Members the original's classes read that the shipped layouts lack**: `infoboxConstruction` `textInProgress`,
`verticalBar`; `infoboxCasern` `containers` (S 0063a8c0).

### Player listings (eight players)

A match has eight player slots (`PlayerTable.SlotCount`), the original's screens list six. Every place of the match and the
menus that lists the players or picks one, what it showed, what it shows, and how; the count comes from the layout's
elements and the match's slots, no screen holds a number of its own (`PlayerListingTests`).

| Place | Before | After | How |
|---|---|---|---|
| Statistics, the player rows (`menuStatistics.xml` `playerInfo0..5`) | six (`StatisticsRules.PlayerRows`); players 7 and 8 never listed | the six as before while the match's players need no more (`PlayerCards.Needed`: the last active player or start of the map); else all eight, a slider scrolling them a row at a time | core.game's `patches/statistics-players.xml`: `playerInfo6`, `playerInfo7` from the shared `playerInfo`, the slider `playerScroll` (the templates' slider2 `slider`); `StatisticsPanel` builds a row per `playerInfo<i>`, `PlayerCardStrip` shows and scrolls them |
| Statistics, the curves (`graphPlayers/graph0..7`) and their switches | eight curves; the switches of rows 0..5 only | eight, each switched by its row | a curve per `graph<i>` of the layout, a switch per row |
| Statistics, the other pages (inventory, buildings, tech tree) | the local player only | unchanged | — |
| Diplomacy, in-game settings tab 0 (`menuIngameSettings.xml` `contPlayers/player0..5`) | six (`DiplomacyRules.Rows`) | as the statistics | core.game's `patches/diplomacy-players.xml`: `player6`, `player7` (the original's row), the slider `contDiplomacy/playerScroll`; `IngameSettingsPanel` binds a row per `player<i>` |
| The sacrifice target chooser (`SacrificeTargetPanel`) | slots 0..7 by a loop of eight; an entry per target | every slot of the match (`PlayerTable.SlotCount`, the roster's slots) | the loop's bound |
| The network info dialog (`menunetinfo.xml`) | eight rows, the original's layout (`NetInfoDialog.Rows`) | unchanged: eight | — (a ninth slot is the deferred "Player slots beyond eight") |
| The chat | no recipient choice: all, or the team with Shift | unchanged | — |
| Messages naming a player, the info boxes' owners | one name each | unchanged | — |
| The minimap, flags and borders | the player's colour index into the world's palette | unchanged; `PlayerColours` grows with the slots instead of holding eight | — |
| The end of the match (`menugameend.xml`) | no list; its buttons open the statistics | unchanged | — |
| Save and load (`menuLoadSave.xml`) | the files, no players | unchanged | — |
| The online lobby's game list (`lobbyBrowseGameDialog.xml` `PlayerList`) | the names the lobby sends, a line each in a text block of 270 × 108 | unchanged; eight lines of `Body_Arial` fit [inferred: not measured] | — |
| The free game's set-up and the room | eight rows (core.game's `free-game-rows.xml`, `lobby-rows.xml`) | the set-up and room lane's | — |
| The map editor: start positions, the objects' owner, the tribes | by the map's starts and slots (Godot's lists) | unchanged | — |
| Replays, observers, campaign screens | no player listing | — | — |

The colours: the interface's palette (`iconconfig.xml` `PlayerColors`, eight) names the players in the statistics and the
diplomacy and draws the curves; the world's (`scripts/menu.cfg`, eight) draws flags, borders and the minimap, and names the
players in the network info dialog and the sacrifice target chooser. Every listing takes a player's colour index, the
index the match draws with; no screen has a table of its own.

## In the match

### menuingame.xml

The game screen: `nMenu::Game`, constructed once at start-up (S 005ee5d0); `Game::LoadFromXml` S 005ecaf0 loads its members by name, `Game::SetupHud` S 005ed700 attaches them on entering a match (ingame-ui.md §3.4). 158 built, 85 partial, 51 missing, 1 dev-only, 12 unused.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `t_sacrificebutton` | partial | `Selection/UiSacrificeButton.cs`, `Selection/InfoBoxSacrifice.cs`, `Selection/SacrificeTip.cs` | S 0062f4e0, S 0062f9c0, S 0062f8e0, S 0062f310 | local template of the temple box sacrifice buttons (selection/infoboxSacrificeSelect/cont0..1/sacrifice_*_*, infoboxSacrificeRunning/sacrifice), applied by UiSacrificeButton there; not used by the sacrifice bar. SetSacrifice S 0062f4e0 with its tooltip kind 1 (SacrificeTip) built; the state frames (mapping_cursorover, mapping_cursoroverandpressed) drawn over the icon are [inferred]: how ApplyGoodIcon S 0060f3f0 and the button's state mappings combine was not read; the remake's own: a sacrifice a mod's layer refuses with a code of its own and its text (`ISacrificesView.RefusalText`) has that text in its tooltip, after the description, the costs, times and frame moved down by its lines (the plain popup: after the name) |
| `t_sacrificebutton/alphafanResearch` | partial | `Selection/UiSacrificeButton.cs`, `Selection/InfoBoxSacrifice.cs` | S 0062f4e0, S 004cdb80, S 004cd4a0 | research fan with its timed texture at the button's questionmarkalpha, drawn with a white vertex colour (no disabled colour, BuildFanVertices S 004cd4a0); shown while the research of this sacrifice runs at this building (S 00561210 / S 0065fb80); the progress branch of SetSacrifice is register-garbled in the decompile and was not compared instruction by instruction |
| `t_sacrificebutton/alphafan` | partial | `Selection/UiSacrificeButton.cs` | S 0062f4e0, S 0062f9c0 | the constructor (S 0062f9c0: AlphaFanPicture::ctor S 004ce490) sets no texture, so the code default timedGoodButton (AlphaFanPicture::Create S 004cdc00) is drawn; the cool-down / running-sacrifice branches of SetSacrifice are register-garbled in the decompile and were not compared instruction by instruction |
| `t_sacrificebutton/questionmark` | built | `Selection/UiSacrificeButton.cs`, `Selection/InfoBoxSacrifice.cs` | S 0062f4e0, S 0062f310, S 0062f8e0, S 004aa310 | shown when the sacrifice needs research (S 00556510), is not researched (S 00662660) and its research does not run at this building (S 00561210 / S 0065fb80); attached last, over the icon (S 0062f8e0); alpha questionmarkalpha (LoadFromXml S 0062f310, default 0.5 S 0062f9c0); on a disabled button drawn in the shape's default disabled colour 0.467 (UiSprite_RenderToOwnerRect S 004aa310, Shape::ctor S 004aa5a0) |
| `chat` | partial | `Hud/ChatPanel.cs`, `Hud/ChatLog.cs`, `Hud/Widgets/PanelWidgets.cs`, `Hud/TypedCommands.cs` | S 004ade70, S 004aca00, S 004ad150, S 004ae670, S 004acdd0, S 004ae200, S 004adb20, S 004ac430, S 004b69c0, S 005ec340, S 005eaed0, S 005ef320, S 005ef530 | nUi::ChatSystem made in code (Game +0xcc88) and configured by this node over LobbyChat (Hud/ChatPanel.cs, Hud/ChatLog.cs): frame, ChatOutput (small_no_alias_white, ChatLog::Draw S 004ac430, String_WordWrap S 004b69c0, 1024 lines), ChatInput (EditEx), ChatScrollbar (synced by Update S 004ae670), ChatMinimize/ChatMaximize, the channel tab Chat (AddChannel S 004ae450, UpdateLayout S 004acdd0); Enter opens it and sends (Shift: team) through the session's chat seam (Sadk.Session/ChatTransport.cs; offline the line comes back as name (!ALL): text, S 005ef320, S 005ef530); the 15 s fade (S 0049fe70); the start line !START; offline the typed cheats as the registry core.game.typedCommands (Hud/TypedCommands.cs, S 005ec340; a mod adds or replaces a line); missing: the tutorial gate of the opening (no tutorial panel), the line-click listeners (the lobby's), the profile name (S 0041f4e0: the literal default); in a network match the lines travel through the session (`Sadk.Session/Net/NetSession.Leave.cs` `NetChat`, S 00410410, S 00409f60) |
| `selectionPicBG` | built | `Hud/Widgets/SelectionWidgets.cs` | S 005ed700 | masked picture |
| `selectionPicture` | partial (in progress: selection3) | `Hud/Widgets/SelectionWidgets.cs`, `Hud/SelectionPreview.cs` | S 00615990, S 0068cae0, S 00681300 | render of the selected building or flag, else noSelectionTexture; when the original redraws it is [inferred] (no writer of MenuSelection +0x2c / +0x49 found); SetupHud S 005ed700 sets its canReceiveFocus, so the picture takes the hover and clicks over it do not reach the world, while UiBuilder makes it mouse-transparent |
| `selectionPicture/btTutorial` | built | `Hud/TutorialPanel.cs` (TutorialButtonWidget) | S 005ec650, S 005eb850 | hidden (layout) until the first tutorial page (SetTutorialButtonVisible); a click or its hotkey t (`core.game.tutorial`) fades the tutorial panel out when shown, else shows its newest page |
| `selectionBorder` | built | `Hud/Widgets/SelectionWidgets.cs` | S 005ed700 | parent of btBack, btForward, btSettings, btStatistics as SetupHud gives it |
| `btBack` | partial | `Hud/Widgets/HudButtonWidget.cs` | S 005eb850 | drawn disabled; cycling the selection to the previous / next object of the type and re-centring (enabled only while a building is selected) is missing |
| `btForward` | partial | `Hud/Widgets/HudButtonWidget.cs` | S 005eb850 | drawn disabled; cycling the selection to the previous / next object of the type and re-centring (enabled only while a building is selected) is missing |
| `btSettings` | partial | `Hud/Widgets/HudButtonWidget.cs`, `Panels/IngameSettingsPanel.cs` | S 005efea0, S 005eaf00, S 0060e390 | read in Game::Update S 005efea0 (not while paused, only with the cursor shown); OpenIngameSettingsPanel S 005eaf00 closes an open panel through Dialog Close S 0060e390 (fade out 0.2 s; the remake hides it at once) and otherwise creates a new panel, which Game::Update deletes once hidden (so each opening starts fresh: default tab, no group chosen; the remake keeps one panel) |
| `btStatistics` | partial | `Hud/Widgets/SelectionWidgets.cs`, `Hud/StatisticsPanel.cs` | S 005eb850, S 005eb780, S 006217f0 | ToggleStatisticPanel S 005eb780: fades out when visible and no fade runs, else fades in over 0.2 s (StatisticsPanel.Toggle); missing: the hotkey s is not bound in the remake (S moves the camera there) |
| `miniMap` | partial | `Minimap/MinimapView.cs`, `Minimap/MinimapOverview.cs`, `Minimap/MinimapPixels.cs`, `Minimap/MinimapSource.cs` | S 005f39b0, S 005f10a0, S 005f1070, S 00680d90, S 005f3dd0, S 005f16d0, S 005f49e0, S 005f1520, S 005f1af0, S 005f2130, S 005f2390, S 005f5bb0, S 005f55a0 | the map picture is the scene rendered from above once, on the first update (RefreshMapTexture S 005f1070, Scene::RenderOverviewTexture S 00680d90: an orthographic camera over the corner cells' box, MapCamera::ctor S 0067f9a0; RenderWaterPass S 00688f70: the terrain, the map objects of priority 0 that are not transparent (MapObjLayer::RenderEntries S 0068d360 at detail 0), the water without mirror, every cell revealed, no fog: MinimapOverview, the render layer Overview), masked with the local player's exploration at every capture (CaptureMapTexture S 005f3dd0, MiniMap_ApplyExplorationMask S 005f16d0: unexplored opaque black); a capture follows any player's exploration step (S 005f11a0), a building coming or going and a sacrifice starting or ending (MarkDirty S 005f1190) and rebuilds both overlays (Render S 005f49e0); it sets the source rectangle back to the whole picture (Shape::BindTexture S 004a86d0), which nearly every frame of a running match undoes the player's zoom: the remake keeps the player's zoom and pan (a harmful UI bug, fixed outright); missing: the re-render after a device reset (OnDeviceReset S 005f1170; a Godot viewport keeps its texture), the device flag that lets every priority through ([TODO] S 0068d360), SetNearPlaneOffset and the pass's cull mode not compared ([TODO] S 00680d90), the water drawn by the remake's water layer (a quad per block) rather than AddWaterTileQuad per cell ([TODO] S 006a7de0), the developer CVars ui.MiniMapRender and ui.MiniMapRenderSymbols not read ([TODO] S 005f49e0, S 005f5bb0). Built: the pictures at 512 x 512 (map) and 256 x 256 (overlays) sampled linearly, the 2 x 2 building dots (S 005f4390), the wheel zoom about the cursor (S 005f2390, S 005f1af0: (15 - notches) / 15, not closer than a tenth), the middle-button pan (S 005f1890, S 005f2130), the click and drag mapping through the source rectangle (S 005f1520), the ship and fight symbols (S 005f5bb0 items 1-3) and the list symbols' fade, all through the round mask (S 005f55a0) |
| `miniMap/overlays` | built | `Minimap/MinimapView.cs`, `Minimap/MinimapPixels.cs` | S 005f3fc0, S 005f4390 | territory and object overlays through this node's mask, 256 x 256 pixels each over the same source rectangle |
| `miniMapBorder` | built | `Hud/Widgets/MinimapWidgets.cs` | S 005ed700 |  |
| `miniMapBorder/btQuests` | partial | Hud/Widgets/PanelWidgets.cs | S 005eb850, S 0049ffc0 | shows or hides the quest log; the hotkey q is the action core.game.quests without a default key (Q turns the engine's camera) |
| `btInfoMap1` | built | `Hud/Widgets/HudButtonWidget.cs`, `BuildMode/BuildController.cs` | S 005eb850, S 005eabd0 | info-map mode; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `btInfoMap2` | built | `Hud/Widgets/HudButtonWidget.cs`, `InfoMaps/InfoOverlayPanel.cs` | S 005eb850, S 0061faf0 | overlay layers 0 / 1; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `btInfoMap3` | built | `Hud/Widgets/HudButtonWidget.cs`, `InfoMaps/InfoOverlayPanel.cs` | S 005eb850, S 0061faf0 | overlay layers 0 / 1; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `btSpeed` | built | `Hud/Widgets/MinimapWidgets.cs`, `CurrentMatch.cs` | S 005efea0, S 00782950 | read in Game::Update S 005efea0 (not while paused, cursor shown, no cinematic camera; the remake has no in-match cinematic); sends 0x20023 with floor(speed) % 3 + 1 (SendCycleGameSpeedCommand S 00782950); checked whole; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `btSpeed/x2` | built | `Hud/Widgets/MinimapWidgets.cs` | S 005efea0 | shown at speed 2 / 3, evaluated only while not paused (Game::Update S 005efea0) |
| `btSpeed/x3` | built | `Hud/Widgets/MinimapWidgets.cs` | S 005efea0 | shown at speed 2 / 3, evaluated only while not paused (Game::Update S 005efea0) |
| `btOptions` | partial | Hud/Widgets/MinimapWidgets.cs | S 005efea0, S 005eac90 | Game::Update reads its click (not while paused) and shows the options panel (SetOptionsPanelVisible S 005eac90: engine.options, routed to the ported OptionsPanel); key O; drawn under btQuests at the same place |
| `questInfo/*` | partial | Hud/QuestInfo.cs, Hud/Widgets/PanelWidgets.cs, MatchMode.cs | S 00627c30, S 00627650, S 00627ee0, S 00627510, S 00627400, S 00627e30, S 004c3d50 | the seven lines bound in start order (quests filled more than 10 ticks ago), right-aligned Body_Arial, the progress coloured around its slash, the fade-in on binding and the fade to inactiveOpacity after inactiveDelay s, all while not paused; [inferred] the fades linear, the XML numbers read by their numeric prefix ("0.4f"); an eighth quest is left out (the original's checked line index ends the program); each line's text top-aligned in its 380 × 16 block (RichTextLayout::Render S 004e3d20) |
| `cbMessages` | partial | Hud/HudDropDown.cs, Hud/Widgets/TopBarWidgets.cs | S 004b3160, S 004b36e0, S 004b29c0, S 004b32a0, S 004b38b0, S 004b2690, S 004b2700, S 004b2770, S 004b2790, S 005f8e80 | nUi::DropDownMenu: the seven filters (user data 1..7, all marked), rows at the box's x 0, a row click notifies and closes, a key-down closes, a click beside closes; missing: the "opened" observers (S 004b38b0); [inferred] the click beside the list is taken |
| `cbMenu` | partial | Hud/HudDropDown.cs, Hud/Widgets/TopBarWidgets.cs, Hud/GameMenu.cs, Hud/HudHandlers.cs, MatchMode.cs | S 005ecaf0, S 005eb310 | OnMenuComboSelected S 005eb310: Save and Load toggle the save and the load panel (each made at its first opening, the other one hidden at once), Options hides both panels and toggles the options panel (core.game.options.toggle), Save, Load, Main Menu and Quit fade a shown options panel out, Main Menu and Quit hide both panels and open the requester (types 2 / 1); a DropDownMenu as cbMessages; in a network match Save stays (each game writes its own copy) and Load only on the host, which loads the save into the running match (core.game.net.load, docs/remake/multiplayer.md §9); the entries are the registry core.game.gameMenu (Hud/GameMenu.cs: the layout's string0..4 as the five base entries, each emitting its intent core.game.gamemenu.save .. .quit, handled in Hud/HudHandlers.cs; a mod adds, replaces or leaves out an entry) |
| `goodInfoPanel` | built | `Hud/Widgets/TopBarWidgets.cs`, `Hud/GoodsBar.cs` | S 006287b0, S 00628720, S 00628780 |  |
| `goodInfoPanel/selector` | built | `Hud/GoodsBar.cs` | S 006287b0 | next good set of the tribe; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `goodInfoPanel/goodInfo` | built | `Hud/GoodsBar.cs` | S 006460d0, S 00645e90 | shared entry look; stock / trend text and colours; the good tip (kind 2, tipGood) through the tip host on picGood |
| `goodInfoPanel/goodInfo/label` | built | `Hud/GoodsBar.cs` | S 006460d0 | amount / [+]delta, red when amount < -delta |
| `goodInfoPanel/goodInfo/picGood` | built | `Hud/GoodsBar.cs` | S 006460d0, S 00645e90 | icon, hidden without one; GoodInfo::SetupGoodTooltip S 00645e90: the good tip (kind 2, tipGood) through the tip host, the good's name as description |
| `goodInfoPanel/goodInfo0` | built | `Hud/GoodsBar.cs` | S 00628720 | places of the four entries; the preset good attributes are replaced by the tribe's set as in the original |
| `goodInfoPanel/goodInfo1` | built | `Hud/GoodsBar.cs` | S 00628720 | places of the four entries; the preset good attributes are replaced by the tribe's set as in the original |
| `goodInfoPanel/goodInfo2` | built | `Hud/GoodsBar.cs` | S 00628720 | places of the four entries; the preset good attributes are replaced by the tribe's set as in the original |
| `goodInfoPanel/goodInfo3` | built | `Hud/GoodsBar.cs` | S 00628720 | places of the four entries; the preset good attributes are replaced by the tribe's set as in the original |
| `sacrificePanel/*` | partial | `Hud/Sacrifices/SacrificeBar.cs`, `Hud/Sacrifices/SacrificeBarModel.cs`, `Hud/Sacrifices/SacrificeWidgets.cs`, `BuildMode/BuildController.cs` | S 006264d0, S 00625300, S 00625d90, S 006269b0, S 006265d0, S 00624bd0 | the sacrifice bar top right (own and incoming sacrifices), the click selecting the site (OnItemClicked S 00624bd0); missing: the incoming row's TooltipSacrifice (kind 1, S 006269b0 / S 00647740: the definition's name stands in); [inferred]: a fresh button's bar and fans start hidden, and in placement modes 2/3 the click only resets the menu selection (the remake keeps no game selection apart from it); the remake's own: an ordered site whose start a mod's layer refuses with a code of its own and its text has that text as the tooltip |
| `selection` | partial | `Selection/SelectionLayout.cs`, `Selection/InfoBoxView.cs`, `Hud/Widgets/SelectionWidgets.cs`, `Selection/SelectionRules.cs`, `Selection/MenuSelection.cs` | S 006164f0, S 006167b0, S 00616f40, S 00617db0 | noSelectionTexture/Mapping and the box elements read; the boxes' ResetAndRefresh S 00617db0 (construction finished, territory upgrade begun, catapult and production type checks) ported in MenuSelection; missing: S 006164f0 renderMarker not read (ring always drawn); S 00616f40 the menu.allowActions override (HasActionOverride / GetActionOverride) not built, kind 0xe action 27 when the catapult target is outside the map not built (always 26); kind 6 binds the attack slider (Selection/AttackSlider.cs); a remake addition for mods: an own building whose type has an upgrade gets action 5 on the first free button of its menu when the original's menu has none (SelectionRules.OffersUpgrade; the archery mod's watchtower) |
| `selection/actionbuttonpanel` | partial | `Selection/SelectionLayout.cs`, `Selection/ActionPanelView.cs`, `Selection/ActionPanelRules.cs` | S 005f04e0, S 005f0510, S 005f05c0, S 005f0880, S 005f0df0, S 005f0770, S 005f0720, S 005f06f0 | PositionAtCursor S 005f0880, LayoutVisibleButtons S 005f0df0, Open S 005f04e0 (0.2 s linear fade-in), CloseUnlessConfirming S 005f0510 (0.2 s linear fade-out), OnKeyDown S 005f0770 (every key), OnMouseButton2Down S 005f0720 (a middle click on it), OnMouseButton1Down S 005f06f0 (a right click on it: the confirmation's fade-out and ResetSelection S 00615d10) ported; missing: OnChildClicked S 005f0550 (a click on a button fades the panel before the button acts) not compared with the remake's order; [inferred] the right click does not reach the world behind the panel (the original returns 0); the remake's own past btAction4 (a mod's actions, SelectionActions.Add): the half circle grows by the arc rule of ActionPanelRules.Geometry (the layout's arc reproduced for four), drawn by ActionPanelArcBackground [inferred] look, hotkeys 5..0 (core.game.action5..10) |
| `selection/actionbuttonpanel/attackslider` | partial | `Selection/AttackSlider.cs`, `Selection/ActionPanelView.cs`, `Selection/SelectionLayout.cs` | S 005ebd30, S 00624ac0, S 00624ab0, S 006247a0, S 00624700, S 00616f40 | built from the element with its subtree (UiBuilder), hidden by every SetSelectionKind and bound, labelled and shown for kind 6; LoadFromXml S 00624ac0 binds slider and updates the labels, OnSliderChanged S 00624ab0 on every change; ExecuteAttack S 00624700 sends 0x2000D with max(GetMinAttackerFraction S 00575f00, value) and ResetAndRefresh(0); [inferred]: its place before the buttons in the drawing order (the panel's creation order not read) and the count formula of Military_CountAttackersByKind S 00575fd0 (the decompile hides the expression handed to __ftol2; taken as DispatchAttackers' (int)(n × f + 0.5)) |
| `selection/actionbuttonpanel/attackslider/container` | built | `Selection/AttackSlider.cs`, `Selection/ActionPanelView.cs`, `Selection/SelectionLayout.cs` | S 005ebd30, S 00624ac0, S 00624ab0, S 006247a0, S 00624700, S 00616f40 | picture of the slider's subtree |
| `selection/actionbuttonpanel/attackslider/container/slider` | built | `Sadk.Presentation/Ui/UiWidgets.cs`, `Selection/AttackSlider.cs`, `Selection/ActionPanelView.cs`, `Selection/SelectionLayout.cs` | S 005ebd30, S 00624ac0, S 00624ab0, S 006247a0, S 00624700, S 00616f40, S 004d0200 | the Slider2 port (UiSlider), value 0.5 from the layout kept across selections (nothing resets it); its changes update the labels |
| `selection/actionbuttonpanel/attackslider/container/textL` | built | `Selection/AttackSlider.cs`, `Selection/ActionPanelView.cs`, `Selection/SelectionLayout.cs` | S 006247a0 | the swordsmen Military_CountAttackersByKind S 00575fd0 counts at max(minimum, value) with the availability test; written only by UpdateLabels (kind 6, slider change, load), never per frame |
| `selection/actionbuttonpanel/attackslider/container/textR` | built | `Selection/AttackSlider.cs`, `Selection/ActionPanelView.cs`, `Selection/SelectionLayout.cs` | S 006247a0 | the bowmen, as textL |
| `selection/actionbuttonpanel/messagebox` | partial | `Selection/ActionPanelView.cs`, `Panels/UiMessageBox.cs` | S 005f0c80, S 0062cd50, S 0062c0d0 | the confirmation built from the element and its template messagebox (UiMessageBox: title, text, Yes / No by mode 1, centred under the HUD root, ShowExecuteConfirmation S 005f0c80); [inferred] the frame's border 128 on a 200 px high box |
| `selection/actionbuttonpanel/btAction1` | partial | `Selection/SelectionLayout.cs`, `Selection/ActionPanelView.cs`, `Selection/GameActions.cs` | S 00623600, S 00623470, S 006243c0, S 00624430, S 00623730 | SetAction S 00623600, SetAvailability S 00623470 (an unavailable button is disabled; the remake greys and darkens its icon with the base game's shaders/ui/unavailable.gdshader instead of the original's mapping_marked picture of roundingamebutton over it, the maintainer's decision 2026-10-28), OnClick S 006243c0 (confirmation set S 005f05c0), Update S 00624430 ported; the tip is the original's default popup; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/actionbuttonpanel/btAction2` | partial | `Selection/SelectionLayout.cs`, `Selection/ActionPanelView.cs`, `Selection/GameActions.cs` | S 00623600, S 00623470, S 006243c0, S 00624430, S 00623730 | SetAction S 00623600, SetAvailability S 00623470 (an unavailable button is disabled; the remake greys and darkens its icon with the base game's shaders/ui/unavailable.gdshader instead of the original's mapping_marked picture of roundingamebutton over it, the maintainer's decision 2026-10-28), OnClick S 006243c0 (confirmation set S 005f05c0), Update S 00624430 ported; the tip is the original's default popup; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/actionbuttonpanel/btAction3` | partial | `Selection/SelectionLayout.cs`, `Selection/ActionPanelView.cs`, `Selection/GameActions.cs` | S 00623600, S 00623470, S 006243c0, S 00624430, S 00623730 | SetAction S 00623600, SetAvailability S 00623470 (an unavailable button is disabled; the remake greys and darkens its icon with the base game's shaders/ui/unavailable.gdshader instead of the original's mapping_marked picture of roundingamebutton over it, the maintainer's decision 2026-10-28), OnClick S 006243c0 (confirmation set S 005f05c0), Update S 00624430 ported; the tip is the original's default popup; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/actionbuttonpanel/btAction4` | partial | `Selection/SelectionLayout.cs`, `Selection/ActionPanelView.cs`, `Selection/GameActions.cs` | S 00623600, S 00623470, S 006243c0, S 00624430, S 00623730 | SetAction S 00623600, SetAvailability S 00623470 (an unavailable button is disabled; the remake greys and darkens its icon with the base game's shaders/ui/unavailable.gdshader instead of the original's mapping_marked picture of roundingamebutton over it, the maintainer's decision 2026-10-28), OnClick S 006243c0 (confirmation set S 005f05c0), Update S 00624430 ported; the tip is the original's default popup; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/actionbuttonpanel/btAction4/actionfailurecodes/*` | built | `Selection/SelectionLayout.cs`, `Selection/GameActions.cs` | S 00624470, S 00623470 | S 00624470 checked: the tag of <ActionName>_<n> per action (the original stops at the first missing n; the shipped lists have no gaps); the Action_Flag_BuildWaterStreet_* entries are dead in the original too (no action carries the name) |
| `selection/actionbuttons` | unused | `Selection/SelectionLayout.cs`, `Selection/GameActions.cs` | S 00624470, S 008801dc | never read by the original: ActionButton::LoadFromXml S 00624470 looks for actionbuttons as a child of each btAction element (FindChild at 006244ce) and reads the four pairs from that element; the shipped one is a child of selection, so the table keeps the exe defaults at S 008801dc..S 008801f8 (mouseoveroffset 0 96, spacing 48 48, start 576 288, size 44 45, equal to the layout). The remake reads this element (SelectionLayout.ReadPanel): same values, wrong source |
| `selection/t_infoboxclosebutton` | built | `BuildMode/BuildMenuLayout.cs`, `Selection/SelectionLayout.cs` | S 00631a50 | local template of infoboxes/closeButton: pictures, size, offset read through BuildMenuLayout.Corner |
| `selection/t_infoboxhelpbutton` | built | `BuildMode/BuildMenuLayout.cs`, `Selection/SelectionLayout.cs` | S 00631a50 | local template of infoboxes/helpButton |
| `selection/infoboxes` | partial | `Selection/SelectionLayout.cs`, `Selection/InfoBoxView.cs`, `BuildMode/BuildMenuView.cs` | S 00631820, S 00631310, S 00631a50, S 00631bc0 | shared frame: size, offset, nine-patch, fadeInTime, focusedActionButton read; a hidden box (InfoBox::Hide S 00631bc0) fades out over fadeOutTime and ends after moveOutTime behind the next box; missing: the move-in/out mover and the zoom (zoomTime, zoomInAngle, zoomOutAngle) |
| `selection/infoboxes/headline` | built | `Selection/SelectionLayout.cs`, `Selection/InfoBoxView.cs` | S 00631310, S 00631820, S 006312f0 | frame label: place (pos and offset, centred vertically on it, Text::Draw S 004b43c0), font, colour, upper case, align; text set per box (layout text or SetHeadlineFromBuilding S 006312f0); per-box overrides are on the box headline rows |
| `selection/infoboxes/closeButton` | partial | `Selection/InfoBoxView.cs`, `BuildMode/BuildMenuView.cs` | S 00631310, S 00631a50 | resets the selection, hotkey 27 as ui_cancel; the click sound uiClick0 (Button::OnClicked S 004b12d0); the box right click reset is [inferred] in the code |
| `selection/infoboxes/helpButton` | partial | `Selection/InfoBoxView.cs`, `BuildMode/BuildMenuView.cs`, `Selection/InfoBoxContent.cs` | S 00631a50, S 00631310, S 006316e0, S 00634a90, S 00638a20 | the building boxes: the info-box building tip (kind 4, tipInfoboxBuilding) of the selected type (InfoBox::UpdateHelpText S 006316e0); the flag box and the build menu show their help texts; missing: InfoBoxCreateBuilding::UpdateHelpText S 00634a90 and InfoBoxFlag::UpdateHelpText S 00638a20 not compared with the remake's texts |
| `selection/infoboxShipRoute` | partial | `Selection/InfoBoxView.cs`, `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxShip.cs`, `Selection/SelectionRules.cs`, `Selection/MenuSelection.cs`, `Selection/WorldPicks.cs` | S 0063d280, S 0063c8a0, S 0063cb70, S 0063d1f0, S 006167b0, S 00787b00 | kind 0 (a sea route whose harbour A or B is the local player's, S 006156a0; a buoy hit by the ray, S 00787b00, or a ship on the route, S 00615a10); ctor S 0063d280 (parents from its disassembly), BindChildControls S 0063c8a0 (the three widths), Update S 0063cb70 (the local player's first ship on the route: its name, state, picture and the transport, sea attack or expedition part with the box's width; !NO SHIP without one) and the help text S 0063d1f0 ported; missing: the frame's move-in/out and zoom (see infoboxes), the tab page fade (see tabControl) |
| `selection/infoboxShipRoute/headline` | built | `Selection/InfoBoxShip.cs` | S 0063cb70 | the shown ship's name key (NNavy::Ship::GetNameKey S 005bb8b0), !NO SHIP without a ship of the local player |
| `selection/infoboxShipRoute/picShip` | built | `Selection/InfoBoxShip.cs`, `Selection/InfoBoxCatapult.cs`, `Selection/WorldPicks.cs` | S 0063d280, S 0063cb70, S 0068cb60 | the ship drawn once into a 128 × 128 SubViewport when the ship changes (RenderShipPreview S 0068cb60: its world box with the swell, the selection picture's camera rule), the cache reset when the box opens (S 0063c570); hidden without a ship |
| `selection/infoboxShipRoute/textShip` | built | `Selection/InfoBoxShip.cs` | S 0063d280 | label under picShip; no code writes it (the layout's !SHIP) |
| `selection/infoboxShipRoute/textState` | built | `Selection/InfoBoxShip.cs` | S 0063d280, S 0063cb70 | label under picShip: !LOADING / !UNLOADING lying still in the ship states 2 / 3, empty lying still otherwise, !EXPEDITION / !TRANSPORT moving |
| `selection/infoboxShipRoute/tabControl` | built | `Selection/InfoBoxShip.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063d280, S 0063cb70, S 004bad00, S 004b9f60, S 004ba120 | two pages, shown for the transport part, hidden otherwise; the pages fade over fadetime 0.3 (ApplyTabState S 004b9f60), a click on the shown page's button does nothing (S 004ba120) |
| `selection/infoboxShipRoute/tabControl/tab0` | built | `Sadk.Presentation/Ui/UiWidgets.cs`, `Selection/InfoBoxShip.cs` | S 0063d280 | holds itemContainer |
| `selection/infoboxShipRoute/tabControl/tab1` | built | `Sadk.Presentation/Ui/UiWidgets.cs`, `Selection/InfoBoxShip.cs` | S 0063d280 | holds settlerContainer |
| `selection/infoboxShipRoute/tabControl/tabButton0` | built | `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063d280 | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxShipRoute/tabControl/tabButton1` | built | `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063d280 | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxShipRoute/expCont` | built | `Selection/InfoBoxShip.cs` | S 0063d280, S 0063cb70 | the expedition part, shown while the ship's expedition is active |
| `selection/infoboxShipRoute/expGoods` | built | `Selection/InfoBoxShip.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063d280, S 0063cb70, S 00649900 | 3 buttons under expCont, no counts: the packages aboard, then the expedition's requests (served with the arrow, open "not available"; SetFromGoodRefsAndPendingGoods S 00649900); a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit) |
| `selection/infoboxShipRoute/expSettler` | built | `Selection/InfoBoxShip.cs` | S 0063d280, S 0063cb70 | under expCont: the first open order's settler type "not available", else the first unit (moving while not aboard), else cleared; a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit) |
| `selection/infoboxShipRoute/expTextBuildGoods` | built | `Selection/InfoBoxShip.cs` | S 0063d280 | label under expCont; no code writes it |
| `selection/infoboxShipRoute/expTextSettlers` | built | `Selection/InfoBoxShip.cs` | S 0063d280 | label under expCont; no code writes it |
| `selection/infoboxShipRoute/itemContainer` | built | `Selection/InfoBoxShip.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063d280, S 0063cb70, S 0064ab50 | 14 buttons on page 0, counting: the goods aboard per good (SetFromGoodObjects S 0064ab50, SetFromGoodCountMap S 00649e80); a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit) |
| `selection/infoboxShipRoute/settlerContainer` | built | `Selection/InfoBoxShip.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063d280, S 0063cb70, S 0064ae80 | 14 buttons on page 1, counting: the cargo's settlers aboard per type (SetFromSettlers S 0064ae80 with onlyAboard); a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit) |
| `selection/infoboxShipRoute/militaryCont` | built | `Selection/InfoBoxShip.cs` | S 0063d280, S 0063cb70 | the sea attack part, shown while the ship's military mission is active |
| `selection/infoboxShipRoute/militaryCont/crew` | built | `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063d280 | label of militaryCont's layout |
| `selection/infoboxShipRoute/militarySoldiers` | built | `Selection/InfoBoxShip.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063d280, S 0063cb70, S 0064ae80 | 6 buttons under militaryCont, counting: the mission's soldiers aboard per type; a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit) |
| `selection/infoboxShip` | partial | `Selection/InfoBoxView.cs`, `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxShip.cs`, `Selection/SelectionRules.cs`, `Selection/MenuSelection.cs`, `Selection/WorldPicks.cs` | S 0063c360, S 0063c090, S 0063c100, S 0063c4e0, S 006167b0, S 00787a30 | kind 1 (the local player's ship hit by the ray, S 00787a30, S 006156a0, without a route or slipway, S 00615a10; no actions); ctor S 0063c360, BindChildControls S 0063c090, Update S 0063c100 (name, the cargo's goods and settlers, the tab control shown) and the help text S 0063c4e0 ported; missing: the frame's move-in/out and zoom (see infoboxes), the tab page fade |
| `selection/infoboxShip/headline` | built | `Selection/InfoBoxShip.cs` | S 0063c100 | the ship's name key (NNavy::Ship::GetNameKey S 005bb8b0) |
| `selection/infoboxShip/tabControl` | built | `Selection/InfoBoxShip.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063c360, S 0063c100, S 004bad00, S 004b9f60, S 004ba120 | two pages, shown every update; the pages fade over fadetime 0.3 (ApplyTabState S 004b9f60), a click on the shown page's button does nothing (S 004ba120) |
| `selection/infoboxShip/tabControl/tabButton0` | built | `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063c360 | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxShip/tabControl/tabButton1` | built | `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063c360 | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxShip/tabControl/tab0` | built | `Sadk.Presentation/Ui/UiWidgets.cs`, `Selection/InfoBoxShip.cs` | S 0063c360 | holds itemContainer |
| `selection/infoboxShip/tabControl/tab1` | built | `Sadk.Presentation/Ui/UiWidgets.cs`, `Selection/InfoBoxShip.cs` | S 0063c360 | holds settlerContainer |
| `selection/infoboxShip/itemContainer` | built | `Selection/InfoBoxShip.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063c360, S 0063c100, S 0064ab50 | 20 buttons on page 0, counting: the goods aboard per good; a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit) |
| `selection/infoboxShip/settlerContainer` | built | `Selection/InfoBoxShip.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063c360, S 0063c100, S 0064ae80 | 20 buttons on page 1, counting: the cargo's settlers aboard per type; a click closes the action panel and moves the camera to the entry's unit (GoodButton::OnClicked S 0062fe50, nMenu_FocusCameraOnUnique S 00648de0; counting lists carry no unit) |
| `selection/infoboxCasern` | partial | `Selection/InfoBoxView.cs`, `Selection/InfoBoxMilitary.cs`, `Selection/SelectionRules.cs` | S 0063aec0, S 0063a8c0, S 0063b590, S 0063abc0 | BindChildControls S 0063a8c0 complete; Update S 0063b590 complete except SetHeadlineFromBuilding (see headline); the 4th-level overflow write of the original is guarded |
| `selection/infoboxCasern/headline` | built | `Selection/SelectionLayout.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs` | S 0063aec0, S 0063a8c0, S 0063b590, S 006312f0 | S 0063b590 writes the building's type name every frame (SetHeadlineFromBuilding S 006312f0); the layout's !CASERN shows for no frame |
| `selection/infoboxCasern/buttons` | built | `Selection/InfoBoxMilitary.cs` | S 0063a8c0 | shared style element loaded into every button before its own |
| `selection/infoboxCasern/contCompany` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063aec0, S 0063a8c0, S 0063b590 |  |
| `selection/infoboxCasern/textCompany` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063aec0, S 0063a8c0, S 0063b590 |  |
| `selection/infoboxCasern/textCosts` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063aec0, S 0063a8c0, S 0063b590 |  |
| `selection/infoboxCasern/textUpgrade` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063aec0, S 0063a8c0, S 0063b590 |  |
| `selection/infoboxCasern/compStd0` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063aec0, S 0063a8c0, S 0063b590, S 0063abc0 | filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxCasern/compStd1` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063aec0, S 0063a8c0, S 0063b590, S 0063abc0 | filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxCasern/compStd2` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063aec0, S 0063a8c0, S 0063b590, S 0063abc0 | filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxCasern/compBow0` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063aec0, S 0063a8c0, S 0063b590, S 0063abc0 | filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxCasern/compBow1` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063aec0, S 0063a8c0, S 0063b590, S 0063abc0 | filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxCasern/compBow2` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063aec0, S 0063a8c0, S 0063b590, S 0063abc0 | filled (stock, +the soldiers on their way: the home settlers at Building+0x108, CountByPropertyId S 0053d840; arrow) and clicks send 0x2001E; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxCasern/contCosts` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063aec0, S 0063a8c0, S 0063b590 |  |
| `selection/infoboxCasern/costStd` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063aec0, S 0063a8c0, S 0063b590 | icon, have/need text, tooltip filled; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxCasern/costBow` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063aec0, S 0063a8c0, S 0063b590 | icon, have/need text, tooltip filled; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxCasern/costBoth0` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063aec0, S 0063a8c0, S 0063b590 | icon, have/need text, tooltip filled; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxCasern/costBoth1` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063aec0, S 0063a8c0, S 0063b590 | icon, have/need text, tooltip filled; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxCasern/contUpgrade` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063aec0, S 0063a8c0, S 0063b590 |  |
| `selection/infoboxCasern/upgrade` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063aec0, S 0063a8c0, S 0063b590 | icon, have/need text, tooltip filled; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxCasern/mappingStd0` | unused |  | S 0063a8c0 | not read: BindChildControls S 0063a8c0 does not load it and no string of the name is in the image |
| `selection/infoboxCasern/mappingStd1` | unused |  | S 0063a8c0 | not read: BindChildControls S 0063a8c0 does not load it and no string of the name is in the image |
| `selection/infoboxCasern/mappingStd2` | unused |  | S 0063a8c0 | not read: BindChildControls S 0063a8c0 does not load it and no string of the name is in the image |
| `selection/infoboxCasern/mappingBow0` | unused |  | S 0063a8c0 | not read: BindChildControls S 0063a8c0 does not load it and no string of the name is in the image |
| `selection/infoboxCasern/mappingBow1` | unused |  | S 0063a8c0 | not read: BindChildControls S 0063a8c0 does not load it and no string of the name is in the image |
| `selection/infoboxCasern/mappingBow2` | unused |  | S 0063a8c0 | not read: BindChildControls S 0063a8c0 does not load it and no string of the name is in the image |
| `selection/infoboxTerritoryBuilding` | built | `Selection/InfoBoxView.cs`, `Selection/InfoBoxMilitary.cs`, `Selection/SelectionRules.cs` | S 0063a050, S 00639d30, S 0063a4b0 | binder S 00639d30 and Update S 0063a4b0 ported (capacity show/hide, SetFromSoldiers, zone icon, health, empty count text); ResetAndRefresh S 00617db0 when an upgrade begins (building+0x104 → +8), in MenuSelection |
| `selection/infoboxTerritoryBuilding/headline` | partial | `Selection/SelectionLayout.cs`, `Selection/InfoBoxView.cs` | S 0063a050, S 00639d30, S 0063a4b0, S 006312f0 | text = building type name as S 0063a4b0 sets it; missing: the box own headline text attributes (pos 35 19, align) loaded over the frame by InfoBox::LoadFromXml S 00631310 are ignored: SelectionLayout takes place and font from the frame only |
| `selection/infoboxTerritoryBuilding/defTactic` | unused |  | S 00639d30 | not read: the binding S 00639d30 loads no such member and no string of the name is in the image |
| `selection/infoboxTerritoryBuilding/contSoldiers` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063a050, S 00639d30, S 0063a4b0 |  |
| `selection/infoboxTerritoryBuilding/textSoldiers` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063a050, S 00639d30, S 0063a4b0 |  |
| `selection/infoboxTerritoryBuilding/settlerList` | partial | `Selection/InfoBoxMilitary.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 0063a050, S 00639d30, S 0063a4b0, S 00649c00 | 12 buttons, garrison and open orders, capacity; a mod's extension (`InfoBoxes.Extend`) replaces the content (`MilitaryBoxPart.Content`) and takes the click; item grid [inferred]: GoodList::LayoutItems S 00649370 not read |
| `selection/infoboxTerritoryBuilding/contBorderDist` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063a050, S 00639d30, S 0063a4b0 |  |
| `selection/infoboxTerritoryBuilding/textBorderDist` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063a050, S 00639d30, S 0063a4b0 |  |
| `selection/infoboxTerritoryBuilding/borderDist` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063a050, S 00639d30, S 0063a4b0 | BorderDist icon by zone, EmptyGood at -1 |
| `selection/infoboxTerritoryBuilding/textNumSoldiers` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063a050, S 00639d30, S 0063a4b0 | left empty as the original does (format never written) |
| `selection/infoboxTerritoryBuilding/health` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063a050, S 00639d30, S 0063a4b0 | hit point ratio |
| `selection/infoboxTerritoryBuilding/textHealth` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxMembers.cs` | S 0063a050, S 00639d30, S 0063a4b0 | %.0f%% |
| `selection/infoboxConstruction` | partial | `Selection/InfoBoxView.cs`, `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxContent.cs` | S 00639210, S 006397e0 | kind 4 icon, tooltip, bar, text, materials (12 slots), builder ported; the progress of a ship-building site from its ship; ResetAndRefresh S 00617db0 when the effective construction has no work left and no upgrade runs; missing: the selection-kind-5 branch of S 006397e0 (a selected ship under construction; no click reaches it: a ship on its slipway selects its site, S 00615a10); the original also reads textInProgress and verticalBar, which the layout lacks |
| `selection/infoboxConstruction/headline` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00639210, S 006397e0 |  |
| `selection/infoboxConstruction/picBuilding` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00639210, S 006397e0 | building icon; the building tip (kind 0, tipBuilding, S 006397e0) through the tip host |
| `selection/infoboxConstruction/separator` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00639210, S 006397e0 |  |
| `selection/infoboxConstruction/contWorkers` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00639210, S 006397e0 |  |
| `selection/infoboxConstruction/textWorkers` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00639210, S 006397e0 |  |
| `selection/infoboxConstruction/picWorker` | built | `Selection/InfoBoxMembers.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00639210, S 006397e0 | the tribe's builder, 1 of 1 with the bound builder (unit, moving, working from its slots 9 and 10), else not available; under contWorkers (ctor disassembly) |
| `selection/infoboxConstruction/contMaterial` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00639210, S 006397e0 |  |
| `selection/infoboxConstruction/textMaterial` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00639210, S 006397e0 |  |
| `selection/infoboxConstruction/listMaterial` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00639210, S 006397e0, S 0064b240, S 0064a3b0 | 12 buttons (InitWithItemCount(12, contMaterial)), 6 × 2, all shown, empty ones drawn empty; one unit per good of the site's stock, then the open requests (arrow / not available); unsorted, no counts |
| `selection/infoboxConstruction/progress` | built | `Selection/InfoBoxMembers.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00639210, S 006397e0 | ((1 − b) + (1 − a)) × 0.5 of the effective construction, or of the site's ship |
| `selection/infoboxConstruction/iconHammers` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00639210, S 006397e0 |  |
| `selection/infoboxConstruction/textProgress` | partial | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00639210, S 006397e0 | %.0f%% of the progress; the rounding of %.0f is [inferred] (half away from zero) in InfoBoxContent.Percent |
| `selection/infoboxFlag` | built | `Selection/InfoBoxView.cs`, `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxContent.cs` | S 00638850, S 00638b10 | help text flag/harbour |
| `selection/infoboxFlag/headline` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00638850, S 00638b10 |  |
| `selection/infoboxFlag/contGoods` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00638850, S 00638b10 |  |
| `selection/infoboxFlag/textGoods` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00638850, S 00638b10 |  |
| `selection/infoboxFlag/listGoods` | partial | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00638850, S 00638b10, S 0064a9b0 | 12 buttons, one per package lying on the flag, no counts; the order within a stack and which stack a package in hand belongs to are [inferred] (FlagGoods) |
| `selection/infoboxFight` | partial | `Selection/InfoBoxFight.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs`, `Selection/SelectionRules.cs`, `Selection/MenuSelection.cs` | S 00637d60, S 00637a10, S 00637cc0, S 006382e0, S 00638180, S 006156a0 | kind 7 (enemy territory building whose active fight the local player leads, S 006156a0); ctor, binding, Show, Update and PulseSoldierCount ported; closes with ResetAndRefresh(0) once the fight is gone or inactive; missing: the frame's move-in/out and zoom (see infoboxes) |
| `selection/infoboxFight/headline` | built | `Selection/SelectionLayout.cs`, `Selection/InfoBoxView.cs` | S 00631310 | the layout's !FIGHT OVERVIEW; the fight box writes no headline |
| `selection/infoboxFight/invisibleL` | built | `Selection/InfoBoxFight.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs` | S 00637d60, S 00637a10, S 00637cc0, S 006382e0, S 00638180 | left side's picture (docked left), parent of its container and name |
| `selection/infoboxFight/invisibleR` | built | `Selection/InfoBoxFight.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs` | S 00637d60, S 00637a10, S 00637cc0, S 006382e0, S 00638180 | right side's picture (docked right) |
| `selection/infoboxFight/name` | built | `Selection/InfoBoxFight.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs` | S 00637d60, S 00637a10, S 00637cc0, S 006382e0, S 00638180 | loaded by both sides: the local player's display name (Show S 00637cc0, Player_GetDisplayName S 00645da0) and the fight's defender (Update S 006382e0) |
| `selection/infoboxFight/textVS` | built | `Selection/InfoBoxFight.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs` | S 00637d60, S 00637a10, S 00637cc0, S 006382e0, S 00638180 | !versus on the box |
| `selection/infoboxFight/tactic` | partial | `Selection/InfoBoxFight.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs` | S 00637d60, S 00637a10, S 00637cc0, S 006382e0, S 00638180 | two btTactic picture buttons, hidden by every Update S 006382e0; their parent is [inferred] (a virtual create in S 00637d60): the side's picture |
| `selection/infoboxFight/container` | built | `Selection/InfoBoxFight.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs` | S 00637d60, S 00637a10, S 00637cc0, S 006382e0, S 00638180 | loaded by both sides, under the side's picture, parent of the soldier buttons |
| `selection/infoboxFight/soldier0` | partial | `Selection/InfoBoxFight.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs` | S 00637d60, S 00637a10, S 00637cc0, S 006382e0, S 00638180 | swordsmen of each side (FightSoldierList+0x1c), the defenders "?" while the start countdown runs (S 00570700); a changed count pulses (scaler 1.4 to 1.0, 0.5 s, easing 1, S 00638180, S 004d24d0); [inferred]: the caption stays in place while the button scales |
| `selection/infoboxFight/soldier1` | partial | `Selection/InfoBoxFight.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs` | S 00637d60, S 00637a10, S 00637cc0, S 006382e0, S 00638180 | bowmen of each side (FightSoldierList+0x20), as soldier0 |
| `selection/infoboxFight/flash0` | partial | `Selection/InfoBoxFight.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs`, `Sadk.Presentation/Ui/UiFlash.cs` | S 00637d60, S 00637a10, S 00637cc0, S 006382e0, S 00638180 | goodFlashIcon started by PulseSoldierCount S 00638180; parent [inferred] (a virtual create in S 00637d60): its soldier button, centred on it |
| `selection/infoboxFight/flash1` | partial | `Selection/InfoBoxFight.cs`, `Selection/InfoBoxView.cs`, `Selection/InfoBoxContent.cs`, `Sadk.Presentation/Ui/UiFlash.cs` | S 00637d60, S 00637a10, S 00637cc0, S 006382e0, S 00638180 | as flash0 |
| `selection/infoboxSacrificeSelect` | built | `Selection/InfoBoxView.cs`, `Selection/InfoBoxSacrifice.cs` | S 00637258, S 006375f0, S 00637340 | kind 8; two rows by research duration, 8 each |
| `selection/infoboxSacrificeSelect/headline` | built | `Selection/SelectionLayout.cs`, `Selection/InfoBoxView.cs` | S 00637258, S 006375f0, S 00637340 |  |
| `selection/infoboxSacrificeSelect/t_headline` | built | `Sadk.Presentation/Ui/UiElement.cs` | S 00637258, S 006375f0, S 00637340 | local template of cont0/head and cont1/head, resolved through the ancestor scope |
| `selection/infoboxSacrificeSelect/cont0` | built | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00637258, S 006375f0, S 00637340 | controltype picture: a free widget in the original too |
| `selection/infoboxSacrificeSelect/cont0/head` | built | `Sadk.Presentation/Ui/UiWidgets.cs` | S 00637258, S 006375f0, S 00637340 | label with the layout text |
| `selection/infoboxSacrificeSelect/cont0/sacrifice_0_0` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont0/sacrifice_0_1` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont0/sacrifice_0_2` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont0/sacrifice_0_3` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont0/sacrifice_0_4` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont0/sacrifice_0_5` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont0/sacrifice_0_6` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont0/sacrifice_0_7` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont1` | built | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00637258, S 006375f0, S 00637340 | controltype picture: a free widget in the original too |
| `selection/infoboxSacrificeSelect/cont1/head` | built | `Sadk.Presentation/Ui/UiWidgets.cs` | S 00637258, S 006375f0, S 00637340 | label with the layout text |
| `selection/infoboxSacrificeSelect/cont1/sacrifice_1_0` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont1/sacrifice_1_1` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont1/sacrifice_1_2` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont1/sacrifice_1_3` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont1/sacrifice_1_4` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont1/sacrifice_1_5` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont1/sacrifice_1_6` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/cont1/sacrifice_1_7` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 00637258, S 006375f0, S 00637340, S 0062f4e0, S 0062f390 | icon, enabled, question mark, fans and click (0x20024 / 0x20027) built; [inferred] in UiSacrificeButton: frame draw order, alphafan default texture, fan radius; rich tooltip tipSacrifice not built |
| `selection/infoboxSacrificeSelect/separator0` | built | `Sadk.Presentation/Ui/UiWidgets.cs` | S 00637258, S 006375f0, S 00637340 | controltype picture |
| `selection/infoboxSacrificeSelect/contBuffs` | built | `Sadk.Presentation/Ui/UiWidgets.cs` | S 00637258, S 006375f0, S 00637340 | controltype picture, empty in the layout; no code fills it [inferred: no string contBuffs in the image] |
| `selection/infoboxSacrificeRunning` | built | `Selection/InfoBoxView.cs`, `Selection/InfoBoxSacrifice.cs` | S 006369e0, S 00636d80 | kind 9; kind re-evaluated when the site state changes (S 00617db0) |
| `selection/infoboxSacrificeRunning/headline` | built | `Selection/InfoBoxView.cs`, `Selection/InfoBoxSacrifice.cs` | S 006369e0, S 00636d80 | title !SACRIFICE READY / !SACRIFICE / !PREPARING SACRIFICE |
| `selection/infoboxSacrificeRunning/contSacrifice` | built | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 006369e0, S 00636d80 |  |
| `selection/infoboxSacrificeRunning/contSacrifice/label` | built | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 006369e0, S 00636d80 | controltype label |
| `selection/infoboxSacrificeRunning/sacrifice` | partial (in progress: selection3) | `Selection/InfoBoxSacrifice.cs`, `Selection/UiSacrificeButton.cs` | S 006369e0, S 00636d80, S 0062f4e0 | button filled; parent [inferred] from its deployment: the creating call is virtual and not read; UiSacrificeButton [inferred] parts as in the select box |
| `selection/infoboxSacrificeRunning/contGoods` | built | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 006369e0, S 00636d80 |  |
| `selection/infoboxSacrificeRunning/contGoods/label` | built | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 006369e0, S 00636d80 | controltype label |
| `selection/infoboxSacrificeRunning/goods` | partial | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 006369e0, S 00636d80, S 0064a720 | 3 buttons (InitWithItemCount(3, contGoods), S 006369e0), all shown; cost goods have/need, counts blanked while running; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxSacrificeRunning/contDesc` | built | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 006369e0, S 00636d80 | hidden as in the layout; Update S 00636d80 never writes it |
| `selection/infoboxSacrificeRunning/descShort` | unused |  | S 006369e0 | not read: the constructor S 006369e0 makes no such member and no string of the name is in the image |
| `selection/infoboxSacrificeRunning/descLong` | built | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 006369e0, S 00636d80 | static layout text under contDesc; Update S 00636d80 never writes it |
| `selection/infoboxSacrificeRunning/arrow` | built | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 006369e0, S 00636d80 |  |
| `selection/infoboxSacrificeRunning/time` | built | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 006369e0, S 00636d80 | m:ss, hidden unless running |
| `selection/infoboxSacrificeRunning/progress` | built | `Selection/InfoBoxSacrifice.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 006369e0, S 00636d80 | (duration - remaining) / duration |
| `selection/infoboxProduction` | partial | `Selection/InfoBoxView.cs`, `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxContent.cs` | S 00635710, S 006350f0, S 00635c50 | kinds 0xa/0xb; S 00635c50 headline (every frame), percent, bar, no-entry layout switch, input slots (either-group expansion, LacksGood filter, sort), worker, product fans (Worker::GetWorkProgress S 0065ce80 while the first worker is in its cycle, else 1) and product1 (the product again for an output above 1, else the second product) ported; ResetAndRefresh S 00617db0 without product and planted deposit; missing: the products' rich tooltips (TooltipCache kind 2) |
| `selection/infoboxProduction/headline` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxProduction/contEntry` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 | hidden without inputs |
| `selection/infoboxProduction/textEntry` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxProduction/entryGoods` | partial | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00635710, S 006350f0, S 00635c50, S 0064a3b0 | 12 buttons (S 00635710), the first stockLimit × inputs shown, refitted and centred; sorted by CompareEntries S 00648d10; entries that compare equal keep their order [inferred]: the original's qsort is not stable |
| `selection/infoboxProduction/contWorker` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxProduction/worker` | built | `Selection/InfoBoxMembers.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00635710, S 006350f0, S 00635c50 | SetFromBuildingWorker S 006308b0: worker type, 1 of 1, unit, moving and working from the worker's slots 9 and 10; not available without one |
| `selection/infoboxProduction/textWorker` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxProduction/contProduct` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxProduction/product0` | partial | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 | AlphaFanPicture (timedGoodButton.png, fan inverted by the constructor) with the product's icon and name or the planted deposit's good with the ForesterTree icon (fan full); progress per S 00635c50; a lone product centred; the good tip (kind 2, tipGood) through the tip host |
| `selection/infoboxProduction/product1` | partial | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 | the product again when slot 0 makes more than one unit, else the second product, else hidden; fan progress as product0; the good tip (kind 2, tipGood) through the tip host |
| `selection/infoboxProduction/textProduct` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxProduction/percent` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 | truncated productivity, noEntryPercentPos without inputs |
| `selection/infoboxProduction/productivity` | built | `Selection/InfoBoxMembers.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00635710, S 006350f0, S 00635c50 | bar = productivity × 100 × 0.01 |
| `selection/infoboxProduction/miniIcon` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxCreateBuilding` | partial | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs`, `BuildMode/BuildMenuModel.cs`, `BuildMode/BuildController.cs` | S 00634db0, S 006343f0, S 006340b0, S 00634160, S 00634a90 | RebuildBuildingButtons S 00634db0 (enable by filter and lock, empty tabs hidden, tab by the filter highest bit, EnsureEnabledTabSelected), LayoutBuildingButtons S 006343f0 (single wrap), UpdateHelpText S 00634a90 (HelpKey matches it exactly; its [inferred] tag can go) ported; missing: the tab page fade (template tabControl fadetime 0.3, S 004bad00) and the frame move-in/zoom (see infoboxes) |
| `selection/infoboxCreateBuilding/headline` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0 |  |
| `selection/infoboxCreateBuilding/buildingButton` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 0064b610, S 00634db0, S 006343f0, S 006340b0 | hover, pressed and marked pictures copied as S 006343f0 does, icon, the building tip (kind 0, tipBuilding, S 0064b610) through the tip host, SetEnabled and disabled colour, choice S 006340b0 ported; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxCreateBuilding/tabControl` | partial | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0, S 004bad00 | captions, pictures, defaultTab, packing S 004ba3f0 ported; missing: the page fade over fadetime 0.3 (template tabControl) read by TabControl::LoadFromXml S 004bad00 |
| `selection/infoboxCreateBuilding/tabControl/tabButton0` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0, S 004bad00 | caption from the layout at the tab button's caption point (style 12, the template's text offset; Button::LayoutCaption S 004afa10), active/inactive pictures; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxCreateBuilding/tabControl/tabButton1` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0, S 004bad00 | caption from the layout at the tab button's caption point (style 12, the template's text offset; Button::LayoutCaption S 004afa10), active/inactive pictures; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxCreateBuilding/tabControl/tabButton2` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0, S 004bad00 | caption from the layout at the tab button's caption point (style 12, the template's text offset; Button::LayoutCaption S 004afa10), active/inactive pictures; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxCreateBuilding/tabControl/tabButton3` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0, S 004bad00 | caption from the layout at the tab button's caption point (style 12, the template's text offset; Button::LayoutCaption S 004afa10), active/inactive pictures; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxCreateBuilding/tabControl/tabButton4` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0, S 004bad00 | caption from the layout at the tab button's caption point (style 12, the template's text offset; Button::LayoutCaption S 004afa10), active/inactive pictures; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxCreateBuilding/tabControl/tab0` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0 | page with the tab building buttons |
| `selection/infoboxCreateBuilding/tabControl/tab1` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0 | page with the tab building buttons |
| `selection/infoboxCreateBuilding/tabControl/tab2` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0 | page with the tab building buttons |
| `selection/infoboxCreateBuilding/tabControl/tab3` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0 | page with the tab building buttons |
| `selection/infoboxCreateBuilding/tabControl/tab4` | built | `BuildMode/BuildMenuLayout.cs`, `BuildMode/BuildMenuView.cs` | S 00634db0, S 006343f0, S 006340b0 | page with the tab building buttons |
| `selection/infoboxDepot` | partial | `Selection/InfoBoxView.cs`, `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxContent.cs` | S 00633460, S 00632d50, S 00633b60, S 00632e40 | goods tab and castle soldier tab (shown for a type that is a store, a barracks and a territory building, S 00633b60) built; a click on any good button sends 0x2001E (S 00632e40), after the mods' extensions (`InfoBoxes.Extend`, `DepotBoxPart.ClickGood`); missing: goods ([inferred] +N) |
| `selection/infoboxDepot/tab` | built | `Selection/InfoBoxMembers.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00633460, S 00632d50, S 00633b60, S 00632e40, S 004bad00, S 004b9f60 | UiTabs from the layout (count, pictures, defaultTab); the pages fade over fadetime 0.3 (ApplyTabState S 004b9f60); the store's page 0 chosen by SelectTab (S 004ba0e0) fades as well |
| `selection/infoboxDepot/tab/tabButton0` | built | `Sadk.Presentation/Ui/UiWidgets.cs` | S 00633460, S 00632d50, S 00633b60, S 00632e40 | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxDepot/tab/tabButton1` | built | `Selection/InfoBoxMembers.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00633460, S 00632d50, S 00633b60, S 00632e40 | shown for a castle (property bytes +0x54, +0xf1, +0xf5), else hidden and page 0 chosen (S 00633b60); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `selection/infoboxDepot/tab/tab0` | built | `Sadk.Presentation/Ui/UiWidgets.cs` | S 00633460, S 00632d50, S 00633b60, S 00632e40 |  |
| `selection/infoboxDepot/tab/tab1` | built | `Sadk.Presentation/Ui/UiWidgets.cs`, `Selection/InfoBoxMembers.cs` | S 00633460, S 00632d50, S 00633b60, S 00632e40 | holds soldiers0/1 and their labels |
| `selection/infoboxDepot/tab/tab2` | unused |  | S 004bad00 | count=2: TabControl::LoadFromXml S 004bad00 reads tab0..tab<count-1> only |
| `selection/infoboxDepot/goods` | partial | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00633460, S 00632d50, S 00633b60, S 00632e40, S 0064a150 | 22 buttons (InitWithItemCount(0x16), S 00633460), cleared and written from the first free one (append), the empty ones drawn empty; tribe wares with stock, +N, accept-flag arrow, the second carrier's good with the store's carriers; click sends 0x2001E; the +N (NeedGoods::CountRequestedByAssignment) is [inferred]: not read |
| `selection/infoboxDepot/settlers` | unused |  | S 00632d50 | not read: LoadFromXml S 00632d50 binds tab, goods, soldiers, soldiers0/1, textSoldiers0/1 only |
| `selection/infoboxDepot/soldiers` | built | `Selection/InfoBoxMembers.cs` | S 00632d50 | shared style loaded into soldiers0/1 before their own element (LoadFromXml S 00632d50) |
| `selection/infoboxDepot/soldiers0` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00633460, S 00632d50, S 00633b60, S 00632e40, S 00566380 | 3 buttons, counts on; per level (SoldierLevelRange ascending) the soldier good with store stock + present soldiers of that level and kind (S 00566380), + the soldiers on their way (the home settlers at Building+0x108, S 0053d840); arrows from the good flags; a click sends 0x2001E |
| `selection/infoboxDepot/soldiers1` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00633460, S 00632d50, S 00633b60, S 00632e40, S 00566380 | as soldiers0 for the bow soldiers |
| `selection/infoboxDepot/textSoldiers0` | built | `Selection/InfoBoxMembers.cs` | S 00633460, S 00632d50 | label under soldiers0 |
| `selection/infoboxDepot/textSoldiers1` | built | `Selection/InfoBoxMembers.cs` | S 00633460, S 00632d50 | label under soldiers1 |
| `selection/infoboxCatapult` | partial | `Selection/InfoBoxView.cs`, `Selection/InfoBoxCatapult.cs`, `Selection/SelectionRules.cs`, `Selection/MenuSelection.cs` | S 00632500, S 00632060, S 006329f0, S 006167b0 | ctor S 00632500 (parents from its disassembly), LoadFromXml S 00632060 and Update S 006329f0 ported: headline, health bar and percent, stones, worker, target picture, ResetAndRefresh S 00617db0 when the type is no catapult; missing: see target ([inferred] drawing of the bound picture) and the frame's move-in/out and zoom (see infoboxes) |
| `selection/infoboxCatapult/target` | partial | `Selection/InfoBoxCatapult.cs` | S 00632500, S 00632060, S 006329f0, S 0068cae0 | the building on the target cell (Catapult+0x08, FindBuildingAtOrNearest S 00558890) drawn once into a 128 × 128 SubViewport (RenderObjectPreview S 0068cae0, the selection picture's camera rule) when it changes; out of the map the layout's picture again; how Shape::BindTexture S 004a86d0 draws the bound picture inside the border=16 nine-slice is [inferred] |
| `selection/infoboxCatapult/separator` | built | `Selection/InfoBoxCatapult.cs` | S 00632500, S 00632060 |  |
| `selection/infoboxCatapult/textTarget` | built | `Selection/InfoBoxCatapult.cs` | S 00632500, S 00632060 | label under target; no code writes it |
| `selection/infoboxCatapult/textOwner` | built | `Selection/InfoBoxCatapult.cs` | S 00632500, S 00632060 | label under target; no code writes it (the layout gives it !TARGET too) |
| `selection/infoboxCatapult/contStones` | built | `Selection/InfoBoxCatapult.cs` | S 00632500, S 00632060 |  |
| `selection/infoboxCatapult/textStones` | built | `Selection/InfoBoxCatapult.cs` | S 00632500, S 00632060 |  |
| `selection/infoboxCatapult/stones` | built | `Selection/InfoBoxCatapult.cs`, `Selection/InfoBoxMembers.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00632500, S 00632060, S 006329f0, S 0064a3b0 | 12 buttons from the constructor, 4 by the layout's count, all shown (empty ones drawn empty); one unit per good of the merged input and output stock, then the open requests (arrow / not available); unsorted, no counts |
| `selection/infoboxCatapult/contWorker` | built | `Selection/InfoBoxCatapult.cs` | S 00632500, S 00632060 |  |
| `selection/infoboxCatapult/worker` | built | `Selection/InfoBoxCatapult.cs`, `Selection/InfoBoxContent.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00632500, S 006329f0, S 006308b0 | SetFromBuildingWorker S 006308b0: worker type, 1 of 1, unit, moving and working from the worker's slots 9 and 10; not available without one |
| `selection/infoboxCatapult/textWorker` | built | `Selection/InfoBoxCatapult.cs` | S 00632500, S 00632060 |  |
| `selection/infoboxCatapult/percent` | built | `Selection/InfoBoxCatapult.cs` | S 00632500, S 006329f0 | health ratio × 100.0 (double) truncated, then % |
| `selection/infoboxCatapult/health` | built | `Selection/InfoBoxCatapult.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00632500, S 006329f0 | Hitpoints::GetRatio S 0055b850 |
| `selection/infoboxCatapult/miniIcon` | built | `Selection/InfoBoxCatapult.cs` | S 00632500, S 00632060 |  |
| `selection/infoboxMine` | partial | `Selection/InfoBoxView.cs`, `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxContent.cs` | S 00635710, S 006350f0, S 00635c50 | kind 0xf (mines whose owner needs food); S 00635c50 as the production box (headline every frame, percent, bar, no-entry switch, either-group inputs, sort, worker, product fans and product1); missing: the products' rich tooltips (TooltipCache kind 2) |
| `selection/infoboxMine/headline` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxMine/contEntry` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 | hidden without inputs |
| `selection/infoboxMine/textEntry` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxMine/entryGoods` | partial | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00635710, S 006350f0, S 00635c50, S 0064a3b0 | 12 buttons (S 00635710), the first stockLimit × inputs shown (Bavarian gold: 2 entries), refitted and centred; sorted by CompareEntries S 00648d10; entries that compare equal keep their order [inferred]: the original's qsort is not stable |
| `selection/infoboxMine/contWorker` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxMine/worker` | built | `Selection/InfoBoxMembers.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00635710, S 006350f0, S 00635c50 | SetFromBuildingWorker S 006308b0: worker type, 1 of 1, unit, moving and working from the worker's slots 9 and 10; not available without one |
| `selection/infoboxMine/textWorker` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxMine/contProduct` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxMine/product0` | partial | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 | AlphaFanPicture (timedGoodButton.png, fan inverted) with the product's icon and name; progress per S 00635c50; a lone product centred; missing: the rich tooltip (TooltipCache kind 2) |
| `selection/infoboxMine/product1` | partial | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 | the product again when slot 0 makes more than one unit, else the second product, else hidden; missing: the rich tooltip (TooltipCache kind 2) |
| `selection/infoboxMine/textProduct` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxMine/percent` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 | truncated productivity, noEntryPercentPos without inputs |
| `selection/infoboxMine/productivity` | built | `Selection/InfoBoxMembers.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00635710, S 006350f0, S 00635c50 | bar = productivity × 100 × 0.01 |
| `selection/infoboxMine/miniIcon` | built | `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxBuildings.cs` | S 00635710, S 006350f0, S 00635c50 |  |
| `selection/infoboxBuildingDefault` | built | `Selection/InfoBoxView.cs`, `Selection/InfoBoxMembers.cs`, `Selection/InfoBoxContent.cs` | S 00631ed0, S 00631d80 | kinds 0x10/0x11 |
| `selection/infoboxBuildingDefault/contWorker` | built | `Selection/InfoBoxMembers.cs` | S 00631ed0, S 00631d80 |  |
| `selection/infoboxBuildingDefault/worker` | partial | `Selection/InfoBoxMembers.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00631ed0, S 00631d80 | worker filled; parent [inferred] from its deployment: the creating call is virtual and not read |
| `selection/infoboxBuildingDefault/textWorker` | built | `Selection/InfoBoxMembers.cs` | S 00631ed0, S 00631d80 |  |
| `selection/infoboxStreet` | built | `Selection/SelectionLayout.cs`, `Selection/InfoBoxView.cs`, `Selection/ActionPanelRules.cs` | S 006167b0 | frame only, as the original; focusedActionButton read |
| `selection/infoboxCreateFlag` | built | `Selection/SelectionLayout.cs`, `Selection/InfoBoxView.cs`, `Selection/ActionPanelRules.cs` | S 006167b0 | frame only, as the original; focusedActionButton read |
| `overlayPanel` | partial | `InfoMaps/InfoOverlayPanel.cs`, `InfoMaps/BuildingOverlayView.cs`, `InfoMaps/SoldierOverlayView.cs`, `InfoMaps/FightOverlayView.cs` | S 0061fc60, S 0061f980, S 0061f770, S 0061f830, S 0063d870 | building, soldier and fight overlays, layers and fades built; [inferred] the panel's place under every HUD widget and the overlays' draw order (creation order) |
| `overlayPanel/alphaPlane` | missing |  | S 0061fc60, S 0061f920 | left out on purpose: the shipped node has no shape, so it draws nothing in the original either |
| `overlayPanel/overlay` | unused |  |  | no class reads a child named overlay (the only string overlay in the image is read by AnimGraph::ParseXml S 0050fe30), no controltype, and templates.xml has no template overlay |
| `pause` | built | `PausePanel.cs`, `CurrentMatch.cs`, `Audio/MatchAudio.cs` | S 005ea9b0, S 005ecaf0 | fades 1.0 s in and out (smootherstep), the dim, the band and the text together (SetOpacity S 004a0630, recursive), brought to front, hover and focus released; Sound_PauseAll / Sound_ResumeAll of SetPaused S 005ea9b0 (effects, emitters and voice pause, music and interface sounds play on; Audio/MatchAudio.cs) |
| `pause/bar` | built | `PausePanel.cs` | S 005ea9b0, S 005ecaf0 | the band, as wide as the setting pauseBar says: the whole screen (FullWidth, the default, the remake's) or the layout's 2048 × 43 centred (Original) |
| `pause/bar/text` | built | `PausePanel.cs` | S 005ecaf0, S 004b1d90, S 004b43c0 | !Pause pulsing between 0.7 and 1.0 once a second (AnimationAlphaPulse attached by Game::LoadFromXml S 005ecaf0); its alpha is the panel's fade × the pulse (Label::SetAlpha S 004b1d90 writes the text colour's alpha, Text::Draw S 004b43c0 multiplies it with the opacity); centred both ways on the band's centre (Text::Draw S 004b43c0) |
| `sacrificestartedeffect` | partial | `Hud/Sacrifices/SacrificeStartedEffect.cs`, `Hud/Sacrifices/SacrificeWidgets.cs` | S 005eae20, S 005eb2e0, S 005d9550 | full-screen frame shown at alpha 1 and faded out linearly over 1.1 s when a sacrifice of or against the local player starts (Game::OnSacrificeStarted S 005eae20) or Lua menu.showSacrificeEffect (S 005d9550); [inferred]: it does not play for the sacrifices a load starts again |
| `sacrificetargetpanel` | built | Hud/SacrificeTargetPanel.cs, Hud/Widgets/PanelWidgets.cs, MatchMode.cs | S 00627210, S 00626ea0, S 00626c20, S 00626d60 | opened by action 22 of a sacrifice aimed at other players: one entry per active, listed, enemy player still playing, in its colour; the column centred on the cursor; a click sends 0x20026 and fades out; Esc fades out |
| `sacrificetargetpanel/entry` | built | Hud/SacrificeTargetPanel.cs | S 00627210, S 00626ea0, S 004af080 | cloned per target: the player's name in the player's colour (Subline_Garamond), stacked from the top; no mapping of its own, so only the hover picture shows |
| `messages` | partial | `Messages/MessageListView.cs`, `Messages/MessageStore.cs` | S 005f86a0, S 005f8fa0, S 005f75a0, S 005f8b90, S 005f73e0, S 005c1900, S 005c2520 | rows made in code as in the original, filters, scroll index, alpha, clicks, expiry, pulse, the list saved with the game and restored on load; a network match's session notices as letters (type 8): joins, leaves, the kick and the checksum letters (`nMenu::Game::ShowCommMessageAsLetter` S 005eb120, `Messages/SessionLetters.cs`); the sounds uiMessage1 (type 1) / uiMessage0 of a new message (PollNewMessages S 005f73e0), uiRemove of a right click, uiClick1 of a row icon's left click (Icon::OnMouseButton0Up S 004ce980); missing: the hovered flag (+0x42e9, set over a slot or a scroll button by Messages::Update S 005f86a0) that keeps the world hover tooltip off (Game::Update S 005efea0) |
| `messages/last` | partial | `Messages/MessageListView.cs` | S 005f86a0, S 005f8fa0 | jumps to the newest and sticks; hidden in the shipped layout; its code tooltip !Jump to last one. (InitAndAttachToParent S 005f8fa0) is missing |
| `messages/up` | partial | `Messages/MessageListView.cs` | S 005f86a0, S 005f8fa0 | one step per click: the original repeats every 0.05 s while the button is held (Messages::Update S 005f86a0); the code tooltips !Scroll up. / !Scroll down. (S 005f8fa0) are missing; whether the layout place or the code place (10, 35) / (10, 60) holds is [TODO] (ingame-ui.md §3.8.5) |
| `messages/down` | partial | `Messages/MessageListView.cs` | S 005f86a0, S 005f8fa0 | one step per click: the original repeats every 0.05 s while the button is held (Messages::Update S 005f86a0); the code tooltips !Scroll up. / !Scroll down. (S 005f8fa0) are missing; whether the layout place or the code place (10, 35) / (10, 60) holds is [TODO] (ingame-ui.md §3.8.5) |
| `questlog` | partial | Hud/QuestLog.cs, Hud/Widgets/PanelWidgets.cs | S 005ea3e0, S 005eb850 | shown and hidden by btQuests, Esc closes; Difficulty<N> of Player +0xec; missing: the reader of questsXOffset (+0x2ec0) was not found |
| `questlog/t_v` | built | `Hud/QuestLog.cs` | S 005e9c90 | local templates of iconFinished / iconFailed, read by QuestLogPanel.Icon |
| `questlog/t_x` | built | `Hud/QuestLog.cs` | S 005e9c90 | local templates of iconFinished / iconFailed, read by QuestLogPanel.Icon |
| `questlog/lbHeadline` | built | `Hud/Widgets/PanelWidgets.cs`, `Hud/QuestLog.cs` |  | static labels from the layout |
| `questlog/lbQuests` | built | `Hud/Widgets/PanelWidgets.cs`, `Hud/QuestLog.cs` |  | static labels from the layout |
| `questlog/lbStatus` | built | `Hud/Widgets/PanelWidgets.cs`, `Hud/QuestLog.cs` |  | static labels from the layout |
| `questlog/lbDesc` | built | `Hud/Widgets/PanelWidgets.cs`, `Hud/QuestLog.cs` |  | static labels from the layout |
| `questlog/descslider` | partial | Sadk.Presentation/Ui/UiSliderEx.cs, Hud/QuestLog.cs | S 005ea3e0 | a SliderEx (Sadk.Presentation/Ui/UiSliderEx.cs: SnapCount 1 from ChatScrollbar, disabled by the layout); its <throttle visible="false"> does not name the member Throttle (FindChild S 006e7980 is case-sensitive), so the throttle shows at the top; missing: the description's scrolling (S 005ea3b0); [inferred] whether a press on the throttle picture reaches the slider |
| `questlog/closeButton` | built | Hud/QuestLog.cs | S 005eb850 | closes the log; hotkey Esc (27) |
| `questlog/questlist` | built | Hud/QuestLog.cs, Sadk.Presentation/Ui/UiChoices.cs | S 005ea100, S 004b8880 | a ListBox2 (Panels/UiList: LayoutItems S 004b8880, Update S 004b8590, the wheel S 004b80e0 / S 004aed50); RebuildList S 005ea100 only on Show S 005ea3a0 and at load: header items (!MAIN QUESTS / !SUB QUESTS, Subline_Garamond, not selectable) wherever the raw kind changes, a questitemtemplate clone per visible quest in the MSVC sort's order (S 005e9bc0: kind 0 first, then the unsigned start tick), the slider enabled while the list has a count; QuestLog::Update S 005e9ef0 refills the listed rows every frame (S 005e9e80, S 005e9c90) |
| `questlog/questlist/slider` | partial | Sadk.Presentation/Ui/UiSliderEx.cs, Hud/QuestLog.cs | S 005ea100 | a SliderEx (Sadk.Presentation/Ui/UiSliderEx.cs: SetValue S 004b92f0, SetCount S 004b9350, StepValue S 004b9270, the arrows S 004b9640, the wheel S 004b93a0, the held press S 004b9400 / S 004b9890, the throttle S 004b9a40 / S 004b9bb0) stepping the list by rows, enabled by RebuildList; [inferred] whether a press on the throttle picture reaches the slider |
| `questlog/questitemtemplate` | built | Hud/QuestLog.cs, Sadk.Presentation/Ui/UiButtonMappings.cs | S 005e9c90, S 005e9f40, S 004af080 | a check button per quest: no mapping of its own, so nothing shows idle or pressed (the zero rectangle, never its shape's opaque ui_menus 10 10 11 11), the hover picture while hovered, the marked one while marked (also hovered); the title red / green / white, the finished or failed icon; a click marks it and shows <title>_desc |
| `questlog/questitemtemplate/name` | built | `Hud/QuestLog.cs` | S 005e9c90 | localised title, red failed / green finished / else white (QuestLog_FillQuestItem S 005e9c90, checked whole) |
| `questlog/questitemtemplate/iconFinished` | built | `Hud/QuestLog.cs` | S 005e9c90 | placed by constants in code equal to the element's deployment (right, -3, y 2), not read from it |
| `questlog/questitemtemplate/iconFailed` | built | `Hud/QuestLog.cs` | S 005e9c90 | placed by constants in code equal to the element's deployment (right, -3, y 2), not read from it |
| `questlog/description` | built | `Hud/QuestLog.cs` | S 005e9f40 | <title>_desc of the selected row, localised (ShowQuestDescription S 005e9f40, checked whole) |
| `questlog/Difficulty` | built | Hud/QuestLog.cs | S 005ea3e0 | the template of Difficulty0..3 |
| `questlog/Difficulty0` | built | Hud/QuestLog.cs | S 005ea3e0 | shown when the local player's Player +0xec is 0 |
| `questlog/Difficulty1` | built | Hud/QuestLog.cs | S 005ea3e0 | shown when the local player's Player +0xec is 1 |
| `questlog/Difficulty2` | built | Hud/QuestLog.cs | S 005ea3e0 | shown when the local player's Player +0xec is 2 |
| `questlog/Difficulty3` | built | Hud/QuestLog.cs | S 005ea3e0 | shown when the local player's Player +0xec is 3 |
| `tutorial/*` | built | `Hud/TutorialPanel.cs` | S 005daa30, S 005fac20, S 005fa100, S 005f97d0, S 005f9c80, S 005f9aa0, S 005f9720 | the tutorial panel (nMenu::Tutorial): `menu.addTutorialPage` pages (key, key_desc), the newest shown when hidden (0.2 s fade, the chat's input closed), lbHeadline / lbText in the clipping outputRect scrolled by slider (0..9 over the overflow), btPrev / btNext, btNext's pulse (2 → 1 over 0.2 s), a right click fades it out; Enter does not open the chat while it is shown. [inferred] IsVisible is true while it fades out |
| `cutsceneDebug/*` | dev-only |  | S 005da8a0 | hidden in the layout; the only code naming it is LuaMenu_AddCutsceneDebugName S 005da8a0, which adds rows and never shows it; its only script caller dbg_addCinematics (mapTools/quests.lua) is called by no shipped script |

### menuIngameSettings.xml

The in-game settings panel `nMenu::IngameSettingsPanel` (`btSettings`, key L; ingame-ui.md §3.8.2, hud-panels.md). 53 built, 1 partial, 1 unused.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `t_slidersublabel` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | local template of the sliders' min / max labels (through t_slidersublabelmin / max) |
| `closeButton` | built | `Panels/IngameSettingsPanel.cs` | S 0060e390, S 0060e440, S 005eaf00 | closes the panel with the dialog close (a linear fade out over 0.2 s, S 0060e390; Esc); each opening starts afresh as the original's new panel does (OpenIngameSettingsPanel S 005eaf00, OnXmlLoaded S 00621480); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `tab` | built | `Panels/IngameSettingsPanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00621480, S 004bad00, S 004b9f60 | each opening starts on defaultTab at once (OnXmlLoaded S 00621480, LoadFromXml with the fade time 0); a click fades the old page out and the new one in over the template's fadetime 0.3 (ApplyTabState S 004b9f60) |
| `tab/tab0` | built | `Panels/IngameSettingsPanel.cs` | S 00621480 | holds contSettings |
| `tab/tab1` | built | `Panels/IngameSettingsPanel.cs` | S 00621480 | holds the priority list and contGoodSpreading |
| `tab/tab1/contGoodPriority` | built | `Panels/IngameSettingsPanel.cs` | S 00620460 | static frame and headline |
| `tab/tab1/contGoodPriority/headline` | built | `Panels/IngameSettingsPanel.cs` | S 00620460 | static frame and headline |
| `tab/tab1/contGoodPriority/container` | built | `Panels/IngameSettingsPanel.cs` | S 00620460 | static frame and headline |
| `tab/tab1/contGoodPriority/container/container` | built | `Panels/IngameSettingsPanel.cs` | S 00620460 | static frame and headline |
| `tab/tab1/contGoodPriority/container/container/slots/*` | built | `Panels/IngameSettingsPanel.cs` | S 00620460 | the 19 rank slots goodprioslot0..18 of the local copy (not-used picture, name tooltip; RefreshGoodSlots S 00620460), pick-up and drop (OnButtonClick S 00620970, CommitSlotDrag S 00620580, right click S 00620d60), their local template t_slot, and dragslot following the cursor (Update S 00620c70); the sound uiCancel of CancelSlotDrag S 00620c90 |
| `tab/tab1/contGoodPriority/container/hp` | built | `Panels/IngameSettingsPanel.cs` |  | static labels in Body_Arial (the vector interface font draws it in Liberation Sans after the original's gold-edged, shadowed Arial glyphs: theme BodyArial) |
| `tab/tab1/contGoodPriority/container/lp` | built | `Panels/IngameSettingsPanel.cs` |  | static labels in Body_Arial (the vector interface font draws it in Liberation Sans after the original's gold-edged, shadowed Arial glyphs: theme BodyArial) |
| `tab/tab1/btConfirm` | built | `Panels/IngameSettingsPanel.cs` | S 00620970, S 0060e390 | sends 0x20013, 0x20014, 0x20015, 0x20021, 0x20011 in that order (OnButtonClick S 00620970), then the panel fades out over 0.2 s (S 0060e390); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `tab/tabButton0` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `tab/tabButton1` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `contSettings` | built | `Panels/IngameSettingsPanel.cs` | S 00621480 | on tab page 0; the remake marks this [inferred], OnXmlLoaded S 00621480 attaches the MilitaryPanel to tab0 and loads contSettings into it |
| `contSettings/t_slidersublabelmin` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | local templates of the four sliders, resolved through the ancestors (UiTemplates) |
| `contSettings/t_slidersublabelmax` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | local templates of the four sliders, resolved through the ancestors (UiTemplates) |
| `contSettings/t_slider` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | local templates of the four sliders, resolved through the ancestors (UiTemplates) |
| `contSettings/t_slider/min` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | local templates of the four sliders, resolved through the ancestors (UiTemplates) |
| `contSettings/t_slider/max` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | local templates of the four sliders, resolved through the ancestors (UiTemplates) |
| `contSettings/t_sliderheadline` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | local templates of the four sliders, resolved through the ancestors (UiTemplates) |
| `contSettings/t_slot` | unused |  |  | empty local template no element under contSettings uses (the priority slots resolve t_slot under slots); no string t_slot in the image |
| `contSettings/contSpreadingBright/*` | built | `Panels/IngameSettingsPanel.cs` | S 00621480, S 00620970 | garrison sliders near / medium / far and the defence slider, set from the local player on opening |
| `contSettings/contDefense/*` | built | `Panels/IngameSettingsPanel.cs` | S 00621480, S 00620970 | garrison sliders near / medium / far and the defence slider, set from the local player on opening |
| `contSettings/contDiplomacyBright` | built | `Panels/IngameSettingsPanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00 | frame of the diplomacy view |
| `contSettings/contDiplomacyBright/contDiplomacy` | built | `Panels/IngameSettingsPanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00 | frame of the diplomacy view |
| `contSettings/contDiplomacyBright/contDiplomacy/headline` | built | `Panels/IngameSettingsPanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00 | frame of the diplomacy view |
| `contSettings/contDiplomacyBright/contDiplomacy/t_shapeAlly` | built | `Panels/IngameSettingsPanel.cs`, `Panels/SettingsModel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00, S 00641ab0 | local template of the diplomacy rows contPlayers/player0..5, filled every frame (MilitaryPanel::UpdatePlayerRow S 00641ab0); the avatar `Avatars/AvatarView.cs`, chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `contSettings/contDiplomacyBright/contDiplomacy/t_shapeEnemy` | built | `Panels/IngameSettingsPanel.cs`, `Panels/SettingsModel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00, S 00641ab0 | local template of the diplomacy rows contPlayers/player0..5, filled every frame (MilitaryPanel::UpdatePlayerRow S 00641ab0); the avatar `Avatars/AvatarView.cs`, chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `contSettings/contDiplomacyBright/contDiplomacy/t_picAlly` | built | `Panels/IngameSettingsPanel.cs`, `Panels/SettingsModel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00, S 00641ab0 | local template of the diplomacy rows contPlayers/player0..5, filled every frame (MilitaryPanel::UpdatePlayerRow S 00641ab0); the avatar `Avatars/AvatarView.cs`, chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `contSettings/contDiplomacyBright/contDiplomacy/t_picEnemy` | built | `Panels/IngameSettingsPanel.cs`, `Panels/SettingsModel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00, S 00641ab0 | local template of the diplomacy rows contPlayers/player0..5, filled every frame (MilitaryPanel::UpdatePlayerRow S 00641ab0); the avatar `Avatars/AvatarView.cs`, chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `contSettings/contDiplomacyBright/contDiplomacy/t_playername` | built | `Panels/IngameSettingsPanel.cs`, `Panels/SettingsModel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00, S 00641ab0 | local template of the diplomacy rows contPlayers/player0..5, filled every frame (MilitaryPanel::UpdatePlayerRow S 00641ab0); the avatar `Avatars/AvatarView.cs`, chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `contSettings/contDiplomacyBright/contDiplomacy/t_playerstate` | built | `Panels/IngameSettingsPanel.cs`, `Panels/SettingsModel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00, S 00641ab0 | local template of the diplomacy rows contPlayers/player0..5, filled every frame (MilitaryPanel::UpdatePlayerRow S 00641ab0); the avatar `Avatars/AvatarView.cs`, chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `contSettings/contDiplomacyBright/contDiplomacy/t_empty` | built | `Panels/IngameSettingsPanel.cs`, `Panels/SettingsModel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00, S 00641ab0 | local template of the diplomacy rows contPlayers/player0..5, filled every frame (MilitaryPanel::UpdatePlayerRow S 00641ab0); the avatar `Avatars/AvatarView.cs`, chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `contSettings/contDiplomacyBright/contDiplomacy/t_avatar` | built | `Panels/IngameSettingsPanel.cs`, `Panels/SettingsModel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00, S 00641ab0 | local template of the diplomacy rows contPlayers/player0..5, filled every frame (MilitaryPanel::UpdatePlayerRow S 00641ab0); the avatar `Avatars/AvatarView.cs`, chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `contSettings/contDiplomacyBright/contDiplomacy/contPlayers/*` | built | `Panels/IngameSettingsPanel.cs`, `Panels/SettingsModel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00641d00, S 00641a60, S 00641ab0, S 00645da0, S 00611320 | rows player0..5 bound by MilitaryPanel::LoadFromXml S 00641d00 and filled every frame (S 00641a60), and the remake's `player6`, `player7` with the slider `contDiplomacy/playerScroll` (core.game's patch `patches/diplomacy-players.xml`: the original's row continued 134 pixels on; a match of seven or eight players scrolls the rows a row at a time, `Panels/PlayerCardStrip.cs`; "Player listings" above): lbEmpty, or the ally or the enemy shape, the name (Player_GetDisplayName S 00645da0) in the player's UI colour (iconconfig.xml PlayerColors, S 00611320) and !FRIENDLY / !ENEMY in their colours, for an active, listed, spotted player (UpdatePlayerRow S 00641ab0); the avatar `Avatars/AvatarView.cs` (InGameAvatar S 0068c490), chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`); a network human's own avatar (`slot_<n>`, `.avo`) is not drawn: [TODO] S 0068bf30 (scope: multiplayer) |
| `contSettings/btConfirm` | built | `Panels/IngameSettingsPanel.cs` | S 00620970, S 0060e390 | sends 0x20013, 0x20014, 0x20015, 0x20021, 0x20011 in that order (OnButtonClick S 00620970), then the panel fades out over 0.2 s (S 0060e390); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `contGoodSpreading` | built | `Panels/IngameSettingsPanel.cs` | S 00621480, S 006410e0, S 006413c0 | on tab page 1 (GoodArrangementPanel) |
| `contGoodSpreading/headline` | built | `Panels/IngameSettingsPanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` |  |  |
| `contGoodSpreading/container` | built | `Panels/IngameSettingsPanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` |  |  |
| `contGoodSpreading/container/t` | built | `Panels/IngameSettingsPanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` |  | static label in Body_Arial (the vector interface font draws it in Liberation Sans after the original's gold-edged, shadowed Arial glyphs: theme BodyArial) |
| `contGoodSpreading/container/waregroup0` | built | `Panels/IngameSettingsPanel.cs` | S 006413c0, S 00641570 | groups with more than one unlocked entry, marked on click; the good tip (kind 2, tipGood) through the tip host (GoodButton::SetEntry S 00630530) |
| `contGoodSpreading/container/waregroup1` | built | `Panels/IngameSettingsPanel.cs` | S 006413c0, S 00641570 | groups with more than one unlocked entry, marked on click; the good tip (kind 2, tipGood) through the tip host (GoodButton::SetEntry S 00630530) |
| `contGoodSpreading/container/waregroup2` | built | `Panels/IngameSettingsPanel.cs` | S 006413c0, S 00641570 | groups with more than one unlocked entry, marked on click; the good tip (kind 2, tipGood) through the tip host (GoodButton::SetEntry S 00630530) |
| `contGoodSpreading/container/waregroup3` | built | `Panels/IngameSettingsPanel.cs` | S 006413c0, S 00641570 | groups with more than one unlocked entry, marked on click; the good tip (kind 2, tipGood) through the tip host (GoodButton::SetEntry S 00630530) |
| `contGoodSpreading/container/waregroup4` | built | `Panels/IngameSettingsPanel.cs` | S 006413c0, S 00641570 | groups with more than one unlocked entry, marked on click; the good tip (kind 2, tipGood) through the tip host (GoodButton::SetEntry S 00630530) |
| `contGoodSpreading/container/waregroup5` | built | `Panels/IngameSettingsPanel.cs` | S 006413c0, S 00641570 | groups with more than one unlocked entry, marked on click; the good tip (kind 2, tipGood) through the tip host (GoodButton::SetEntry S 00630530) |
| `contGoodSpreading/container/waregroup6` | built | `Panels/IngameSettingsPanel.cs` | S 006413c0, S 00641570 | groups with more than one unlocked entry, marked on click; the good tip (kind 2, tipGood) through the tip host (GoodButton::SetEntry S 00630530) |
| `contGoodSpreading/container/waregroup7` | built | `Panels/IngameSettingsPanel.cs` | S 006413c0, S 00641570 | groups with more than one unlocked entry, marked on click; the good tip (kind 2, tipGood) through the tip host (GoodButton::SetEntry S 00630530) |
| `contGoodSpreading/container/waregroup8` | built | `Panels/IngameSettingsPanel.cs` | S 006413c0, S 00641570 | groups with more than one unlocked entry, marked on click; the good tip (kind 2, tipGood) through the tip host (GoodButton::SetEntry S 00630530) |
| `contGoodSpreading/container/waregroup9` | built | `Panels/IngameSettingsPanel.cs` | S 006413c0, S 00641570 | groups with more than one unlocked entry, marked on click; the good tip (kind 2, tipGood) through the tip host (GoodButton::SetEntry S 00630530) |
| `contGoodSpreading/container/separator` | built | `Panels/IngameSettingsPanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` |  |  |
| `contGoodSpreading/container/t2` | built | `Panels/IngameSettingsPanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` |  | static label in Body_Arial (the vector interface font draws it in Liberation Sans after the original's gold-edged, shadowed Arial glyphs: theme BodyArial) |
| `contGoodSpreading/container/building0/*` | partial | `Panels/IngameSettingsPanel.cs` | S 00641570, S 006413c0, S 006412f0 | the six pairs nested building0..5, filled on a group click (HandleWaregroupClick S 00641570, ShowGoodDistribution S 006413c0): the building's icon of the local tribe with its name as the tip, the slider set to the entry's weight without notifying and given the entry's index, the pairs after the last shown hidden; slider0..5 send 0x2001F at once (OnSliderValueChanged S 006412f0); static labels buildingname0 (empty: no class fills it, no string in the image), tl, tm, tr; a new panel chooses the first group at once (GoodArrangementPanel::LoadFromXml S 006415f0 → HandleWaregroupClick(waregroupButton0)); the byte +0x100 S 006413c0 sets on each shown building picture is not identified |

### menuStatistics.xml

The statistics panel `nMenu::StatisticPanel` (`btStatistics`; ingame-ui.md §3.8.1, hud-panels.md). 33 built, 10 partial, 0 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `closeButton` | built | `Hud/StatisticsPanel.cs` | S 006217f0, S 0060e440 | StatisticPanel::OnHide S 006217f0: fades out over 0.2 s, then hidden (and the match is left when the end dialog's btEnd opened it); a right click closes too, not while a fade runs (S 0060e440) |
| `tab` | built | `Hud/StatisticsPanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00621d20, S 006225d0, S 004bad00 | four pages: statistics, inventory, buildings, tech tree; the pages fade over the template's fadetime 0.3 (UiTabs, TabControl S 004b9f60) |
| `tab/tab0` | built | `Hud/StatisticsPanel.cs`, `Hud/StatisticsPanel.Players.cs` | S 00621d20 | holds contPlayerInfo and contGraphPlayers |
| `tab/tab1` | built | `Hud/StatisticsPanel.cs`, `Hud/StatisticsPanel.Inventory.cs` | S 00621d20 | holds contInventory and contGraphInventory |
| `tab/tab2` | built | `Hud/StatisticsPanel.cs`, `Hud/StatisticsPanel.Buildings.cs` | S 00621d20 | holds the building rows |
| `tab/tab3` | built | `Hud/StatisticsPanel.Buildings.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 004bad00, S 006225d0 | page 3 of count="4"; holds the tech tree pictures |
| `tab/tab3/techtreeBavarian` | built | `Hud/StatisticsPanel.Buildings.cs` | S 006225d0 | OnXmlLoaded shows techtree + the local tribe's name (Bavarian, Egyptian, Scots); the others stay hidden; the language's variant through the renderer's file lookup; the texture name with .dds (BuildMenuLayout.TexturePath) |
| `tab/tab3/techtreeEgyptian` | built | `Hud/StatisticsPanel.Buildings.cs` | S 006225d0 | OnXmlLoaded shows techtree + the local tribe's name (Bavarian, Egyptian, Scots); the others stay hidden; the language's variant through the renderer's file lookup; the texture name with .dds (BuildMenuLayout.TexturePath) |
| `tab/tab3/techtreeScots` | built | `Hud/StatisticsPanel.Buildings.cs` | S 006225d0 | OnXmlLoaded shows techtree + the local tribe's name (Bavarian, Egyptian, Scots); the others stay hidden; the language's variant through the renderer's file lookup; the texture name with .dds (BuildMenuLayout.TexturePath) |
| `tab/tabButton0` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `tab/tabButton1` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `tab/tabButton2` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `tab/tabButton3` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `contPlayerInfo/*` | built | `Hud/StatisticsPanel.Players.cs`, `Panels/PlayerCardStrip.cs` | S 006225d0 | container on page 0 with the label textPlayers; the remake's rows `playerInfo6` and `playerInfo7` and the slider `playerScroll` (core.game's patch `patches/statistics-players.xml`: the rows continue the original's 140 pixels right of the container, the templates' slider2 `slider` right of the headline); a match whose players need no more than six shows the original's six as before, one of seven or eight every row, scrolled a row at a time, each window of six where the original's six stand (`PlayerCardStrip`; "Player listings" above) |
| `playerInfo/*` | built | `Hud/StatisticsPanel.Players.cs`, `Hud/StatisticsModel.cs` | S 00645650, S 006458a0, S 00645400, S 00621910 | shared element of the rows, the original's six and the remake's two (StatsPlayerInfo::LoadFromXml S 006458a0: picture, name, state, playerButton, textEmpty, textFriendly, textInWar, colRed, colGreen, avatar); the children drawn in the order StatsPlayerInfo::ctor S 00645650 attaches them, the avatar first and under the rest; the lists, names and avatars ask the map info's type (MapInfo+0x1d0, kept by a save); StatsPlayerInfo::Refresh S 00645400 every frame: for an active, listed (IsShownInPlayerLists S 005be7a0), spotted player the name (Player_GetDisplayName S 00645da0) in the player's UI colour (S 0060ee20), textInWar in colRed when IsEnemyOf S 005be280, else textFriendly in colGreen, the switch playerButton (checkbutton, marked; OnButtonClick S 00621910 sets graphEnabled[id]) and the avatar; else only textEmpty; the avatar `Avatars/AvatarView.cs` (InGameAvatar S 0068c490), chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `playerInfo0` | built | `Hud/StatisticsPanel.Players.cs` | S 006458a0, S 00645400, S 00621910 | row of player 0 (id 0); StatsPlayerInfo::Refresh S 00645400 every frame: for an active, listed (IsShownInPlayerLists S 005be7a0), spotted player the name (Player_GetDisplayName S 00645da0) in the player's UI colour (S 0060ee20), textInWar in colRed when IsEnemyOf S 005be280, else textFriendly in colGreen, the switch playerButton (checkbutton, marked; OnButtonClick S 00621910 sets graphEnabled[id]) and the avatar; else only textEmpty; the avatar `Avatars/AvatarView.cs` (InGameAvatar S 0068c490), chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `playerInfo1` | built | `Hud/StatisticsPanel.Players.cs` | S 006458a0, S 00645400, S 00621910 | row of player 1 (id 1); StatsPlayerInfo::Refresh S 00645400 every frame: for an active, listed (IsShownInPlayerLists S 005be7a0), spotted player the name (Player_GetDisplayName S 00645da0) in the player's UI colour (S 0060ee20), textInWar in colRed when IsEnemyOf S 005be280, else textFriendly in colGreen, the switch playerButton (checkbutton, marked; OnButtonClick S 00621910 sets graphEnabled[id]) and the avatar; else only textEmpty; the avatar `Avatars/AvatarView.cs` (InGameAvatar S 0068c490), chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `playerInfo2` | built | `Hud/StatisticsPanel.Players.cs` | S 006458a0, S 00645400, S 00621910 | row of player 2 (id 2); StatsPlayerInfo::Refresh S 00645400 every frame: for an active, listed (IsShownInPlayerLists S 005be7a0), spotted player the name (Player_GetDisplayName S 00645da0) in the player's UI colour (S 0060ee20), textInWar in colRed when IsEnemyOf S 005be280, else textFriendly in colGreen, the switch playerButton (checkbutton, marked; OnButtonClick S 00621910 sets graphEnabled[id]) and the avatar; else only textEmpty; the avatar `Avatars/AvatarView.cs` (InGameAvatar S 0068c490), chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `playerInfo3` | built | `Hud/StatisticsPanel.Players.cs` | S 006458a0, S 00645400, S 00621910 | row of player 3 (id 3); StatsPlayerInfo::Refresh S 00645400 every frame: for an active, listed (IsShownInPlayerLists S 005be7a0), spotted player the name (Player_GetDisplayName S 00645da0) in the player's UI colour (S 0060ee20), textInWar in colRed when IsEnemyOf S 005be280, else textFriendly in colGreen, the switch playerButton (checkbutton, marked; OnButtonClick S 00621910 sets graphEnabled[id]) and the avatar; else only textEmpty; the avatar `Avatars/AvatarView.cs` (InGameAvatar S 0068c490), chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `playerInfo4` | built | `Hud/StatisticsPanel.Players.cs` | S 006458a0, S 00645400, S 00621910 | row of player 4 (id 4); StatsPlayerInfo::Refresh S 00645400 every frame: for an active, listed (IsShownInPlayerLists S 005be7a0), spotted player the name (Player_GetDisplayName S 00645da0) in the player's UI colour (S 0060ee20), textInWar in colRed when IsEnemyOf S 005be280, else textFriendly in colGreen, the switch playerButton (checkbutton, marked; OnButtonClick S 00621910 sets graphEnabled[id]) and the avatar; else only textEmpty; the avatar `Avatars/AvatarView.cs` (InGameAvatar S 0068c490), chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `playerInfo5` | built | `Hud/StatisticsPanel.Players.cs` | S 006458a0, S 00645400, S 00621910 | row of player 5 (id 5); StatsPlayerInfo::Refresh S 00645400 every frame: for an active, listed (IsShownInPlayerLists S 005be7a0), spotted player the name (Player_GetDisplayName S 00645da0) in the player's UI colour (S 0060ee20), textInWar in colRed when IsEnemyOf S 005be280, else textFriendly in colGreen, the switch playerButton (checkbutton, marked; OnButtonClick S 00621910 sets graphEnabled[id]) and the avatar; else only textEmpty; the avatar `Avatars/AvatarView.cs` (InGameAvatar S 0068c490), chosen by Avatar::SetupForPlayer S 0060eac0 (`AvatarNames`) |
| `contGraphPlayers` | built | `Hud/StatisticsPanel.cs` | S 006225d0 |  |
| `contGraphPlayers/textStats` | built | `Hud/StatisticsPanel.cs` | S 006225d0 |  |
| `contGraphPlayers/timeScaling/*` | built | `Hud/StatisticsPanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00621820 | time range 60..960 minutes |
| `contGraphPlayers/filter` | partial | `Hud/StatisticsPanel.cs`, `Hud/StatisticsPanel.Series.cs`, `Sadk.Presentation/Ui/UiChoices.cs` | S 00642fe0, S 004b12d0 | the layout's ComboBoxNew (template comboboxSettings) as `UiCombo` (`UiBuilder.Build<UiCombo>`), its header and rows click uiClick0 (the header on the release, only while enabled); the remake's own: after the layout's eight entries a match's mod series in the order of their ids, titled `!<name>` (`StatisticsPanel.Series.cs`, `StatisticsSeriesFilter`); missing: the list's keyboard handling (as every `UiCombo`) |
| `contGraphPlayers/filter/headline` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | static label |
| `t_graphPointList/*` | built | `Hud/StatisticsPanel.cs` | S 0064bd60, S 0064bde0 | local template of graphPlayers and graphInventory: the seven time and two value labels of both graphs |
| `graphPlayers` | built | `Hud/StatisticsPanel.Players.cs` | S 00642fe0, S 0064bd60, S 0064bde0 | the time labels every frame (S 0064be30), the value labels from the shared maximum (SetValueAxisMax S 0064bde0) |
| `graphPlayers/graph0` | partial | `Hud/StatisticsPanel.Players.cs`, `Hud/StatisticsGraph.cs` | S 006435c0, S 00642fe0, S 004c8fd0, S 004c7f90, S 006424e0 | the curve of player 0 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil) |
| `graphPlayers/graph1` | partial | `Hud/StatisticsPanel.Players.cs`, `Hud/StatisticsGraph.cs` | S 006435c0, S 00642fe0, S 004c8fd0, S 004c7f90, S 006424e0 | the curve of player 1 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil) |
| `graphPlayers/graph2` | partial | `Hud/StatisticsPanel.Players.cs`, `Hud/StatisticsGraph.cs` | S 006435c0, S 00642fe0, S 004c8fd0, S 004c7f90, S 006424e0 | the curve of player 2 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil) |
| `graphPlayers/graph3` | partial | `Hud/StatisticsPanel.Players.cs`, `Hud/StatisticsGraph.cs` | S 006435c0, S 00642fe0, S 004c8fd0, S 004c7f90, S 006424e0 | the curve of player 3 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil) |
| `graphPlayers/graph4` | partial | `Hud/StatisticsPanel.Players.cs`, `Hud/StatisticsGraph.cs` | S 006435c0, S 00642fe0, S 004c8fd0, S 004c7f90, S 006424e0 | the curve of player 4 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil) |
| `graphPlayers/graph5` | partial | `Hud/StatisticsPanel.Players.cs`, `Hud/StatisticsGraph.cs` | S 006435c0, S 00642fe0, S 004c8fd0, S 004c7f90, S 006424e0 | the curve of player 5 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil) |
| `graphPlayers/graph6` | partial | `Hud/StatisticsPanel.Players.cs`, `Hud/StatisticsGraph.cs` | S 006435c0, S 00642fe0, S 004c8fd0, S 004c7f90, S 006424e0 | the curve of player 6 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil); its switch is row 6's or 7's, which core.game's patch adds (`contPlayerInfo/*`) |
| `graphPlayers/graph7` | partial | `Hud/StatisticsPanel.Players.cs`, `Hud/StatisticsGraph.cs` | S 006435c0, S 00642fe0, S 004c8fd0, S 004c7f90, S 006424e0 | the curve of player 7 (StatsGraphPlayers::RefreshGraphs S 00642fe0, every frame): shown with its switch, for an active, listed, spotted player; mesh of BuildLineMesh S 004c8fd0 extruded as ui_graphshader.fx on the CPU (UiGraph, GraphMesh), colour the UI table S 0087f8c8 at the player's colour index; missing: Graph::Draw S 004c7f90 draws the mesh with EnableStencilNoOverdraw, so overlapping segments of a sharp bend blend once there and twice in the remake (Godot's canvas has no stencil); its switch is row 6's or 7's, which core.game's patch adds (`contPlayerInfo/*`) |
| `contInventory` | built | `Hud/StatisticsPanel.Inventory.cs` | S 006225d0 | container on page 1, parent of goods and soldiers |
| `contInventory/textGoods` | built | `Hud/StatisticsPanel.Inventory.cs` | S 006225d0 | static label |
| `goods/*` | built | `Hud/StatisticsPanel.Inventory.cs`, `Hud/StatisticsModel.cs` | S 00644ff0, S 00644a50, S 00644840, S 00644430, S 0064c8e0, S 0064c650, S 0064c5a0 | StatsGoodList fill mode 0: 22 rows of 11 (LayoutItems), refilled every frame with the tribe's wares, then its jobs that are no soldiers; a row (StatsGoodInfo): the good's icon under the button's pictures (PictureButton::Draw S 004b3a60), the good's colour on the hover and marked frames, countDepots = stock + mobile stock (red at 0), countOutside = the trend of S 00533c40 (+ before a positive, red below 0), the name as tip; a click switches the good's inventory curve and the marked frame; rows without a good hidden |
| `soldiers/*` | built | `Hud/StatisticsPanel.Inventory.cs`, `Hud/StatisticsModel.cs` | S 00644ff0, S 00644a50, S 00644840, S 006446c0, S 0064c8e0, S 0064c650 | StatsGoodList fill mode 1: per kind (sword, bow) a line with the local tribe's soldier goods in ascending levels (SoldierLevelRange S 005703d0, GetSoldierId S 00554090), the rest hidden; rows as goods/* |
| `contGraphInventory/*` | built | `Hud/StatisticsPanel.Inventory.cs` | S 006225d0, S 00622380, S 00621820 | container on page 1 with textGraphInventory and its own timeScaling, bound to the inventory graph (BindWidgets S 00622380, OnSliderChanged S 00621820) |
| `graphInventory/*` | partial | `Hud/StatisticsPanel.Inventory.cs`, `Hud/StatisticsGraph.cs`, `Hud/StatisticsModel.cs` | S 00642100, S 00642970, S 00642bb0, S 00642590 | StatsGraphInventory: the layout's graph child is never read (LoadFromXml S 00642100); a curve per switched-on good from templates.xml graph (CreateGraph S 00642970: the good's colour, alpha 0.9; DestroyGraph S 00642bb0), the viewing player's cumulative histories, one maximum from index 1 (RefreshGraphs S 00642590); refreshed when a shown history changes (the original on the statistics listener, S 00642930); missing: the stencil of Graph::Draw S 004c7f90 (see graphPlayers/graph0) |
| `building/*` | built | `Hud/StatisticsPanel.Buildings.cs`, `Hud/StatisticsModel.cs` | S 00621d20, S 006225d0, S 006437a0, S 00643b60, S 00643f60, S 00643a90, S 00533160, S 00533e60 | a row per building type of the local tribe with a construction time and a size, placed by bldOffset, bldSpread, numBldPerLine; every frame (StatsBuilding::Refresh S 00643f60): icon and name, finished and unfinished counts (the texts children of their icons, ctor S 00643b60), 0.4 opaque without any, the red health bar (GetAverageBuildingHealth S 00533e60) for a type with hit points, else the green productivity bar (GetAverageBuildingProductivity S 00533160) for a productive type, else none; a click on m_building selects the player's building of the type nearest to cell (0, 0), moves the camera there and closes the panel (OnButtonClick S 00643a90) |

### menugameend.xml

The end-of-game dialogs `Victory`, `Report`, `Defeat` (base `nMenu::GameEnded` S 0061ffe0; the image names the file `menuGameEnd.xml`; frontend-screens.md §2.9, §3.10). 2 built, 4 partial, 1 missing, 2 unused.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `t_button` | partial | `Hud/GameEndDialog.cs` |  | local template of btContinue and btEnd; both partial (see their rows) |
| `title` | built | `Hud/GameEndDialog.cs` | S 006201f0, S 00600c50, S 005fe6c0 | wonTitle or defeatTitle |
| `dialog` | partial | `Hud/GameEndDialog.cs` | S 006200f0, S 0062e110, S 006201f0, S 0061ff50 | Victory and Defeat built (Report, a free-game win, shares Victory texts S 00600c50); opening does not hide btQuests nor close an open statistics panel (GameEnded::LoadFromXml S 006200f0); a click on any other button of the dialog fades it out (S 0061ff50); opening sounds uiDialog0 (GameEnded::OnShow S 0061ff20 → Overlapped::OnShow S 0062e750) |
| `dialog/text` | partial | `Hud/GameEndDialog.cs` | S 006201f0, S 00600c50, S 005fe6c0 | wonDesc or defeatDesc; the MP key variant of a network role (S 006201f0) is not ported (no network sessions yet) |
| `dialog/btContinue` | partial | `Hud/GameEndDialog.cs` | S 0061ff50, S 005fe6c0 | toggles the statistics and fades out; Defeat disables it (S 005fe6c0) with a 0.5 modulate, not the shape disabledColor 0.4667; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `dialog/btEnd` | built | `Hud/GameEndDialog.cs` | S 0061ff50 | statistics leave-on-close, then leaves; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `close` | missing |  | S 0062e110 | the Overlapped close button; hidden by the layout (visible=false), nothing the player sees |
| `messagebox` | unused |  |  | no reader: GameEnded S 006200f0, Overlapped S 0062e110 and Report S 00600c50 do not ask for it; the string messagebox is read only by LoadSavePanel S 0060e0e0 and ActionButtonPanel S 005f0f00 |
| `messagebox/title` | unused |  |  | no reader: GameEnded S 006200f0, Overlapped S 0062e110 and Report S 00600c50 do not ask for it; the string messagebox is read only by LoadSavePanel S 0060e0e0 and ActionButtonPanel S 005f0f00 |

### menuLoading.xml

The loading panel `nMenu::LoadingPanel` S 0062ae40, created by `Game::OnEnter` S 005eed00 (frontend-screens.md §2.6, §3.9); the remake shows it over a match's load (core.game's `MatchLoadingView`) and over the start on a converted installation (the remake's own: the check, the mods' load and the main menu's entry, `StartStages`), both through the engine's `LoadingScreen`. 9 built, 2 partial.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `contBar` | built | `src/Sadk.Presentation/Ui/LoadingPanel.cs` | S 0062ab00, S 0062b4a0 |  |
| `blackBar0` | built | `src/Sadk.Presentation/Ui/LoadingPanel.cs` | S 0062b4a0 | negative mapping width drawn mirrored (the original reading is [inferred] in the docs) |
| `blackBar1` | built | `src/Sadk.Presentation/Ui/LoadingPanel.cs` | S 0062b4a0 |  |
| `redBar` | partial | `src/Sadk.Presentation/Ui/LoadingPanel.cs` | S 0062aa00, S 0062b2e0, S 00683b50 | width = full width x fraction as Update S 0062aa00, no smoothing; the fraction is the original's accumulated weight / 600 (`LoadStages`, EmitTick S 00683b50), reported by `MatchView.Load` before the work of each stage; a frame is drawn whenever the status text changes, so reports of the same text move the bar without a frame of their own (the original draws one per report); the remake's stages stand at the counterparts of the original's ([inferred]); [TODO] S 00694c00, S 006821b0: one report per child element, S 006bec70: one per 16 vertex rows (the remake reports per layer) |
| `goldBar0` | built | `src/Sadk.Presentation/Ui/LoadingPanel.cs` | S 0062b4a0 | negative mapping width drawn mirrored (the original reading is [inferred] in the docs) |
| `goldBar1` | built | `src/Sadk.Presentation/Ui/LoadingPanel.cs` | S 0062b4a0 |  |
| `lightBar` | built | `src/Sadk.Presentation/Ui/LoadingPanel.cs` | S 0062b4a0 |  |
| `glow` | partial | `src/Sadk.Presentation/Ui/LoadingPanel.cs` | S 0062ab00, S 0062aa00 | Update S 0062aa00 sets x = (laid-out glow x - redBar x) + bar width; the remake adds the bar x and subtracts half the glow width (3 px to the right); the pulse is a linear 0.8..1.0 triangle, AlphaPulse S 00763510 is 0.8 + 0.2 (0.5 + 0.5 sin(2 pi t)) at 1 Hz |
| `progressText` | built | `src/Sadk.Presentation/Ui/LoadingPanel.cs` | S 0062b2e0 | the status key of the stage under way (!Loading scene... to !Finalizing world, then !completed), S 00683b50 |
| `tipHeadline` | built | `src/Sadk.Presentation/Ui/LoadingPanel.cs` | S 0062b4a0 |  |
| `tipText` | built | `src/Sadk.Presentation/Ui/LoadingPanel.cs` | S 0062b4a0 | tip key formula with the frame time in place of GetTickCount |

### menuLoadSave.xml

The load / save panel `nMenu::LoadSavePanel` S 0060ce40 (`cbMenu` Save and Load, the main menu's Load; frontend-screens.md §2.4, §3.6). In a match the HUD's panels (Hud/Widgets/TopBarWidgets.cs); over the main menu the overlay `core.game.loadgame` (Hud/LoadGameOverlay.cs), the same panel in the load mode. 4 built, 4 partial.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `headline` | built | Hud/LoadSavePanel.cs | S 0060e0e0 | textLoad in the load mode, textSave in the save mode (S 0060e0e0) |
| `closeButton` | built | Hud/LoadSavePanel.cs | S 0060d4a0 | fades the panel out; hotkey Esc |
| `btLoad` | partial | Hud/LoadSavePanel.cs, MatchMode.cs | S 0060e0e0, S 0060d000, S 0060d5b0, S 005aa260 | caption textLoad or textSave; Confirm S 0060d000, Enter: the load mode loads the marked save (the match mode with load=), the save mode saves under the edit line's name (GameFile_Save S 005aa260, the name made safe) or, when a listed save has that name in any case, asks !Overwrite file? under !Save; missing from GameFile_Save: the busy cursor and UserProfile::SetLastSaveName; the click sound uiClick0 |
| `btDelete` | partial | Hud/LoadSavePanel.cs | S 0060d4a0, S 0060d5b0 | the message box (action 1) !Remove this file? / !Delete file; Yes deletes the marked save and reads the list again (S 0060d5b0, Update S 0060dd7d); missing: the hotkey d (D moves the engine's camera); the click sound uiClick0 |
| `listbox` | partial | Hud/LoadSavePanel.cs, Sadk.Presentation/Ui/UiChoices.cs | S 0060da50, S 0060dd7d, S 0060d4a0 | the *.aav saves without the extension, read at every opening and after a delete (a deviation: the original reads them only when the panel is made and after a delete, Update S 0060dd7d); a row click writes its name into the edit line (OnButtonClick S 0060d4a0); the FindFirstFileA order (S 006e4310, no sort) taken as NTFS's case-insensitive name order; missing: the hotkeys 0..9 of the first ten rows |
| `listbox/slider` | partial | Sadk.Presentation/Ui/UiChoices.cs | S 0060e0e0 | a SliderEx of template sliderV (Sadk.Presentation/Ui/UiSliderEx.cs) stepping the list by rows (ListBox2 S 004b8880 / S 004b8590); [inferred] whether a press on the throttle picture reaches the slider |
| `edit` | built | Hud/LoadSavePanel.cs, Sadk.Presentation/Ui/UiEdit.cs | S 0060e0e0, S 0060dd90, S 0049e4a0, S 0049ebd0, S 0049f100, S 0049f530, S 0049ad00, S 0049af70 | a single-line EditEx (Sadk.Presentation/Ui/UiEdit.cs: ui_menus 79 799 241 18, Body_Arial, padding 4 1 4 2, caret, selection, scrolling, the character and key rules): hidden in the load mode, shown in the save mode with the default name made when the panel is made (SaveGame_BuildDefaultSaveName S 0060dd90); the focus sound uiClick0 (EditEx::OnMouseButton0Down S 0049b7b0) |
| `messagebox` | built | Hud/LoadSavePanel.cs, Panels/UiMessageBox.cs | S 0060ce40, S 0060d4a0, S 0060d5b0 | both questions: !Remove this file? under !Delete file (action 1) and !Overwrite file? under !Save (action 0; a deviation: the original's Confirm S 0060d000 leaves the action as it was, so a yes after a delete question deleted the marked save); its first button acts by the action (S 0060d5b0); missing: the buttons' click sound |

### menurequester.xml

The requester that asks before `cbMenu` Main Menu and Quit (root element `menuLoadSave`; ingame-ui.md §3.8.8). 4 built, 3 partial, 2 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `t_button` | built | Hud/Requester.cs | S 005ffb90 | NormalDialog_BigButton for yes and no |
| `dialog` | built | Hud/Requester.cs | S 005ffef0 | 480 x 224, centred (CenterDialog), its nine-slice background; opening sounds uiDialog0 (BuildWidgets S 005ffef0 → Overlapped::OnShow S 0062e750) |
| `yes` | partial | Hud/Requester.cs, MatchMode.cs | S 005ffef0, S 006009b0, S 006008b0 | !Yes, Enter: the buttons disabled, !Finalizing..., type 1 quits, type 2 returns to the main screen; missing: the network branches (EventUserLeave, the referee's GiveUpGame, the logouts), which do not apply offline |
| `no` | partial | Hud/Requester.cs | S 005ffef0, S 006009b0 | !No, Esc: closes; missing: the cursor warp to the camera's cell on closing in the game screen |
| `title` | built | Hud/Requester.cs | S 005ffef0 | !Request! |
| `text` | built | Hud/Requester.cs | S 00600300 | !Exit to desktop? (type 1) or !Exit to title? (type 2 offline) |
| `close` | missing |  | S 005ffb90 | the dialog's close button, hidden by the layout (visible="false"); not created |
| `close/symbol` | missing |  | S 005ffb90 | see close |
| `autosave` | partial | Hud/Requester.cs | S 005ffef0, S 005ffb90 | the in-match !Autosave... box is loaded from the layout only while shown, and the layout hides it, so it never shows; not created |

### menucinematic.xml

The cinematic screen of the map scripts (camera-input-cutscenes.md §3.8; `Cinematics/CinematicScreen.cs`, its rules
`Cinematics/Cinematic.cs`, the pages' camera paths `Cinematics/CutscenePath.cs`). 12 built. `PanelCinematic::Create`
S 0062dbc0 hangs `textMissionBlock` and `miniMap` under `barTop`, `miniMapFrame` under `miniMap`, `textHeadline` and
`textDescription` under `barBottom`; every value of the layout is a fraction of the screen, so the panel is built anew for each
screen size.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `blackDesktop` | built | Cinematics/CinematicScreen.cs | S 005fbd30, S 005fb3e0, S 005fb040 | the 1 × 1 texel over the screen; fades in over 1 s at the start (after 2 s of simulation time) and at the end, out when the pages start and when the HUD comes back |
| `panel` | built | Cinematics/CinematicScreen.cs | S 005fb3e0, S 005fb040 | faded in over 1 s when the pages start (at once in the match's first 2 s), out at the end |
| `panel/avatar0` | built | Cinematics/CinematicSpeakerSlot.cs, Avatars/AvatarView.cs, Avatars/AvatarModels.cs | S 0062d210, S 0062d7b0, S 0062d810, S 0062d3c0, S 0062d520, S 0068c490 | the left speaker: the first `[Name:N]` tag's avatar (`game/npc/<Name>.npc`), sliding from `start` to `end` in 0.5 s (smootherstep), the centre of its bones' box on the screen's last row, seen from `dist` turned by −heading (S 0068c490) through a lens of 50° across the screen's width (S 006e97e0), the model at the characters' scale 1.2 (S 008816e0); the black fog RenderAvatarAt sets for N = 0 does not show in the original and is not drawn |
| `panel/avatar1` | built | Cinematics/CinematicSpeakerSlot.cs, Avatars/AvatarView.cs, Avatars/AvatarModels.cs | S 0062d210, S 0062d7b0, S 0062d810, S 0062d3c0, S 0062d520, S 0068c490 | the right speaker (the second tag), `alignRight`: x counted from the screen's right edge; see avatar0 |
| `panel/barTop` | built | Cinematics/CinematicScreen.cs | S 0062dbc0, S 004bc570 | 107 high over the screen's width (`anchor="top"` keeps only the size's height), its slice stretched |
| `panel/barBottom` | built | Cinematics/CinematicScreen.cs | S 0062dbc0, S 004bc570 | 135 high at the screen's bottom, over its width |
| `panel/textMissionBlock` | built | Cinematics/CinematicScreen.cs, Sadk.Presentation/Ui/UiTextBlock.cs | S 0062df00, S 004b7c50, S 004e4270, S 004e3d20 | a TextBlock under barTop at its own pos 10, 45 (pixels, over the deployment's), 800 × 87: `<vcenter>` + the map's name + `  <_sub>` + `<map>_sub` in textMissionSubFont; the text starts at the block's top, the smaller font centred on the line by half the bases' difference |
| `panel/textHeadline` | built | Cinematics/CinematicScreen.cs | S 005faec0 | the page's caption (`<key>_title`, the speaker's name), looked up as a key [inferred]; under barBottom at 23 % of the screen's width, 45 |
| `panel/textDescription` | built | Cinematics/CinematicScreen.cs | S 005fb3e0, S 005faf50 | the page's text, localised, its speaker tags `[Name:N]` stripped; under barBottom at 23 %, 75; wraps at 600 |
| `panel/miniMap` | built | Cinematics/CinematicScreen.cs, Minimap/MinimapView.cs | S 005f10a0, S 005f5bb0, S 005f2a50 | the HUD's minimap class under barTop at its top right less 20, 20 (182 × 182), with the cinematic camera's frustum (renderfrustrum); takes no clicks (canReceiveFocus false); made when the screen opens and fed the ticks' events while it is open |
| `panel/miniMap/overlays` | built | Minimap/MinimapView.cs | S 005f10a0 | the minimap's territory and object overlays, as the HUD's |
| `panel/miniMapFrame` | built | Cinematics/CinematicScreen.cs | S 0062dbc0 | 208 × 208 centred on the minimap (`anchor="none"`, both axes centred) |

### menunetinfo.xml

The network info dialog `nMenu::NetInfo` S 005fd080 (scope: multiplayer; frontend-screens.md §2.9, §3.11). 45 built, 2 missing, 1 unused.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `t_button` | built | Hud/NetInfoDialog.cs | S 005fd350 | NormalDialog_BigButton, the template of exit |
| `dialog` | built | Hud/NetInfoDialog.cs, MatchMode.cs | S 0062e110, S 005fd350 | 580 x 334, centred, its nine-slice background; opened and closed by the key x in a network match (OnChar S 005eb180, `core.game.netinfo`); opening sounds uiDialog0 |
| `title` | built | Hud/NetInfoDialog.cs | S 0062e110, S 005fd350 | !Game info |
| `text` | unused |  | S 0062e110 | the Overlapped text label, which NetInfo never fills; the remake makes none |
| `exit` | built | Hud/NetInfoDialog.cs | S 005fd350 | made with !Cancel, then the layout's member (!OK); closes the dialog, as Esc does |
| `close` | missing |  | S 0062e110 | hidden by the layout; not created |
| `close/symbol` | missing |  | S 0062e110 | hidden by the layout; not created |
| `id0` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | Player #1: ; player table row, refreshed in the first update after opening and then every 1.0 s of real time (Update S 005fdf00); a row of an inactive entry keeps its texts |
| `name0` | built | Hud/NetInfoDialog.cs | S 005fdf80, S 005fd5a0 | the player's name in the player's colour |
| `team0` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Team <team + 1>; empty for a player without a team (the original shows the missing key `!Team 0`) |
| `controller0` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | the session slot's kind: !OPEN, !USER, !AI, !CLOSED |
| `net0` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Host or !Client, the way the player came in to the host (the remake's in place of the line chosen in the options: own network, direct, punched, relayed; !NONE for the host and a computer; NetSession.WayInOf), (+) for a filled slot (IsFilled S 00414ed0), else (-) |
| `id1` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | Player #2: ; player table row, refreshed in the first update after opening and then every 1.0 s of real time (Update S 005fdf00); a row of an inactive entry keeps its texts |
| `name1` | built | Hud/NetInfoDialog.cs | S 005fdf80, S 005fd5a0 | the player's name in the player's colour |
| `team1` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Team <team + 1>; empty for a player without a team (the original shows the missing key `!Team 0`) |
| `controller1` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | the session slot's kind: !OPEN, !USER, !AI, !CLOSED |
| `net1` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Host or !Client, the way the player came in to the host (the remake's in place of the line chosen in the options: own network, direct, punched, relayed; !NONE for the host and a computer; NetSession.WayInOf), (+) for a filled slot (IsFilled S 00414ed0), else (-) |
| `id2` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | Player #3: ; player table row, refreshed in the first update after opening and then every 1.0 s of real time (Update S 005fdf00); a row of an inactive entry keeps its texts |
| `name2` | built | Hud/NetInfoDialog.cs | S 005fdf80, S 005fd5a0 | the player's name in the player's colour |
| `team2` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Team <team + 1>; empty for a player without a team (the original shows the missing key `!Team 0`) |
| `controller2` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | the session slot's kind: !OPEN, !USER, !AI, !CLOSED |
| `net2` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Host or !Client, the way the player came in to the host (the remake's in place of the line chosen in the options: own network, direct, punched, relayed; !NONE for the host and a computer; NetSession.WayInOf), (+) for a filled slot (IsFilled S 00414ed0), else (-) |
| `id3` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | Player #4: ; player table row, refreshed in the first update after opening and then every 1.0 s of real time (Update S 005fdf00); a row of an inactive entry keeps its texts |
| `name3` | built | Hud/NetInfoDialog.cs | S 005fdf80, S 005fd5a0 | the player's name in the player's colour |
| `team3` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Team <team + 1>; empty for a player without a team (the original shows the missing key `!Team 0`) |
| `controller3` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | the session slot's kind: !OPEN, !USER, !AI, !CLOSED |
| `net3` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Host or !Client, the way the player came in to the host (the remake's in place of the line chosen in the options: own network, direct, punched, relayed; !NONE for the host and a computer; NetSession.WayInOf), (+) for a filled slot (IsFilled S 00414ed0), else (-) |
| `id4` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | Player #5: ; player table row, refreshed in the first update after opening and then every 1.0 s of real time (Update S 005fdf00); a row of an inactive entry keeps its texts |
| `name4` | built | Hud/NetInfoDialog.cs | S 005fdf80, S 005fd5a0 | the player's name in the player's colour |
| `team4` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Team <team + 1>; empty for a player without a team (the original shows the missing key `!Team 0`) |
| `controller4` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | the session slot's kind: !OPEN, !USER, !AI, !CLOSED |
| `net4` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Host or !Client, the way the player came in to the host (the remake's in place of the line chosen in the options: own network, direct, punched, relayed; !NONE for the host and a computer; NetSession.WayInOf), (+) for a filled slot (IsFilled S 00414ed0), else (-) |
| `id5` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | Player #6: ; player table row, refreshed in the first update after opening and then every 1.0 s of real time (Update S 005fdf00); a row of an inactive entry keeps its texts |
| `name5` | built | Hud/NetInfoDialog.cs | S 005fdf80, S 005fd5a0 | the player's name in the player's colour |
| `team5` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Team <team + 1>; empty for a player without a team (the original shows the missing key `!Team 0`) |
| `controller5` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | the session slot's kind: !OPEN, !USER, !AI, !CLOSED |
| `net5` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Host or !Client, the way the player came in to the host (the remake's in place of the line chosen in the options: own network, direct, punched, relayed; !NONE for the host and a computer; NetSession.WayInOf), (+) for a filled slot (IsFilled S 00414ed0), else (-) |
| `id6` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | Player #7: ; player table row, refreshed in the first update after opening and then every 1.0 s of real time (Update S 005fdf00); a row of an inactive entry keeps its texts |
| `name6` | built | Hud/NetInfoDialog.cs | S 005fdf80, S 005fd5a0 | the player's name in the player's colour |
| `team6` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Team <team + 1>; empty for a player without a team (the original shows the missing key `!Team 0`) |
| `controller6` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | the session slot's kind: !OPEN, !USER, !AI, !CLOSED |
| `net6` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Host or !Client, the way the player came in to the host (the remake's in place of the line chosen in the options: own network, direct, punched, relayed; !NONE for the host and a computer; NetSession.WayInOf), (+) for a filled slot (IsFilled S 00414ed0), else (-) |
| `id7` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | Player #8: ; player table row, refreshed in the first update after opening and then every 1.0 s of real time (Update S 005fdf00); a row of an inactive entry keeps its texts |
| `name7` | built | Hud/NetInfoDialog.cs | S 005fdf80, S 005fd5a0 | the player's name in the player's colour |
| `team7` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Team <team + 1>; empty for a player without a team (the original shows the missing key `!Team 0`) |
| `controller7` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | the session slot's kind: !OPEN, !USER, !AI, !CLOSED |
| `net7` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fdf80, S 005fd5a0 | !Host or !Client, the way the player came in to the host (the remake's in place of the line chosen in the options: own network, direct, punched, relayed; !NONE for the host and a computer; NetSession.WayInOf), (+) for a filled slot (IsFilled S 00414ed0), else (-) |
| `sync` | built | Hud/NetInfoDialog.cs, Hud/NetInfoLines.cs | S 005fd5a0 | V<version>, Synchron: !Yes or !No, the net tick length; the separator `, ` (the original's ` - ` needs a global that only ever holds 0 [inferred]) |

## Front end

### menumain.xml

The main menu `nMenu::Main` S 005e4ea0 with its campaign panel and credits (frontend-screens.md §2.1, §3.2, §3.3, §3.8), built from this layout by `src/Sadk.MainMenu/MainMenuView.cs` at every activation; the profile it reads and writes (last save, difficulty, map states) is `Sadk.Presentation/Campaign/UserProfile.cs`. The 3D world behind the menu (`BG_3D`, S 0060cb80, S 005d98f0: `MainMenuRules.WorldActiveAfter`, `MainMenuBackdrop`; camera preset by panel, S 005df8b0) is the lobby village (zone 0) while the layout's flag is set and the user setting "3D menu background" is on; with it off a plain colour stands there. The materials are the lobby view's, not yet the original's shaders. 65 built, 4 partial, 2 unused.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Background` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e0bb0 | built from the layout (visible="false" there; no code shows it); the 3D world behind the menu is `BG_3D`'s (root attribute, S 0060cb80), not this picture |
| `blackarea` | built | src/Sadk.MainMenu/MainMenuView.cs, src/Sadk.MainMenu/CampaignPanelController.cs | S 005df8b0 | faded in (0.2 s) on entering the campaign panel and out on leaving it (SwitchPanel) |
| `legalLines` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e0bb0, S 005e3810 | the layout's text; faded out over 5.0 s 8 s after the load (Update S 005e3810), over 1.0 s on a switch to another panel and on the hover help |
| `difficultybutton` | partial | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0 | local template of DiffButton0..3 (OverlayButton: marked picture, background icon, uiClick0); [TODO] S 004b22f0, S 004b2450: the `highlight` child's 0.1 s fade on hover is not built |
| `mainmenubutton` | built | src/Sadk.MainMenu/MainMenuButton.cs | S 005e0bb0 | MainMenuButton (S 00630d20, S 006310b0, S 00630e80, S 00630fc0): the cursor-over picture and font cross-faded with fadeInTime / fadeOutTime; uiClick0 on a click |
| `CampaignButton` | built | src/Sadk.MainMenu/CampaignPanelController.cs, src/Sadk.MainMenu/MainMenuButton.cs | S 005df440 | local template of the mission tiles; RefreshCampaignTiles: enabled with white texts when unlocked, else disabled and grey |
| `CampaignButton/Subline` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005df440 | the map's name as a text key (its title) |
| `CampaignButton/PicPlayed0` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005df440 | the badge of a map won at most with difficulty 0 |
| `CampaignButton/PicPlayed1` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005df440 | the badge of a map won at most with difficulty 1 |
| `CampaignButton/PicPlayed2` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005df440 | the badge of a map won at most with difficulty 2 |
| `CampaignButton/PicPlayed3` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005df440 | the badge of a map won at most with difficulty 3 |
| `CampaignDesc` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | the hovered tile's map desc (UpdateCampaignMapHover); shown while a tile is hovered |
| `CampaignDesc/CampaignHeadline` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | `!MISSION <n>` |
| `CampaignDesc/CampaignSubline` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | the map's name as a text key |
| `CampaignDesc/CampaignNumberPic` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | local template of CampaignNumberPic0..10 |
| `CampaignDesc/CampaignNumberPic0` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | shown for the hovered tile only |
| `CampaignDesc/CampaignNumberPic1` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | shown for the hovered tile only |
| `CampaignDesc/CampaignNumberPic2` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | shown for the hovered tile only |
| `CampaignDesc/CampaignNumberPic3` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | shown for the hovered tile only |
| `CampaignDesc/CampaignNumberPic4` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | shown for the hovered tile only |
| `CampaignDesc/CampaignNumberPic5` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | shown for the hovered tile only |
| `CampaignDesc/CampaignNumberPic6` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | shown for the hovered tile only |
| `CampaignDesc/CampaignNumberPic7` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | shown for the hovered tile only |
| `CampaignDesc/CampaignNumberPic8` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | shown for the hovered tile only |
| `CampaignDesc/CampaignNumberPic9` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | shown for the hovered tile only |
| `CampaignDesc/CampaignNumberPic10` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e2d30 | shown for the hovered tile only |
| `ButtonDesc` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005dfc40 | the hover help (UpdateButtonDescription): the hovered button's tip description; panel 2: the difficulty buttons' |
| `ButtonDesc/ButtonHeadline` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005dfc40 | the hovered button's caption |
| `CampaignStartButton` | unused |  |  | no controltype, no template user, and no string CampaignStartButton in the image (string search) |
| `Banner` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005deee0, S 005e0bb0 | template banner; the scale-in over zoomInTime (S 004c39b0) when it is not 0 (0 in the install) |
| `Banner/LogoSettlers` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e0bb0 |  |
| `Banner/LogoUbisoft` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e0bb0 |  |
| `Banner/LogoBluebyte` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e0bb0 |  |
| `Banner/LogoFunatics` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e0bb0 |  |
| `Banner/PanelMain` | built | src/Sadk.MainMenu/MainMenuView.cs, src/Base/core.mainmenu/intents.xml | S 005e0bb0, S 005df8b0 | panel 0, declared by core.mainmenu's intents.xml (camera preset 0), faded 0.4 s by SwitchPanel; its buttons are the declared entries in the layout's rows: the original's five (core.game's Multiplayer in BtLobby's row) and the remake's "Mods & tools" above BtExitGame, which moves one row lower; entries that do not fit above LogoSettlers scroll above the last one (remake-own) |
| `Banner/PanelMain/BtSinglePlayer` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e27c0 | the entry core.mainmenu.singleplayer: core.mainmenu.panel to PanelSinglePlayer; hotkey s |
| `Banner/PanelMain/BtMultiplayer` | built | src/Base/core.game/intents.xml, src/Base/core.game/patches/main-menu.xml, src/Sadk.MainMenu/MainMenuView.cs | S 005e0bb0 | the original creates it hidden (visible=false) and OnInitLoadXml never registers it (frontend-screens.md §3.2); core.game's patch shows it, and its entry core.game.multiplayer (in BtLobby's row, a tip of its own `!core.game.multiplayer.tip`) emits core.mainmenu.panel to core.game's panel core.game.multiplayer (online lobby, LAN, back; remake-own); hotkey m |
| `Banner/PanelMain/BtLobby` | partial | src/Sadk.MainMenu/MainMenuView.cs, src/Base/core.game/intents.xml | S 005e27c0 | core.game takes core.mainmenu's entry away and names the button in its own entry core.game.lobby on its panel core.game.multiplayer (its first row; hotkey l): the remake's lobby (`core.game.lobby`, `src/Sadk.Client/Lobby/LobbyOverlay.cs`): the login, the game list, the pre-game room; the original sets the lobby request (System +0xb4, S 005e27c0) and enters the lobby's own screens (account, avatar, village), which are not built |
| `Banner/PanelMain/BtSettings` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e27c0 | the entry core.mainmenu.settings (engine.options, the remake's tabbed options) |
| `Banner/PanelMain/BtCredits` | built | src/Sadk.MainMenu/MainMenuView.cs, src/Sadk.MainMenu/MenuScrollers.cs | S 005e27c0 | the entry core.mainmenu.credits: the credits filled and faded in (0.2 s), menu track credits |
| `Banner/PanelMain/BtExitGame` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e27c0 | the entry core.mainmenu.quit: the requester "exit to desktop" (menurequester.xml), yes quits |
| `Banner/PanelSinglePlayer` | built | src/Sadk.MainMenu/MainMenuView.cs, src/Base/core.mainmenu/intents.xml | S 005e0bb0, S 005df8b0 | panel 1, declared by core.mainmenu's intents.xml (camera preset 1); its buttons are the declared entries in the layout's rows |
| `Banner/PanelSinglePlayer/BtCampaign` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e27c0 | the entry core.mainmenu.campaign: core.mainmenu.panel to PanelCampaign |
| `Banner/PanelSinglePlayer/BtFreegame` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e27c0, S 005de8e0 | core.game's entry (core.game.freegame, the free-game panel, core.game's intents.xml); not built without an entry |
| `Banner/PanelSinglePlayer/BtLoad` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e27c0 | core.game's entry (core.game.loadgame, core.game's intents.xml); not built without an entry |
| `Banner/PanelSinglePlayer/BtContinue` | partial | src/Sadk.MainMenu/MainMenuView.cs | S 005e27c0, S 005e1dfd | the entry core.mainmenu.continue (core.mainmenu.continue): ContinueLastSavegame S 005dfef0: the profile's last save (.aav, else .aavx) or the message box !FILENOTFOUND; disabled and grey without a last save (the condition core.mainmenu.lastsave); [TODO] S 005dfef0: the test MapInfo +0x1f0 < 2 (!INVALID_SAVEGAME) is left to the load |
| `Banner/PanelSinglePlayer/BtBack` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e27c0, S 005dfc00 | the entry core.mainmenu.back: GoBackPanel S 005dfc00 (the panel's declared way back); Esc |
| `Banner/PanelCampaign` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | panel 2, declared by core.mainmenu's intents.xml (back to PanelSinglePlayer; its buttons keep the layout's places) |
| `Banner/PanelCampaign/DiffContainer` | built | src/Sadk.MainMenu/CampaignPanelController.cs, `Sadk.Presentation/Ui/UiWidgets.cs` | S 005e0bb0, S 005df440, S 005e2d30, S 004a14f0 | fitted to its visible children while DiffButton3 stands (FitToChildrenBounds S 004a14f0, SetSize S 004bca30: 282 × 96, centred again; the children aligned again in the new size [inferred], NotifySizeChanged S 004a0720), once per build |
| `Banner/PanelCampaign/DiffContainer/DiffHeadLine` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 |  |
| `Banner/PanelCampaign/DiffContainer/DiffButton0` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | marked when its data is the profile's difficulty; a click marks it alone and writes the profile (S 005ded70) |
| `Banner/PanelCampaign/DiffContainer/DiffButton1` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | marked when its data is the profile's difficulty; a click marks it alone and writes the profile (S 005ded70) |
| `Banner/PanelCampaign/DiffContainer/DiffButton2` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | marked when its data is the profile's difficulty; a click marks it alone and writes the profile (S 005ded70) |
| `Banner/PanelCampaign/DiffContainer/DiffButton3` | built | src/Sadk.MainMenu/CampaignPanelController.cs, src/Base/core.mainmenu/patches/campaign.xml | S 005e0bb0, S 005df440, S 005e2d30, S 004a14f0 | the diamond (hardcore, data 3); the remake shows it from the start: core.mainmenu's patch takes the layout's visible="false" away (the maintainer, 2026-12-15); the original shows it once the campaign's last map is completed (S 005df440), a rule the code keeps for a layout that hides it; marked and clicked as DiffButton0 |
| `Banner/PanelCampaign/CampaignScroller` | built | src/Sadk.MainMenu/MenuScrollers.cs | S 005e0bb0, S 005df440, S 005e2d30 | nUi::Scroller (S 004c9d20, S 004ca2e0, S 004c9f00, S 004ca0a0): pans with the cursor in 0.01 s steps by smoothing; snapped on leaving the panel (S 004ca060) |
| `Banner/PanelCampaign/CampaignScroller/bigchild` | built | src/Sadk.MainMenu/MenuScrollers.cs | S 005e0bb0, S 005df440, S 005e2d30 | the scroller's content |
| `Banner/PanelCampaign/CampaignScroller/bigchild/Campaign0` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | StartCampaignMap S 005df2c0: the event core.mainmenu.campaignmap with the highest marked difficulty, on which core.game's listener core.game.campaignmap starts the match; hotkey 1 |
| `Banner/PanelCampaign/CampaignScroller/bigchild/Campaign1` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | StartCampaignMap S 005df2c0: the event core.mainmenu.campaignmap with the highest marked difficulty, on which core.game's listener core.game.campaignmap starts the match; hotkey 2 |
| `Banner/PanelCampaign/CampaignScroller/bigchild/Campaign2` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | StartCampaignMap S 005df2c0: the event core.mainmenu.campaignmap with the highest marked difficulty, on which core.game's listener core.game.campaignmap starts the match; hotkey 3 |
| `Banner/PanelCampaign/CampaignScroller/bigchild/Campaign3` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | StartCampaignMap S 005df2c0: the event core.mainmenu.campaignmap with the highest marked difficulty, on which core.game's listener core.game.campaignmap starts the match; hotkey 4 |
| `Banner/PanelCampaign/CampaignScroller/bigchild/Campaign4` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | StartCampaignMap S 005df2c0: the event core.mainmenu.campaignmap with the highest marked difficulty, on which core.game's listener core.game.campaignmap starts the match; hotkey 5 |
| `Banner/PanelCampaign/CampaignScroller/bigchild/Campaign5` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | StartCampaignMap S 005df2c0: the event core.mainmenu.campaignmap with the highest marked difficulty, on which core.game's listener core.game.campaignmap starts the match; hotkey 6 |
| `Banner/PanelCampaign/CampaignScroller/bigchild/Campaign6` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | StartCampaignMap S 005df2c0: the event core.mainmenu.campaignmap with the highest marked difficulty, on which core.game's listener core.game.campaignmap starts the match; hotkey 7 |
| `Banner/PanelCampaign/CampaignScroller/bigchild/Campaign7` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | StartCampaignMap S 005df2c0: the event core.mainmenu.campaignmap with the highest marked difficulty, on which core.game's listener core.game.campaignmap starts the match; hotkey 8 |
| `Banner/PanelCampaign/CampaignScroller/bigchild/Campaign8` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | StartCampaignMap S 005df2c0: the event core.mainmenu.campaignmap with the highest marked difficulty, on which core.game's listener core.game.campaignmap starts the match; hotkey 9 |
| `Banner/PanelCampaign/CampaignScroller/bigchild/Campaign9` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | StartCampaignMap S 005df2c0: the event core.mainmenu.campaignmap with the highest marked difficulty, on which core.game's listener core.game.campaignmap starts the match |
| `Banner/PanelCampaign/CampaignScroller/bigchild/Campaign10` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 | StartCampaignMap S 005df2c0: the event core.mainmenu.campaignmap with the highest marked difficulty, on which core.game's listener core.game.campaignmap starts the match |
| `Banner/PanelCampaign/Line` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 |  |
| `Banner/PanelCampaign/Line2` | built | src/Sadk.MainMenu/CampaignPanelController.cs | S 005e0bb0, S 005df440, S 005e2d30 |  |
| `Banner/PanelCampaign/CampaignBack0` | built | src/Sadk.MainMenu/MainMenuView.cs | S 005e0bb0, S 005df440, S 005e2d30 | the entry core.mainmenu.campaignback: core.mainmenu.back to PanelSinglePlayer; Esc |
| `creditsText` | partial | src/Sadk.MainMenu/MenuScrollers.cs | S 005e2550, S 004cacb0, S 004ca8f0 | TextScroller: lines cr000.. from the text tables, styled by % and #, rising at scrollSpeed and faded over 100 px at the edges; [TODO] S 004b3ce0: whether the original clamps the fade factor (above 1 between the edges) is open; clamped |

### menufreegame.xml

The free-game set-up `nMenu::FreeGamePanel` S 005e6e30 (frontend-screens.md §2.2, §3.4). 42 built, 16 partial.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `MatchmakingCombobox` | partial | `FreeGame/FreeGamePanel.cs`, `Sadk.Presentation/Ui/UiChoices.cs` | S 005e8820 | local template of the combo boxes; the combos are partial (see their rows) |
| `MatchmakingCombobox/SubLabel` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | created empty in every combo, as the original: the free game never fills it (the name is read only by the lobby popup menus, S 0046212a) |
| `PlayerPreviewTemplate` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | local template of PlayerPreview |
| `PlayerSetupTemplate` | partial | `FreeGame/FreeGamePanel.cs`, `FreeGame/SlotColumn.cs` | S 005e6f50 | local template of PlayerOne..PlayerSix and the remake's PlayerSeven, PlayerEight; members partial (see their rows); the remake's difficulty list `PlayerDifficulty` under the tribe, where the avatar stands (core.game's `patches/ai-difficulty.xml`, `AiDifficulties`: a computer's levels, then every offered AI profile that is no level; hidden in a human's or a closed row, its place kept); the remake's slot column below it, a `SlotSettings` container of the set's listed slot settings (a mod's) put into the row template when the set declares one (core.game's `patches/slot-settings.xml`: the templates `SlotSettingsTemplate` with two places, `SlotSettingCombo`, `SlotSettingEdit` in the room's text field look, `SlotSettingMore` and `SlotSettingsPanel`) |
| `PlayerSetupTemplate/avatar` | partial | `FreeGame/FreeGamePanel.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 005e7830, S 0060e9a0 | created as an empty control: the portrait branch of PlayerRow_Refresh (hidden when the tribe is -1 or the row is out of range, else shown for kind != 0, Avatar::SetNameFromTribe with level + 1 for a computer, 2 otherwise) is not ported |
| `PlayerSetupTemplate/PlayerType` | partial | `FreeGame/FreeGamePanel.cs`, `Sadk.Presentation/Ui/UiChoices.cs` | S 005e8820, S 005e8200, S 005e7830 | row 0 shows !Player first: the profile name (UserProfile +0x5c, S 005e8820) is not read; the remake's own: the combo says who sits there, !Player or !core.game.ai ("AI") in row 0 (a computer there makes the match watched), !Closed or !core.game.ai in the others, and a computer's level is chosen in `PlayerDifficulty` (core.game's !core.game.ai.easy .. .hard; the original lists !CPU Easy .. !CPU Hard here, S 005e8820); changes are dropped while the map chooser is open; the original drops only clicks (S 005e8050 tests the chooser, S 005e8200 does not); UiCombo approximates ComboBoxNew (S 004cc180, S 004cb9e0, S 004cb2b0): the chosen text is a label 6 px in instead of the header button caption at its text offset, fitted by the ... rule S 004b4e60; the header is not marked while open; the rows are not shifted up at the screen bottom; disabled look is a 0.5 modulate of the whole combo, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `PlayerSetupTemplate/PlayerTribe` | partial | `FreeGame/FreeGamePanel.cs`, `Sadk.Presentation/Ui/UiChoices.cs` | S 005e8200, S 005e7830 | changes are dropped while the map chooser is open; the original drops only clicks (S 005e8050 tests the chooser, S 005e8200 does not); UiCombo approximates ComboBoxNew (S 004cc180, S 004cb9e0, S 004cb2b0): the chosen text is a label 6 px in instead of the header button caption at its text offset, fitted by the ... rule S 004b4e60; the header is not marked while open; the rows are not shifted up at the screen bottom; disabled look is a 0.5 modulate of the whole combo, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `PlayerSetupTemplate/PlayerTeam` | partial | `FreeGame/FreeGamePanel.cs`, `TeamEmblems.cs` | S 005e8050, S 005e7830 | team cycle complete, a team per row that plays (the original's wraps at six, S 005e8050; the remake's, as the room's); a team without an emblem shows its number in the button's text (core.game's `patches/team-numbers.xml`, the room's look; `TeamEmblems`); the OverlayButton member highlight (S 004b2280, template freegamebutton) is not built; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `PlayerSetupTemplate/PlayerTeam/team0` | built | `FreeGame/FreeGamePanel.cs`, `TeamEmblems.cs` | S 005e7830 | only team<team + 1> is shown; team1 .. are made from the emblems' table (the original's six, then the data's `visuals/team-emblems.xml`) |
| `PlayerSetupTemplate/PlayerTeam/team1` | built | `FreeGame/FreeGamePanel.cs`, `TeamEmblems.cs` | S 005e7830 | only team<team + 1> is shown; team1 .. are made from the emblems' table (the original's six, then the data's `visuals/team-emblems.xml`) |
| `PlayerSetupTemplate/PlayerTeam/team2` | built | `FreeGame/FreeGamePanel.cs`, `TeamEmblems.cs` | S 005e7830 | only team<team + 1> is shown; team1 .. are made from the emblems' table (the original's six, then the data's `visuals/team-emblems.xml`) |
| `PlayerSetupTemplate/PlayerTeam/team3` | built | `FreeGame/FreeGamePanel.cs`, `TeamEmblems.cs` | S 005e7830 | only team<team + 1> is shown; team1 .. are made from the emblems' table (the original's six, then the data's `visuals/team-emblems.xml`) |
| `PlayerSetupTemplate/PlayerTeam/team4` | built | `FreeGame/FreeGamePanel.cs`, `TeamEmblems.cs` | S 005e7830 | only team<team + 1> is shown; team1 .. are made from the emblems' table (the original's six, then the data's `visuals/team-emblems.xml`) |
| `PlayerSetupTemplate/PlayerTeam/team5` | built | `FreeGame/FreeGamePanel.cs`, `TeamEmblems.cs` | S 005e7830 | only team<team + 1> is shown; team1 .. are made from the emblems' table (the original's six, then the data's `visuals/team-emblems.xml`) |
| `PlayerSetupTemplate/PlayerTeam/team6` | built | `FreeGame/FreeGamePanel.cs`, `TeamEmblems.cs` | S 005e7830 | only team<team + 1> is shown; team1 .. are made from the emblems' table (the original's six, then the data's `visuals/team-emblems.xml`) |
| `PlayerSetupTemplate/PlayerColor` | partial | `FreeGame/FreeGamePanel.cs` | S 005e8050, S 005e7830 | colour cycle complete, through the players' palette (the original's `mod 8`, the remake's twelve: `PlayerPalette`); the OverlayButton member highlight (S 004b2280, template freegamebutton) is not built; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `PlayerSetupTemplate/PlayerColor/PlayerColorBlob` | built | `FreeGame/FreeGamePanel.cs` | S 005e7830 | drawn in the slot colour (the table S 0087f8c8, filled from menu.cfg; past its eight the palette's, `PlayerPalette`) |
| `PlayerSetupTemplate/PlayerHQ` | partial | `FreeGame/FreeGamePanel.cs` | S 005e8050, S 005e7830 | start cycle and caption (start + 1 or ?, in the slot colour) complete; the OverlayButton member highlight (S 004b2280, template freegamebutton) is not built; the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog` | partial | `FreeGame/FreeGamePanel.cs` | S 005e8820, S 005e8050 | no 0.2 s fade-in on opening (BindWidgets S 005e8820) and no fade-out on Leave or Start (S 005e8050); SetWorldActive (S 005e8820) has no counterpart without the 3D main menu |
| `Dialog/closeButton` | partial | `FreeGame/FreeGamePanel.cs` | S 005e8050 | leaves like LeaveButton; no 0.2 s fade-out, and the start does not wait for it (S 005e8050, Main::Update S 005e3810); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog/PlayerSetupPanel` | built | `FreeGame/FreeGamePanel.cs` | S 005e8820 | the remake's rows `PlayerSeven` and `PlayerEight` (core.game's patch `patches/free-game-rows.xml`: a fourth column, the dialog, the settings panel and this panel 68 pixels wider, rows 1 to 4 above and 5 to 8 below), one per slot of a match; a map offers the rows of its start positions |
| `Dialog/PlayerSetupPanel/PlayerOne` | built | `FreeGame/FreeGamePanel.cs` | S 005e6f50, S 005e7830 | one player row (container; its members have their own rows) |
| `Dialog/PlayerSetupPanel/PlayerOne/PlayerPreview` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | drawn empty, as the original [inferred]: the template shape has no texture and the free game never sets one (only the lobby UpdatePlayerRow S 00454db8 reads PlayerPreview) |
| `Dialog/PlayerSetupPanel/PlayerTwo` | built | `FreeGame/FreeGamePanel.cs` | S 005e6f50, S 005e7830 | one player row (container; its members have their own rows) |
| `Dialog/PlayerSetupPanel/PlayerTwo/PlayerPreview` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | drawn empty, as the original [inferred]: the template shape has no texture and the free game never sets one (only the lobby UpdatePlayerRow S 00454db8 reads PlayerPreview) |
| `Dialog/PlayerSetupPanel/PlayerThree` | built | `FreeGame/FreeGamePanel.cs` | S 005e6f50, S 005e7830 | one player row (container; its members have their own rows) |
| `Dialog/PlayerSetupPanel/PlayerThree/PlayerPreview` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | drawn empty, as the original [inferred]: the template shape has no texture and the free game never sets one (only the lobby UpdatePlayerRow S 00454db8 reads PlayerPreview) |
| `Dialog/PlayerSetupPanel/PlayerFour` | built | `FreeGame/FreeGamePanel.cs` | S 005e6f50, S 005e7830 | one player row (container; its members have their own rows) |
| `Dialog/PlayerSetupPanel/PlayerFour/PlayerPreview` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | drawn empty, as the original [inferred]: the template shape has no texture and the free game never sets one (only the lobby UpdatePlayerRow S 00454db8 reads PlayerPreview) |
| `Dialog/PlayerSetupPanel/PlayerFive` | built | `FreeGame/FreeGamePanel.cs` | S 005e6f50, S 005e7830 | one player row (container; its members have their own rows) |
| `Dialog/PlayerSetupPanel/PlayerFive/PlayerPreview` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | drawn empty, as the original [inferred]: the template shape has no texture and the free game never sets one (only the lobby UpdatePlayerRow S 00454db8 reads PlayerPreview) |
| `Dialog/PlayerSetupPanel/PlayerSix` | built | `FreeGame/FreeGamePanel.cs` | S 005e6f50, S 005e7830 | one player row (container; its members have their own rows) |
| `Dialog/PlayerSetupPanel/PlayerSix/PlayerPreview` | built | `Sadk.Presentation/Ui/UiWidgets.cs` |  | drawn empty, as the original [inferred]: the template shape has no texture and the free game never sets one (only the lobby UpdatePlayerRow S 00454db8 reads PlayerPreview) |
| `Dialog/GameSettingsPanel` | built | `FreeGame/FreeGamePanel.cs` | S 005e8820 | gets the remake-own GodMode combo and MapMods line added to a copy of the layout |
| `Dialog/GameSettingsPanel/MapPreviewFrame` | built | `FreeGame/FreeGamePanel.cs` | S 005e8820 |  |
| `Dialog/GameSettingsPanel/MapPreviewFrame/MapPreview` | partial | `FreeGame/FreeGamePanel.cs` | S 005e7220 | fill as UpdateMapPreviewImage (the package picture in place of the .bmp search, frontend-screens.md §3.4); the layout clipping="true" is not honoured (UiBuilder ignores clipping) |
| `Dialog/GameSettingsPanel/MapPreviewFrame/MapPreview/t_start` | built | `FreeGame/FreeGamePanel.cs` | S 005e7cc0 | local template of start0..7 |
| `Dialog/GameSettingsPanel/MapPreviewFrame/MapPreview/start0` | built | `FreeGame/FreeGamePanel.cs` | S 005e7cc0 | placed, numbered and coloured by colour index i as MapPreview_PlaceStartMarkers |
| `Dialog/GameSettingsPanel/MapPreviewFrame/MapPreview/start1` | built | `FreeGame/FreeGamePanel.cs` | S 005e7cc0 | placed, numbered and coloured by colour index i as MapPreview_PlaceStartMarkers |
| `Dialog/GameSettingsPanel/MapPreviewFrame/MapPreview/start2` | built | `FreeGame/FreeGamePanel.cs` | S 005e7cc0 | placed, numbered and coloured by colour index i as MapPreview_PlaceStartMarkers |
| `Dialog/GameSettingsPanel/MapPreviewFrame/MapPreview/start3` | built | `FreeGame/FreeGamePanel.cs` | S 005e7cc0 | placed, numbered and coloured by colour index i as MapPreview_PlaceStartMarkers |
| `Dialog/GameSettingsPanel/MapPreviewFrame/MapPreview/start4` | built | `FreeGame/FreeGamePanel.cs` | S 005e7cc0 | placed, numbered and coloured by colour index i as MapPreview_PlaceStartMarkers |
| `Dialog/GameSettingsPanel/MapPreviewFrame/MapPreview/start5` | built | `FreeGame/FreeGamePanel.cs` | S 005e7cc0 | placed, numbered and coloured by colour index i as MapPreview_PlaceStartMarkers |
| `Dialog/GameSettingsPanel/MapPreviewFrame/MapPreview/start6` | built | `FreeGame/FreeGamePanel.cs` | S 005e7cc0 | placed, numbered and coloured by colour index i as MapPreview_PlaceStartMarkers |
| `Dialog/GameSettingsPanel/MapPreviewFrame/MapPreview/start7` | built | `FreeGame/FreeGamePanel.cs` | S 005e7cc0 | placed, numbered and coloured by colour index i as MapPreview_PlaceStartMarkers |
| `Dialog/GameSettingsPanel/MapPreviewFrame/SelectMapButton` | built | `FreeGame/FreeGamePanel.cs` | S 005e8050 | opens the map chooser (hotkey m); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog/GameSettingsPanel/MapName` | built | `FreeGame/FreeGamePanel.cs` | S 005e8410 | as SetMap: title cut before (, w x h, start count |
| `Dialog/GameSettingsPanel/MapSize` | built | `FreeGame/FreeGamePanel.cs` | S 005e8410 | as SetMap: title cut before (, w x h, start count |
| `Dialog/GameSettingsPanel/MaxPlayer` | built | `FreeGame/FreeGamePanel.cs` | S 005e8410 | as SetMap: title cut before (, w x h, start count |
| `Dialog/GameSettingsPanel/StartResources` | partial | `FreeGame/FreeGamePanel.cs`, `Sadk.Presentation/Ui/UiChoices.cs`, `src/Base/core.game/patches/free-game.xml` | S 005e8820, S 005e8200, S 005e8410 | the remake's fourth entry !LOBBY_MATCHMAKING_STARTRESOURCES_HARDCORE (3, hardcore, the campaign's diamond) through core.game's patches/free-game.xml (the original's three: HIGH, MEDIUM, LOW); changes are dropped while the map chooser is open; the original drops only clicks (S 005e8050 tests the chooser, S 005e8200 does not); UiCombo approximates ComboBoxNew (S 004cc180, S 004cb9e0, S 004cb2b0): the chosen text is a label 6 px in instead of the header button caption at its text offset, fitted by the ... rule S 004b4e60; the header is not marked while open; the rows are not shifted up at the screen bottom; disabled look is a 0.5 modulate of the whole combo, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog/GameSettingsPanel/StartResources/description` | built | `FreeGame/FreeGamePanel.cs` | S 004a76c0, S 004a0500 | the descriptor label above the combo (the widget own text) |
| `Dialog/GameSettingsPanel/WinCondition` | partial | `FreeGame/FreeGamePanel.cs`, `Sadk.Presentation/Ui/UiChoices.cs` | S 005e8820, S 005e8200, S 005e8410 | changes are dropped while the map chooser is open; the original drops only clicks (S 005e8050 tests the chooser, S 005e8200 does not); UiCombo approximates ComboBoxNew (S 004cc180, S 004cb9e0, S 004cb2b0): the chosen text is a label 6 px in instead of the header button caption at its text offset, fitted by the ... rule S 004b4e60; the header is not marked while open; the rows are not shifted up at the screen bottom; disabled look is a 0.5 modulate of the whole combo, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog/GameSettingsPanel/WinCondition/description` | built | `FreeGame/FreeGamePanel.cs` | S 004a76c0, S 004a0500 | the descriptor label above the combo (the widget own text) |
| `Dialog/GameSettingsPanel/FogOfWar` | partial | `FreeGame/FreeGamePanel.cs`, `Sadk.Presentation/Ui/UiChoices.cs` | S 005e8820, S 005e8200, S 005e8410 | the remake's own: disabled and shown off while row 0 is a computer's (a watched match reveals the map); changes are dropped while the map chooser is open; the original drops only clicks (S 005e8050 tests the chooser, S 005e8200 does not); UiCombo approximates ComboBoxNew (S 004cc180, S 004cb9e0, S 004cb2b0): the chosen text is a label 6 px in instead of the header button caption at its text offset, fitted by the ... rule S 004b4e60; the header is not marked while open; the rows are not shifted up at the screen bottom; disabled look is a 0.5 modulate of the whole combo, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog/GameSettingsPanel/FogOfWar/description` | built | `FreeGame/FreeGamePanel.cs` | S 004a76c0, S 004a0500 | the descriptor label above the combo (the widget own text) |
| `Dialog/LeaveButton` | partial | `FreeGame/FreeGamePanel.cs` | S 005e8050 | hotkey Esc; no 0.2 s fade-out, and the start does not wait for it (S 005e8050, Main::Update S 005e3810); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog/ReadyButton` | partial | `FreeGame/FreeGamePanel.cs` | S 005e8050, S 005e77c0 | start rule complete (S 005e77c0); no 0.2 s fade-out, and the start does not wait for it (S 005e8050, Main::Update S 005e3810); disabled look is a 0.5 modulate, not the shape disabledColor 0.4667 (S 004aa700); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog/title` | built | `FreeGame/FreeGamePanel.cs` |  |  |

### menuselectmapdialog.xml

The map chooser `nMenu::SelectMapDialog` S 00614410 (frontend-screens.md §2.3, §3.5). 4 built, 4 partial.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog` | built | `FreeGame/SelectMapDialog.cs` | S 00614410, S 00615430 | the chooser frame inside the free-game panel |
| `Dialog/closeButton` | built | `FreeGame/SelectMapDialog.cs` | S 00614ac0 | closes without a choice (hotkey Esc); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog/title` | built | `FreeGame/SelectMapDialog.cs` |  |  |
| `Dialog/MapList` | partial | `FreeGame/SelectMapDialog.cs`, `Sadk.Presentation/Ui/UiChoices.cs` | S 00615370, S 00614ec0, S 00612e70, S 00614b50 | rows, colours, selection and double click built; user maps (type 3, own colour, listed after the install maps, S 00615370) are not listed apart; a ListBox2 (Panels/UiList: rows stacked by their heights, clipped to the list by clipping="true", rows outside hidden, the slider's row steps and the wheel); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog/MapList/slider` | partial | `Sadk.Presentation/Ui/UiChoices.cs` | S 004b94c0 | a SliderEx of template sliderV (Sadk.Presentation/Ui/UiSliderEx.cs) at the layout's place, stepping the list by rows; [inferred] whether a press on the throttle picture reaches the slider |
| `Dialog/OkayButton` | partial | `FreeGame/SelectMapDialog.cs` | S 00612e70, S 00614ac0, S 00615370 | the remake disables it until a row is selected; the original leaves it enabled after RefreshMapList (S 00615370) and only a selection change sets it (S 00612e70); Enter (its hotkey) closes the remake dialog without a valid row where the original OK does nothing (S 00614ac0); the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog/AbortButton` | built | `FreeGame/SelectMapDialog.cs` | S 00614ac0 | the click sound uiClick0 (Button::OnClicked S 004b12d0) |
| `Dialog/text` | partial | `FreeGame/SelectMapDialog.cs` |  | built and shows nothing; the remake marks its reading [inferred] and frontend-screens.md §3.5 leaves open whether the original draws it |

### menuoptions.xml

The options panel `nMenu::OptionsPanel` S 005e62f0, on the main menu, in the match (`btOptions`, `cbMenu` Options) and in the lobby (the image names the file `menuOptions.xml`; frontend-screens.md §2.5, §3.7), as the remake's tabbed options in the original's look (the maintainer, 2026-10-19: every setting once): `Options/OptionsPanel.cs` builds the frame and the close button from this layout, the tab control from `menuIngameSettings.xml`'s `tab` (same frame; template `tabControl`, `Sadk.Presentation/Ui/UiWidgets.cs` `UiTabs`) and on its pages the headline bars with their controls (`Options/OptionsLayout.cs`): Graphics (a display group and `barVideo`), Shadows, Quality, Sound (`barAudio`), Keys, Interface, Mods (core.game's settings in `barInput` and `barGame`, a group per other mod). The original's controls that stay keep their elements and value mapping (`Options/OriginalOptions.cs`: S 005e5bd0, S 005e55b0, S 005e5560, S 005e54d0, S 005e64b0); where the remake has a finer control for the same value, that is shown instead, and the options that do nothing today (the lobby's invert mouse, the connection type, `cDetail`, `cTextureQuality`) and the lobby's graphics options (the game's own settings draw the lobby, `LobbyGraphics`) are not shown (`OptionsLayout.OriginalPlaces`); `engine.options` is routed to it (`Options/OptionsOverlay.cs`). 43 built, 3 partial, 42 missing (not shown by that decision).

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `t_headlinebar` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | the bars of every tab (the original's barVideo, barAudio, barInput, barGame and the remake's groups), as wide as the tab page |
| `t_slidersubline` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Sadk.Presentation/Ui/UiElement.cs | S 005e6780 | local template of the option controls (and of the remake's) |
| `t_sliderVolume` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Sadk.Presentation/Ui/UiElement.cs | S 005e6780 | local template of the option controls (and of the remake's) |
| `t_sliderVolume/min` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Sadk.Presentation/Ui/UiElement.cs | S 005e6780 | local template of the option controls (and of the remake's) |
| `t_sliderVolume/max` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Sadk.Presentation/Ui/UiElement.cs | S 005e6780 | local template of the option controls (and of the remake's) |
| `t_sliderVolumeHeadline` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Sadk.Presentation/Ui/UiElement.cs | S 005e6780 | local template of the option controls (and of the remake's) |
| `t_combo` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Sadk.Presentation/Ui/UiElement.cs | S 005e6780 | local template of the option controls (and of the remake's) |
| `t_comboLowMedHigh` | missing |  | S 005e6780 | local template of cGroundDetail, cShadowQuality, cShadowDetail, cMirrorStrength, cMirrorQuality, cObjectDetails, cDetail, cTextureQuality, cLobbyObjectDetails, none of which the tabs show (maintainer, 2026-10-19: every setting once) |
| `t_comboLowHigh` | missing |  | S 005e6780 | local template of cLobbyShaderDetail, cLobbyTextureQuality, none of which the tabs show (maintainer, 2026-10-19: every setting once) |
| `t_comboOffLowMedHigh` | missing |  | S 005e6780 | local template of cLobbyShadowQuality, none of which the tabs show (maintainer, 2026-10-19: every setting once) |
| `t_comboStaticRealtime` | missing |  | S 005e6780 | local template of cLobbyMirrorQuality, none of which the tabs show (maintainer, 2026-10-19: every setting once) |
| `t_comboOffOn` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Sadk.Presentation/Ui/UiElement.cs | S 005e6780 | local template of the option controls (and of the remake's) |
| `t_combodesc` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Sadk.Presentation/Ui/UiElement.cs | S 005e6780 | local template of the option controls (and of the remake's) |
| `closeButton` | built | Options/OptionsPanel.cs | S 005e5b70, S 005e61b0 | Esc and the click fade the panel out over 0.2 s (smoother-step); the game writes settings.xml |
| `barNetwork` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the connection type is only stored (NetworkSettings) while the remake has no network session (maintainer, 2026-10-19: only options that do something) |
| `barNetwork/desc` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the connection type is only stored (NetworkSettings) while the remake has no network session (maintainer, 2026-10-19: only options that do something) |
| `barNetwork/networkBase` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the connection type is only stored (NetworkSettings) while the remake has no network session (maintainer, 2026-10-19: only options that do something) |
| `barNetwork/networkBase/cConnectionType` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the connection type is only stored (NetworkSettings) while the remake has no network session (maintainer, 2026-10-19: only options that do something) |
| `barNetwork/networkBase/cConnectionType/desc` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the connection type is only stored (NetworkSettings) while the remake has no network session (maintainer, 2026-10-19: only options that do something) |
| `barGame` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e62f0 | core.game's group on the Game tab after the interface: the autosave and the remake's pause band |
| `barGame/desc` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | its title |
| `barGame/gameBase` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e62f0 | holds cAutosave and the pause band |
| `barGame/gameBase/cAutosave` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Options/OriginalOptions.cs | S 005e5bd0, S 005e55b0 | core.game's user setting; the autosave is built (Autosave.cs, S 0078b040) |
| `barGame/gameBase/cAutosave/desc` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barInput` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e62f0 | core.game's group on the Controls tab above the key bindings, with the remake's camera style and zoom |
| `barInput/desc` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | its title |
| `barInput/inputBase` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e62f0 | its five controls in their order, then the remake's |
| `barInput/inputBase/sScrollSpeed` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Options/OriginalOptions.cs | S 005e5bd0, S 005e55b0 | the original's match camera (Camera/MatchCamera.cs) |
| `barInput/inputBase/sScrollSpeed/min` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barInput/inputBase/sScrollSpeed/max` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barInput/inputBase/sScrollSpeed/headline` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barInput/inputBase/cInvertScrolling` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Options/OriginalOptions.cs | S 005e5bd0, S 005e55b0 | the original's match camera |
| `barInput/inputBase/cInvertScrolling/desc` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barInput/inputBase/cBorderScrolling` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Options/OriginalOptions.cs | S 005e5bd0, S 005e55b0 | the original's match camera |
| `barInput/inputBase/cBorderScrolling/desc` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barInput/inputBase/cSmartCursor` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Options/OriginalOptions.cs | S 005e5bd0, S 005e55b0 | action panel and message boxes |
| `barInput/inputBase/cSmartCursor/desc` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barInput/inputBase/cFreeCamera` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Options/OriginalOptions.cs | S 005e5bd0, S 005e55b0 | the look-around's vertical axis of the original's match camera |
| `barInput/inputBase/cFreeCamera/desc` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barAudio` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e62f0 | the Sound tab's group, with the remake's ambience, voice and mute |
| `barAudio/desc` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | its title |
| `barAudio/audioBase` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e62f0 | the four sliders in their places |
| `barAudio/audioBase/masterVol` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Options/OriginalOptions.cs | S 005e5bd0, S 005e55b0 | applied at once and shown |
| `barAudio/audioBase/masterVol/headline` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barAudio/audioBase/musicVol` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Options/OriginalOptions.cs | S 005e5bd0, S 005e55b0 | applied at once and shown |
| `barAudio/audioBase/musicVol/headline` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barAudio/audioBase/effectVol` | partial | Options/OptionsPanel.cs | S 005e5bd0, S 005e55b0 | sets and shows the effects (category 3) only: the original's also sets the ambience (category 0, case 18), which has its own slider here (every setting once) |
| `barAudio/audioBase/effectVol/headline` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barAudio/audioBase/interfaceVol` | partial | Options/OptionsPanel.cs | S 005e5bd0, S 005e55b0 | sets and shows the interface only: the original's category 2 holds the voice too, which has its own slider here |
| `barAudio/audioBase/interfaceVol/headline` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barVideoLobby` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby's graphics options are the game's own settings (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21), and its invert mouse does nothing without a walkable lobby (stored in core.game's user settings) |
| `barVideoLobby/desc` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby's graphics options are the game's own settings (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21), and its invert mouse does nothing without a walkable lobby (stored in core.game's user settings) |
| `barVideoLobby/videoLobbyBase` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby's graphics options are the game's own settings (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21), and its invert mouse does nothing without a walkable lobby (stored in core.game's user settings) |
| `barVideoLobby/videoLobbyBase/cLobbyShadowQuality` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby is drawn with the game's own graphics settings, which the Display and Graphics tabs show once (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21: one set for the match and the lobby); the control's value mapping writes and shows those settings (`Options/OriginalOptions.cs`) |
| `barVideoLobby/videoLobbyBase/cLobbyShadowQuality/desc` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby is drawn with the game's own graphics settings, which the Display and Graphics tabs show once (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21: one set for the match and the lobby); the control's value mapping writes and shows those settings (`Options/OriginalOptions.cs`) |
| `barVideoLobby/videoLobbyBase/cLobbyMirrorQuality` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby is drawn with the game's own graphics settings, which the Display and Graphics tabs show once (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21: one set for the match and the lobby); the control's value mapping writes and shows those settings (`Options/OriginalOptions.cs`) |
| `barVideoLobby/videoLobbyBase/cLobbyMirrorQuality/desc` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby is drawn with the game's own graphics settings, which the Display and Graphics tabs show once (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21: one set for the match and the lobby); the control's value mapping writes and shows those settings (`Options/OriginalOptions.cs`) |
| `barVideoLobby/videoLobbyBase/cLobbyShaderDetail` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby is drawn with the game's own graphics settings, which the Display and Graphics tabs show once (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21: one set for the match and the lobby); the control's value mapping writes and shows those settings (`Options/OriginalOptions.cs`) |
| `barVideoLobby/videoLobbyBase/cLobbyShaderDetail/desc` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby is drawn with the game's own graphics settings, which the Display and Graphics tabs show once (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21: one set for the match and the lobby); the control's value mapping writes and shows those settings (`Options/OriginalOptions.cs`) |
| `barVideoLobby/videoLobbyBase/cLobbyTextureQuality` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby is drawn with the game's own graphics settings, which the Display and Graphics tabs show once (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21: one set for the match and the lobby); the control's value mapping writes and shows those settings (`Options/OriginalOptions.cs`) |
| `barVideoLobby/videoLobbyBase/cLobbyTextureQuality/desc` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby is drawn with the game's own graphics settings, which the Display and Graphics tabs show once (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21: one set for the match and the lobby); the control's value mapping writes and shows those settings (`Options/OriginalOptions.cs`) |
| `barVideoLobby/videoLobbyBase/cLobbyObjectDetails` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby is drawn with the game's own graphics settings, which the Display and Graphics tabs show once (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21: one set for the match and the lobby); the control's value mapping writes and shows those settings (`Options/OriginalOptions.cs`) |
| `barVideoLobby/videoLobbyBase/cLobbyObjectDetails/desc` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the lobby is drawn with the game's own graphics settings, which the Display and Graphics tabs show once (`Sadk.Presentation/Lobby/LobbyGraphics.cs`; the maintainer, 2026-11-21: one set for the match and the lobby); the control's value mapping writes and shows those settings (`Options/OriginalOptions.cs`) |
| `barVideoLobby/videoLobbyBase/cLobbyInvertMouse` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the remake has no walkable lobby (the original disables it without one); the value stays stored in core.game's user settings |
| `barVideoLobby/videoLobbyBase/cLobbyInvertMouse/desc` | missing |  | S 005e62f0, S 005e5bd0, S 005e55b0 | not shown: the remake has no walkable lobby (the original disables it without one); the value stays stored in core.game's user settings |
| `barVideo` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e62f0 | the Display tab's first group (its title "!VIDEO"), as the original's the window first (`cVideoMode`, the display mode, the screen, V-Sync, the frame limit), then the graphics preset and the picture's quality settings |
| `barVideo/desc` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | its title |
| `barVideo/videoBase` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e62f0 | holds the renderer's world settings (the remake's controls) |
| `barVideo/videoBase/cVideoMode` | partial | Options/OptionsPanel.cs, Options/OptionsLayout.cs, Options/OriginalOptions.cs | S 005e64b0, S 005e55b0, S 005e5bd0 | in the Graphics tab's display group; the sizes are the screen's and the common ones (Godot lists no display modes; their order ascending [inferred]); a full screen keeps the screen's resolution, so a chosen size applies to the window |
| `barVideo/videoBase/cVideoMode/desc` | built | Options/OptionsPanel.cs, Options/OptionsLayout.cs | S 005e6780 | label of its control |
| `barVideo/videoBase/cDisplayMode` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control winMode (windowed, borderless or exclusive full screen) (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cDisplayMode/desc` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control winMode (windowed, borderless or exclusive full screen) (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cGroundDetail` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxGroundDetail (a slider 0..1) (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cGroundDetail/desc` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxGroundDetail (a slider 0..1) (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cShadowQuality` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxShadows and gfxShadowMapSize (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cShadowQuality/desc` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxShadows and gfxShadowMapSize (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cShadowDetail` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxShadowQuality (the level 0..6) (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cShadowDetail/desc` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxShadowQuality (the level 0..6) (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cMirrorStrength` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxReflectionDetail (0..4) (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cMirrorStrength/desc` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxReflectionDetail (0..4) (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cMirrorQuality` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxMirrorQuality (a slider 0.25..1) (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cMirrorQuality/desc` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxMirrorQuality (a slider 0.25..1) (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cObjectDetails` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxBuildingLod and gfxObjectDetails (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cObjectDetails/desc` | missing |  | S 005e5bd0, S 005e55b0 | its value is shown by the remake's finer control gfxBuildingLod and gfxObjectDetails (maintainer, 2026-10-19: every setting once); the original's mapping (OriginalOptions) holds for the stored value |
| `barVideo/videoBase/cDetail` | missing |  | S 005e5bd0, S 005e55b0 | not shown: stored, no effect yet (the priority gate of map objects is not applied (S 0068d360)); the maintainer may decide to show it |
| `barVideo/videoBase/cDetail/desc` | missing |  | S 005e5bd0, S 005e55b0 | not shown: stored, no effect yet (the priority gate of map objects is not applied (S 0068d360)); the maintainer may decide to show it |
| `barVideo/videoBase/cTextureQuality` | missing |  | S 005e5bd0, S 005e55b0 | not shown: stored, no effect yet (the texture reduction is not applied (S 004e79f0)); the maintainer may decide to show it |
| `barVideo/videoBase/cTextureQuality/desc` | missing |  | S 005e5bd0, S 005e55b0 | not shown: stored, no effect yet (the texture reduction is not applied (S 004e79f0)); the maintainer may decide to show it |

### menusplash_dev.xml

The logo sequence `nMenu::Splash` S 0060ba30 (frontend-screens.md §3.1). 16 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `backdrop` | missing |  | S 0060b7d0, S 0060bbd0, S 0060c5a0 | logo sequence member; the remake has no logo sequence (its boot shows its own install and conversion screens) |
| `logo` | missing |  | S 0060b7d0 | logo sequence member; hidden by the layout |
| `continue` | missing |  | S 0060b7d0 | logo sequence member; hidden by the layout |
| `text0` | missing |  | S 0060b7d0, S 0060bbd0, S 0060c5a0 | logo sequence member; the remake has no logo sequence (its boot shows its own install and conversion screens) |
| `text1` | missing |  | S 0060b7d0 | logo sequence member; hidden by the layout |
| `text2` | missing |  | S 0060b7d0, S 0060bbd0, S 0060c5a0 | logo sequence member; the remake has no logo sequence (its boot shows its own install and conversion screens) |
| `contBar` | missing |  | S 0060c5a0 | created by the factory hidden, shown in state 3 of the logo sequence |
| `contBar/blackBar0` | missing |  | S 0060c5a0 | created by the factory hidden, shown in state 3 of the logo sequence |
| `contBar/blackBar1` | missing |  | S 0060c5a0 | created by the factory hidden, shown in state 3 of the logo sequence |
| `contBar/redBar` | missing |  | S 0060c5a0 | created by the factory hidden, shown in state 3 of the logo sequence |
| `contBar/goldBar0` | missing |  | S 0060c5a0 | created by the factory hidden, shown in state 3 of the logo sequence |
| `contBar/goldBar1` | missing |  | S 0060c5a0 | created by the factory hidden, shown in state 3 of the logo sequence |
| `contBar/progressText` | missing |  | S 0060c5a0 | created by the factory hidden, shown in state 3 of the logo sequence |
| `contBar/lightBar` | missing |  | S 0060c5a0 | created by the factory hidden, shown in state 3 of the logo sequence |
| `contBar/glow` | missing |  | S 0060c5a0 | created by the factory hidden, shown in state 3 of the logo sequence |
| `video` | missing |  | S 0060b7d0, S 0060bbd0, S 0060c5a0 | logo sequence member; the remake has no logo sequence (its boot shows its own install and conversion screens) |

### menusplash.xml

Not loaded by the image (frontend-screens.md §1). 8 unused.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `backdrop` | unused |  |  | file not loaded: the image names menusplash_dev.xml and no menusplash.xml (string search; frontend-screens.md §1) |
| `background` | unused |  |  | file not loaded: the image names menusplash_dev.xml and no menusplash.xml (string search; frontend-screens.md §1) |
| `logo` | unused |  |  | file not loaded: the image names menusplash_dev.xml and no menusplash.xml (string search; frontend-screens.md §1) |
| `continue` | unused |  |  | file not loaded: the image names menusplash_dev.xml and no menusplash.xml (string search; frontend-screens.md §1) |
| `text0` | unused |  |  | file not loaded: the image names menusplash_dev.xml and no menusplash.xml (string search; frontend-screens.md §1) |
| `text1` | unused |  |  | file not loaded: the image names menusplash_dev.xml and no menusplash.xml (string search; frontend-screens.md §1) |
| `text2` | unused |  |  | file not loaded: the image names menusplash_dev.xml and no menusplash.xml (string search; frontend-screens.md §1) |
| `video` | unused |  |  | file not loaded: the image names menusplash_dev.xml and no menusplash.xml (string search; frontend-screens.md §1) |

### menucampaign.xml

Not loaded by the image (frontend-screens.md §1). 1 unused.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `*` | unused |  |  | file not loaded: no string menucampaign in the image (frontend-screens.md §1); one root element, no children |

## Shared

### templates.xml

The templates every layout applies with `template="X"` (ingame-ui.md §3.1.3) and the ones code applies by name; one entry per template, covering its subtree. A template is `built` when the remake applies it (through `Sadk.Presentation/Ui/UiElement.cs` for the users it builds, or by name where the original applies it by name); the users' behaviour is in their own rows, and the notes count the game users the remake does not build yet. 100 built, 8 partial, 65 missing, 115 unused.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `clock/*` | built | `InfoMaps/UiClockSymbol.cs` | S 0062ee50, S 0062f010, S 0062f070, S 0062ecd0 | users: templates `overlayBuilding`, `overlayFight`; the fight overlay's clock (frames pic0..7, the counting number); overlayBuilding/clocksymbol is never created: it has controltype only through this template, and Factory::CreateChildrenFromXml S 004c21d0 reads controltype from the child's own element |
| `buff/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `t_sacrificebutton` |
| `buffsmall/*` | unused |  |  | users: templates `buffsmall0`, `buffsmall1`, `buffsmall10`, `buffsmall11` …; no user that the image applies, no string in the image [known: string search] |
| `buffsmall0/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall1/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall2/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall3/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall4/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall5/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall6/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall7/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall8/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall9/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall10/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall11/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall12/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall13/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall14/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall15/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall16/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall17/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall18/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall19/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall20/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall21/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall22/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `buffsmall23/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `roundingamebuttonhighlight/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `roundingamebutton` |
| `roundingamebutton/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `btSettings`; templates `bt_action1`, `bt_action2`, `bt_action3`, `bt_action4` … |
| `bt_action1/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `selection/actionbuttonpanel/btAction1` |
| `bt_action2/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `selection/actionbuttonpanel/btAction2` |
| `bt_action3/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `selection/actionbuttonpanel/btAction3` |
| `bt_action4/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `selection/actionbuttonpanel/btAction4` |
| `bt_back/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `btBack` |
| `bt_forward/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `btForward` |
| `bt_bag/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `miniMapBorder/btQuests` |
| `bt_tutorial/*` | built | src/Sadk.Presentation/Ui/UiWidgets.cs |  | users: menuingame.xml `selectionPicture/btTutorial` |
| `bt_infomap1/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `btInfoMap1` |
| `bt_infomap2/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `btInfoMap2` |
| `bt_infomap3/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `btInfoMap3` |
| `bt_speed/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `btSpeed` |
| `bt_borders/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `btOptions` |
| `bt_statistics/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `btStatistics` |
| `smallgoodicon/*` | unused |  |  | users: templates `smallgoodicon0`, `smallgoodicon1`, `smallgoodicon10`, `smallgoodicon11` …; no user that the image applies, no string in the image [known: string search] |
| `smallgoodicon0/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon1/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon2/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon3/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon4/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon5/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon6/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon7/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon8/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon9/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon10/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon11/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon12/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon13/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon14/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon15/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon16/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon17/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon18/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon19/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon20/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon21/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `smallgoodicon22/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `combobox/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `cbMessages`; menuingame.xml `cbMenu`; lobbyWorldScreen.xml `MainMenu` |
| `comboboxSettings/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users), Sadk.Presentation/Ui/UiChoices.cs (`UiCombo`, `DropDownRules`) | S 004b29c0 | users: menuStatistics.xml `contGraphPlayers/filter`; menufreegame.xml `MatchmakingCombobox`; menuoptions.xml `t_combo`; lobbySetupGameDialog.xml `MatchmakingCombobox`; the list opens below the box, or lifted to end on the screen's bottom (LayoutItems S 004b29c0); the remake's own: a list taller than the screen shows the rows the screen holds with templates.xml `sliderV`, the chosen entry among them, the wheel over a row stepping it (the original's runs off the screen's top) |
| `banner/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menumain.xml `Banner` |
| `menubutton_tabactive/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `menubutton_tabinactive/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `tabBackground/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Tool/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Wood/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Plank/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Stone/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Pig/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Corn/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Flour/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Fish/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Flesh/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Bread/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Bread2/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Water/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Beer/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Coal/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Iron/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Gold/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Coin/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Hammer/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Sword/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_IronOre/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Donkey/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Weapons/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Bow/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Explorer/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Smelter/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Fisher/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Scholar/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Farmer/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Baker/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Hunter/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Slaughter/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Woodcutter/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Constructor/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Forester/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Miner/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Cabinetmaker/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Smith/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Brewer/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Coiner/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Miller/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Building_Helper/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Helper/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Private/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Private_first_class/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Seargeant/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Officer/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_General/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Bow_Private/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Bow_Private_first_class/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Bow_Sergeant/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Bow_Officer/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `good_Bow_General/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `goodList/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml (15); templates `goodListItems`, `goodListJobs`; every game user built or partial |
| `greenGoodArrow/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `goodIngameButton` |
| `goodNotAvailable/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `goodIngameButton` |
| `goodMoving/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `goodIngameButton` |
| `goodUpgrading/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `goodIngameButton` |
| `goodFighting/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `goodIngameButton` |
| `goodWorking/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `goodIngameButton` |
| `smallTriUp/*` | missing |  |  | users: lobbyMiniGameMatchMakingDialog.xml `Dialog/Tabs/tab1/LabelBetMin/bet/betinc`; lobbyMiniGameMatchMakingDialog.xml `Dialog/Tabs/tab1/LabelBetMin/currency/currencyinc`; scope: lobby |
| `smallTriDown/*` | missing |  |  | users: lobbyMiniGameMatchMakingDialog.xml `Dialog/Tabs/tab1/LabelBetMin/bet/betdec`; lobbyMiniGameMatchMakingDialog.xml `Dialog/Tabs/tab1/LabelBetMin/currency/currencydec`; scope: lobby |
| `smallTriLeft/*` | missing |  |  | users: lobbyMiniGameMatchMakingDialog.xml `Dialog/Tabs/tab1/LabelMaxPlayerCnt/playerdec`; lobbyMinigameDialog_Poker.xml `Dialog/editWager/decreaseWager`; scope: lobby |
| `smallTriRight/*` | missing |  |  | users: lobbyMiniGameMatchMakingDialog.xml `Dialog/Tabs/tab1/LabelMaxPlayerCnt/playerinc`; lobbyMinigameDialog_Poker.xml `Dialog/editWager/increaseWager`; scope: lobby |
| `bigTriLeft/*` | missing |  |  | users: lobbySetStackDialog.xml `Dialog/LabelStack/editWager/stackDec`; scope: lobby |
| `bigTriRight/*` | missing |  |  | users: lobbySetStackDialog.xml `Dialog/LabelStack/editWager/stackInc`; scope: lobby |
| `goodListItems/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `goodListJobs/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `selection/infoboxTerritoryBuilding/settlerList` |
| `goodIngameButton/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuIngameSettings.xml (11); menuingame.xml (7); templates `goodList`; every game user built or partial |
| `goodPic/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml (4) |
| `goodFlashIcon/*` | built | `Sadk.Presentation/Ui/UiFlash.cs` | S 00637c00, S 0064b760, S 0064b7b0, S 0064b740, S 0064b880 | nMenu::Flash: Create defaults, minScale / maxScale / scalePerFrame, StartPulse, the per-frame shrink and hide; the flash resizes itself and is aligned again by its own alignx / aligny (S 004bc0b0); users: menuingame.xml `selection/infoboxFight/flash0`, `flash1` |
| `btTactic/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `selection/infoboxFight/tactic` (built, always hidden by the box); `selection/infoboxTerritoryBuilding/defTactic` is unused |
| `container/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuIngameSettings.xml (5); menuStatistics.xml (4); menufreegame.xml (3); menuingame.xml (21); lobbyBrowseGameDialog.xml `Dialog/containerJoin`; lobbyMiniGameMatchMakingDialog.xml (6); lobbySetupGameDialog.xml (3); templates `containerBlack`; 6 game user(s) not built yet: menuStatistics.xml `contPlayerInfo`, menuStatistics.xml `contInventory`, menuStatistics.xml `contGraphInventory` … |
| `containerBlack/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuIngameSettings.xml (5); menufreegame.xml `PlayerSetupTemplate`; menufreegame.xml `Dialog/GameSettingsPanel/MapPreviewFrame`; lobbyBrowseGameDialog.xml (3); lobbySetupGameDialog.xml `PlayerSetupTemplate`; lobbySetupGameDialog.xml `Dialog/GameSettingsPanel/MapPreviewFrame` |
| `infoboxContainerText/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `selection/infoboxDepot/textSoldiers0`; menuingame.xml `selection/infoboxDepot/textSoldiers1` |
| `progressbar/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml (5); templates `overlayBuilding`, `progressbarBlue`, `progressbarGreen`, `progressbarRed` |
| `progressbarRed/*` | built | `InfoMaps/BuildingOverlayView.cs` | S 0063f550 | applied by name in code: OverlayBuilding::InitAndAttachToParent |
| `progressbarGreen/*` | built | `InfoMaps/BuildingOverlayView.cs` | S 0063f550 | applied by name in code: OverlayBuilding::InitAndAttachToParent |
| `progressbarBlue/*` | partial | Sadk.Presentation/Ui/UiElement.cs (through its users) | S 0063f550 | applied by name in code: OverlayBuilding::InitAndAttachToParent; users: menuingame.xml `selection/infoboxProduction/productivity`; the remake applies it only through its layout users, not by name as the original does |
| `progressbarSmall/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuingame.xml `sacrificePanel/buff/progress`; menuingame.xml `sacrificePanel/antibuff/progress`; templates `progressbarSmallBlue`, `progressbarSmallGreen`, `progressbarSmallRed` |
| `progressbarSmallRed/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuStatistics.xml `building/m_progress1` |
| `progressbarSmallGreen/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuStatistics.xml `building/m_progress0` |
| `progressbarSmallBlue/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `progressbarSmallest/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `progressbarSmallestGreen`, `progressbarSmallestRed`, `progressbarSmallestYellow` |
| `progressbarSmallestRed/*` | built | `InfoMaps/SoldierOverlayView.cs` | S 0063dcb0, S 0063dd30 | users: templates `overlaySoldier` |
| `progressbarSmallestGreen/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `goodIngameButton`, `overlaySoldier` |
| `progressbarSmallestYellow/*` | built | `InfoMaps/SoldierOverlayView.cs` | S 0063dcb0, S 0063dd30 | users: templates `overlaySoldier` |
| `slider/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuIngameSettings.xml (7); menuStatistics.xml `contGraphPlayers/timeScaling`; menuStatistics.xml `contGraphInventory/timeScaling`; templates `slider_snap`; 1 game user(s) not built yet: menuStatistics.xml `contGraphInventory/timeScaling` |
| `slider_snap/*` | built | Sadk.Presentation/Ui/UiWidgets.cs (through its users) |  | users: menuoptions.xml `t_sliderVolume`; menuoptions.xml `barInput/inputBase/sScrollSpeed` |
| `tabBox/*` | built | `BuildMode/BuildMenuLayout.cs` |  | users: templates `tabControl` |
| `tabButton/*` | built | `BuildMode/BuildMenuLayout.cs` |  | users: templates `tabControl` |
| `tabControl/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuIngameSettings.xml `tab`; menuStatistics.xml `tab`; menuingame.xml (4); every game user built or partial |
| `ov_bar/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `overlayBuilding`, `overlayFight` |
| `ov_ship/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `overlayBuilding` |
| `ov_swords/*` | built | `InfoMaps/FightOverlayView.cs` | S 0063e450, S 0063e190 | users: templates `overlayBuilding`, `overlayFight`; built in the fight overlay; overlayBuilding/swords has no controltype and no code loads it |
| `ov_notshooting/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `overlayBuilding` |
| `ov_idle/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `overlayBuilding` |
| `ov_productionStopped/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `overlayBuilding` |
| `ov_coinsStopped/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `overlayBuilding` |
| `ov_swordsmen/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `overlayBuilding` |
| `ov_bowmen/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: templates `overlayBuilding` |
| `ov_clock0/*` | built | `InfoMaps/UiClockSymbol.cs` | S 0062ee50 | users: templates `clock` |
| `ov_clock1/*` | built | `InfoMaps/UiClockSymbol.cs` | S 0062ee50 | users: templates `clock` |
| `ov_clock2/*` | built | `InfoMaps/UiClockSymbol.cs` | S 0062ee50 | users: templates `clock` |
| `ov_clock3/*` | built | `InfoMaps/UiClockSymbol.cs` | S 0062ee50 | users: templates `clock` |
| `ov_clock4/*` | built | `InfoMaps/UiClockSymbol.cs` | S 0062ee50 | users: templates `clock` |
| `ov_clock5/*` | built | `InfoMaps/UiClockSymbol.cs` | S 0062ee50 | users: templates `clock` |
| `ov_clock6/*` | built | `InfoMaps/UiClockSymbol.cs` | S 0062ee50 | users: templates `clock` |
| `ov_clock7/*` | built | `InfoMaps/UiClockSymbol.cs` | S 0062ee50 | users: templates `clock` |
| `ov_exclamation0/*` | missing |  |  | users: templates `overlayBuilding`; member exclamation0 of overlayBuilding: created and never shown, its atlas cell is empty (hud-panels.md §3.6.1); the remake leaves it out |
| `ov_exclamation1/*` | missing |  |  | users: templates `overlayBuilding`; member exclamation1 of overlayBuilding: created and never shown, its atlas cell is empty (hud-panels.md §3.6.1); the remake leaves it out |
| `ov_exclamation2/*` | missing |  |  | users: templates `overlayBuilding`; member exclamation2 of overlayBuilding: created and never shown, its atlas cell is empty (hud-panels.md §3.6.1); the remake leaves it out |
| `overlayBuilding/*` | built | `InfoMaps/BuildingOverlayView.cs` | S 0061fc60, S 0063f550 | applied by name in code: OverlayPanel::LoadFromXml, OverlayBuilding::InitAndAttachToParent; members exclamation0..2, swords, clocksymbol left out (never shown or not referenced by S 006403c0, hud-panels.md §3.6.1); the overlay's fill and behaviour are classified at menuingame.xml overlayPanel |
| `overlayFight/*` | built | `InfoMaps/FightOverlayView.cs`, `InfoMaps/InfoOverlayPanel.cs` | S 0061f830, S 0063e3b0, S 0063e450, S 0063e190, S 0063e310 | applied by name in code: OverlayFight::InitAndAttachToParent; label, swords and clock bound by name, filled by UpdateDisplay, placed on the fight cell |
| `overlaySettler/*` | missing |  | S 0061fc60, S 0064bb50 | applied by name in code: OverlayPanel::LoadFromXml, OverlaySettler::InitAndAttachToParent; never applied in the original: no settler overlay exists (the only caller of OverlaySettler's constructor S 0064b960 is OverlaySoldier's S 0063de90, which sets kind 3, and OverlaySoldier::InitAndAttachToParent S 0063e030 skips OverlaySettler's) |
| `overlaySoldier/*` | built | `InfoMaps/SoldierOverlayView.cs`, `InfoMaps/InfoOverlayPanel.cs` | S 0061fc60, S 0063e030, S 0063dcb0, S 0063dd30, S 0064ba40 | applied by name in code: OverlayPanel::LoadFromXml, OverlaySoldier::InitAndAttachToParent; health bars by ratio, the owner's colour dot, placed on the character's top |
| `separator/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuIngameSettings.xml `contSettings/contSpreadingBright/contSpreading/separatorL`; menuIngameSettings.xml `contSettings/contSpreadingBright/contSpreading/separatorR`; menuingame.xml (3), `selection/infoboxCatapult/separator` |
| `separatorH/*` | built | `Sadk.Presentation/Ui/UiElement.cs`, `Sadk.Presentation/Ui/UiRichTip.cs` |  | applied through the users the remake builds: the rich tips |
| `slidersubline/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuIngameSettings.xml (18) |
| `graph/*` | partial | `Hud/StatisticsGraph.cs` | S 006435c0, S 00642970, S 004c9940, S 004c8fd0, S 004c7f90 | applied by name in code: StatsGraphPlayers::LoadFromXml (through the layout's graph0..7), StatsGraphInventory::CreateGraph (UiTemplates.Template("graph")); UiGraph reads every attribute (Graph::LoadFromXml S 004c9940) and draws the mesh of BuildLineMesh S 004c8fd0 with the vertex program of ui_graphshader.fx on the CPU, alphaani and lineani included; missing: the stencil of Graph::Draw S 004c7f90; users: menuStatistics.xml (9) |
| `button/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuIngameSettings.xml `tab/tab1/btConfirm`; menuIngameSettings.xml `contSettings/btConfirm`; menuLoadSave.xml `btLoad`; menuLoadSave.xml `btDelete`; menuStatistics.xml `building/m_building/button`; menugameend.xml `t_button`; 3 game user(s) not built yet: menuLoadSave.xml `btLoad`, menuLoadSave.xml `btDelete`, menuStatistics.xml `building/m_building/button` |
| `tipDefault/*` | partial | `Sadk.Presentation/Ui/UiTip.cs`, `Selection/WorldTooltip.cs` | S 004c61c0, S 004c6320, S 004c5e30, S 004b5a70, S 004b5a20, S 004b6030 | the default popup of every widget tip and of the world tip (TipListenerDefault::CreatePopup S 004c5e30: text wrapped at 200 px, border, minsize, the text block centred with its offset); the widget tips' Tip::Update S 004b5a70 and UiHoverTooltip_Cancel S 004b5a20 run in the tip host in place of Godot's tooltips (0.07 s still hover, 0.2 s eased fades, closed by a mouse button and by leaving); [inferred] the widget whose tip shows is the hovered control or its first ancestor with a tip (Godot's tooltip walk; nUi's hover flag was not compared); the world tip and the widget tips use two popup objects where the original shares one |
| `t_good/*` | built | `Sadk.Presentation/Ui/UiElement.cs`, `Sadk.Presentation/Ui/UiRichTip.cs` | S 00646830 | applied through the rich tips' good slots (Tooltip::FillGoodSlots S 00646830) |
| `t_goodnum/*` | built | `Sadk.Presentation/Ui/UiElement.cs`, `Sadk.Presentation/Ui/UiRichTip.cs` | S 00646830 | the good slots' amount (goodnum, Tooltip::ApplyGoodSlots S 006465e0) |
| `tipGood/*` | partial | `Sadk.Presentation/Ui/UiRichTip.cs`, `Selection/RichTips.cs` | S 006464c0, S 00647be0, S 00647d20, S 00646830, S 006465e0, S 00646e90 | TooltipGood::ShowFor S 00647d20 ported: lbGoodName, !Produced by: and the local tribe's producers (Economy_CollectProducerBuildings S 00534d00) in lbBuildingName, the good's costs in good0..3; users: good buttons (GoodButton::SetEntry S 00630530, kind 2), goods bar (S 00645e90), production box products (S 00635c50), the castle's company buttons; [inferred] the text block (a TextBlock) is laid out by a Godot rich text wrapped in its box; TextBlock's own line layout was not read |
| `tipSacrifice/*` | partial | `Selection/SacrificeTip.cs`, `Sadk.Presentation/Ui/UiRichTip.cs` | S 006464c0, S 00647740 | TooltipSacrifice::ShowFor S 00647740 ported (name, description, costs, durations); users: the temple box's sacrifice buttons; the sacrifice bar's buttons do not use it yet (SacrificeBar, S 006269b0); [inferred] the text block (a TextBlock) is laid out by a Godot rich text wrapped in its box; TextBlock's own line layout was not read |
| `tipBuilding/*` | built | `Sadk.Presentation/Ui/UiRichTip.cs`, `Selection/RichTips.cs` | S 006464c0, S 00647150 | TooltipBuilding::ShowFor S 00647150: lbName, costs0..3 (GetAllCosts S 00553460), production0..3, needs0..4 (the first product's costs unless the type ignores good costs and is no barracks); users: the build menu's buttons (S 0064b610) and the construction box's picture (S 006397e0) |
| `tipInfoboxBuilding/*` | built | `Sadk.Presentation/Ui/UiRichTip.cs`, `Selection/RichTips.cs` | S 006464c0, S 00648700 | TooltipInfoboxBuilding::ShowFor S 00648700: lbName, lbDesc (!<name>_tipp_lang), lbDepends (the local tribe's consumers of its products, Economy_CollectConsumerBuildings S 00534f40, in type id order); user: the info boxes' help button (InfoBox::LoadFromXml S 00631310, UpdateHelpText S 006316e0) |
| `tipSoldier/*` | built | `Sadk.Presentation/Ui/UiRichTip.cs`, `Selection/RichTips.cs` | S 006464c0, S 00648070 | TooltipSoldier::ShowFor S 00648070: only for a living soldier; lbName, lbHealth, lbArmor and lbDamage with the sacrifice bonus (S 00658f00, S 00658f20), lbRank; users: the garrison's buttons (kind 3 entries, GoodListEntry::InitFromSettler S 0062fed0) and the world tooltip over an own soldier (S 005ef740) |
| `freegamebutton/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menufreegame.xml (3); lobbySetupGameDialog.xml (3) |
| `t_freegamebuttoniconcaro/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) | S 007bed70 | applied by name in code: g_FreeGameButtonIconNames (team icons of the free-game panel and the room's `PlayerTeamIcon`; `TeamEmblems`); users: menufreegame.xml `PlayerSetupTemplate/PlayerTeam/team1` |
| `t_freegamebuttoniconheart/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) | S 007bed70 | applied by name in code: g_FreeGameButtonIconNames (team icons of the free-game panel and the room's `PlayerTeamIcon`; `TeamEmblems`); users: menufreegame.xml `PlayerSetupTemplate/PlayerTeam/team2` |
| `t_freegamebuttoniconmoon/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) | S 007bed70 | applied by name in code: g_FreeGameButtonIconNames (team icons of the free-game panel and the room's `PlayerTeamIcon`; `TeamEmblems`); users: menufreegame.xml `PlayerSetupTemplate/PlayerTeam/team3` |
| `t_freegamebuttoniconpik/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) | S 007bed70 | applied by name in code: g_FreeGameButtonIconNames (team icons of the free-game panel and the room's `PlayerTeamIcon`; `TeamEmblems`); users: menufreegame.xml `PlayerSetupTemplate/PlayerTeam/team4` |
| `t_freegamebuttoniconstar/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) | S 007bed70 | applied by name in code: g_FreeGameButtonIconNames (team icons of the free-game panel and the room's `PlayerTeamIcon`; `TeamEmblems`); users: menufreegame.xml `PlayerSetupTemplate/PlayerTeam/team5` |
| `t_freegamebuttoniconcross/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) | S 007bed70 | applied by name in code: g_FreeGameButtonIconNames (team icons of the free-game panel and the room's `PlayerTeamIcon`; `TeamEmblems`); users: menufreegame.xml `PlayerSetupTemplate/PlayerTeam/team6` |
| `t_freegamebuttoniconnone/*` | missing |  | S 007bed70 | applied by name in code: g_FreeGameButtonIconNames (team icons of the free-game panel) |
| `sliderV/*` | partial | Sadk.Presentation/Ui/UiSliderEx.cs | S 004b94c0 | users: menuLoadSave.xml `listbox/slider`; menuingame.xml `cutsceneDebug/slider`; menuselectmapdialog.xml `Dialog/MapList/slider`; lobbyBrowseGameDialog.xml `Dialog/containerJoin/GameListContainer/GameList/slider`; lobbyFriendIgnoreListDialog.xml `Dialog/Tabs/tab0/FriendList/slider`; lobbyFriendIgnoreListDialog.xml `Dialog/Tabs/tab1/IgnoreList/slider`; lobbyHallOfFameDialog.xml `Dialog/Slider`; lobbyMailboxDialog.xml `Dialog/Tabs/tab1/Inbox/slider`; lobbyMiniGameMatchMakingDialog.xml `Dialog/Tabs/tab0/containerGameType/ListBox_GameType/slider`; lobbySelectAvatarDialog.xml `Dialog/AvatarStuff/AvatarList/slider`; lobbySelectMapDialog.xml `Dialog/MapList/slider`; lobbySelectVillageServerDialog.xml `Dialog/ServerList/slider`; applied as the SliderEx of the built list boxes (Sadk.Presentation/Ui/UiSliderEx.cs) |
| `sliderF/*` | missing |  |  | users: lobbyMiniGameMatchMakingDialog.xml `Dialog/Tabs/tab2/containerJoinInnerList/gamelist/slider`; scope: lobby |
| `messagebox/*` | partial | `Panels/UiMessageBox.cs` | S 0062cd50, S 0062c610, S 0062c0d0, S 0062c150, S 0062c290 | applied by MessageBox2::LoadFromXml S 0062cd50 for the action panel's confirmation (UiMessageBox); [inferred] the frame's border 128 on a 200 px high box (how the original draws a border above half the size was not read); users: menuLoadSave.xml and menugameend.xml `messagebox` have their own rows |
| `chat/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `l_quest/*` | built | Hud/QuestInfo.cs | S 00627400 | applied to questInfo's quest lines (QuestLineStyle reads its colours, opacity and delay) |
| `stackSliderObj/*` | missing |  | S 004bb280 | applied by name in code: StackedSlider::ctor (the lobby poker dialog); scope: lobby |
| `stackedSlider/*` | missing |  |  | users: lobbyMinigameDialog_Poker.xml `Dialog/StackSlider`; scope: lobby |
| `Descriptor/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menufreegame.xml (3); lobbyGetPasswordDialog.xml `Dialog/PasswordEdit/PasswordEditLabel/text`; lobbySetPasswordDialog.xml `Dialog/PasswordEdit/PasswordEditLabel/text`; lobbySetupGameDialog.xml (6); templates `NormalDialog_Edit`, `NormalDialog_Label` |
| `NormalDialog/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `NormalDialog_Dialog/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menufreegame.xml `Dialog`; menuselectmapdialog.xml `Dialog`; lobbyBrowseGameDialog.xml `Dialog`; lobbyCreateAccountDialog.xml `Dialog`; lobbyCustomizeAvatarDialog.xml `Dialog`; lobbyDummyDialog.xml `Dialog`; lobbyEnterPasswordDialog.xml `Dialog`; lobbyFriendIgnoreListDialog.xml `Dialog`; lobbyGetPasswordDialog.xml `Dialog`; lobbyHallOfFameDialog.xml `Dialog`; lobbyLoginDialog.xml `Dialog`; lobbyMailDialog.xml `Dialog`; lobbyMailboxDialog.xml `Dialog`; lobbyMessageBoxDialog.xml `Dialog`; lobbyMiniGameManualDialog.xml `Dialog`; lobbyMiniGameMatchMakingDialog.xml `Dialog`; lobbyMotDDialog.xml `Dialog`; lobbyReportIssueDialog.xml `Dialog`; lobbySelectAvatarDialog.xml `Dialog`; lobbySelectMapDialog.xml `Dialog`; lobbySelectVillageServerDialog.xml `Dialog`; lobbySetPasswordDialog.xml `Dialog`; lobbySetStackDialog.xml `Dialog`; lobbySetupGameDialog.xml `Dialog`; lobbyShopDialog.xml `Dialog`; templates `NormalDialog` |
| `NormalDialog_Grabber/*` | missing |  |  | users: lobbyBrowseGameDialog.xml `Grabber`; lobbyCreateAccountDialog.xml `Grabber`; lobbyCustomizeAvatarDialog.xml `Grabber`; lobbyDummyDialog.xml `Grabber`; lobbyEnterPasswordDialog.xml `Grabber`; lobbyFriendIgnoreListDialog.xml `Grabber`; lobbyGetPasswordDialog.xml `Grabber`; lobbyHallOfFameDialog.xml `Grabber`; lobbyLoginDialog.xml `Grabber`; lobbyMailDialog.xml `Grabber`; lobbyMailboxDialog.xml `Grabber`; lobbyMessageBoxDialog.xml `Grabber`; lobbyMiniGameMatchMakingDialog.xml `Grabber`; lobbyMotDDialog.xml `Grabber`; lobbyReportIssueDialog.xml `Grabber`; lobbySelectAvatarDialog.xml `Grabber`; lobbySelectMapDialog.xml `Grabber`; lobbySelectVillageServerDialog.xml `Grabber`; lobbySetPasswordDialog.xml `Grabber`; lobbySetStackDialog.xml `Grabber`; lobbySetupGameDialog.xml `Grabber`; lobbyShopDialog.xml `Grabber`; templates `NormalDialog`; scope: lobby |
| `NormalDialog_Title/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menufreegame.xml `Dialog/title`; menuselectmapdialog.xml `Dialog/title`; lobbyBrowseGameDialog.xml `Title`; lobbyCreateAccountDialog.xml `Title`; lobbyCustomizeAvatarDialog.xml `Title`; lobbyDummyDialog.xml `Title`; lobbyEnterPasswordDialog.xml `Title`; lobbyFriendIgnoreListDialog.xml `Title`; lobbyGetPasswordDialog.xml `Title`; lobbyHallOfFameDialog.xml `Title`; lobbyLoginDialog.xml `Title`; lobbyMailDialog.xml `Title`; lobbyMailboxDialog.xml `Title`; lobbyMessageBoxDialog.xml `Title`; lobbyMiniGameManualDialog.xml `Title`; lobbyMiniGameMatchMakingDialog.xml `Title`; lobbyMinigameDialog_Dice.xml `Title`; lobbyMinigameDialog_Observer.xml `Title`; lobbyMinigameDialog_PawnChess.xml `Title`; lobbyMinigameDialog_Poker.xml `Title`; lobbyMotDDialog.xml `Title`; lobbyReportIssueDialog.xml `Title`; lobbySelectAvatarDialog.xml `Title`; lobbySelectMapDialog.xml `Title`; lobbySelectVillageServerDialog.xml `Title`; lobbySetPasswordDialog.xml `Title`; lobbySetStackDialog.xml `Title`; lobbySetupGameDialog.xml `Title`; lobbyShopDialog.xml `Title`; templates `NormalDialog` |
| `NormalDialog_CloseButton/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menuIngameSettings.xml `closeButton`; menuLoadSave.xml `closeButton`; menuStatistics.xml `closeButton`; menufreegame.xml `Dialog/closeButton`; menuingame.xml `questlog/closeButton`; menuoptions.xml `closeButton`; menuselectmapdialog.xml `Dialog/closeButton`; lobbyAvatarScreen.xml `AvatarScreenTitleLabelBackground/BackButton`; lobbyConfirmTaylorDialog.xml `Dialog/TitleLabelBackground/BackButtonTaylor`; lobbyCreateAccountDialog.xml `DialogCloseButton`; lobbyCustomizeAvatarDialog.xml `DialogCloseButton`; lobbyFriendIgnoreListDialog.xml `DialogCloseButton`; lobbyLoginDialog.xml `DialogCloseButton`; lobbyMessageBoxDialog.xml `DialogCloseButton`; lobbyMinigameDialog_Dice.xml `Dialog/leaveMiniGame`; lobbyMinigameDialog_Dice.xml `DialogCloseButton`; lobbyMinigameDialog_Observer.xml `Dialog/leaveMiniGame`; lobbyMinigameDialog_Observer.xml `DialogCloseButton`; lobbyMinigameDialog_PawnChess.xml `Dialog/leaveMiniGame`; lobbyMinigameDialog_PawnChess.xml `DialogCloseButton`; lobbyMinigameDialog_Poker.xml `Dialog/leaveMiniGame`; lobbyMinigameDialog_Poker.xml `DialogCloseButton`; lobbyMotDDialog.xml `DialogCloseButton`; lobbySelectAvatarDialog.xml `DialogCloseButton`; lobbySelectVillageServerDialog.xml `DialogCloseButton`; 1 game user(s) not built yet: menuLoadSave.xml `closeButton` |
| `NormalDialog_HelpButton/*` | missing |  |  | users: lobbyMinigameDialog_Dice.xml `Dialog/helpMiniGame`; lobbyMinigameDialog_PawnChess.xml `Dialog/helpMiniGame`; lobbyMinigameDialog_Poker.xml `Dialog/helpMiniGame`; scope: lobby |
| `InventoryDialog_CloseButton/*` | missing |  |  | users: lobbySelectionInfoDialog.xml `DialogCloseButton`; scope: lobby |
| `NormalDialog_BigButton/*` | partial | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | applied for menurequester.xml yes / no and the message boxes; other users not built yet |
| `Poker_BigButton/*` | missing |  |  | users: lobbyMinigameDialog_Poker.xml (4); scope: lobby |
| `Chip1/*` | missing |  |  | users: lobbyMinigameDialog_Dice.xml `Dialog/chip0`; scope: lobby |
| `Chip5/*` | missing |  |  | users: lobbyMinigameDialog_Dice.xml `Dialog/chip1`; scope: lobby |
| `Chip10/*` | missing |  |  | users: lobbyMinigameDialog_Dice.xml `Dialog/chip2`; scope: lobby |
| `Chip25/*` | missing |  |  | users: lobbyMinigameDialog_Dice.xml `Dialog/chip3`; scope: lobby |
| `Chip100/*` | missing |  |  | users: lobbyMinigameDialog_Dice.xml `Dialog/chip4`; scope: lobby |
| `NormalDialog_Button/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menufreegame.xml (3); menuselectmapdialog.xml `Dialog/OkayButton`; menuselectmapdialog.xml `Dialog/AbortButton`; lobbyBrowseGameDialog.xml (3); lobbyCustomizeAvatarDialog.xml `Dialog/Randomize`; lobbyCustomizeAvatarDialog.xml `Dialog/SaveAsTemplate`; lobbyEnterPasswordDialog.xml `Dialog/OkButton`; lobbyEnterPasswordDialog.xml `Dialog/CancelButton`; lobbyFriendIgnoreListDialog.xml (4); lobbyGetPasswordDialog.xml `Dialog/OkayButton`; lobbyGetPasswordDialog.xml `Dialog/AbortButton`; lobbyHallOfFameDialog.xml (3); lobbyLoginDialog.xml (4); lobbyMailDialog.xml `Dialog/Delete`; lobbyMailDialog.xml `Dialog/Reply`; lobbyMailboxDialog.xml `Dialog/Tabs/tab0/MessageSend`; lobbyMailboxDialog.xml `Dialog/Tabs/tab0/MessageAbort`; lobbyMessageBoxDialog.xml (7); lobbyMiniGameMatchMakingDialog.xml `Dialog/Tabs/tab0/Button_Manual`; lobbyMotDDialog.xml `Okay`; lobbySelectAvatarDialog.xml `Dialog/CreateNewAvatar`; lobbySelectAvatarDialog.xml `Dialog/DeleteAvatar`; lobbySelectMapDialog.xml `Dialog/OkayButton`; lobbySelectMapDialog.xml `Dialog/AbortButton`; lobbySetPasswordDialog.xml (3); lobbySetStackDialog.xml `Dialog/OkButton`; lobbySetStackDialog.xml `Dialog/CancelButton`; lobbySetupGameDialog.xml (6) |
| `NormalDialog_Edit/*` | missing |  |  | users: lobbyCreateAccountDialog.xml (5); lobbyGetPasswordDialog.xml `Dialog/PasswordEdit`; lobbyLoginDialog.xml (3); lobbyReportIssueDialog.xml `Dialog/GenericDetails/IssueShortDescription`; lobbyReportIssueDialog.xml `Dialog/GenericDetails/IssueLongDescription`; lobbySetPasswordDialog.xml `Dialog/PasswordEdit`; scope: lobby |
| `NormalDialog_Label/*` | built | Sadk.Presentation/Ui/UiElement.cs (through its users) |  | users: menufreegame.xml (3); lobbyGetPasswordDialog.xml `Dialog/PasswordEdit/PasswordEditLabel`; lobbySetPasswordDialog.xml `Dialog/PasswordEdit/PasswordEditLabel`; lobbySetupGameDialog.xml (5) |
| `SelectionInfoDialog_Dialog/*` | missing |  |  | users: lobbySelectionInfoDialog.xml `Dialog`; scope: lobby |
| `SelectionInfoDialog_Grabber/*` | missing |  |  | users: lobbySelectionInfoDialog.xml `Grabber`; scope: lobby |
| `SelectionInfoDialog_Title/*` | missing |  |  | users: lobbySelectionInfoDialog.xml `Title`; scope: lobby |
| `LargeDialog_Dialog/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `BigArrowLeftButton/*` | missing |  |  | users: lobbyCustomizeAvatarDialog.xml (8); scope: lobby |
| `BigArrowRightButton/*` | missing |  |  | users: lobbyCustomizeAvatarDialog.xml (8); scope: lobby |
| `BigArrowUpButton/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `BigArrowDownButton/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `LabelBackground/*` | missing |  |  | users: lobbyCustomizeAvatarDialog.xml (8); scope: lobby |
| `LabelText/*` | missing |  |  | users: lobbyCustomizeAvatarDialog.xml (8); scope: lobby |
| `RoundSelectionButton/*` | missing |  |  | users: lobbyWorldScreen.xml (4); templates `LobbyAction_HairColor`, `LobbyAction_HoF`, `LobbyAction_HostGame`, `LobbyAction_ListGames` …; scope: lobby |
| `EgyptMale/*` | missing |  |  | users: lobbyCustomizeAvatarDialog.xml `Dialog/TribeSelector/AvatarButton_4/background`; scope: lobby |
| `EgyptFemale/*` | missing |  |  | users: lobbyCustomizeAvatarDialog.xml `Dialog/TribeSelector/AvatarButton_5/background`; scope: lobby |
| `BavarianMale/*` | missing |  |  | users: lobbyCustomizeAvatarDialog.xml `Dialog/TribeSelector/AvatarButton_0/background`; scope: lobby |
| `BavarianFemale/*` | missing |  |  | users: lobbyCustomizeAvatarDialog.xml `Dialog/TribeSelector/AvatarButton_1/background`; scope: lobby |
| `ScotMale/*` | missing |  |  | users: lobbyCustomizeAvatarDialog.xml `Dialog/TribeSelector/AvatarButton_2/background`; scope: lobby |
| `ScotFemale/*` | missing |  |  | users: lobbyCustomizeAvatarDialog.xml `Dialog/TribeSelector/AvatarButton_3/background`; scope: lobby |
| `EgyptMaleSmall/*` | missing |  | S 0043fa40 | applied by name in code: SelectAvatarDialog::Update composes <tribe><gender> + "Small" [inferred: the string "Small" is read there]; scope: lobby |
| `EgyptFemaleSmall/*` | missing |  | S 0043fa40 | applied by name in code: SelectAvatarDialog::Update composes <tribe><gender> + "Small" [inferred: the string "Small" is read there]; scope: lobby |
| `BavarianMaleSmall/*` | missing |  | S 0043fa40 | applied by name in code: SelectAvatarDialog::Update composes <tribe><gender> + "Small" [inferred: the string "Small" is read there]; scope: lobby |
| `BavarianFemaleSmall/*` | missing |  | S 0043fa40 | applied by name in code: SelectAvatarDialog::Update composes <tribe><gender> + "Small" [inferred: the string "Small" is read there]; scope: lobby |
| `ScotMaleSmall/*` | missing |  | S 0043fa40 | applied by name in code: SelectAvatarDialog::Update composes <tribe><gender> + "Small" [inferred: the string "Small" is read there]; scope: lobby |
| `ScotFemaleSmall/*` | missing |  | S 0043fa40 | applied by name in code: SelectAvatarDialog::Update composes <tribe><gender> + "Small" [inferred: the string "Small" is read there]; scope: lobby |
| `TribeButton/*` | missing |  |  | users: lobbyCustomizeAvatarDialog.xml (6); scope: lobby |
| `ArrowLeft/*` | missing |  |  | users: lobbySelectionInfoDialog.xml `Dialog/PersonalAvatarInfo/InventoryBackground/ButtonLeft`; scope: lobby |
| `ArrowRight/*` | missing |  |  | users: lobbySelectionInfoDialog.xml `Dialog/PersonalAvatarInfo/InventoryBackground/ButtonRight`; scope: lobby |
| `MiniButton/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `ChatButtonActive/*` | built | `Hud/ChatPanel.cs` | S 004acdd0 | applied by name in code: ChatSystem::UpdateLayout: the active channel button (the chat's tab rebuilt in its look) |
| `ChatButton/*` | built | `Hud/ChatPanel.cs` | S 004ae450, S 004acdd0 | the chat's channel tab (AddChannel S 004ae450, labelled in code); users: templates `LobbyChat`, `chat` |
| `ChatScrollbar/*` | built | Sadk.Presentation/Ui/UiSliderEx.cs, `Hud/ChatPanel.cs` | S 004ae670 | applied for the quest log's slider and descslider, the options' page scroll bar and the in-match chat's scroll bar |
| `ChatInput/*` | built | `Sadk.Presentation/Ui/UiEdit.cs`, `Hud/ChatPanel.cs` | S 0049e4a0 | the chat's edit field (maxLength 255, clearonesc); users: templates `LobbyChat` |
| `ChatMinimize/*` | built | `Hud/ChatPanel.cs` | S 004ae670 | the chat's minimise button (MinHeight); users: templates `LobbyChat` |
| `ChatMaximize/*` | built | `Hud/ChatPanel.cs` | S 004ae670 | the chat's maximise button (MaxHeight); users: templates `LobbyChat` |
| `LobbyChat/*` | built | `Hud/ChatPanel.cs` | S 004ad150 | applied for menuingame.xml `chat`; the lobby's user (lobbyWorldScreen.xml `Chat`) is not built (no lobby) |
| `EmptyInventorySlot/*` | missing |  |  | users: lobbySelectionInfoDialog.xml (16); lobbyShopDialog.xml (25); scope: lobby |
| `EditExLabel/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `XPProgressBar/*` | missing |  |  | users: lobbySelectionInfoDialog.xml `Dialog/XPProgress`; scope: lobby |
| `CheckBox/*` | missing |  |  | users: lobbyAvatarScreen.xml `AvatarScreenCustomizeTools/ResetPositionLabel/ResetLoginPosition`; lobbyLoginDialog.xml `Dialog/SaveUsername`; lobbyMinigameDialog_Poker.xml `Dialog/sitOutButton`; scope: lobby |
| `LBButton/*` | missing |  |  | users: lobbySelectAvatarDialog.xml `Dialog/AvatarStuff/AvatarList/item`; lobbySelectVillageServerDialog.xml `Dialog/ServerList/item`; scope: lobby |
| `MBButton/*` | missing |  |  | users: lobbyMailboxDialog.xml `Dialog/Tabs/tab1/Inbox/item`; scope: lobby |
| `LobbyAction_None/*` | missing |  | S 00433f60 | applied by name in code: WorldScreen::RefreshActionSlots; scope: lobby |
| `LobbyAction_HairColor/*` | missing |  | S 00433f60 | applied by name in code: WorldScreen::RefreshActionSlots; scope: lobby |
| `LobbyAction_HoF/*` | missing |  | S 00433f60 | applied by name in code: WorldScreen::RefreshActionSlots; scope: lobby |
| `LobbyAction_MinigameMatchmaking/*` | missing |  | S 00433f60 | applied by name in code: WorldScreen::RefreshActionSlots; scope: lobby |
| `LobbyAction_Mailbox/*` | missing |  | S 00433f60 | applied by name in code: WorldScreen::RefreshActionSlots; scope: lobby |
| `LobbyAction_HostGame/*` | missing |  | S 00433f60 | applied by name in code: WorldScreen::RefreshActionSlots; scope: lobby |
| `LobbyAction_ListGames/*` | missing |  | S 00433f60 | applied by name in code: WorldScreen::RefreshActionSlots; scope: lobby |
| `LobbyAction_OpenShop/*` | missing |  | S 00433f60 | applied by name in code: WorldScreen::RefreshActionSlots; scope: lobby |
| `MinimapTargetArrow/*` | missing |  | S 0045fbf0 | applied by name in code: MinimapMarker::SetArrowImage (lobby world screen); scope: lobby |
| `MinimapTarget/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `IssueComboBox/*` | missing |  |  | users: lobbyReportIssueDialog.xml `Dialog/GenericDetails/IssueType`; scope: lobby |
| `EmoteList/*` | missing |  |  | users: lobbyWorldScreen.xml `Chat/ChatInput/EmoteButton`; scope: lobby |
| `TeamIconRandom/*` | unused |  |  | no layout user, no string in the image, no script names it [known: string search] |
| `EditExVScroll/*` | missing |  | S 0049e4a0 | applied by name in code: EditEx::Create: the scroll bar of a code-made edit field |

## UI data files

### iconconfig.xml

`IconConfig`, loaded by `Game::LoadFromXml` S 005ecaf0: the icons of goods, buildings, settlers and sacrifices. 1 built, 6 partial, 2 missing, 2 unused.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Goods/*` | partial | `Selection/InfoBoxView.cs`, `Sadk.Presentation/Ui/UiWidgets.cs` | S 00611320, S 0060f4f0 | large good icons, EmptyGood, ForesterTree (texture, pos, size as UiIcon_ReadDescFromXml S 0060f4f0); the remake looks the child up ignoring case [inferred]; the original XmlDoc::FindChild S 006e7980 compares exactly (case-sensitive, same length) |
| `SmallGoods/*` | partial | `Hud/GoodsBar.cs` | S 00611320 | goods bar icons; the remake looks the child up ignoring case [inferred]; the original XmlDoc::FindChild S 006e7980 compares exactly (case-sensitive, same length) |
| `SmallRedGoods/*` | partial | `InfoMaps/InfoOverlayPanel.cs` | S 00611320 | missing-goods icons of the productivity overlay; the remake looks the child up ignoring case [inferred]; the original XmlDoc::FindChild S 006e7980 compares exactly (case-sensitive, same length) |
| `Tactic/*` | unused |  | S 00611320 | tactic0..2 are read into IconConfig (tacticIcon0..2) by S 00611320, but no code reads those fields: only the IconConfig ctor S 00612b50, dtor S 00612990 and LoadFromXml name them [known: search of the decompilation cache] |
| `BorderDist/*` | built | `Selection/InfoBoxMilitary.cs`, `Selection/InfoBoxView.cs` | S 00611320 | dist0..2 by exact name, as the original |
| `Good_NotAvailable/*` | unused |  |  | no string Good_NotAvailable in the image (string search); settles the [TODO] of ingame-ui.md §6 |
| `Good_MovingToConstructionSite/*` | unused |  |  | no string Good_MovingToConstructionSite in the image (string search); settles the [TODO] of ingame-ui.md §6 |
| `Sacrifices/*` | partial | `Selection/InfoBoxView.cs`, `Selection/UiSacrificeButton.cs` | S 00611320 | sacrifice icons (the original stores them in the large good icon map keyed by sacrifice id); the remake looks the child up ignoring case [inferred]; the original XmlDoc::FindChild S 006e7980 compares exactly (case-sensitive, same length) |
| `Buildings/*` | partial | `BuildMode/BuildMenuLayout.cs` | S 00611320 | per tribe and building, lower-case name with spaces as _, exact lookup as the original; a building without a child gets the default icon g_DefaultIconDesc (S 0088bb2c) after the print "no building config for ... found" in the original, the remake reports it and shows no icon |
| `GoodColors/*` | built | `Hud/StatisticsModel.cs` | S 00611320, S 0060f270 | GoodColours: per good name (spaces as _), color by nUi_Xml_ReadColorAttr S 004c1530; GetGoodColor S 0060f270 white without one; the statistics goods rows' frames (S 0064c8e0) and the inventory curves (S 00642970) |
| `PlayerColors/*` | partial | `Panels/SettingsModel.cs`, `Panels/IngameSettingsPanel.cs` | S 00611320 | read into UiPlayerColours (the table S 0087f8c8, attributes blue red green yellow white black magenta grey; nUi_Xml_ReadColorAttr S 004c1530) as the interface colours of the players' palette (`PlayerPalette`, its colours after the original's eight from core.game's `visuals/player-colours.xml`) for the settings panel's diplomacy names, the statistics curves and the soldiers' overlays; the other readers of the table (Table_0087f8c8_GetEntryForPlayer S 0060ee20) were not checked; the remake's other screens take the player colours by index from the palette's world colours (menu.cfg's eight, then core.game's) |

### goodinfosets.xml

The goods bar's sets (`nMenu::GoodSetsReader` S 0062a4b0). 1 built.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Set/*` | built | `Hud/GoodsBar.cs` | S 0062a4b0, S 0062a820, S 00629ce0 | the goods bar sets: set and Good compared without case, name, tribe resolved by name, goods by name in the tribe, as GoodSetsReader |

### mapSymbols.xml

The minimap symbols. 1 built.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `symbol/*` | built | `Minimap/MinimapSymbols.cs` | S 005f5400, S 005f4c90 | type, texture, name, mapping, lifetime as MapSymbolDatas::LoadFromXml and MapSymbolData::LoadFromXml; the original never reads center (the remake parses it, unused); symbol is compared without case in the original, exactly in the remake (the data matches) |

### cursors.xml

The mouse cursors (ingame-ui.md §3.2.4). 4 built.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `cursor0/*` | built | `Sadk.Presentation/Ui/UiCursor.cs`, `Selection/WorldTooltip.cs` | S 00493190, S 00492d80, S 00492960, S 00492370, S 00492260, S 005deee0, S 005ef740 | the main cursor: loaded as a hardware cursor with its hot spot; selected at the start, after a load or save, and by the world hover where no own object is under the mouse (or the HUD is hidden); the main menu's selection (`Main::Activate`) rides with the menu built from `menumain.xml`; the setting `originalCursor` (Interface) shows the system's cursor instead |
| `cursor1/*` | built | `Sadk.Presentation/Ui/UiCursor.cs`, `MatchLoad.cs`, `CurrentMatch.Save.cs` | S 00493190, S 00492d80, S 00492960, S 00492370, S 00492260, S 005eed00, S 005aa260, S 005ab180 | the clock: 8 frames at 5 fps, the frame stepped by the whole frame durations of each frame's time with the rest kept; shown while the match loads (a new world or a save) and while a save is written |
| `cursor2/*` | built | `Sadk.Presentation/Ui/UiCursor.cs`, `Selection/WorldTooltip.cs` | S 00493190, S 00492d80, S 00492960, S 005ef740 | selected by the world hover over the local player's flag on the cursor cell, a building or the local player's ship (`HoverTip.OwnObject`); the shipped file gives it the main cursor's picture |
| `cursor3/*` | built | `Sadk.Presentation/Ui/UiCursor.cs` | S 00493190, S 00492d80 | the house: loaded; the original's code never selects it (the callers of `SelectCursor` S 00492960 pass 0, 1 and 2 only); a mod selects it by index (`UiCursors.Select(3)`) |

### campaigns.xml

The campaign list of the main menu (scope: campaign; app-shell.md §2.5), read by the campaign panel (`Sadk.Presentation/Campaign/CampaignTable.cs`). 1 built.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Campaign/*` | built | `Sadk.Presentation/Campaign/CampaignTable.cs`, src/Sadk.MainMenu/CampaignPanelController.cs | S 005e52a0, S 005e45e0, S 005e3370, S 005decf0 | the campaign table (CampaignTable) and the unlock rule (CampaignRules: prerequisites completed in the profile, UserMapStates) |

## Lobby (scope: lobby; the remake builds the login, the game list and the pre-game room)

### lobbyAccountScreen.xml

Scope: lobby. 1 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `*` | missing |  |  | scope: lobby; the file has no elements |

### lobbyAvatarScreen.xml

Scope: lobby. 2 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `AvatarScreenTitleLabelBackground/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `AvatarScreenCustomizeTools/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyBrowseGameDialog.xml

Scope: lobby. 1 built, 1 partial, 1 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | partial | Lobby/LobbyBrowseGameDialog.cs, Lobby/LobbyDialogHelper.cs |  | the game list of the lobby (171/170) with join, create and close; the protected and ranked columns |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | built | Lobby/LobbyDialogHelper.cs |  | the dialog's title (NormalDialog_Title) |

### lobbyConfirmTaylorDialog.xml

Scope: lobby. 3 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyCreateAccountDialog.xml

Scope: lobby. 4 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyCustomizeAvatarDialog.xml

Scope: lobby. 4 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyDummyDialog.xml

Scope: lobby. 3 unused.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | unused |  |  | the image never loads the file [known: no string lobbyDummyDialog in the image] |
| `Grabber/*` | unused |  |  | the image never loads the file [known: no string lobbyDummyDialog in the image] |
| `Title/*` | unused |  |  | the image never loads the file [known: no string lobbyDummyDialog in the image] |

### lobbyEnterPasswordDialog.xml

Scope: lobby. 3 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyFriendIgnoreListDialog.xml

Scope: lobby. 4 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyGetPasswordDialog.xml

Scope: lobby. 1 built, 1 partial, 1 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | built | Lobby/LobbyDialogHelper.cs |  | the dialog's title (NormalDialog_Title) |
| `Dialog/*` | partial | Lobby/LobbyPasswordDialog.cs, Lobby/LobbyDialogHelper.cs |  | the password a protected game asks for at the join |

### lobbyHallOfFameDialog.xml

Scope: lobby. 3 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyLoginDialog.xml

Scope: lobby. 1 built, 1 partial, 2 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | partial | Lobby/LobbyLoginDialog.cs, Lobby/LobbyDialogHelper.cs |  | the login (lobby-screens.md): user name, password, CD key, save login, OK, create account; the remake adds the server address and goes from the login straight to the game list (no account or avatar screen) |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | built | Lobby/LobbyDialogHelper.cs |  | the dialog's title (NormalDialog_Title) |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyMailDialog.xml

Scope: lobby. 3 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyMailboxDialog.xml

Scope: lobby. 3 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyMessageBoxDialog.xml

Scope: lobby. 13 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `HiddenButton/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `OkayButton/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `YesButton/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `NoButton/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `RetryButton/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `IgnoreButton/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `CancelButton_A/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `CancelButton_B/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Message/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyMiniGameManualDialog.xml

Scope: lobby. 2 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyMiniGameMatchMakingDialog.xml

Scope: lobby. 3 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyMinigameDialog_Dice.xml

Scope: lobby. 7 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `CountDown/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Dice1/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Dice2/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyMinigameDialog_Observer.xml

Scope: lobby. 4 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyMinigameDialog_PawnChess.xml

Scope: lobby. 4 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyMinigameDialog_Poker.xml

Scope: lobby. 5 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `CountDown/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyMotDDialog.xml

Scope: lobby. 6 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Message/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Okay/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyReportIssueDialog.xml

Scope: lobby. 3 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbySelectAvatarDialog.xml

Scope: lobby. 4 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbySelectMapDialog.xml

Scope: lobby. 1 built, 1 partial, 1 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | partial | Lobby/LobbySelectMapDialog.cs, Lobby/LobbyDialogHelper.cs |  | the room host's map list |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | built | Lobby/LobbyDialogHelper.cs |  | the dialog's title (NormalDialog_Title) |

### lobbySelectVillageServerDialog.xml

Scope: lobby. 4 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbySelectionInfoDialog.xml

Scope: lobby. 4 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DialogCloseButton/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbySetPasswordDialog.xml

Scope: lobby. 1 built, 1 partial, 1 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | built | Lobby/LobbyDialogHelper.cs |  | the dialog's title (NormalDialog_Title) |
| `Dialog/*` | partial | Lobby/LobbySetPasswordDialog.cs, Lobby/LobbyDialogHelper.cs |  | the room host's game password |

### lobbySetStackDialog.xml

Scope: lobby. 3 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbySetupGameDialog.xml

Scope: lobby. 2 built, 2 partial, 2 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `MatchmakingCombobox/*` | built | Lobby/LobbySetupGameDialog.cs |  | the room's combo boxes (start resources, win condition, fog of war, the rows' kind, tribe, team, start position) |
| `PlayerPreviewTemplate/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `PlayerSetupTemplate/*` | partial | Lobby/LobbySetupGameDialog.cs, FreeGame/SlotColumn.cs |  | the player rows, eight (the original's six and the remake's two below); a team without an emblem (`TeamEmblems`: the original's six S 0087a7c8, then the data's) shows its number in `PlayerTeam`'s text, an emblem stands at its template's place (24 x 24 centred; the layout's `PlayerTeamIcon` has no size); the host takes a team per seat; the type combo says who sits there (the host's: a human by name, !core.game.ai, !LOBBY_SLOT_CLOSED, !LOBBY_SLOT_OPEN; the original's lists the three levels, S 004550f0) and a computer's difficulty is the remake's `PlayerDifficulty` (`patches/ai-difficulty.xml`), the host's alone and checked by the session; `PlayerColor` and `PlayerHQ` drawn in the colour the match draws (the palette's world colour, as the free game's; the original's room table S 0087a958 shows other colours, its colour 5 a dark teal where the match draws dark grey: fixed outright); `PlayerStatus` says ready or not and, the remake's, how a joined player came in to the host (own network, direct, punched, relayed; NetSession.WayInOf); the remake's slot column below the difficulty as in the free game (`patches/slot-settings.xml`): the host sets any slot's values, a player its own, a save's room none; missing: the row's avatar preview |
| `Dialog/*` | partial | Lobby/LobbySetupGameDialog.cs, Lobby/LobbyDialogHelper.cs |  | the pre-game room (match-setup-room.md): the settings, the map preview, the player rows, ready, leave; the remake's rows `PlayerSetupPanel/PlayerSeven` and `PlayerEight` (core.game's patch `patches/lobby-rows.xml`: a fourth column, the dialog, the settings panel and the rows' panel 68 pixels wider, rows 1 to 4 above and 5 to 8 below, `RoomRows`), one per slot a session can have; the remake's addition `MapPreviewFrame/LoadSaveButton` (core.game's patch `patches/lobby-save.xml`, which also moves `SelectMapButton` up 12 pixels and makes both 18 high): the match's load panel (`menuLoadSave.xml`) over the player's saves, the host's choice starts the room from that save (docs/remake/multiplayer.md §9; in a save room the settings' combos are locked and the start position button swaps the save's humans); missing: the wager (bet) dialog's effect, the avatar previews |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | built | Lobby/LobbyDialogHelper.cs |  | the dialog's title (NormalDialog_Title) |

### lobbyShopDialog.xml

Scope: lobby. 3 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Dialog/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Grabber/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Title/*` | missing |  |  | scope: lobby; the remake has no lobby |

### lobbyWorldScreen.xml

Scope: lobby. 7 missing.

| Element | Status | Remake | Original | Notes |
|---|---|---|---|---|
| `Chat/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `SelectionBackground/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Minimap/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `MainMenu/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `Friends/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `VillageInfoBar/*` | missing |  |  | scope: lobby; the remake has no lobby |
| `DebugOutput/*` | missing |  |  | scope: lobby; the remake has no lobby |
