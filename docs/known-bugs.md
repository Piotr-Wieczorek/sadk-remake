# Known bugs

| Bug | Notes |
|---|---|
| Building-place icons grow huge and overlap up close | The draw order is the original's (after the whole map and water, before the particles, far to near per terrain block), and nearer plants and rocks cover icons in the original too: its icons are world-sized, depth-tested quads (`RenderBuildPlacementOverlay` S 00688c40). They grow only because the remake's free camera comes much closer (minimum distance 5, pitch down to 2°) than the original's (within about 84 units at a fixed tilt range). Decision pending: the original camera's limits, or a setting that caps the icons' size on screen. |
| Workers and builders are sometimes wrongly rotated | Reported second-hand, not confirmed yet. |
| A click on a sacrifice in the top-right bar does nothing | It should select the sacrifice site. Not reproducible: the click (now a port of `SacrificePanel::OnItemClicked` S 00624bd0) selects the site through the intent and through real mouse events, at 1600×900 and 1920×1080, for ordered, researching and ready sites. Needs the maintainer's click again, with what was on screen (window size, open panels). |
| Region mesh rebuilds stutter | They run synchronously in the frame; they should be async. |
| Terrain meshes are not always the same | Seen most on tall, narrow rock formations. The mesher gives identical blocks for identical input, built in sequence or in parallel. Open races: meshes built from half-updated heights are shown (`TerrainLayer.Apply`), and workers read the smooth normals without the lock. |
| Inventories outside the info boxes may hide their empty slots | A rule of the original: every inventory shows all its slots, empty ones included. The info boxes do (each list has its constructor's button count, e.g. a construction site's 6 × 2); the other inventories are unchecked. |
| No sound effects in the world | The interface sounds, the music (menu theme, tribe playlist, battle loop) and pause work; the world's effects (footsteps, doors, collapse, catapult, projectiles, effect movies, falling trees, animation `<Sound>` events, ambient emitters) are in progress (sadk-resurrected `docs/sim/audio.md` §3.9 lists their trigger sites). |
| Doors never open or close in a match | An animation: the door trigger S 006c7510; `BuildingFeed.Door/Work` only run in the gallery (backlog P7). |

## Bugs of the original that the refined mode fixes

Compatibility mode keeps these as the original has them; the refined mode fixes them (behind its switch).

| Bug | Notes |
|---|---|
| The Egyptian "Blessing of the bountiful fields" (`sacrifice_nilfloodEgypt`) does nothing (maintainer) | The original doubles only a product slot holding the literal good id `17626a03` (`corn`, test at S 00661c6f in `GetEntryWithModifiers` S 00661c50, `ApplyAmountDoubling` S 00663450); Egyptian farms produce `egyptCorn`. The Bavarian blessing works (2 corn become 4 per harvest). Compatibility mode reproduces this; the `refined` mod names the doubled goods per sacrifice (`sf_addDoubledGood`), so the Egyptian blessing doubles `egyptCorn`. |
| An olympic flame offered a sacrifice with grouped costs never becomes ready | Sacrifice sites receive grouped goods only as entries of the groups `GoodArrangement::InitFromTribe` S 005c1370 builds from product slot 0; the flame's `sacrificeGoodOlympicFlame` lists only wood, coinBav, oxen, goat, gold and halberd (`SelectByArrangement` S 00652b70). Not fixed in the refined mode yet. |
