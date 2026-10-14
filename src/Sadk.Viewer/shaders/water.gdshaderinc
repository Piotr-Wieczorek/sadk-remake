// Port of Water_PS_2_0 (water_shader.fx; rendering.md §3.5), unexplored parts left out. The water computes its own
// light from the globals of original_light.gdshaderinc, as the original. reflection_mode picks the mirror M:
//   0 off: the branch for hardware without a reflection target (M = 1)
//   1 screen-space: the remake's own; the reflected view ray is marched through the picture and depth drawn so far,
//     a sky gradient where it leaves the screen
//   2 planar: the original's mirror branch, sampling the reflection camera's picture at the projected position plus
//     reflectionNoise * N.xz (the original's g_MirrorTex and tex2Dproj)
// Mode 1 needs the screen and depth textures, which cost Godot a copy of each every frame; only the variant with
// SCREEN_SPACE defined (water_ssr.gdshader) reads them, water.gdshader serves modes 0 and 2.
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "res://shaders/sky_layer.gdshaderinc"
uniform sampler2D normal0 : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal1 : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D overlay : filter_linear, repeat_disable;     // "WorldElevationMap": blue = 1 - relative depth
uniform vec3 water_color;
uniform vec3 wave_color;
uniform vec2 opacity;
global uniform vec3 sadk_light_dir;      // direction the light travels, original's world
global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
global uniform float sadk_shadow;
uniform int reflection_mode = 1;
#ifdef SCREEN_SPACE
uniform sampler2D screen_tex : hint_screen_texture, filter_linear, repeat_disable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
#endif
uniform float reflection_strength = 1.0;          // scales reflectionFactor (the remake's own slider)
uniform float ssr_strength = 0.12;                // how much the waves bend the screen-space reflection
uniform sampler2D mirror_tex : filter_linear, repeat_disable;
uniform mat4 mirror_vp;        // view-projection of the reflection camera
uniform vec2 reflection_noise;
uniform float noise_min_depth = 20.0;
uniform float reflection_factor;
uniform vec4 tex_rot;          // cos, sin of tex0Rot, tex1Rot
uniform vec4 phase;            // phaseSpeed0, phaseSpeed1
uniform vec4 overlay_map;      // u = x * .x + .y ; v = z * .z + .w
// The map's water area in Godot's axes (x0, x1, z min, z max); beyond it lies the border skirt. The border water
// mirrors nothing and has the opacity of deep water in every reflection mode, so it reads as the black ground under
// a faint sheen (the remake's choice: beyond the map the overlay clamps to its edge column, which alternates per row
// and would stripe the water's opacity; in the original the reflection view draws neither skirt nor water).
uniform vec4 map_rect = vec4(-1e9, 1e9, -1e9, 1e9);
varying vec3 wpos;

void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

// The shadowed techniques multiply the colour by saturate(shadow + 0.8) (shadow: 1 lit, g_ShadowIntensity in shadow);
// everything else the fragment computes itself.
void light() {
	float sh = clamp(mix(sadk_shadow, 1.0, ATTENUATION) + 0.8, 0.0, 1.0);
	DIFFUSE_LIGHT = vec3(pow(sh, 2.2));
}

#ifdef SCREEN_SPACE
// view-space depth of the opaque scene at a screen position
float scene_z(vec2 uv, mat4 inv_proj) {
	float d = texture(depth_tex, uv).r;
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	vec4 ndc = vec4(uv * 2.0 - 1.0, d * 2.0 - 1.0, 1.0);
#else
	vec4 ndc = vec4(uv * 2.0 - 1.0, d, 1.0);
#endif
	vec4 v = inv_proj * ndc;
	return v.z / v.w;
}

// The reflection of a view-space point along a view-space direction; .a = how much was found on screen.
vec4 trace(vec3 origin, vec3 dir, mat4 proj, mat4 inv_proj) {
	vec3 p = origin;
	float step = 0.4;
	for (int i = 0; i < 48; i++) {
		p += dir * step;
		step *= 1.1;
		vec4 c = proj * vec4(p, 1.0);
		vec2 uv = c.xy / c.w * 0.5 + 0.5;
		if (c.w <= 0.0 || any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) break;
		float z = scene_z(uv, inv_proj);
		if (p.z < z && p.z > z - step * 3.0) {        // behind the drawn surface, but not far behind it
			vec2 e = min(uv, 1.0 - uv);
			float fade = clamp(min(e.x, e.y) * 10.0, 0.0, 1.0) * (1.0 - float(i) / 48.0);
			return vec4(textureLod(screen_tex, uv, 0.0).rgb, fade);
		}
	}
	return vec4(0.0);
}
#endif

vec2 rot(vec2 v, float c, float s) { return vec2(v.x * c - v.y * s, v.x * s + v.y * c); }

void fragment() {
	vec3 p = vec3(wpos.x, wpos.y, -wpos.z);
	vec3 cam = vec3(CAMERA_POSITION_WORLD.x, CAMERA_POSITION_WORLD.y, -CAMERA_POSITION_WORLD.z);
	vec2 t0 = rot(p.xz * vec2(0.19, 0.17) * 0.3, tex_rot.x, tex_rot.y) + TIME * phase.xy;
	vec2 t1 = rot(p.zx * vec2(0.23, 0.19) * 0.3, tex_rot.z, tex_rot.w) + TIME * phase.zw;
	vec3 V = normalize(cam - p);
	vec3 N0 = 2.0 * texture(normal0, t0 * 1.7).rgb - 1.0;
	vec3 N1 = 2.0 * texture(normal1, t1 * 1.6).rgb - 1.0;
	vec3 N = normalize(N0.xzy * N1.xzy * 2.0);
	vec3 L = -sadk_light_dir;
	vec3 D = mix(1.0, 0.4, clamp(dot(L, N), 0.0, 1.0)) * sadk_light_color + sadk_ambient;
	vec3 C = mix(wave_color, water_color, N.y);
	vec3 M = vec3(1.0);
	bool border = wpos.x < map_rect.x || wpos.x > map_rect.y || wpos.z < map_rect.z || wpos.z > map_rect.w;
	if (border) {
		M = vec3(0.0);
#ifdef SCREEN_SPACE
	} else if (reflection_mode == 1) {
		vec3 nw = normalize(vec3(N.x * ssr_strength, 1.0, -N.z * ssr_strength));   // Godot axes
		vec3 nv = normalize((VIEW_MATRIX * vec4(nw, 0.0)).xyz);
		vec3 rv = reflect(normalize(VERTEX), nv);
		vec3 rw = (INV_VIEW_MATRIX * vec4(rv, 0.0)).xyz;
		vec3 sky = layered_sky(normalize(rw), sadk_time);
		vec4 hit = trace(VERTEX, rv, PROJECTION_MATRIX, INV_PROJECTION_MATRIX);
		// the screen holds linear colour; the formula works in gamma
		M = mix(sky, pow(max(hit.rgb, vec3(0.0)), vec3(1.0 / 2.2)), hit.a);
#endif
	} else if (reflection_mode == 2) {
		vec4 c = mirror_vp * vec4(wpos, 1.0);
		// The original adds the noise before the projective divide, so the shift grows as 1 / depth and warps the
		// reflection strongly right in front of the camera; below noise_min_depth it stops growing (0 = original).
		vec2 m = vec2(0.5 * c.x + 0.5 * c.w, -0.5 * c.y + 0.5 * c.w) / c.w
		       + reflection_noise * N.xz / max(c.w, noise_min_depth);
		M = texture(mirror_tex, m).rgb;                             // the viewport's picture is sRGB, as the formula wants
	}
	vec3 rgb = reflection_mode != 0 || border ? clamp(D, 0.0, 1.0) * mix(C, M, clamp(reflection_factor * reflection_strength * D.r, 0.0, 1.0)) : D * C;
	vec3 h = normalize(normalize(L) + V);
	float S = clamp(pow(max(dot(h, N), 0.0), 8.0), 0.0, 1.0) * 0.4;
	float a = (M.r + 0.15) * clamp(opacity.y - abs(V.y) * opacity.x, 0.0, 1.0);
	vec4 hm = texture(overlay, vec2(p.x * overlay_map.x + overlay_map.y, p.z * overlay_map.z + overlay_map.w));
	a += S * 0.6;
	a *= border ? 1.0 : clamp(1.2 - hm.b, 0.0, 1.0);
	ALBEDO = pow(max(rgb, vec3(0.0)), vec3(2.2));
	ALPHA = clamp(a, 0.0, 1.0);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
