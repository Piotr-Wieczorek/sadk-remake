// The blend pass of a pattern: laid over the lower patterns through its transition mask, whose alpha is the cover and
// whose red channel brightens or darkens the seam (UV2: two masks side by side, centred on the corner that differs).
// The wrapper sets render_mode blend_mix, depth_draw_never and defines TERRAIN_BLEND_PASS before its includes, by which
// the shared part (common.gdshaderinc) pulls it toward the eye. A ground layer: the buildings drawn after it cover it.
#ifndef TERRAIN_BLEND_PASS
#error "a terrain blend wrapper defines TERRAIN_BLEND_PASS before its includes"
#endif
#include "vfs://shaders/sadk/ground_layer.gdshaderinc"
#ifndef TERRAIN_GPU
uniform sampler2D mask_tex : filter_linear_mipmap_anisotropic, repeat_enable;
#endif

#ifdef TERRAIN_GPU
#include "run.gdshaderinc"
#else
void fragment() {
	// the mirror view draws only what lies above the water (the original's user clip plane 0)
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && wpos.y < sadk_water_level) discard;
	// where the mask covers nothing the pass adds nothing: dropped before its textures, normal and light are worked out
	vec4 mask = texture(mask_tex, UV2 + 0.5 / vec2(textureSize(mask_tex, 0)));
	if (mask.a <= 0.0) discard;
	// the pixel's view, for a type part that reflects (sadk/reflection.gdshaderinc)
	SadkView view = sadk_view(VERTEX, VIEW_MATRIX, INV_VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX);
	vec3 p = sadk_to_d3d(wpos);
	vec3 cam = sadk_to_d3d(CAMERA_POSITION_WORLD);
	// a pattern with a depth map: the point the eye sees below the surface (common: terrain_parallax; p itself otherwise)
	TerrainLayer layer = terrain_material_layer();
	p = terrain_parallax(layer, p, cam);
	if (sadk_terrain_normal_on && baked_weight > 0.0) {
		// the baked smooth normal in place of the interpolated one where the level keeps every height sample (common:
		// terrain_light_normal), its tangent made as the vertices' ((n x X) x n)
		vec3 n = terrain_light_normal((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz, wpos);
		NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
		TANGENT = normalize((VIEW_MATRIX * vec4(cross(cross(n, vec3(1.0, 0.0, 0.0)), n), 0.0)).xyz);
		BINORMAL = cross(NORMAL, TANGENT);
	}
	vec2 uv = terrain_uv(p.xz * tex_scale, p);
	vec4 d = texture(diffuse_tex, uv);
	vec4 nm = terrain_normal(layer, p);
	if (has_normal) NORMAL_MAP = nm.rgb;
	spec_mask = nm.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	vec3 emission;
	ALBEDO = terrain_surface(layer, view, d.rgb + (mask.r * 2.0 - 1.0), d.a, p, cam, uv, nm, COLOR, emission);
	// the selection markers' light (overlay/markers.gdshaderinc), added as the original's decal pass adds it
	EMISSION = emission + sadk_markers(wpos, CAMERA_VISIBLE_LAYERS);
	// the baked ambient occlusion (occlusion.gdshaderinc; 1 with the setting Off): not on the emission (lava, ice)
	ALBEDO *= sadk_ground_occlusion_factor(wpos);
	ALBEDO = terrain_debug(ALBEDO, UV);
	ALPHA = mask.a;
	// the fog of war (CalcFOW, the last step of every pass of terrain_shader.fx) with the distance fog
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, wpos);
}
#endif
