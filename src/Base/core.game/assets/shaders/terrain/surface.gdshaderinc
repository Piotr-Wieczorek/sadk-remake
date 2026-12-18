// The terrain's surface on the graphics processor (docs/remake/renderer.md §10.6; TerrainGpu.cs): the fine vertex grid's
// heights in a texture (with the refined details' Hermite slopes) and the surface over them as the CPU has it
// (TerrainSurface.At): at the faithful look the fine grid's flat triangles, at the refined details a cubic patch per fine
// triangle. Included by the terrain's own shaders (gpu.gdshaderinc) and by whatever stands on the ground and needs its height
// (sadk_ground_height: the houses' base, buildings/house.gdshaderinc).
#ifndef SADK_TERRAIN_SURFACE
#define SADK_TERRAIN_SURFACE
#include "vfs://shaders/tiles.gdshaderinc"

// per fine vertex its height (r); at the refined details also its Hermite slopes toward +(1, 0), +(½, 1) and +(−½, 1) (gba,
// TerrainSurface.LatticeSlopes); the grid is cut into tiles along the terrain's chunks, one layer each (tiles.gdshaderinc: a
// height change sends only the tiles it touches)
global uniform sampler2DArray sadk_tg_heights : filter_nearest, repeat_disable;
global uniform ivec4 sadk_tg_tiles;        // the tiles' shape (TileLayout.Shape): the fine vertex grid's size, a tile's size
global uniform vec4 sadk_tg_grid;          // step x, step z, origin x, origin z (grid space to world: x · step + origin, z negated); 0 without a terrain
global uniform bool sadk_tg_smooth;        // the refined details' smooth surface and edges (false: the faithful look)

// The fine vertex grid's size, and a fine vertex's height texel (its height, at the refined details with its slopes): read
// texel by texel, a lookup at a seam reads its own tile, so the tiles need no border.
ivec2 tg_size() { return sadk_tg_tiles.xy; }
vec4 tg_height_texel(ivec2 v) { return texelFetch(sadk_tg_heights, sadk_tile_texel(v, sadk_tg_tiles, 0), 0); }

// A fine vertex's grid point (TerrainSurface.GridPoint), a grid point in world x, z, and a world x, z's grid point.
vec2 tg_grid_point(ivec2 v) { return vec2(float(v.x) + 0.5 * float(v.y & 1), float(v.y)); }
vec2 tg_world_xz(vec2 g) { return vec2(g.x * sadk_tg_grid.x + sadk_tg_grid.z, -(g.y * sadk_tg_grid.y + sadk_tg_grid.w)); }
vec2 tg_grid_of(vec2 xz) { return vec2((xz.x - sadk_tg_grid.z) / sadk_tg_grid.x, (-xz.y - sadk_tg_grid.w) / sadk_tg_grid.y); }

// Every vertex of every level lies on the lattice of 1/48 grid steps (cell corners two or four steps apart, split 1, 2, 4, 8,
// 12 or 16 times): a point worked out along different edges or in different blocks is snapped to it, so it is the same point
// everywhere and the surface there is the same height.
vec2 tg_snap(vec2 g) { return round(g * 48.0) / 48.0; }

// The fine vertex at a grid point on the lattice (clamped to the map).
ivec2 tg_vertex(vec2 g) {
	int row = int(g.y + 0.5);
	ivec2 size = tg_size();
	return clamp(ivec2(int(floor(g.x - 0.5 * float(row & 1) + 0.5)), row), ivec2(0), size - 1);
}
bool tg_on_vertex(vec2 g) {
	float row = round(g.y);
	float u = g.x - 0.5 * float(int(row) & 1);
	return abs(g.y - row) < 1e-3 && abs(u - round(u)) < 1e-3;
}

// The fine triangle under a grid point and the point's weights on its corners (TerrainSurface.Locate).
void tg_locate(vec2 p, ivec2 size, out ivec2 a, out ivec2 b, out ivec2 c, out vec3 w) {
	float fy = clamp(p.y, 0.0, float(size.y - 1));
	int r = min(int(fy), size.y - 2);
	float t = clamp(fy - float(r), 0.0, 1.0);
	bool even = (r & 1) == 0;
	float s = even ? p.x - 0.5 * t : p.x - 0.5 * (1.0 - t);
	s = clamp(s, 0.0, float(size.x - 1));
	int i = min(int(s), size.x - 2);
	float sf = clamp(s - float(i), 0.0, 1.0);
	if (even) {
		if (sf + t <= 1.0) { a = ivec2(i, r); b = ivec2(i + 1, r); c = ivec2(i, r + 1); w = vec3(1.0 - sf - t, sf, t); }
		else { a = ivec2(i + 1, r + 1); b = ivec2(i, r + 1); c = ivec2(i + 1, r); w = vec3(sf + t - 1.0, 1.0 - sf, 1.0 - t); }
	} else {
		if (sf >= t) { a = ivec2(i, r); b = ivec2(i + 1, r); c = ivec2(i + 1, r + 1); w = vec3(1.0 - sf, sf - t, t); }
		else { a = ivec2(i, r); b = ivec2(i + 1, r + 1); c = ivec2(i, r + 1); w = vec3(1.0 - t, sf, t - sf); }
	}
}

// The Hermite slope at fine vertex a toward its lattice neighbour b (TerrainSurface.Slope), from a's slopes s toward +(1, 0),
// +(½, 1) and +(−½, 1) (TerrainSurface.LatticeSlopes); toward the opposite neighbour it is their negative.
float tg_slope(vec3 s, ivec2 a, ivec2 b) {
	vec2 d = tg_grid_point(b) - tg_grid_point(a);
	float sgn = (d.y < -0.5 || (abs(d.y) < 0.5 && d.x < 0.0)) ? -1.0 : 1.0;
	d *= sgn;
	return sgn * (abs(d.y) < 0.5 ? s.x : d.x > 0.0 ? s.y : s.z);
}

// The refined details' cubic patch at a grid point (TerrainSurface.At): the fine triangle around it (a, b, c) and the point's
// weights w on its corners; its edges are Hermite curves with the corners' slopes, the centre control by the PN rule, limited
// to the corners' range.
float tg_patch(vec2 g, out ivec2 a, out ivec2 b, out ivec2 c, out vec3 w) {
	tg_locate(g, tg_size(), a, b, c, w);
	vec4 ta = tg_height_texel(a), tb = tg_height_texel(b), tc = tg_height_texel(c);
	float ha = ta.r, hb = tb.r, hc = tc.r;
	float b210 = ha + tg_slope(ta.gba, a, b) / 3.0, b120 = hb + tg_slope(tb.gba, b, a) / 3.0;
	float b021 = hb + tg_slope(tb.gba, b, c) / 3.0, b012 = hc + tg_slope(tc.gba, c, b) / 3.0;
	float b102 = hc + tg_slope(tc.gba, c, a) / 3.0, b201 = ha + tg_slope(ta.gba, a, c) / 3.0;
	float e = (b210 + b120 + b021 + b012 + b102 + b201) / 6.0, v = (ha + hb + hc) / 3.0;
	float b111 = clamp(e + (e - v) / 2.0, min(ha, min(hb, hc)), max(ha, max(hb, hc)));
	float u = w.x, vv = w.y, ww = w.z;
	return ha * u * u * u + hb * vv * vv * vv + hc * ww * ww * ww
		+ 3.0 * b210 * u * u * vv + 3.0 * b120 * u * vv * vv + 3.0 * b201 * u * u * ww
		+ 3.0 * b021 * vv * vv * ww + 3.0 * b102 * u * ww * ww + 3.0 * b012 * vv * ww * ww + 6.0 * b111 * u * vv * ww;
}

// Whether a terrain is shown (its grid set).
bool sadk_ground_shown() { return sadk_tg_grid.x > 0.0; }

// The ground under a world x, z where something stands on it: the lower of the fine grid's flat triangle (the original's
// surface, which the levels down to the fine grid keep and the kept ground under a plot never leaves) and, at the refined
// details, the smooth patch the finer levels lie on, so what reaches down to it meets whichever of them is drawn.
float sadk_ground_height(vec2 xz) {
	ivec2 a, b, c;
	vec3 w;
	vec2 g = tg_grid_of(xz);
	tg_locate(g, tg_size(), a, b, c, w);
	float plane = dot(w, vec3(tg_height_texel(a).r, tg_height_texel(b).r, tg_height_texel(c).r));
	return sadk_tg_smooth ? min(plane, tg_patch(g, a, b, c, w)) : plane;
}

#endif
