# Known bugs

| Bug | Notes |
|---|---|
| Harbour flags are broken | Their path circle is missing. |
| Building-place icons are drawn as 3D quads in the world | They are hidden by water, rocks and plants (depth-tested), overlap each other and grow huge up close (maintainer's screenshot "broken rendering for building hints"). Check how the original draws its info-map icons (`rendering.md` §3.14; the cursor's icon is a UI sprite). |
| Workers and builders are sometimes wrongly rotated | Reported second-hand, not confirmed yet. |
| A click on a sacrifice in the top-right bar does nothing | It should select the sacrifice site. |
| The "Fahne" hover tooltip is oddly offset at the castle | Only at the castle's flag; other flags look right. |
| Region mesh rebuilds stutter | They run synchronously in the frame; they should be async. |
| Terrain meshes are not always the same | Seen most on tall, narrow rock formations. The mesher gives identical blocks for identical input, built in sequence or in parallel. Open races: meshes built from half-updated heights are shown (`TerrainLayer.Apply`), and workers read the smooth normals without the lock. |
| Inventories hide their empty slots | A rule of the original: every inventory shows all its slots, empty ones included (e.g. a construction site's 6 × 2 good slots). |
| No sound effects at all | Every sound is missing. The presentation audit lists the original's trigger sites (backlog P13). |
| Doors never open or close in a match | An animation: the door trigger S 006c7510; `BuildingFeed.Door/Work` only run in the gallery (backlog P7). |
| Attacking does not work | No attack slider and the "begin attack" button can't be clicked. The UI coverage inventory lists `actionbuttonpanel/attackslider`, `selection/infoboxFight` and `btTactic` as missing. |

## Bugs of the original that the refined mode fixes

Compatibility mode keeps these as the original has them; the refined mode fixes them (behind its switch).

| Bug | Notes |
|---|---|
| The "Blessing of the bountiful fields" sacrifice does nothing (maintainer) | Its effect is `CornDoubleProduction` (`sacrifice_nilflood`, `sacrifice_nilfloodEgypt`). The original doubles only a product slot holding the literal good id `17626a03` (`corn`) while the owner's modifier flag 12 is above 0 (S 00663450 via S 00661c50; read by `Production::DeliverProducts` S 00565990 and `NMovie::PutDownPackage::Update` S 0077a8e0). Egyptian farms produce `egyptCorn` (`4a852f49`), so the Egyptian variant can never act; why the Bavarian one shows no effect is still to be measured. Refined fix: express the doubled good as data on the effect instead of the literal id. |
