# Known bugs

| Bug | Notes |
|---|---|
| Castle and storehouses send settlers out to carry goods away | In the original a carrier walks in to fetch the good. Probably fixed by the unmerged `fix/transportfix`. |
| Harbour flags are broken | Their path circle is missing. |
| Building-place icons are drawn as 3D quads in the world | They are hidden by water, rocks and plants (depth-tested), overlap each other and grow huge up close (maintainer's screenshot "broken rendering for building hints"). Check how the original draws its info-map icons (`rendering.md` §3.14; the cursor's icon is a UI sprite). |
| Workers and builders are sometimes wrongly rotated | Reported second-hand, not confirmed yet. |
| A click on a sacrifice in the top-right bar does nothing | It should select the sacrifice site. |
| The "Fahne" hover tooltip is oddly offset at the castle | Only at the castle's flag; other flags look right. |
| Region mesh rebuilds stutter | They run synchronously in the frame; they should be async. |
| Terrain meshes are not always the same | Seen most on tall, narrow rock formations. The mesher gives identical blocks for identical input, built in sequence or in parallel. Open races: meshes built from half-updated heights are shown (`TerrainLayer.Apply`), and workers read the smooth normals without the lock. |
| Attacking does not work | No attack slider and the "begin attack" button can't be clicked. The UI coverage inventory lists `actionbuttonpanel/attackslider`, `selection/infoboxFight` and `btTactic` as missing. |
