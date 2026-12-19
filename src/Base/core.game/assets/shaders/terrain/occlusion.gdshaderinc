// The ground's ambient occlusion baked on the CPU (docs/remake/renderer.md §25 item 1; the remake's own, the setting
// <Terrain occlusion>; Sadk.Client GroundOcclusionLayer, core.game's globals): RG8 over the map's x, z, R the share of the
// sky a ground point sees with the map objects around it, G without them; 1 is open sky. The strength is the power the
// visibility is raised to; 0 (the setting Off, or no bake yet) skips the read, so the original's light stays exact. Kept in
// tiles (vfs://shaders/tiles.gdshaderinc) with a border of SADK_OCCLUSION_BORDER texels, which keeps the filtered reads at the
// seams those of one texture down to the mipmap level whose texel spans the border, so a change sends only its tiles.
// A reader multiplies its albedo by one of the factors below: the darkening is applied in the original's gamma space (the
// visibility to the power 2.2 on a linear albedo), to the whole diffuse light, so the terrain and the objects standing on
// it darken alike.
#include "vfs://shaders/tiles.gdshaderinc"

global uniform sampler2DArray sadk_ground_occlusion : filter_linear_mipmap, repeat_disable;
global uniform ivec4 sadk_ground_occlusion_tiles;     // its tiles (TileLayout.Shape)
global uniform vec4 sadk_ground_occlusion_map;        // u = x * a + b, v = z * c + d over the whole bake
global uniform float sadk_ground_occlusion_strength;
const int SADK_OCCLUSION_BORDER = 8;                  // GroundOcclusionLayer.Border

vec2 sadk_ground_occlusion_uv(vec3 world) {
	return vec2(world.x * sadk_ground_occlusion_map.x + sadk_ground_occlusion_map.y,
		world.z * sadk_ground_occlusion_map.z + sadk_ground_occlusion_map.w);
}

// A world point on the bake, in its texels.
vec2 sadk_ground_occlusion_texel(vec3 world) { return sadk_ground_occlusion_uv(world) * vec2(sadk_ground_occlusion_tiles.xy); }

// The factor for the ground (the terrain, the streets, the ground decals): R, the objects included. Filtered and mipmapped
// as one texture is: the tile's layer is read with the gradients of the whole bake's coordinates (fragment stage).
float sadk_ground_occlusion_factor(vec3 world) {
	if (sadk_ground_occlusion_strength <= 0.0) return 1.0;
	vec2 t = sadk_ground_occlusion_texel(world);
	vec2 side = sadk_tile_layer_size(sadk_ground_occlusion_tiles, SADK_OCCLUSION_BORDER);
	vec3 uv = sadk_tile_uv(t, sadk_ground_occlusion_tiles, SADK_OCCLUSION_BORDER);
	float v = textureGrad(sadk_ground_occlusion, uv, dFdx(t) / side, dFdy(t) / side).r;
	return pow(max(v, 1e-3), 2.2 * sadk_ground_occlusion_strength);
}

// The factor for a map object at a point `height` above its foot, in gamma space (its colour before the light is
// multiplied by it; read per vertex: textureLod): G, the terrain alone, so the object does not darken itself, faded out
// over the lowest SADK_OCCLUSION_FOOT units [the remake's own: the ground contact, not the whole object].
const float SADK_OCCLUSION_FOOT = 3.0;
float sadk_object_occlusion_gamma(vec3 world, float height) {
	if (sadk_ground_occlusion_strength <= 0.0) return 1.0;
	vec3 uv = sadk_tile_uv(sadk_ground_occlusion_texel(world), sadk_ground_occlusion_tiles, SADK_OCCLUSION_BORDER);
	float v = textureLod(sadk_ground_occlusion, uv, 0.0).g;
	v = mix(v, 1.0, clamp(height / SADK_OCCLUSION_FOOT, 0.0, 1.0));
	return pow(max(v, 1e-3), sadk_ground_occlusion_strength);
}
