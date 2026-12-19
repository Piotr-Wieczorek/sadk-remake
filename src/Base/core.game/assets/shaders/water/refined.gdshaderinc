// The refined water (the remake's own look, RenderSettings.WaterLook Refined; docs/remake/renderer.md §25): the
// original's water (water/common.gdshaderinc, Water_PS_2_0) with three changes, each tuned by the <Look>'s values in
// shaders/water/water.xml:
//   colour by depth   the preset's colour absorbed along the relative depth (the overlay's blue: 1 - depth), deep water
//                     darker and more opaque
//   Fresnel           Schlick's term with a tunable F0 instead of the original's fixed reflection factor; a physical F0
//                     (0.02) would lose most of the original's mirror at the match camera's steep view
//   shore foam        a band along the shore from the CPU-baked distance field (ShoreField: world units to the nearest
//                     land), broken up by the scrolling wave normals; the original data has no foam texture
// The wrapper includes one sadk/reflection_*.gdshaderinc before this file, as for water/reflective.gdshaderinc.
#include "common.gdshaderinc"

uniform sampler2DArray shore_field : filter_linear, repeat_disable;  // R: distance to the shore over the field's reach; in tiles
uniform ivec4 shore_tiles;                                      // its tiles (TileLayout.Shape), a texel's border
uniform vec4 shore_map;                                         // u = x * .x + .y, v = z * .z + .w (Godot axes)
uniform vec3 depth_absorption = vec3(0.4, 0.18, 0.08);
uniform float depth_opacity = 0.15;
uniform float fresnel_f0 = 0.2;
uniform float foam_width = 0.3;                                 // the band's width, a share of the field's reach
uniform float foam_strength = 0.75;
uniform vec3 foam_color = vec3(0.9, 0.95, 1.0);

// relative depth below the water level, 0 at the shore, 1 at the deep-water level
float water_depth(vec3 p) {
	return clamp(1.0 - water_overlay(p).b, 0.0, 1.0);
}

float water_foam(vec3 world, WaterSample s) {
	vec2 uv = vec2(world.x * shore_map.x + shore_map.y, world.z * shore_map.z + shore_map.w);
	float d = texture(shore_field, sadk_tile_uv(uv * vec2(shore_tiles.xy), shore_tiles, 1)).r;
	float band = 1.0 - smoothstep(0.0, foam_width, d);
	float breakup = smoothstep(0.4, 0.6, 0.5 + 4.0 * (s.N.x * s.N.z) + 0.35 * band);
	return clamp(band * breakup * foam_strength, 0.0, 1.0);
}

vec4 refined_finish(WaterSample s, vec3 M, bool mirrored, float shore, float depth, float foam) {
	vec3 C = s.C * exp(-depth_absorption * depth * 2.0);
	float cos_v = clamp(dot(s.V, s.N), 0.0, 1.0);
	float F = clamp((fresnel_f0 + (1.0 - fresnel_f0) * pow(1.0 - cos_v, 5.0)) * reflection_strength, 0.0, 1.0);
	vec3 rgb = mirrored ? clamp(s.D, 0.0, 1.0) * mix(C, M, F) : s.D * C;
	vec3 h = normalize(normalize(s.L) + s.V);
	float S = clamp(pow(max(dot(h, s.N), 0.0), 8.0), 0.0, 1.0) * 0.4;
	float a = (M.r + 0.15) * clamp(opacity.y - abs(s.V.y) * opacity.x, 0.0, 1.0);
	a = mix(a, 1.0, depth * depth_opacity);
	a += S * 0.6;
	a *= shore;
	rgb = mix(rgb, foam_color * clamp(s.D, 0.0, 1.0), foam);
	a = max(a, foam);
	float fa = s.overview ? 1.0 : fow_alpha(s.p);
	rgb *= fa;
	a += 1.0 - fa;
	return vec4(sadk_lin(rgb), clamp(a, 0.0, 1.0));
}

void fragment() {
	SadkView view = sadk_view(VERTEX, VIEW_MATRIX, INV_VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX);
	WaterSample s = water_sample(wpos, CAMERA_POSITION_WORLD, CAMERA_VISIBLE_LAYERS);
	vec4 m = s.overview ? vec4(0.0) : sadk_reflect(view, wpos, vec3(0.0, 1.0, 0.0), reflection_noise * s.N.xz);
	float shore = water_shore(s.p);
	float depth = water_depth(s.p);
	float foam = water_foam(wpos, s);
	vec4 c = m.a > 0.0 ? refined_finish(s, m.rgb, true, shore, depth, foam)
	                   : refined_finish(s, vec3(1.0), false, shore, depth, foam);
	ALBEDO = c.rgb;
	ALPHA = c.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog(VERTEX, CAMERA_VISIBLE_LAYERS);
}
