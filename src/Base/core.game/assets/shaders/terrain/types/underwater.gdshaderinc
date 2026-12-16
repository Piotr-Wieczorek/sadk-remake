// Pattern type 1, the ground under water (terrain_shader.fx; the wobble's constants are BaseLayerCaustics'): the
// texture wobbles below -0.15, and the lit colour fades into the under-water tint, which the terrain computes for every
// vertex as its colour: lerp(tint, lit, tint alpha). The map's and its zones' water colour (water/tint.gdshaderinc, the remake's
// own) moves that tint toward its own by its strength, as it moves the water's.
#include "../common.gdshaderinc"
#include "../../water/tint.gdshaderinc"

vec2 terrain_uv(vec2 uv, vec3 p) {
	if (p.y < -0.15) {
		float s = 0.008 * clamp(-p.y * 1.42, 0.0, 1.0);
		uv += s * vec2(sin((sadk_time + (p.z + p.y) / 0.4) * 2.25), sin((sadk_time + (p.x + p.y) / 0.4) * 2.25));
	}
	return uv;
}

vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	emission = sadk_lin(water_tinted(color.rgb, color.rgb, p)) * (1.0 - color.a);
	return sadk_lin(rgb) * color.a;
}
