// Pattern type 2, swamp (terrain_shader.fx): the texture sways, and where its alpha is set the environment cube map
// (graphics.xml <Enviroment><Cubemap>) replaces the lit colour, looked up along a wobbling view direction. Without a
// cube map (has_env_cube false) the lit texture is drawn.
#include "../common.gdshaderinc"
uniform samplerCube env_cube : filter_linear_mipmap;
uniform bool has_env_cube;

vec2 terrain_uv(vec2 uv, vec3 p) {
	uv.y -= sin((sadk_time + (p.x + p.y) * 0.1) * 1.5) * 0.004;
	return uv;
}

vec3 terrain_surface(TerrainLayer layer, SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission) {
	emission = vec3(0.0);
	if (!has_env_cube) return sadk_lin(rgb);
	vec3 dir = cam - p + 5.0 * sin((sadk_time * 1.5 + p.x + p.z) * 1.5);
	emission = sadk_lin(texture(env_cube, vec3(dir.x, dir.y, -dir.z)).rgb) * alpha;
	return sadk_lin(rgb) * (1.0 - alpha);
}
