// A map-sized grid kept as a texture array whose layers are tiles along the terrain's chunks (docs/remake/renderer.md §10.6,
// TiledTexture.cs): a change sends only the tiles it touches. The grid's global gives its shape (TileLayout.Shape): its width
// and height in texels and a tile's width and height without its border. Tile (column, row) is layer row · columns + column,
// its texels at (border, border) of the layer; a tile read with filtering keeps a border of its neighbours' texels, so a
// lookup at a seam reads the same texels the whole grid had there.
#ifndef SADK_TILES
#define SADK_TILES

// The layer and the place in it of the grid's texel v (on the grid: tile edges included, it reads its own tile).
ivec3 sadk_tile_texel(ivec2 v, ivec4 shape, int border) {
	ivec2 tile = v / shape.zw;
	int columns = (shape.x + shape.z - 1) / shape.z;
	return ivec3(v - tile * shape.zw + border, tile.y * columns + tile.x);
}

// The layer's coordinates (u, v in the layer, the layer) of a point t of the grid in texels (texel i's centre at i + 0.5), for a
// filtered read: the tile holding t (the nearest one off the grid), whose border covers the filter's reach up to the mipmap
// level whose texel spans the border.
vec3 sadk_tile_uv(vec2 t, ivec4 shape, int border) {
	ivec2 count = (shape.xy + shape.zw - 1) / shape.zw;
	ivec2 tile = clamp(ivec2(floor(t / vec2(shape.zw))), ivec2(0), count - 1);
	return vec3((t - vec2(tile * shape.zw) + float(border)) / vec2(shape.zw + 2 * border), float(tile.y * count.x + tile.x));
}

// The size of a tile's layer in texels (its border on each side included): divides a gradient in grid texels into the layer's.
vec2 sadk_tile_layer_size(ivec4 shape, int border) { return vec2(shape.zw + 2 * border); }

#endif
