// The terrain as it is drawn, at any world x, z (docs/remake/renderer.md §10.3, §13.1): the height of the level of detail
// the terrain draws there, for a mesh that lies on the ground with vertices of its own (the building plots,
// buildings/decal.gdshader). The layers built along the ground on the CPU carry their offsets per level instead
// (lod.gdshaderinc, GroundLevels.Offset); this is the same surface worked out per vertex from the heights' texture
// (surface.gdshaderinc), so a mesh needs no attributes and follows a height change without being laid again.
// A level's surface (TerrainSurface.LevelHeight): the level splits every cell triangle's edges n times, its vertices are
// the fine grid's lattice scaled by 4 / n grid steps, placed on the surface and flat between them.
// The faithful stitch (TerrainMesher.FaithfulStitch: an odd vertex of a block's side toward a coarser neighbour takes its two
// neighbours' average, the next level's edge) is followed as GroundLevels.FaithfulStitches carries it for the streets: by the
// sides the block's texel names.
// [inferred] As for the streets (GroundLevels), the refined stitch and an edge vertex's blend, which takes the larger scale of
// the blocks sharing the edge, are not followed: a vertex there follows its block's level.
#ifndef SADK_TERRAIN_DRAWN
#define SADK_TERRAIN_DRAWN
#include "surface.gdshaderinc"
#include "lod.gdshaderinc"

// the chain of levels (TerrainLodChain): x its resolutions, finest first, five bits each; y how many levels; z the level the
// water mirror draws in place of every finer one (TerrainLodChain.MirrorLevel); 0 levels without a terrain
global uniform ivec4 sadk_terrain_chain;

int tg_chain_resolution(int level) { return (sadk_terrain_chain.x >> (5 * level)) & 31; }

// A level's vertex at a grid point: a height sample up to the fine grid (where every surface mode passes), the refined
// details' patch at the finer levels' vertices.
float tg_level_vertex(vec2 g, int n) {
	if (n <= 4 || !sadk_tg_smooth || tg_on_vertex(g)) return tg_height_texel(tg_vertex(g)).r;
	ivec2 a, b, c;
	vec3 w;
	return tg_patch(g, a, b, c, w);
}

// The surface of the level of resolution n at a grid point (TerrainSurface.LevelHeight).
float tg_level_height(vec2 g, int n) {
	float spacing = 4.0 / float(n);
	ivec2 fine = tg_size();
	ivec2 size = ivec2(int(float(fine.x - 1) / spacing) + 1, int(float(fine.y - 1) / spacing) + 1);
	ivec2 a, b, c;
	vec3 w;
	tg_locate(g / spacing, size, a, b, c, w);
	return dot(w, vec3(tg_level_vertex(tg_snap(spacing * tg_grid_point(a)), n),
		tg_level_vertex(tg_snap(spacing * tg_grid_point(b)), n), tg_level_vertex(tg_snap(spacing * tg_grid_point(c)), n)));
}

// The side of the block of the cells c0 .. c1 whose faithful stitch moves the lattice point q of a level of resolution n
// (GroundLevels.StitchedSide; 0: column c0.x, 1: column c1.x, 2: row c0.y, 3: row c1.y), or -1: a point of a cell edge along
// that side, odd along it. A cell corner lies at (4 x + 2 (y & 1), 4 y) (TerrainMesher.Corner).
int tg_stitched_side(vec2 q, int n, ivec2 c0, ivec2 c1) {
	const float eps = 1e-3;
	for (int side = 2; side <= 3; side++) {
		int row = side == 2 ? c0.y : c1.y;
		if (abs(q.y - 4.0 * float(row)) > eps) continue;
		float shift = 2.0 * float(row & 1);
		float from = 4.0 * float(c0.x) + shift;
		if (q.x < from - eps || q.x > 4.0 * float(c1.x) + shift + eps) continue;
		if ((int(round((q.x - from) * float(n) / 4.0)) & 1) == 1) return side;
	}
	int y = int(floor(q.y / 4.0 + eps));
	float t = (q.y - 4.0 * float(y)) / 4.0;
	if (y < c0.y || y >= c1.y || t < eps || (int(round(t * float(n))) & 1) != 1) return -1;
	for (int side = 0; side <= 1; side++) {
		float column = 4.0 * float(side == 0 ? c0.x : c1.x);
		float from = column + 2.0 * float(y & 1), to = column + 2.0 * float((y + 1) & 1);
		if (abs(q.x - mix(from, to, t)) <= eps) return side;
	}
	return -1;
}

// A level's vertex as a block draws it with the faithful stitch of the sides in `mask` (the block's texel): an odd vertex
// of such a side on the next level's edge.
float tg_stitched_vertex(vec2 q, int n, int next, ivec2 c0, ivec2 c1, int mask) {
	int side = tg_stitched_side(q, n, c0, c1);
	if (side >= 0 && ((mask >> side) & 1) == 1) return tg_level_height(q, next);
	return tg_level_vertex(q, n);
}

// The surface of the level of resolution n at a grid point in the block `block`, stitched on the sides in `mask` toward the
// level of resolution `next` (GroundLevels.FaithfulStitches).
float tg_stitched_height(vec2 g, int n, int next, ivec2 block, int mask) {
	float spacing = 4.0 / float(n);
	ivec2 fine = tg_size();
	ivec2 size = ivec2(int(float(fine.x - 1) / spacing) + 1, int(float(fine.y - 1) / spacing) + 1);
	ivec2 a, b, c;
	vec3 w;
	tg_locate(g / spacing, size, a, b, c, w);
	ivec2 c0 = block * 4;
	ivec2 c1 = min(c0 + 4, (fine - 1) / 4 - 1);   // GroundLevels.FaithfulStitches: the map's cells less one
	float h = 0.0;
	if (w.x > 1e-6) h += w.x * tg_stitched_vertex(tg_snap(spacing * tg_grid_point(a)), n, next, c0, c1, mask);
	if (w.y > 1e-6) h += w.y * tg_stitched_vertex(tg_snap(spacing * tg_grid_point(b)), n, next, c0, c1, mask);
	if (w.z > 1e-6) h += w.z * tg_stitched_vertex(tg_snap(spacing * tg_grid_point(c)), n, next, c0, c1, mask);
	return h;
}

// The block that draws the ground at a grid point (GroundLevels.BlockAt): the cell triangle under it, whose corners'
// smallest column and row are its quad's; four cells a block.
ivec2 tg_block_at(vec2 g) {
	ivec2 fine = tg_size();
	ivec2 a, b, c;
	vec3 w;
	tg_locate(g / 4.0, ivec2((fine.x - 1) / 4 + 1, (fine.y - 1) / 4 + 1), a, b, c, w);
	return clamp(min(a, min(b, c)) / 4, ivec2(0), sadk_terrain_level_tiles.xy - 1);
}

// The height of the drawn terrain under a world x, z: the level its block is drawn at (sadk_terrain_levels), blended toward
// the next coarser level as the block's vertices blend; in the water mirror (`mirror`: sadk_is_mirror_pass) a block finer
// than the mirror's level at that level. The fine grid's flat triangles until the levels are known.
float sadk_drawn_ground(vec2 xz, bool mirror) {
	vec2 g = tg_grid_of(xz);
	int count = sadk_terrain_chain.y;
	if (!sadk_terrain_levels_on || count <= 0) return tg_level_height(g, 4);
	ivec2 block = tg_block_at(g);
	vec4 lod = texelFetch(sadk_terrain_levels, sadk_tile_texel(block, sadk_terrain_level_tiles, 0), 0);
	int l = clamp(int(lod.x + 0.5), 0, count - 1);
	bool blends = sadk_terrain_morph && l + 1 < count;
	// the sides the block stitches (the faithful levels 0 and 1; 0 with the refined details)
	int mask = l <= 1 && l + 1 < count ? int(lod.w + 0.5) : 0;
	if (mirror && l < sadk_terrain_chain.z) {
		l = sadk_terrain_chain.z;
		blends = false;
		mask = 0;
	}
	if (mask != 0) return tg_stitched_height(g, tg_chain_resolution(l), tg_chain_resolution(l + 1), block, mask);
	float h = tg_level_height(g, tg_chain_resolution(l));
	if (!blends) return h;
	float m = clamp((distance(xz, sadk_terrain_eye) - lod.y) / max(lod.z - lod.y, 1e-3), 0.0, 1.0);
	if (m <= 0.0) return h;
	return mix(h, tg_level_height(g, tg_chain_resolution(l + 1)), m);
}
#endif
