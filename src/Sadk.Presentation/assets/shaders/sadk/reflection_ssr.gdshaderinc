// sadk_reflect() traced through the picture drawn so far (sadk/reflection.gdshaderinc; the remake's own, no part of the
// original): the view ray reflected about the mirror plane's normal is marched through the screen and depth textures;
// where it hits a drawn surface that colour is taken, where it leaves the screen the sky the reflected direction sees
// (sky/layer.gdshaderinc), so something is always found. The offset moves the found point on the screen as it moves the
// lookup in the planar picture (which is flipped left to right and counts down, hence the signs). Reading the screen and
// depth textures costs Godot a copy of each every frame, so only shaders that include this file declare them.
#include "reflection.gdshaderinc"
#include "../sky/layer.gdshaderinc"
uniform sampler2D sadk_screen_tex : hint_screen_texture, filter_linear, repeat_disable;
uniform sampler2D sadk_depth_tex : hint_depth_texture, filter_nearest, repeat_disable;

// view-space depth of the scene drawn so far at a screen position
float sadk_scene_z(SadkView view, vec2 uv) {
	float d = texture(sadk_depth_tex, uv).r;
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	vec4 ndc = vec4(uv * 2.0 - 1.0, d * 2.0 - 1.0, 1.0);
#else
	vec4 ndc = vec4(uv * 2.0 - 1.0, d, 1.0);
#endif
	vec4 v = view.inv_projection * ndc;
	return v.z / v.w;
}

vec4 sadk_reflect(SadkView view, vec3 world, vec3 normal, vec2 offset) {
	vec3 nv = normalize((view.view * vec4(normal, 0.0)).xyz);
	vec3 dir = reflect(normalize(view.view_pos), nv);
	vec3 sky = sadk_gamma(layered_sky(normalize((view.inv_view * vec4(dir, 0.0)).xyz), sadk_time));
	vec2 shift = vec2(-offset.x, -offset.y) / max(-view.view_pos.z, sadk_mirror_min_depth);
	vec3 p = view.view_pos;
	float step = 0.4;
	for (int i = 0; i < 48; i++) {
		p += dir * step;
		step *= 1.1;
		vec4 c = view.projection * vec4(p, 1.0);
		vec2 uv = c.xy / c.w * 0.5 + 0.5;
		if (c.w <= 0.0 || any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) break;
		float z = sadk_scene_z(view, uv);
		if (p.z < z && p.z > z - step * 3.0) {        // behind the drawn surface, but not far behind it
			vec2 e = min(uv, 1.0 - uv);
			float fade = clamp(min(e.x, e.y) * 10.0, 0.0, 1.0) * (1.0 - float(i) / 48.0);
			vec3 hit = textureLod(sadk_screen_tex, clamp(uv + shift, vec2(0.0), vec2(1.0)), 0.0).rgb;
			// the screen holds linear colour; the reflection is returned in gamma space
			return vec4(mix(sky, sadk_gamma(hit), fade), 1.0);
		}
	}
	return vec4(sky, 1.0);
}
