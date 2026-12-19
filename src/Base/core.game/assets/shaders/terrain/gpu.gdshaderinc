// The terrain on the graphics processor (docs/remake/renderer.md §10.6; TerrainGpu.cs), included by common.gdshaderinc where
// the wrapper defines TERRAIN_GPU. The map's data lives in textures: the fine vertex grid's heights (with the refined
// details' Hermite slopes) and normals, every cell triangle's layers (worked out on the CPU by the original's rule when the
// cells change) and the pattern table; the patterns' pictures lie in texture arrays, one per picture size and format, as the
// files have them. A draw is one template mesh (a cell quad's two triangles split N ways at one level) instanced over the
// quads of a chunk's blocks that have a run of this material's terrain type at this material's run position; the vertex
// shader keeps the cell triangles whose run at run_slot is of run_type (the other triangle of a quad is dropped) and hands the
// run's layers to the fragment shader as flat values, which are constant over a pixel quad, so sampling under them keeps its
// derivatives.
//
// The surface (terrain/surface.gdshaderinc, shared with whatever stands on the ground) is the CPU's (TerrainSurface.At): at the faithful look the fine grid's flat triangles with the stored normals;
// at the refined details the smooth surface, a cubic patch per fine triangle from its corners' heights and slopes, with the
// baked normals between the samples. A refined level's vertex blends toward the next coarser level's
// triangle by its distance from the selection point (the geomorph, renderer.md §10.3); toward a coarser neighbour a block's
// edge takes the faithful stitch (an odd vertex: the average of its two neighbours on the edge) or, refined, the neighbour's
// own edge with its blend.
//
// The template (TerrainGpu.Template): VERTEX the lattice indices (i, t, j): the vertex A + (B − A) i / N + (C − A) j / N of the
// quad's triangle t (its corner cells A, B, C as TerrainMesher.Triangle orders them, which gives every cell triangle the same
// winding). INSTANCE_CUSTOM (read at half precision, whole numbers exact to 2048): the block's column and row, its level + 8 ×
// its stitch bits (bit s: side s takes the coarser neighbour's edge), the quad in the block (row · 4 + column).

#include "vfs://shaders/terrain/surface.gdshaderinc"
global uniform sampler2DArray sadk_tg_normals : filter_nearest, repeat_disable;   // tiled as sadk_tg_heights
global uniform sampler2DArray sadk_tg_layers : filter_nearest, repeat_disable;    // tiled along the chunks (tg_layer_texel)
global uniform ivec4 sadk_tg_layer_tiles;  // its tiles' shape (TileLayout.Shape)
global uniform sampler2D sadk_tg_patterns : filter_nearest, repeat_disable;
global uniform sampler2DArray sadk_tg_scales : filter_nearest, repeat_disable;    // tiled along the chunks
global uniform ivec4 sadk_tg_scale_tiles;  // its tiles' shape (TileLayout.Shape)
global uniform bool sadk_tg_scaled;        // some block's bands reach further than the chain's (TerrainLodScales)
global uniform vec4 sadk_tg_tint_shallow;  // the under-water tint (TerrainMesher.Tint): shallow colour, w 1 when tinted
global uniform vec4 sadk_tg_tint_deep;     // deep colour
// The patterns' pictures, one array per size and format (TerrainGpu.Pictures: a compressed picture of at least 512 × 512
// texels as the file has it, a smaller or uncompressed one as RGBA8, which is exact); a layer's table row names array and layer.
global uniform sampler2DArray sadk_tg_pictures0 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures1 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures2 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures3 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures4 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures5 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures6 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures7 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures8 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures9 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures10 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures11 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures12 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures13 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures14 : filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2DArray sadk_tg_pictures15 : filter_linear_mipmap_anisotropic, repeat_enable;

uniform int run_slot;   // which run of a cell triangle this material draws: 0 the first, opaque; then the blended ones
uniform int run_type;   // the terrain type it draws (types.xml id)
// The chain of levels (TerrainLodChain), finest first, and their count: x how often a level splits a cell triangle's edges, y
// and z the distances from the selection point over which its vertices blend into the next coarser level (TG_NEVER: none).
uniform vec4 tg_chain[5];
uniform int tg_levels = 1;
const float TG_NEVER = 60000.0;   // TerrainLodChain.Never

const int TG_LAYERS = 4;
varying flat ivec4 tg_pattern;   // the run's layers' dense pattern indices in drawing order, -1 after the last
varying flat ivec4 tg_kind;      // 0 the solid layer, 1 a blend layer held at one corner, 2 held at two
varying flat vec4 tg_corner01;   // the blend corners (world x, z) of layers 0 and 1
varying flat vec4 tg_corner23;   // and of layers 2 and 3
varying vec2 terrain_spec;       // the run's specular intensity and power, mixed by coverage (light/specular.gdshaderinc)

// A picture of the arrays: (array, layer) at a texture coordinate; nothing for array -1.
vec4 tg_picture(ivec2 at, vec2 uv) {
	vec3 c = vec3(uv, float(at.y));
	switch (at.x) {
		case 0: return texture(sadk_tg_pictures0, c);
		case 1: return texture(sadk_tg_pictures1, c);
		case 2: return texture(sadk_tg_pictures2, c);
		case 3: return texture(sadk_tg_pictures3, c);
		case 4: return texture(sadk_tg_pictures4, c);
		case 5: return texture(sadk_tg_pictures5, c);
		case 6: return texture(sadk_tg_pictures6, c);
		case 7: return texture(sadk_tg_pictures7, c);
		case 8: return texture(sadk_tg_pictures8, c);
		case 9: return texture(sadk_tg_pictures9, c);
		case 10: return texture(sadk_tg_pictures10, c);
		case 11: return texture(sadk_tg_pictures11, c);
		case 12: return texture(sadk_tg_pictures12, c);
		case 13: return texture(sadk_tg_pictures13, c);
		case 14: return texture(sadk_tg_pictures14, c);
		case 15: return texture(sadk_tg_pictures15, c);
	}
	return vec4(1.0);   // no picture: white, as an unset sampler of the patch meshes' materials
}

vec4 tg_picture_grad(ivec2 at, vec2 uv, vec2 gx, vec2 gy) {
	vec3 c = vec3(uv, float(at.y));
	switch (at.x) {
		case 0: return textureGrad(sadk_tg_pictures0, c, gx, gy);
		case 1: return textureGrad(sadk_tg_pictures1, c, gx, gy);
		case 2: return textureGrad(sadk_tg_pictures2, c, gx, gy);
		case 3: return textureGrad(sadk_tg_pictures3, c, gx, gy);
		case 4: return textureGrad(sadk_tg_pictures4, c, gx, gy);
		case 5: return textureGrad(sadk_tg_pictures5, c, gx, gy);
		case 6: return textureGrad(sadk_tg_pictures6, c, gx, gy);
		case 7: return textureGrad(sadk_tg_pictures7, c, gx, gy);
		case 8: return textureGrad(sadk_tg_pictures8, c, gx, gy);
		case 9: return textureGrad(sadk_tg_pictures9, c, gx, gy);
		case 10: return textureGrad(sadk_tg_pictures10, c, gx, gy);
		case 11: return textureGrad(sadk_tg_pictures11, c, gx, gy);
		case 12: return textureGrad(sadk_tg_pictures12, c, gx, gy);
		case 13: return textureGrad(sadk_tg_pictures13, c, gx, gy);
		case 14: return textureGrad(sadk_tg_pictures14, c, gx, gy);
		case 15: return textureGrad(sadk_tg_pictures15, c, gx, gy);
	}
	return vec4(1.0);
}

// A pattern's row of the table (TerrainGpu.WriteRow, five texels): where its pictures lie, its scales and values (the layer);
// then its mask's half texel.
TerrainLayer tg_layer(int pattern) {
	vec4 t0 = texelFetch(sadk_tg_patterns, ivec2(0, pattern), 0);
	vec4 t1 = texelFetch(sadk_tg_patterns, ivec2(1, pattern), 0);
	vec4 t2 = texelFetch(sadk_tg_patterns, ivec2(2, pattern), 0);
	vec4 t3 = texelFetch(sadk_tg_patterns, ivec2(3, pattern), 0);
	return TerrainLayer(ivec4(floor(t0 + 0.5)), ivec4(floor(t1 + 0.5)), t2, t3);
}
// the transition mask's half texel (u, v)
vec2 tg_mask_half(int pattern) { return texelFetch(sadk_tg_patterns, ivec2(4, pattern), 0).xy; }

vec4 terrain_layer_normal_tex(TerrainLayer layer, vec2 uv) { return tg_picture(layer.pictures.zw, uv); }
vec4 terrain_normal(TerrainLayer layer, vec3 p) {
	return layer.pictures.z >= 0 ? tg_picture(layer.pictures.zw, p.xz * layer.scales.zw) : vec4(0.5, 0.5, 1.0, 0.0);
}
bool terrain_has_depth(TerrainLayer layer) { return layer.more.x >= 0; }
float terrain_depth_at(TerrainLayer layer, vec2 uv, vec2 gx, vec2 gy) { return tg_picture_grad(layer.more.xy, uv, gx, gy).r; }

// ── The surface ──────────────────────────────────────────────────────────────────────────────────────────────────

// A cell sample's fine vertex in grid space (TerrainMesher.Corner).
vec2 tg_fine(ivec2 cell) { return vec2(4.0 * float(cell.x) + 2.0 * float(cell.y & 1), 4.0 * float(cell.y)); }

// A fine vertex's stored normal (the original's at the faithful look, the smooth surface's at the refined details).
vec3 tg_normal_of(ivec2 v) { return normalize(texelFetch(sadk_tg_normals, sadk_tile_texel(v, sadk_tg_tiles, 0), 0).rgb * 2.0 - 1.0); }

// A layer texel (column quad · 4 + texel, row quad row), from its tile.
vec4 tg_layer_texel(ivec2 t) { return texelFetch(sadk_tg_layers, sadk_tile_texel(t, sadk_tg_layer_tiles, 0), 0); }

// The PN-triangle mid-edge normal (TerrainSurface.NormalField).
vec3 tg_pn_mid(vec3 p0, vec3 n0, vec3 p1, vec3 n1) {
	vec3 d = p1 - p0;
	float vij = 2.0 * dot(d, n0 + n1) / dot(d, d);
	vec3 m = n0 + n1 - vij * d;
	return dot(m, m) < 1e-12 ? normalize(n0 + n1) : normalize(m);
}

// The surface at a grid point (TerrainSurface.At): its height and unit normal. A fine vertex has its sample and its normal
// (the stored one at the faithful look, the smooth one at the refined details); between them the refined details' cubic
// patch over the fine triangle (its edges Hermite curves with the corners' slopes, the centre control by the PN rule, limited
// to the corners' range), lit by the baked normals there (TerrainNormals; the PN-triangle normal field over the corners'
// normals until they are baked). Only levels finer than the fine grid have such points, and the baked normals light them per
// pixel; their vertex normal gives their tangent.
void tg_surface(vec2 g, out float h, out vec3 n) {
	if (!sadk_tg_smooth || tg_on_vertex(g)) {
		ivec2 v = tg_vertex(g);
		h = tg_height_texel(v).r;
		n = tg_normal_of(v);
		return;
	}
	ivec2 a, b, c;
	vec3 w;
	h = tg_patch(g, a, b, c, w);
	float ha = tg_height_texel(a).r, hb = tg_height_texel(b).r, hc = tg_height_texel(c).r;
	float u = w.x, vv = w.y, ww = w.z;
	vec2 xz = tg_world_xz(g);
	if (sadk_terrain_normal_on) {
		n = terrain_baked_normal_lod0(xz);
		return;
	}
	vec3 na = tg_normal_of(a), nb = tg_normal_of(b), nc = tg_normal_of(c);
	vec2 xa = tg_world_xz(tg_grid_point(a)), xb = tg_world_xz(tg_grid_point(b)), xc = tg_world_xz(tg_grid_point(c));
	vec3 pa = vec3(xa.x, ha, xa.y), pb = vec3(xb.x, hb, xb.y), pc = vec3(xc.x, hc, xc.y);
	n = normalize(na * (u * u) + nb * (vv * vv) + nc * (ww * ww)
		+ tg_pn_mid(pa, na, pb, nb) * (u * vv) + tg_pn_mid(pb, nb, pc, nc) * (vv * ww) + tg_pn_mid(pc, nc, pa, na) * (ww * u));
}

// ── Levels ───────────────────────────────────────────────────────────────────────────────────────────────────────

// The scale a vertex of a level blends with (TerrainLodScales.VertexScale): the largest scale of the blocks holding every cell
// it lies between (the cells with a weight above 0), from the blocks' scales per level (sadk_tg_scales: block column · levels +
// level, block row); 1 while every block keeps the chain's bands.
float tg_vertex_scale(ivec2 cells[3], vec3 w, int level) {
	if (!sadk_tg_scaled) return 1.0;
	int first = w.x > 1e-5 ? 0 : w.y > 1e-5 ? 1 : w.z > 1e-5 ? 2 : -1;
	if (first < 0) return 1.0;
	ivec2 ssize = sadk_tg_scale_tiles.xy;
	int columns = ssize.x / tg_levels, rows = ssize.y;
	// the map's last cell column and row: a block holds cells x0 .. min(x0 + 4, W − 1)
	ivec2 lsize = sadk_tg_layer_tiles.xy;
	ivec2 last = ivec2(lsize.x / 4, lsize.y);
	ivec2 c = cells[first];
	float best = 1.0;
	for (int by = max(0, c.y / 4 - 1); by <= min(rows - 1, c.y / 4); by++)
		for (int bx = max(0, c.x / 4 - 1); bx <= min(columns - 1, c.x / 4); bx++) {
			ivec2 lo = ivec2(bx, by) * 4, hi = min(lo + 4, last);
			bool all = true;
			for (int q = 0; q < 3; q++)
				if (w[q] > 1e-5 && (any(lessThan(cells[q], lo)) || any(greaterThan(cells[q], hi)))) all = false;
			if (all) best = max(best, texelFetch(sadk_tg_scales, sadk_tile_texel(ivec2(bx * tg_levels + level, by), sadk_tg_scale_tiles, 0), 0).r);
		}
	return best;
}

// The height and normal one level coarser at lattice point (i, j) of resolution n of the cell triangle with the corners ga, gb,
// gc in grid space (TerrainMesher.Coarser): the coarser level's triangle through its own vertices, linear between them, the
// normal not normalised.
void tg_coarser(int i, int j, int n, int nc, vec2 ga, vec2 gb, vec2 gc, out float h, out vec3 nrm) {
	float ci = float(i) * float(nc) / float(n), cj = float(j) * float(nc) / float(n);
	int i0 = int(floor(ci + 1e-4)), j0 = int(floor(cj + 1e-4));
	float fi = max(0.0, ci - float(i0)), fj = max(0.0, cj - float(j0));
	ivec3 ki, kj;
	vec3 kw;
	if (fi + fj <= 1.0 + 1e-4) { ki = ivec3(i0, i0 + 1, i0); kj = ivec3(j0, j0, j0 + 1); kw = vec3(1.0 - fi - fj, fi, fj); }
	else { ki = ivec3(i0 + 1, i0, i0 + 1); kj = ivec3(j0 + 1, j0 + 1, j0); kw = vec3(fi + fj - 1.0, 1.0 - fi, 1.0 - fj); }
	h = 0.0;
	nrm = vec3(0.0);
	for (int q = 0; q < 3; q++) {
		if (kw[q] <= 1e-5) continue;
		float qh;
		vec3 qn;
		tg_surface(tg_snap(ga + (gb - ga) * (float(ki[q]) / float(nc)) + (gc - ga) * (float(kj[q]) / float(nc))), qh, qn);
		h += kw[q] * qh;
		nrm += kw[q] * qn;
	}
}

// A level's vertex at a point t (a multiple of one over the level's resolution) of a cell triangle edge from cell c0 to c1
// (TerrainMesher.EdgeVertex): its height and normal, the next coarser level's height and normal there, and the distances over
// which it blends into them (TG_NEVER for the chain's last level).
void tg_edge_vertex(vec2 p0, vec2 p1, float t, ivec2 c0, ivec2 c1, int level, out float h, out vec3 n, out float mh, out vec3 mn,
		out vec2 dist) {
	tg_surface(tg_snap(p0 + (p1 - p0) * t), h, n);
	mh = h;
	mn = n;
	dist = vec2(TG_NEVER);
	if (level + 1 >= tg_levels || tg_chain[level].y >= TG_NEVER) return;
	int nc = int(tg_chain[level + 1].x + 0.5);
	float s = t * float(nc);
	int s0 = int(floor(s + 1e-4));
	float f = max(0.0, s - float(s0));
	tg_surface(tg_snap(p0 + (p1 - p0) * (float(s0) / float(nc))), mh, mn);
	if (f >= 1e-4) {
		float h1;
		vec3 n1;
		tg_surface(tg_snap(p0 + (p1 - p0) * (float(s0 + 1) / float(nc))), h1, n1);
		mh = mix(mh, h1, f);
		mn = mix(mn, n1, f);
	}
	ivec2 cells[3] = ivec2[3](c0, c1, c1);
	dist = tg_chain[level].yz * tg_vertex_scale(cells, vec3(1.0 - t, t, 0.0), level);
}

// The refined stitch (TerrainMesher.RefinedStitch): what the coarser neighbour's level draws at point t of the shared edge, its
// vertices there interpolated, so both blocks move the edge alike at every blend.
void tg_refined_stitch(vec2 p0, vec2 p1, float t, ivec2 c0, ivec2 c1, int level, out float h, out vec3 n, out float mh,
		out vec3 mn, out vec2 dist) {
	int nn = int(tg_chain[level].x + 0.5);
	float s = t * float(nn);
	int s0 = int(floor(s + 1e-4));
	float f = max(0.0, s - float(s0));
	tg_edge_vertex(p0, p1, float(s0) / float(nn), c0, c1, level, h, n, mh, mn, dist);
	if (f < 1e-4) return;
	float h1, mh1;
	vec3 n1, mn1;
	vec2 d1;
	tg_edge_vertex(p0, p1, float(s0 + 1) / float(nn), c0, c1, level, h1, n1, mh1, mn1, d1);
	h = mix(h, h1, f);
	n = mix(n, n1, f);
	mh = mix(mh, mh1, f);
	mn = mix(mn, mn1, f);
	dist = mix(dist, d1, f);
}

// The under-water tint of a height (TerrainMesher.Tint): rgb the tint, a the share of the ground's own colour.
vec4 tg_tint(float y) {
	if (sadk_tg_tint_shallow.w < 0.5) return vec4(1.0);
	float d = (y + 0.05) / 7.0;
	if (d >= 0.0) return vec4(1.0);
	if (d <= -1.0) return vec4(0.0);
	float t = clamp(-sin(d * PI / 2.0), 0.0, 1.0);
	if (y > -10.0) t *= 0.97;
	if (y < -0.1) t = clamp(t, 0.07, 1.0);
	return vec4(mix(sadk_tg_tint_shallow.rgb, sadk_tg_tint_deep.rgb, t), 1.0 - t);
}

// The block side (0: x − 1, 1: x + 1, 2: y − 1, 3: y + 1) a cell triangle edge between cells p and q lies on, −1 for none
// (TerrainMesher.AddTriangle SideOf; cells from the block's first).
int tg_side_of(ivec2 p, ivec2 q) {
	return p.x == 0 && q.x == 0 ? 0 : p.x == 4 && q.x == 4 ? 1 : p.y == 0 && q.y == 0 ? 2 : p.y == 4 && q.y == 4 ? 3 : -1;
}

void vertex() {
	ivec2 bxy = ivec2(INSTANCE_CUSTOM.xy + 0.5);
	int packed = int(INSTANCE_CUSTOM.z + 0.5);
	int level = packed & 7, stitch = packed >> 3;
	int quad_index = int(INSTANCE_CUSTOM.w + 0.5);
	int i = int(VERTEX.x + 0.5), t = int(VERTEX.y + 0.5), j = int(VERTEX.z + 0.5);
	ivec2 cell0 = bxy * 4;
	ivec2 quad = cell0 + ivec2(quad_index & 3, quad_index >> 2);
	// the triangle's corner cells (TerrainMesher.Triangle, tables S 007fad68 / S 007fad80)
	bool odd = (quad.y & 1) == 1;
	ivec2 k[3] = ivec2[3](quad, quad + ivec2(1, 0), quad + (odd ? ivec2(1, 1) : ivec2(0, 1)));
	if (t == 1) {
		k[0] = odd ? quad + ivec2(1, 1) : quad + ivec2(0, 1);
		k[1] = odd ? quad + ivec2(0, 1) : quad + ivec2(1, 0);
		k[2] = odd ? quad : quad + ivec2(1, 1);
	}

	// the cell triangle's layers in drawing order, worked out on the CPU (TerrainGpu.Classify): two texels per triangle, the
	// layers' dense patterns (-1: none) and per layer kind + 4 corner + 16 run + 64 terrain type. This draw takes the layers of
	// run run_slot when it is of run_type
	tg_pattern = ivec4(-1);
	tg_kind = ivec4(0);
	tg_corner01 = vec4(0.0);
	tg_corner23 = vec4(0.0);
	int taken = 0;
	{
		int x = quad.x * 4 + t * 2;
		vec4 patterns = tg_layer_texel(ivec2(x, quad.y));
		vec4 kinds = tg_layer_texel(ivec2(x + 1, quad.y));
		for (int l = 0; l < TG_LAYERS; l++) {
			if (patterns[l] < -0.5) continue;
			int bits = int(kinds[l] + 0.5);
			if (((bits >> 4) & 3) != run_slot || (bits >> 6) != run_type) continue;
			tg_pattern[taken] = int(patterns[l] + 0.5);
			tg_kind[taken] = bits & 3;
			vec2 corner = tg_world_xz(tg_fine(k[(bits >> 2) & 3]));
			if (taken == 0) tg_corner01.xy = corner;
			else if (taken == 1) tg_corner01.zw = corner;
			else if (taken == 2) tg_corner23.xy = corner;
			else tg_corner23.zw = corner;
			taken++;
		}
	}
	baked_weight = 0.0;
	UV = vec2(float(level), 0.0);
	if (taken == 0) {
		// not this draw's: a degenerate triangle
		VERTEX = vec3(0.0);
	} else {
		int n = int(tg_chain[level].x + 0.5);
		vec2 ga = tg_fine(k[0]), gb = tg_fine(k[1]), gc = tg_fine(k[2]);
		vec2 g = tg_snap(ga + (gb - ga) * (float(i) / float(n)) + (gc - ga) * (float(j) / float(n)));
		float h;
		vec3 nrm;
		tg_surface(g, h, nrm);
		COLOR = tg_tint(h);
		// the tangent (n x X) x n from the vertex's own normal, which a stitched vertex keeps (TerrainMesher, S 006c0410)
		vec3 tangent = normalize(cross(cross(nrm, vec3(1.0, 0.0, 0.0)), nrm));
		vec2 xz = tg_world_xz(g);
		// the refined details: the distances over which the vertex blends into the next coarser level, and that level's height
		// and normal here where it does
		float mh = h;
		vec3 mn = nrm;
		vec2 dist = vec2(TG_NEVER);
		bool coarser = sadk_tg_smooth && level + 1 < tg_levels && tg_chain[level].y < TG_NEVER;
		if (coarser) dist = tg_chain[level].yz * tg_vertex_scale(k, vec3(float(n - i - j), float(i), float(j)) / float(n), level);
		// a vertex inside a cell triangle edge (j = 0: A to B, i = 0: A to C, i + j = n: B to C; not at a corner) that lies on a
		// block side toward a coarser neighbour
		int e0 = j == 0 ? 0 : i == 0 ? 0 : 1;
		int e1 = j == 0 ? 1 : 2;
		int along = j == 0 ? i : j;
		bool inside_edge = (j == 0 && i > 0 && i < n) || (i == 0 && j > 0 && j < n) || (i + j == n && j > 0 && j < n);
		int side = inside_edge ? tg_side_of(k[e0] - cell0, k[e1] - cell0) : -1;
		bool stitched = side >= 0 && (stitch & (1 << side)) != 0;
		if (stitched) {
			vec2 p0 = tg_fine(k[e0]), p1 = tg_fine(k[e1]);
			if (sadk_tg_smooth)
				tg_refined_stitch(p0, p1, float(along) / float(n), k[e0], k[e1], level + 1, h, nrm, mh, mn, dist);
			else if ((along & 1) == 1) {
				// the faithful stitch (TerrainMesher.FaithfulStitch): an odd vertex takes its two neighbours' average
				float h0, h1;
				vec3 n0, n1;
				tg_surface(tg_snap(p0 + (p1 - p0) * (float(along - 1) / float(n))), h0, n0);
				tg_surface(tg_snap(p0 + (p1 - p0) * (float(along + 1) / float(n))), h1, n1);
				h = (h0 + h1) * 0.5;
				nrm = (n0 + n1) * 0.5;
				mh = h;
				mn = nrm;
			}
		}
		float m = sadk_terrain_morph ? clamp((distance(xz, sadk_terrain_eye) - dist.x) / max(dist.y - dist.x, 1e-3), 0.0, 1.0) : 0.0;
		// (a stitched vertex has its blend target already)
		if (coarser && m > 0.0 && !stitched) tg_coarser(i, j, n, int(tg_chain[level + 1].x + 0.5), ga, gb, gc, mh, mn);
		VERTEX = vec3(xz.x, mix(h, mh, m), xz.y);
		NORMAL = normalize(mix(nrm, mn, m));
		TANGENT = tangent;
		BINORMAL = cross(NORMAL, TANGENT);
		baked_weight = level < sadk_terrain_fine_levels - 1 ? 1.0 : level == sadk_terrain_fine_levels - 1 ? 1.0 - m : 0.0;
	}
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
#ifdef TERRAIN_BLEND_PASS
	POSITION = sadk_pulled_position(MODELVIEW_MATRIX, PROJECTION_MATRIX, VERTEX, 0.05);
#endif
}

// The transition mask's coordinates at a world point around a blend corner (TerrainMesher.AddTriangle, S 006bd940): two
// masks side by side, centred on the corner, the left for a pattern at two corners, the right for one at one corner.
vec2 tg_mask_uv(vec3 world, vec2 corner, bool one_corner, float half_texel_u, float half_texel_v) {
	float inv = 1.0 / (4.0 * sadk_tg_grid.x);
	float u = ((world.x - corner.x) * inv + 1.0) * 0.25 + (one_corner ? 0.5 : 0.0);
	float v = ((-world.z + corner.y) * inv + 1.0) * 0.5;
	return vec2(u + half_texel_u, v + half_texel_v);
}
