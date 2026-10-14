// Port of Water_PS_2_0 (water_shader.fx; rendering.md §3.5), unexplored parts left out. Without use_mirror the branch
// for hardware without a reflection target; with it the mirror branch, sampling the reflection camera's picture at
// the projected position plus reflectionNoise * N.xz in projective coordinates (the original's g_MirrorTex and
// tex2Dproj). The water computes its own light from the globals of original_light.gdshaderinc, as the original.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;
uniform sampler2D normal0 : filter_linear_mipmap, repeat_enable;
uniform sampler2D normal1 : filter_linear_mipmap, repeat_enable;
uniform sampler2D overlay : filter_linear, repeat_disable;     // "WorldElevationMap": blue = 1 - relative depth
uniform vec3 water_color;
uniform vec3 wave_color;
uniform vec2 opacity;
global uniform vec3 sadk_light_dir;      // direction the light travels, original's world
global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
global uniform float sadk_shadow;
uniform bool use_mirror = false;
uniform sampler2D mirror_tex : filter_linear, repeat_disable;
uniform mat4 mirror_vp;        // view-projection of the reflection camera
uniform vec2 reflection_noise;
uniform float noise_min_depth = 20.0;
uniform float reflection_factor;
uniform vec4 tex_rot;          // cos, sin of tex0Rot, tex1Rot
uniform vec4 phase;            // phaseSpeed0, phaseSpeed1
uniform vec4 overlay_map;      // u = x * .x + .y ; v = z * .z + .w
varying vec3 wpos;

void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

// The shadowed techniques multiply the colour by saturate(shadow + 0.8) (shadow: 1 lit, g_ShadowIntensity in shadow);
// everything else the fragment computes itself.
void light() {
	float sh = clamp(mix(sadk_shadow, 1.0, ATTENUATION) + 0.8, 0.0, 1.0);
	DIFFUSE_LIGHT = vec3(pow(sh, 2.2));
}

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
	if (use_mirror) {
		vec4 c = mirror_vp * vec4(wpos, 1.0);
		// The original adds the noise before the projective divide, so the shift grows as 1 / depth and warps the
		// reflection strongly right in front of the camera; below noise_min_depth it stops growing (0 = original).
		vec2 m = vec2(0.5 * c.x + 0.5 * c.w, -0.5 * c.y + 0.5 * c.w) / c.w
		       + reflection_noise * N.xz / max(c.w, noise_min_depth);
		M = texture(mirror_tex, m).rgb;                             // the viewport's picture is sRGB, as the formula wants
	}
	vec3 rgb = use_mirror ? clamp(D, 0.0, 1.0) * mix(C, M, reflection_factor * D.r) : D * C;
	vec3 h = normalize(normalize(L) + V);
	float S = clamp(pow(max(dot(h, N), 0.0), 8.0), 0.0, 1.0) * 0.4;
	float a = (M.r + 0.15) * clamp(opacity.y - abs(V.y) * opacity.x, 0.0, 1.0);
	vec4 hm = texture(overlay, vec2(p.x * overlay_map.x + overlay_map.y, p.z * overlay_map.z + overlay_map.w));
	a += S * 0.6;
	a *= clamp(1.2 - hm.b, 0.0, 1.0);
	ALBEDO = pow(max(rgb, vec3(0.0)), vec3(2.2));
	ALPHA = clamp(a, 0.0, 1.0);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
