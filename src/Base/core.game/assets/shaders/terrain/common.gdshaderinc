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
//   vec3 terrain_surface(SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission)
//       the lit part (returned, as Godot albedo) and the part that replaces the lit colour after lighting (emission);
//       rgb, alpha = the diffuse sample, cam = the eye in the original's axes, nm = the normal map's sample (its alpha
//       masks the specular light and the ice's bump), color = the vertex colour (the under-water tint)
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
varying vec3 wpos;
varying float spec_mask;
// The levels of detail (docs/remake/renderer.md §10.3; core.game's globals, set by the terrain layer every frame): the
// refined settings' vertices blend toward the next coarser level's position and normal, which the CPU stored in CUSTOM0
// and CUSTOM1, by their x, z distance from the point the levels are chosen from (CUSTOM0.w where the blend starts,
// CUSTOM1.w where it is complete). Everything else (the surface, the stitching) is in the vertex buffers already.
global uniform vec2 sadk_terrain_eye;
global uniform bool sadk_terrain_morph;
global uniform bool sadk_terrain_debug;   // colour the levels (UV.x: the level)
// The smooth surface's normals baked on the CPU (renderer.md §10.2), two bytes per texel (x and z; y follows), over the
// map's x, z rectangle (x0, z0, width, depth): the light of every terrain detail but the faithful one reads them, so it
// follows the surface's curvature without more triangles.
global uniform sampler2D sadk_terrain_normals : filter_linear_mipmap, repeat_disable;
global uniform vec4 sadk_terrain_normal_rect;
global uniform bool sadk_terrain_normal_on;
// How many of the finest levels keep every height sample (TerrainLayer.FineLevelsGlobal). The original lights every level
// with the stored normals of the height samples it keeps, interpolated over its triangles (rendering.md §3.3), so a level
// that drops a sample (a rock needle) drops its light too. The baked normals light the levels that keep every sample; the
// last of them hands over to its vertices' own normals while it blends into the coarser level (UV.x: the vertex's level).
global uniform int sadk_terrain_fine_levels;
varying float baked_weight;

// The baked normal at a world point (world axes).
vec3 terrain_baked_normal(vec3 world) {
	vec2 nxz = texture(sadk_terrain_normals, (world.xz - sadk_terrain_normal_rect.xy) / sadk_terrain_normal_rect.zw).rg * 2.0 - 1.0;
	return vec3(nxz.x, sqrt(max(0.0, 1.0 - dot(nxz, nxz))), nxz.y);
}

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
vec4 terrain_normal(vec3 p) { return has_normal ? texture(normal_tex, p.xz * nrm_scale) : vec4(0.5, 0.5, 1.0, 0.0); }
