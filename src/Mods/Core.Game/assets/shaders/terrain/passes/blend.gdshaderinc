// The blend pass of a pattern: laid over the lower patterns through its transition mask, whose alpha is the cover and
// whose red channel brightens or darkens the seam (UV2: two masks side by side, centred on the corner that differs).
// The wrapper sets render_mode blend_mix, depth_draw_never.
uniform sampler2D mask_tex : filter_linear_mipmap_anisotropic, repeat_enable;

void fragment() {
	// the mirror view draws only what lies above the water (the original's user clip plane 0)
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && wpos.y < sadk_water_level) discard;
	// the pixel's view, for a type part that reflects (sadk/reflection.gdshaderinc)
	sadk_v_view_pos = VERTEX;
	sadk_v_view = VIEW_MATRIX;
	sadk_v_inv_view = INV_VIEW_MATRIX;
	sadk_v_projection = PROJECTION_MATRIX;
	sadk_v_inv_projection = INV_PROJECTION_MATRIX;
	vec3 p = sadk_to_d3d(wpos);
	vec3 cam = sadk_to_d3d(CAMERA_POSITION_WORLD);
	vec2 uv = terrain_uv(p.xz * tex_scale, p);
	vec4 d = texture(diffuse_tex, uv);
	vec4 mask = texture(mask_tex, UV2 + 0.5 / vec2(textureSize(mask_tex, 0)));
	vec4 nm = terrain_normal(p);
	if (has_normal) NORMAL_MAP = nm.rgb;
	spec_mask = nm.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	vec3 emission;
	ALBEDO = terrain_surface(d.rgb + (mask.r * 2.0 - 1.0), d.a, p, cam, uv, nm, COLOR, emission);
	EMISSION = emission;
	ALPHA = mask.a;
}
