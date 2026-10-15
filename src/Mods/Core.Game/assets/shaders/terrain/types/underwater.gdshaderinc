// Pattern type 1, the ground under water (terrain_shader.fx; the wobble's constants are BaseLayerCaustics'): the
// texture wobbles below -0.15, and the lit colour
// fades into the under-water tint of the vertex colour: lerp(tint, lit, tint alpha). Only this type uses the vertex
// colour.
#include "shaders/terrain/common.gdshaderinc"

vec2 terrain_uv(vec2 uv, vec3 p) {
	if (p.y < -0.15) {
		float s = 0.008 * clamp(-p.y * 1.42, 0.0, 1.0);
		uv += s * vec2(sin((sadk_time + (p.z + p.y) / 0.4) * 2.25), sin((sadk_time + (p.x + p.y) / 0.4) * 2.25));
	}
	return uv;
}

vec3 terrain_surface(vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	emission = sadk_lin(color.rgb) * (1.0 - color.a);
	return sadk_lin(rgb) * color.a;
}
