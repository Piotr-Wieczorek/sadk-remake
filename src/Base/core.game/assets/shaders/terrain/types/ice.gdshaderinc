// Pattern type 6, ice (terrain_shader.fx, toning and offset constants as written there): where the diffuse alpha is
// set, what the ice mirrors replaces the lit colour, toned pale and grey. The lookup is shifted along the picture's
// vertical axis by the normal map's alpha (the offset of sadk_reflect(), which shrinks as one over depth). What it
// mirrors is the wrapper's choice of sadk/reflection_*.gdshaderinc: the planar picture (the water's, as in the
// original), or the screen traced about the ice's plane; where nothing is found the ice is drawn plain.
#include "../common.gdshaderinc"

vec2 terrain_uv(vec2 uv, vec3 p) { return uv; }

vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	emission = vec3(0.0);
	vec4 m = sadk_reflect(view, sadk_from_d3d(p), vec3(0.0, 1.0, 0.0), vec2(0.0, nm.a * 8.0 * cam.y * 0.015));
	if (m.a <= 0.0) return sadk_lin(rgb);
	vec3 r = m.rgb;
	r.rg *= 0.8;
	r = r * 1.5 - 0.25;
	r = clamp(r * 0.4 + vec3((r.r + r.g + r.b) / 3.0) * 0.6, 0.0, 1.0);
	emission = sadk_lin(r) * alpha;
	return sadk_lin(rgb) * (1.0 - alpha);
}
