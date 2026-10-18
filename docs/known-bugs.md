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
| The "Blessing of the bountiful fields" sacrifice does nothing (maintainer) | Its effect is `CornDoubleProduction` (`sacrifice_nilflood`, `sacrifice_nilfloodEgypt`). The original doubles only a product slot holding the literal good id `17626a03` (`corn`) while the owner's modifier flag 12 is above 0 (S 00663450 via S 00661c50; read by `Production::DeliverProducts` S 00565990 and `NMovie::PutDownPackage::Update` S 0077a8e0). Egyptian farms produce `egyptCorn` (`4a852f49`), so the Egyptian variant can never act; why the Bavarian one shows no effect is still to be measured. Refined fix: express the doubled good as data on the effect instead of the literal id. |
