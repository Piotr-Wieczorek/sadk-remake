// What a map object's pass writes while its element's far picture is baked (impostor_bake, common.gdshaderinc;
// Objects/ObjectImpostors.cs): the colour before the light in gamma space (the picture reads it back with sadk_lin), the
// unit normal of the pixel in the bake view's axes (x right, y up, z toward the camera) mapped to 0..1, the light factor
// the kind multiplies into its direct light (v_factor: a tree's vertex colour), or the pixel's height in the model over the
// range impostor_bake_height (red; for the ground's occlusion and the cut at the water) with green 1 where the kind darkens
// its foot by the ground's occlusion (ground_occlusion.gdshaderinc). The colour leaves that factor out: the bake's own
// world has no ground, and the picture applies the factor of the object's place by the pixel's height. The bake has no
// light and no fog, so the emission is the picture's value.
vec3 object_bake_value(vec3 albedo, mat4 model) {
	if (impostor_bake == 1) {
		vec3 c = pow(max(albedo, vec3(0.0)), vec3(1.0 / 2.2));
#ifdef SADK_GROUND_OCCLUSION_ON
		c /= max(v_ground_occlusion, 1e-3);
#endif
		return c;
	}
	if (impostor_bake == 2) return normalize(v_normal) * 0.5 + 0.5;
	if (impostor_bake == 3) return v_factor;
	float y = (inverse(model) * vec4(world_pos, 1.0)).y;
	float occlusion = 0.0;
#ifdef SADK_GROUND_OCCLUSION_ON
	occlusion = 1.0;
#endif
	return vec3(clamp((y - impostor_bake_height.x) / max(impostor_bake_height.y - impostor_bake_height.x, 1e-4), 0.0, 1.0),
		occlusion, 0.0);
}
