// sadk_reflect() traced through the picture drawn so far (sadk/reflection.gdshaderinc; the remake's own, no part of the
// original): the view ray reflected about the mirror plane's normal is marched through the screen and depth textures;
// where it hits a drawn surface that colour is taken, where it leaves the screen the sky the reflected direction sees
// (sky/layer.gdshaderinc), so something is always found. Reading the screen and depth textures costs Godot a copy of
// each every frame, so only shaders that include this file declare them.
//
// The original's offset (the water's waves, the ice's bump) moves where the planar picture is read, so the outline of
// what is mirrored ripples with it. To look the same, the ray here starts from the mirror plane's point seen at the
// screen position moved by that offset (the planar picture is flipped left to right and counts down, hence the signs):
// the reflection found there is what the planar picture holds at the moved position. Moving only the colour fetched at
// the hit instead would leave the outline straight, a clean mirror. What lies outside the screen is never found; the
// sky stands in for it.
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

// the screen position (0..1, y up) of a view-space point
vec2 sadk_screen_uv(SadkView view, vec3 p, out float w) {
	vec4 c = view.projection * vec4(p, 1.0);
	w = c.w;
	return c.xy / c.w * 0.5 + 0.5;
}

vec4 sadk_reflect(SadkView view, vec3 world, vec3 normal, vec2 offset) {
	vec3 nv = normalize((view.view * vec4(normal, 0.0)).xyz);
	float w0;
	vec2 uv0 = sadk_screen_uv(view, view.view_pos, w0);
	vec2 moved = uv0 - offset / max(-view.view_pos.z, sadk_mirror_min_depth);
	// the view ray through the moved position (any point on it: depth 0.5 lies between the near and far planes in both
	// depth conventions), cut with the mirror plane through the pixel's point
	vec4 q = view.inv_projection * vec4(moved * 2.0 - 1.0, 0.5, 1.0);
	vec3 ray = normalize(q.xyz / q.w);
	float facing = dot(ray, nv);
	vec3 start = abs(facing) > 1e-4 ? ray * (dot(view.view_pos, nv) / facing) : view.view_pos;
	vec3 dir = reflect(normalize(start), nv);
	// the sky where the ray leaves the screen: the main camera's cloud layer met from the mirror plane's point, the place
	// the planar mirror's ray through that point meets it as well (sky/layer.gdshaderinc)
	vec3 sky = sadk_gamma(layered_sky_from((view.inv_view * vec4(start, 1.0)).xyz, normalize((view.inv_view * vec4(dir, 0.0)).xyz),
		sadk_time));
	vec3 p = start;
	float step = 0.4;
	for (int i = 0; i < 48; i++) {
		p += dir * step;
		step *= 1.1;
		float w;
		vec2 uv = sadk_screen_uv(view, p, w);
		if (w <= 0.0 || any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) break;
		float z = sadk_scene_z(view, uv);
		if (p.z < z && p.z > z - step * 3.0) {        // behind the drawn surface, but not far behind it
			vec2 e = min(uv, 1.0 - uv);
			float fade = clamp(min(e.x, e.y) * 10.0, 0.0, 1.0) * (1.0 - float(i) / 48.0);
			vec3 hit = textureLod(sadk_screen_tex, uv, 0.0).rgb;
			// the screen holds linear colour; the reflection is returned in gamma space
			return vec4(mix(sky, sadk_gamma(hit), fade), 1.0);
		}
	}
	return vec4(sky, 1.0);
}
