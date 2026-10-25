// The surface the terrain draws, for a mesh laid on its finest level (Core.Game.Rendering.Terrain.TerrainFollow;
// docs/remake/renderer.md §10.3, §13; the remake's own). The refined settings draw each block at a level chosen from the
// eye and blend its vertices toward the next coarser level, so the drawn ground moves with the camera; a ground decal laid
// once on the finest level (0.01 above it, GroundDecalMesh::Build S 006da2a0) would sink where a coarser level rises. The
// mesh carries per blending level (finest first) d = (delta, gx, gz, a): the next coarser level's surface over this one's
// at the vertex; the moment of the triangle corners' deltas, with which each corner's own blend is taken to first order in
// its distance; and the corners' rising part (their positive deltas weighted; the falling part is that minus delta). Where a
// blend starts or ends between the corners the first order misses the clamp of the corners past it: the terrain lies above
// it only by the rising part near the start and the falling part near the end, times how far the corners reach past it, so
// the vertex is lifted by that bound there, never lowered. It also carries its block. The height to
// add: the whole delta of every level finer than the one the block is drawn at, plus that level's blended part. The
// faithful look adds nothing: its decals lie where the original lays them.
#include "levels.gdshaderinc"
// per block (column, row): the level it is drawn at (a byte), and per blending level one over its blend scale (the setting
// Terrain lod="Shape"; 1 otherwise)
global uniform sampler2D sadk_terrain_levels : filter_nearest, repeat_disable;
global uniform sampler2D sadk_terrain_blend_scales : filter_nearest, repeat_disable;
// per blending level: where its vertices start and end blending (before the block's scale), and the edge of its triangles
global uniform vec4 sadk_terrain_morph_start;
global uniform vec4 sadk_terrain_morph_end;
global uniform vec4 sadk_terrain_follow_reach;
// how many blending levels the chain has (at most four)
global uniform int sadk_terrain_follow_levels;

float sadk_terrain_follow(vec2 xz, vec4 d0, vec4 d1, vec4 d2, vec4 d3, vec2 block) {
	if (!sadk_terrain_morph) return 0.0;
	ivec2 texel = ivec2(block);
	int drawn = int(texelFetch(sadk_terrain_levels, texel, 0).r * 255.0 + 0.5);
	vec4 inverse_scale = texelFetch(sadk_terrain_blend_scales, texel, 0);
	vec2 to = xz - sadk_terrain_eye;
	float dist = length(to);
	vec2 dir = to / max(dist, 1e-4);
	vec4 d[4] = vec4[4](d0, d1, d2, d3);
	float y = 0.0;
	for (int l = 0; l < min(sadk_terrain_follow_levels, 4); l++) {
		if (l < drawn) {
			y += d[l].x;
			continue;
		}
		// the blend as the terrain's vertex shader computes it (terrain/common.gdshaderinc: from start · scale to end · scale),
		// in units of the blend's width, at the vertex and to first order at the triangle's corners
		float s = sadk_terrain_morph_start[l], w = max(sadk_terrain_morph_end[l] - s, 1e-3);
		float a = (dist * inverse_scale[l] - s) / w;
		float slope = a > 0.0 && a < 1.0 ? inverse_scale[l] / w : 0.0;
		y += clamp(a, 0.0, 1.0) * d[l].x + slope * dot(dir, d[l].yz);
		// where the blend's start or end lies within the corners' spread, the bound of the first order's miss
		float spread = sadk_terrain_follow_reach[l] * inverse_scale[l] / w;
		y += max(0.0, spread - abs(a)) * d[l].w + max(0.0, spread - abs(a - 1.0)) * (d[l].w - d[l].x);
		break;
	}
	return y;
}
