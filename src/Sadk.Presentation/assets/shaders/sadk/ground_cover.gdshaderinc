// A surface that covers the ground layers (docs/remake/renderer.md §8.2). The original draws the terrain's blend layers,
// the streets with their door paths, buoys and sea routes, and the building plots (ground decals) first and without z
// write (CMapRenderer::Render S 006898f0: CLandscape::Render, StreetSet::Render, BorderMgr::Render,
// HouseDecalRenderer::Render; then BuildingRenderer::Render, MapObjLayer::RenderEntries, and Scene::RenderPasses S 0067eb20
// draws the characters, goods, animals and ships after the map), so whatever comes later hides them wherever it passes the
// depth test, even where it lies level with the ground: the floor of a half-built house, a goods pile, a settler's feet.
// Godot draws its opaque objects first and the blended ground layers after them, so an opaque surface drawn after the
// ground layers in the original marks its pixels in the stencil buffer and a ground layer (sadk/ground_layer.gdshaderinc)
// leaves the marked pixels alone. Include it in opaque (or alpha-scissored) shaders only.
stencil_mode write, compare_always, 1;
