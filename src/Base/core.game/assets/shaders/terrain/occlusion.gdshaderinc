// The ground's ambient occlusion baked on the CPU (docs/remake/renderer.md §25 item 1; the remake's own, the setting
// <Terrain occlusion>; Sadk.Client GroundOcclusionLayer, core.game's globals): RG8 over the map's x, z, R the share of the
// sky a ground point sees with the map objects around it, G without them; 1 is open sky. The strength is the power the
// visibility is raised to; 0 (the setting Off, or no bake yet) skips the read, so the original's light stays exact.
// A reader multiplies its albedo by one of the factors below: the darkening is applied in the original's gamma space (the
// visibility to the power 2.2 on a linear albedo), to the whole diffuse light, so the terrain and the objects standing on
// it darken alike.
global uniform sampler2D sadk_ground_occlusion : filter_linear_mipmap, repeat_disable;
global uniform vec4 sadk_ground_occlusion_map;        // u = x * a + b, v = z * c + d
global uniform float sadk_ground_occlusion_strength;

vec2 sadk_ground_occlusion_uv(vec3 world) {
	return vec2(world.x * sadk_ground_occlusion_map.x + sadk_ground_occlusion_map.y,
		world.z * sadk_ground_occlusion_map.z + sadk_ground_occlusion_map.w);
}

// The factor for the ground (the terrain, the streets, the ground decals): R, the objects included.
float sadk_ground_occlusion_factor(vec3 world) {
	if (sadk_ground_occlusion_strength <= 0.0) return 1.0;
	float v = texture(sadk_ground_occlusion, sadk_ground_occlusion_uv(world)).r;
	return pow(max(v, 1e-3), 2.2 * sadk_ground_occlusion_strength);
}

// The factor for a map object at a point `height` above its foot, in gamma space (its colour before the light is
// multiplied by it; read per vertex: textureLod): G, the terrain alone, so the object does not darken itself, faded out
// over the lowest SADK_OCCLUSION_FOOT units [the remake's own: the ground contact, not the whole object].
const float SADK_OCCLUSION_FOOT = 3.0;
float sadk_object_occlusion_gamma(vec3 world, float height) {
	if (sadk_ground_occlusion_strength <= 0.0) return 1.0;
	float v = textureLod(sadk_ground_occlusion, sadk_ground_occlusion_uv(world), 0.0).g;
	v = mix(v, 1.0, clamp(height / SADK_OCCLUSION_FOOT, 0.0, 1.0));
	return pow(max(v, 1e-3), sadk_ground_occlusion_strength);
}
