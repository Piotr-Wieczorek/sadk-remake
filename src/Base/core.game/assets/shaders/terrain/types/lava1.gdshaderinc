// Pattern type 5, flowing lava (terrain_shader.fx): as type 4, with the glow's coordinate scrolling instead of swaying.
#include "../common.gdshaderinc"

vec2 terrain_uv(vec2 uv, vec3 p) { return uv; }

vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	vec2 luv = uv + vec2(0.0, fract(sadk_time * 0.1));
	vec3 lava = mix(vec3(1.0, 0.3, 0.0), vec3(1.0, 0.7, 0.4), terrain_layer_normal_tex(layer, luv).a);
	emission = sadk_lin(lava) * alpha;
	return sadk_lin(rgb) * (1.0 - alpha);
}
