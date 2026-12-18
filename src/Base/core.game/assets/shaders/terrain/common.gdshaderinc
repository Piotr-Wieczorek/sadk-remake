// The terrain's shared part, a port of terrain_shader.fx (sadk-resurrected docs/sim/rendering.md §3.3, §3.4; remake
// docs/remake/renderer.md §7.1, §10.1). A terrain shader is composed of this file, one type part (types/*: the
// pattern type's texture coordinate and surface), one light part (light/*) and one pass (passes/solid or
// passes/blend; a blend pass's wrapper defines TERRAIN_BLEND_PASS before its includes). Colours are computed in gamma
// space and handed to Godot as linear values (sadk/gamma).
//
// A type part defines:
//   vec2 terrain_uv(vec2 uv, vec3 p)
//       the diffuse texture coordinate; uv = the original's world x, z through the pattern's texScale, p = the point
//       in the original's axes
//   vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission)
//       the lit part (returned, as Godot albedo) and the part that replaces the lit colour after lighting (emission);
//       rgb, alpha = the diffuse sample, cam = the eye in the original's axes, nm = the normal map's sample (its alpha
//       masks the specular light and the ice's bump), color = the vertex colour (the under-water tint); layer = the layer drawn
//       (its pictures through terrain_layer_normal_tex, its values), never the material's uniforms, which the terrain on the
//       graphics processor does not have (one material draws the layers of many patterns)
// A type part that reflects calls sadk_reflect() (sadk/reflection.gdshaderinc); its wrappers include one of the
// sadk/reflection_*.gdshaderinc files first, which one per reflection mode being the table's (types.xml). The passes
// hand it the pixel's view.
#include "../sadk/globals.gdshaderinc"
#include "../sadk/gamma.gdshaderinc"
#include "../sadk/axes.gdshaderinc"
#include "../sadk/shadow.gdshaderinc"
#include "../sadk/mirror.gdshaderinc"
#include "../sadk/fog.gdshaderinc"
#include "../sadk/reflection.gdshaderinc"
#include "../fow/fow.gdshaderinc"
#include "occlusion.gdshaderinc"
#include "vfs://shaders/overlay/markers.gdshaderinc"
#include "../sadk/pull.gdshaderinc"
uniform sampler2D diffuse_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_normal;
uniform vec2 tex_scale = vec2(1.0);
uniform vec2 nrm_scale = vec2(1.0);
// One layer of a cell triangle, as the type part's functions get it (renderer.md §10.6): on the terrain drawn on the
// graphics processor (TERRAIN_GPU) a row of the pattern table (where its pictures lie, its scales, its specular and
// parallax values); on the patch meshes the material's own uniforms, which terrain_material_layer() stands for.
struct TerrainLayer {
	ivec4 pictures;   // the diffuse picture (array, layer), the normal map (array, layer); array -1: none
	ivec4 more;       // the depth map (array, layer), the transition mask (array, layer)
	vec4 scales;      // tex_scale, nrm_scale
	vec4 values;      // specular intensity and power, parallax depth, the terrain type
};
varying vec3 wpos;
varying float spec_mask;
// The levels of detail (docs/remake/renderer.md §10.3; core.game's globals, set by the terrain layer every frame): the
// refined settings' vertices blend toward the next coarser level's position and normal, which the CPU stored in CUSTOM0
// and CUSTOM1, by their x, z distance from the point the levels are chosen from (CUSTOM0.w where the blend starts,
// CUSTOM1.w where it is complete). Everything else (the surface, the stitching) is in the vertex buffers already.
#include "lod_globals.gdshaderinc"
#include "vfs://shaders/tiles.gdshaderinc"
global uniform bool sadk_terrain_debug;   // colour the levels (UV.x: the level)
// The smooth surface's normals baked on the CPU (renderer.md §10.2), two bytes per texel (x and z; y follows), over the
// map's x, z rectangle (x0, z0, width, depth): the light of every terrain detail but the faithful one reads them, so it
// follows the surface's curvature without more triangles. Kept in tiles along the terrain's chunks (tiles.gdshaderinc: a
// height change sends only the tiles it touches) with a border of TERRAIN_NORMAL_BORDER texels, which keeps the filtered
// reads at the seams those of one texture down to the mipmap level whose texel spans the border (the fourth, 8 texels).
global uniform sampler2DArray sadk_terrain_normals : filter_linear_mipmap, repeat_disable;
global uniform vec4 sadk_terrain_normal_rect;
global uniform ivec4 sadk_terrain_normal_tiles;   // the tiles' shape (TileLayout.Shape)
global uniform bool sadk_terrain_normal_on;
const int TERRAIN_NORMAL_BORDER = 8;              // TerrainNormals.Border
// How many of the finest levels keep every height sample (TerrainLayer.FineLevelsGlobal). The original lights every level
// with the stored normals of the height samples it keeps, interpolated over its triangles (rendering.md §3.3), so a level
// that drops a sample (a rock needle) drops its light too. The baked normals light the levels that keep every sample; the
// last of them hands over to its vertices' own normals while it blends into the coarser level (UV.x: the vertex's level).
global uniform int sadk_terrain_fine_levels;
varying float baked_weight;

// A world x, z on the baked normal texture, in its texels.
vec2 terrain_normal_texel(vec2 xz) {
	return (xz - sadk_terrain_normal_rect.xy) / sadk_terrain_normal_rect.zw * vec2(sadk_terrain_normal_tiles.xy);
}

// A baked normal's x, z as read (-1 .. 1) to the unit normal.
vec3 terrain_normal_of_xz(vec2 nxz) { return vec3(nxz.x, sqrt(max(0.0, 1.0 - dot(nxz, nxz))), nxz.y); }

// The baked normal at a world point (world axes), filtered and mipmapped as one texture is: the tile's layer is read with the
// gradients of the whole texture's coordinates, so the seam between two tiles picks the level its neighbours do.
vec3 terrain_baked_normal(vec3 world) {
	vec2 t = terrain_normal_texel(world.xz);
	vec2 side = sadk_tile_layer_size(sadk_terrain_normal_tiles, TERRAIN_NORMAL_BORDER);
	vec3 uv = sadk_tile_uv(t, sadk_terrain_normal_tiles, TERRAIN_NORMAL_BORDER);
	return terrain_normal_of_xz(textureGrad(sadk_terrain_normals, uv, dFdx(t) / side, dFdy(t) / side).rg * 2.0 - 1.0);
}

// The baked normal at a world x, z from the texture's finest level (for the vertex stage).
vec3 terrain_baked_normal_lod0(vec2 xz) {
	vec3 uv = sadk_tile_uv(terrain_normal_texel(xz), sadk_terrain_normal_tiles, TERRAIN_NORMAL_BORDER);
	return terrain_normal_of_xz(textureLod(sadk_terrain_normals, uv, 0.0).rg * 2.0 - 1.0);
}

#ifdef TERRAIN_GPU
// the terrain on the graphics processor (renderer.md §10.6): its data, the template vertex and the layers' helpers
#include "gpu.gdshaderinc"
#else
void vertex() {
	float m = 0.0;
	if (sadk_terrain_morph) {
		m = clamp((distance(VERTEX.xz, sadk_terrain_eye) - CUSTOM0.w) / max(CUSTOM1.w - CUSTOM0.w, 1e-3), 0.0, 1.0);
		VERTEX = mix(VERTEX, CUSTOM0.xyz, m);
		NORMAL = normalize(mix(NORMAL, CUSTOM1.xyz, m));
	}
	int level = int(UV.x + 0.5);
	baked_weight = level < sadk_terrain_fine_levels - 1 ? 1.0 : level == sadk_terrain_fine_levels - 1 ? 1.0 - m : 0.0;
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
#ifdef TERRAIN_BLEND_PASS
	// a blend layer lies on the solid pass's triangles (the same positions and blend targets: TerrainMesher), but its vertex
	// code is compiled apart from the solid pass's, and [inferred] that gave depths differing from theirs in the last bits:
	// whole triangles failed the depth test, the lower pattern showed through and flickered as the view moved (the refined
	// details on Forward+). Moved 0.05 units toward the eye [the remake's own: enough at every distance, too little to see],
	// it lies in front of them. The original's passes transform the same vertices with the same code and no blend
	// (TerrainVertexShader, terrain_shader.fx)
	POSITION = sadk_pulled_position(MODELVIEW_MATRIX, PROJECTION_MATRIX, VERTEX, 0.05);
#endif
}
#endif

// The world normal the light uses with the baked normals on: the baked one on the levels that keep every height sample,
// the interpolated vertex normal on the coarser ones, blended while a vertex moves from the one to the other.
vec3 terrain_light_normal(vec3 vertex_normal, vec3 world) {
	return baked_weight <= 0.0 ? normalize(vertex_normal) : normalize(mix(normalize(vertex_normal), terrain_baked_normal(world), baked_weight));
}

// The level colours over the lit colour (finest red, then orange, yellow, green, blue).
vec3 terrain_debug(vec3 albedo, vec2 uv) {
	if (!sadk_terrain_debug) return albedo;
	const vec3 c[5] = vec3[5](vec3(1.0, 0.1, 0.1), vec3(1.0, 0.55, 0.1), vec3(1.0, 1.0, 0.1), vec3(0.2, 0.9, 0.2), vec3(0.2, 0.4, 1.0));
	return mix(albedo, c[clamp(int(uv.x + 0.5), 0, 4)] * 0.6, 0.6);
}

// The normal map at a point in the original's axes: rgb the normal, a the mask of the specular light and the ice's
// bump; flat and unmasked without a map.
#ifndef TERRAIN_GPU
// The layer's normal map at a texture coordinate (a type part that reads it itself: the lava's glow).
vec4 terrain_layer_normal_tex(TerrainLayer layer, vec2 uv) { return texture(normal_tex, uv); }
vec4 terrain_normal(TerrainLayer layer, vec3 p) { return has_normal ? texture(normal_tex, p.xz * nrm_scale) : vec4(0.5, 0.5, 1.0, 0.0); }
#endif

// The depth map of a pattern that has one (terrain_static_data.xml <Pattern depth>, the remake's own attribute; a mod's or a
// map's own texture, renderer.md §25 item 3): one channel, 1 the drawn surface and 0 parallax_depth world units below it
// (<Pattern parallaxHeight>), tiled as the normal map. Drawn with parallax occlusion mapping where the terrain detail is a
// refined one (sadk_terrain_parallax, TerrainLayer.ParallaxGlobal: every detail but Faithful, the cheap setting); flat
// without a depth map, with a depth of 0 or with the Faithful detail, as every base pattern is. [TODO] what the original's
// terrain_shader.fx does with parallaxHeight (def+0x7c, read by TerrainPatterns_RegisterFromXml S 006bade0): not read yet.
#ifndef TERRAIN_GPU
uniform sampler2D depth_tex : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform bool has_depth;
uniform float parallax_depth = 0.0;
float terrain_depth_at(TerrainLayer layer, vec2 uv, vec2 gx, vec2 gy) { return textureGrad(depth_tex, uv, gx, gy).r; }
bool terrain_has_depth(TerrainLayer layer) { return has_depth; }
// The patch meshes' layer: the material's own uniforms (one material per pattern and pass).
TerrainLayer terrain_material_layer() {
	return TerrainLayer(ivec4(0), ivec4(0), vec4(tex_scale, nrm_scale), vec4(0.0, 0.0, parallax_depth, 0.0));
}
#endif
global uniform bool sadk_terrain_parallax;
const int TERRAIN_PARALLAX_STEPS = 16;

// The point, in the original's axes, whose texels the eye's ray through p meets first below the drawn surface (p itself
// without parallax). The ground is taken as level under the ray: its slope is small against the ray's at the camera's
// heights.
vec3 terrain_parallax(TerrainLayer layer, vec3 p, vec3 cam) {
	float parallax = layer.values.z;
	vec2 scale = layer.scales.zw;
	if (!terrain_has_depth(layer) || !sadk_terrain_parallax || parallax <= 0.0) return p;
	vec3 v = normalize(cam - p);
	vec2 run = -v.xz / max(v.y, 0.2);
	vec2 uv = p.xz * scale;
	vec2 gx = dFdx(uv), gy = dFdy(uv);
	float step = parallax / float(TERRAIN_PARALLAX_STEPS);
	float d = 0.0;
	float surf = (1.0 - terrain_depth_at(layer, uv, gx, gy)) * parallax;
	float prev_d = 0.0, prev_surf = surf;
	for (int i = 0; i < TERRAIN_PARALLAX_STEPS && surf > d; i++) {
		prev_d = d;
		prev_surf = surf;
		d += step;
		surf = (1.0 - terrain_depth_at(layer, uv + run * d * scale, gx, gy)) * parallax;
	}
	float a = prev_surf - prev_d, b = surf - d;
	float hit = d <= 0.0 ? 0.0 : mix(prev_d, d, clamp(a / max(a - b, 1e-5), 0.0, 1.0));
	return vec3(p.x + run.x * hit, p.y, p.z + run.y * hit);
}
