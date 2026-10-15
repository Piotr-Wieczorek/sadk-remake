// The opaque pass of a pattern: the cells it covers fully, or partly with no lower-ranked pattern beside it.
void fragment() {
	// the mirror view draws only what lies above the water (the original's user clip plane 0)
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && wpos.y < sadk_water_level) discard;
	// the pixel's view, for a type part that reflects (sadk/reflection.gdshaderinc)
	SadkView view = sadk_view(VERTEX, VIEW_MATRIX, INV_VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX);
	vec3 p = sadk_to_d3d(wpos);
	vec3 cam = sadk_to_d3d(CAMERA_POSITION_WORLD);
	vec2 uv = terrain_uv(p.xz * tex_scale, p);
	vec4 d = texture(diffuse_tex, uv);
	vec4 nm = terrain_normal(p);
	if (has_normal) NORMAL_MAP = nm.rgb;
	spec_mask = nm.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	vec3 emission;
	ALBEDO = terrain_surface(view, d.rgb, d.a, p, cam, uv, nm, COLOR, emission);
	EMISSION = emission;
	FOG = sadk_fog(VERTEX, CAMERA_VISIBLE_LAYERS);
}
