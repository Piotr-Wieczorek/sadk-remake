// One run of a cell triangle's layers on the terrain drawn on the graphics processor (renderer.md §10.6; included by
// passes/solid and passes/blend where TERRAIN_GPU is defined): each layer's pictures sampled, its type part's surface
// worked out, the layers composited in drawing order by their masks (the solid layer covers, a blend layer through its
// transition mask, whose red channel brightens or darkens the seam), and the result lit once. The colours, emissions,
// normal maps and specular values are mixed by the same weights; the first run is opaque, a later one is blended over the
// runs below it with the run's coverage.
void fragment() {
	// the mirror view draws only what lies above the water (the original's user clip plane 0)
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && wpos.y < sadk_water_level) discard;
	// the pixel's view, for a type part that reflects (sadk/reflection.gdshaderinc)
	SadkView view = sadk_view(VERTEX, VIEW_MATRIX, INV_VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX);
	vec3 p0 = sadk_to_d3d(wpos);
	vec3 cam = sadk_to_d3d(CAMERA_POSITION_WORLD);
	if (sadk_terrain_normal_on && baked_weight > 0.0) {
		vec3 n = terrain_light_normal((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz, wpos);
		NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
		TANGENT = normalize((VIEW_MATRIX * vec4(cross(cross(n, vec3(1.0, 0.0, 0.0)), n), 0.0)).xyz);
		BINORMAL = cross(NORMAL, TANGENT);
	}
	// the blend layers' masks first: a blended run that covers nothing here is discarded before anything else is read (as the
	// patch meshes' blend passes do). A layer is not skipped where its own mask is empty: the pixels of a quad would take
	// different paths, and the texture reads after it would lose their derivatives
	vec4 masks[TG_LAYERS];
	float any_cover = 0.0;
	for (int i = 0; i < TG_LAYERS; i++) {
		masks[i] = vec4(1.0, 1.0, 1.0, 1.0);
		int pattern = tg_pattern[i];
		if (pattern < 0) break;
		int kind = tg_kind[i];
		if (kind != 0) {
			vec2 corner = i == 0 ? tg_corner01.xy : i == 1 ? tg_corner01.zw : i == 2 ? tg_corner23.xy : tg_corner23.zw;
			vec2 half_texel = tg_mask_half(pattern);
			ivec2 at = ivec2(round(texelFetch(sadk_tg_patterns, ivec2(1, pattern), 0).zw));   // the mask's array and layer
			masks[i] = tg_picture(at, tg_mask_uv(wpos, corner, kind == 1, half_texel.x, half_texel.y));
		}
		any_cover = max(any_cover, masks[i].a);
	}
#ifdef TERRAIN_BLEND_PASS
	if (any_cover <= 0.0) discard;
#endif
	vec3 albedo = vec3(0.0), emission = vec3(0.0), normal_map = vec3(0.0);
	float cover = 0.0, mask_spec = 0.0;
	vec2 spec_values = vec2(0.0);
	for (int i = 0; i < TG_LAYERS; i++) {
		int pattern = tg_pattern[i];
		if (pattern < 0) break;
		float a = masks[i].a;
		TerrainLayer layer = tg_layer(pattern);
		vec3 p = terrain_parallax(layer, p0, cam);
		vec2 uv = terrain_uv(p.xz * layer.scales.xy, p);
		vec4 d = tg_picture(layer.pictures.xy, uv);
		vec3 rgb = d.rgb;
		if (tg_kind[i] != 0) rgb += masks[i].r * 2.0 - 1.0;
		vec4 nm = terrain_normal(layer, p);
		vec3 e;
		vec3 s = terrain_surface(layer, view, rgb, d.a, p, cam, uv, nm, COLOR, e);
		albedo = albedo * (1.0 - a) + s * a;
		emission = emission * (1.0 - a) + e * a;
		normal_map = normal_map * (1.0 - a) + (layer.pictures.z >= 0 ? nm.rgb : vec3(0.5, 0.5, 1.0)) * a;
		mask_spec = mask_spec * (1.0 - a) + nm.a * a;
		spec_values = spec_values * (1.0 - a) + layer.values.xy * a;
		cover = cover * (1.0 - a) + a;
	}
	float inv = cover > 0.0 ? 1.0 / cover : 0.0;
	NORMAL_MAP = normal_map * inv;
	spec_mask = mask_spec * inv;
	terrain_spec = spec_values * inv;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	ALBEDO = albedo * inv;
	EMISSION = emission * inv + sadk_markers(wpos, CAMERA_VISIBLE_LAYERS);
	ALBEDO *= sadk_ground_occlusion_factor(wpos);
	ALBEDO = terrain_debug(ALBEDO, UV);
#ifdef TERRAIN_BLEND_PASS
	ALPHA = cover;
#endif
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, wpos);
}
