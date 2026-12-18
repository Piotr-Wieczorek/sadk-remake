// Port of Water_PS_2_0 (water_shader.fx; sadk-resurrected docs/sim/rendering.md §3.5), with the fog of war's overlay alpha:
// what every water shader shares. The water computes its own light from the light globals, as the original; only
// the shadow comes from Godot's sun. The water shaders (docs/remake/renderer.md §11; which one draws in which
// reflection mode is the table shaders/water/water.xml):
//   water.gdshader         the planar mirror (sadk/reflection_planar, through water/reflective)
//   water_ssr.gdshader     the screen-space reflection (sadk/reflection_ssr, through water/reflective)
//   water_plain.gdshader   no reflection: the branch for hardware without a reflection target (M = 1)
#include "../sadk/globals.gdshaderinc"
#include "../sadk/gamma.gdshaderinc"
#include "../sadk/axes.gdshaderinc"
#include "../sadk/shadow.gdshaderinc"
#include "../sadk/fog.gdshaderinc"
#include "../fow/fow.gdshaderinc"
#include "../tiles.gdshaderinc"

uniform sampler2D normal0 : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal1 : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray overlay : filter_linear, repeat_disable; // "WorldElevationMap": blue = 1 - relative depth; in tiles
uniform ivec4 overlay_tiles;              // the overlay's tiles (TileLayout.Shape; a texel's border: water_overlay)
uniform vec3 water_color;
uniform vec3 wave_color;
uniform vec2 opacity;
uniform vec2 reflection_noise;
uniform float reflection_factor;
uniform float reflection_strength = 1.0;  // scales reflectionFactor (RenderSettings.ReflectionStrength)
uniform vec4 tex_rot;                     // cos, sin of tex0Rot, tex1Rot
uniform vec4 phase;                       // phaseSpeed0, phaseSpeed1
uniform vec4 overlay_map;                 // overlay u = x * .x + .y, v = z * .z + .w (original axes)
varying vec3 wpos;
#include "tint.gdshaderinc"

void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

// The shadowed techniques multiply the colour by saturate(shadow + 0.8); everything else the fragment computes itself.
void light() {
	float sh = clamp(sadk_shadow_factor(ATTENUATION) + 0.8, 0.0, 1.0);
	DIFFUSE_LIGHT = vec3(pow(sh, 2.2));
}

vec2 water_rot(vec2 v, float c, float s) { return vec2(v.x * c - v.y * s, v.x * s + v.y * c); }

// What a water pixel needs before the mirror: its point and view direction in the original's axes, the wave normal,
// the light D and the water colour C.
struct WaterSample {
	vec3 p;
	vec3 V;
	vec3 N;
	vec3 L;
	vec3 D;
	vec3 C;
	// the minimap's overview pass (sadk_is_overview_pass): no mirror and no fog of war (BeginWaterPass S 006a7c70 with
	// useReflection false picks RenderWaterNoMirror; PrepareFullCellPass S 0068a270 forces the overlay's alpha to 0xff)
	bool overview;
};

// `layers`: CAMERA_VISIBLE_LAYERS
WaterSample water_sample(vec3 world, vec3 camera_world, uint layers) {
	WaterSample s;
	s.overview = sadk_is_overview_pass(layers);
	s.p = sadk_to_d3d(world);
	vec3 cam = sadk_to_d3d(camera_world);
	vec2 t0 = water_rot(s.p.xz * vec2(0.19, 0.17) * 0.3, tex_rot.x, tex_rot.y) + sadk_time * phase.xy;
	vec2 t1 = water_rot(s.p.zx * vec2(0.23, 0.19) * 0.3, tex_rot.z, tex_rot.w) + sadk_time * phase.zw;
	s.V = normalize(cam - s.p);
	vec3 N0 = 2.0 * texture(normal0, t0 * 1.7).rgb - 1.0;
	vec3 N1 = 2.0 * texture(normal1, t1 * 1.6).rgb - 1.0;
	s.N = normalize(N0.xzy * N1.xzy * 2.0);
	s.L = -sadk_light_dir;
	// the overview shows the map's own light (globals.gdshaderinc)
	vec3 light_color = s.overview ? sadk_map_light_color : sadk_light_color, ambient = s.overview ? sadk_map_ambient : sadk_ambient;
	s.D = mix(1.0, 0.4, clamp(dot(s.L, s.N), 0.0, 1.0)) * light_color + ambient;
	s.C = water_tinted(mix(wave_color, water_color, s.N.y), water_color, s.p);
	return s;
}

// The overlay at a point (original axes), filtered as one texture is: its tile's layer, whose border of one texel holds the
// neighbours' texels the filter reaches (tiles.gdshaderinc).
vec4 water_overlay(vec3 p) {
	vec2 uv = vec2(p.x * overlay_map.x + overlay_map.y, p.z * overlay_map.z + overlay_map.w);
	return texture(overlay, sadk_tile_uv(uv * vec2(overlay_tiles.xy), overlay_tiles, 1));
}

// The shore fade: the overlay's blue channel, 1 - relative depth below the water level.
float water_shore(vec3 p) {
	return clamp(1.2 - water_overlay(p).b, 0.0, 1.0);
}

// The water's colour (linear) and alpha from a sample, the mirror M (gamma space), whether a mirror was mixed in at
// all (the original's branches differ), and the shore factor.
vec4 water_finish(WaterSample s, vec3 M, bool mirrored, float shore) {
	vec3 rgb = mirrored ? clamp(s.D, 0.0, 1.0) * mix(s.C, M, clamp(reflection_factor * reflection_strength * s.D.r, 0.0, 1.0))
	                    : s.D * s.C;
	vec3 h = normalize(normalize(s.L) + s.V);
	float S = clamp(pow(max(dot(h, s.N), 0.0), 8.0), 0.0, 1.0) * 0.4;
	float a = (M.r + 0.15) * clamp(opacity.y - abs(s.V.y) * opacity.x, 0.0, 1.0);
	a += S * 0.6;
	a *= shore;
	// fog of war (bUseWorldMap): rgb *= overlay.a; a += 1 - overlay.a, so unexplored water is opaque black
	float fa = s.overview ? 1.0 : fow_alpha(s.p);
	rgb *= fa;
	a += 1.0 - fa;
	return vec4(sadk_lin(rgb), clamp(a, 0.0, 1.0));
}
