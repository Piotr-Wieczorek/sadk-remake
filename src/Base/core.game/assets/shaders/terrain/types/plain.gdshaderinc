// Pattern types 0 (plain) and 3 (specular): the lit texture.
#include "../common.gdshaderinc"

vec2 terrain_uv(vec2 uv, vec3 p) { return uv; }

vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	emission = vec3(0.0);
	return sadk_lin(rgb);
}
