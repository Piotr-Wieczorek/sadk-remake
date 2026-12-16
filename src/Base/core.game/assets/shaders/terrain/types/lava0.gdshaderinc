// Pattern type 4, lava (terrain_shader.fx, colours and sway as written there): where the diffuse alpha is set the lava
// glows, its colour between orange and pale orange by the normal map's alpha, looked up at a coordinate that sways.
#include "../common.gdshaderinc"

vec2 terrain_uv(vec2 uv, vec3 p) { return uv; }

vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	vec2 luv = uv + vec2(sin((sadk_time + p.z + p.y) * 2.25), sin((sadk_time + p.x + p.y) * 2.25)) * 0.04;
	vec3 lava = mix(vec3(1.0, 0.3, 0.0), vec3(1.0, 0.7, 0.4), terrain_layer_normal_tex(layer, luv).a);
	emission = sadk_lin(lava) * alpha;
	return sadk_lin(rgb) * (1.0 - alpha);
}
