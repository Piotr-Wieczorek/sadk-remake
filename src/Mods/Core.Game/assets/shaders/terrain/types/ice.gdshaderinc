// Pattern type 6, ice (terrain_shader.fx, toning and offset constants as written there): where the diffuse alpha is
// set, the water's reflection picture (the planar mirror) replaces the lit colour, toned pale and grey and shifted
// along the picture's vertical axis by the normal map's alpha. The shift grows as one over depth (added before the
// projective divide); below sadk_mirror_min_depth (the remake's cap) it stops growing.
// Without the mirror (the water's planar reflection off) the ice is drawn plain.
#include "shaders/terrain/common.gdshaderinc"

vec2 terrain_uv(vec2 uv, vec3 p) { return uv; }

vec3 terrain_surface(vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	emission = vec3(0.0);
	if (!sadk_mirror_enabled) return sadk_lin(rgb);
	vec4 c;
	vec2 m = sadk_mirror_uv(sadk_from_d3d(p), c);
	m.y += nm.a * 8.0 * cam.y * 0.015 / max(c.w, sadk_mirror_min_depth);
	vec3 r = texture(sadk_mirror_tex, m).rgb;
	r.rg *= 0.8;
	r = r * 1.5 - 0.25;
	r = clamp(r * 0.4 + vec3((r.r + r.g + r.b) / 3.0) * 0.6, 0.0, 1.0);
	emission = sadk_lin(r) * alpha;
	return sadk_lin(rgb) * (1.0 - alpha);
}
