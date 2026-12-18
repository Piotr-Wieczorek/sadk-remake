// The terrain's levels of detail as the layers laid on it read them (docs/remake/renderer.md §10.3, §15.1; core.game's
// globals, set by the terrain layer every frame): besides the point the levels are chosen from and the blend's switch
// (lod_globals.gdshaderinc), per terrain block (one texel per 4 x 4 cell block, in rows) the level it is drawn at with the
// x, z distances from that point over which the level blends into the next coarser one (TerrainLayer, GroundLevels.Texel).
#ifndef SADK_TERRAIN_LOD
#define SADK_TERRAIN_LOD
#include "lod_globals.gdshaderinc"
#include "vfs://shaders/tiles.gdshaderinc"
global uniform sampler2DArray sadk_terrain_levels : filter_nearest, repeat_disable;   // tiled along the chunks
global uniform ivec4 sadk_terrain_level_tiles;     // its tiles' shape (TileLayout.Shape)
global uniform bool sadk_terrain_levels_on;

// How far a vertex laid on the drawn surface moves up or down to lie on the level the terrain draws under it
// (GroundLevels.Offset on the CPU): offsets holds its offset from that surface on the levels 0 to 3, extra.x on level 4,
// extra.yz its block's column and row, extra.w 2 when it carries them (a mesh without the attributes reads 0 or 1 there);
// stitch0 and stitch1 how far the faithful stitch of each side of its block (x - 1, x + 1, y - 1, y + 1) moves level 0's and
// level 1's surface there. The offset at the block's level with the sides the block stitches (the texel's w), blended toward
// the next level's as the terrain's vertices blend.
float sadk_ground_level_offset(vec3 world, vec4 offsets, vec4 extra, vec4 stitch0, vec4 stitch1) {
	if (!sadk_terrain_levels_on || extra.w < 1.5) return 0.0;
	vec4 lod = texelFetch(sadk_terrain_levels, sadk_tile_texel(ivec2(extra.yz + 0.5), sadk_terrain_level_tiles, 0), 0);
	float o[5] = float[5](offsets.x, offsets.y, offsets.z, offsets.w, extra.x);
	int l = clamp(int(lod.x + 0.5), 0, 4);
	int mask = int(lod.w + 0.5);
	vec4 sides = vec4(float(mask & 1), float((mask >> 1) & 1), float((mask >> 2) & 1), float((mask >> 3) & 1));
	float h = o[l] + (l == 0 ? dot(stitch0, sides) : l == 1 ? dot(stitch1, sides) : 0.0);
	if (!sadk_terrain_morph) return h;
	float m = clamp((distance(world.xz, sadk_terrain_eye) - lod.y) / max(lod.z - lod.y, 1e-3), 0.0, 1.0);
	return mix(h, o[min(l + 1, 4)], m);
}
#endif
