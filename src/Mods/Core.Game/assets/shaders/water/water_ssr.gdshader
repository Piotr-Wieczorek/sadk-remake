// The water with the remake's screen-space reflection (water/common.gdshaderinc): the reflected view ray is marched
// through the picture and depth drawn so far; where it leaves the screen, the sky (sky/layer.gdshaderinc). Reading the
// screen and depth textures costs Godot a copy of each every frame, so only this variant declares them.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "shaders/water/common.gdshaderinc"
#include "shaders/sky/layer.gdshaderinc"
uniform sampler2D screen_tex : hint_screen_texture, filter_linear, repeat_disable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
uniform float ssr_strength = 0.12;        // how much the waves bend the reflection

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

void fragment() {
	WaterSample s = water_sample(wpos, CAMERA_POSITION_WORLD);
	vec3 nw = normalize(vec3(s.N.x * ssr_strength, 1.0, -s.N.z * ssr_strength));   // Godot axes
	vec3 nv = normalize((VIEW_MATRIX * vec4(nw, 0.0)).xyz);
	vec3 rv = reflect(normalize(VERTEX), nv);
	vec3 rw = (INV_VIEW_MATRIX * vec4(rv, 0.0)).xyz;
	vec3 sky = sadk_gamma(layered_sky(normalize(rw), sadk_time));
	vec4 hit = trace(VERTEX, rv, PROJECTION_MATRIX, INV_PROJECTION_MATRIX);
	// the screen and the sky are linear; the formula works in gamma
	vec3 M = mix(sky, sadk_gamma(hit.rgb), hit.a);
	vec4 c = water_finish(s, M, true, water_shore(s.p));
	ALBEDO = c.rgb;
	ALPHA = c.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
