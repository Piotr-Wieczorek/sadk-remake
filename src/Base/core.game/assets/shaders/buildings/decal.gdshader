shader_type spatial;
// A ground decal, the plot of a building, a ruin or a harbour place: house_decal.fx (sadk-resurrected
// docs/sim/rendering.md §3.9 "Ground decal"): z test without z write, blended (STATES_ZENABLE_NOZWRITE_ABLEND_NOATEST:
// srcAlpha, 1 - srcAlpha) on the framebuffer's display values (sadk/gamma_blend.gdshaderinc), drawn after the streets and
// before the buildings (CMapRenderer::Render S 006898f0), so a building covers it (sadk/ground_layer.gdshaderinc);
//     rgb = (ambient + saturate(N . -L) * lightColor * shadow) * tex.rgb,   a = tex.a
// The texture is the mesh's own, sampled at the mesh's texture coordinates.
// The original cuts the mesh against the terrain triangles under it and lays every piece 0.01 above the fine terrain
// (GroundDecalMesh::Build S 006da2a0, no depth bias: house_decal.fx). The remake draws the mesh itself, split into small
// triangles (DecalMeshes.Subdivide), and its vertex shader puts every vertex on the level of detail the terrain draws under
// it (terrain/drawn.gdshaderinc), read from the heights' texture: nothing is cut or laid again when the ground changes.
// Between its vertices the mesh leaves the terrain's triangles by a little where it crosses their edges; depth_bias pulls it
// that far toward the eye, as the streets are pulled (streets/street.gdshader).
render_mode depth_draw_never, cull_disabled;
#include "vfs://shaders/sadk/ground_layer.gdshaderinc"
#include "vfs://shaders/sadk/gamma_blend.gdshaderinc"
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
#include "vfs://shaders/terrain/occlusion.gdshaderinc"
#include "vfs://shaders/overlay/markers.gdshaderinc"
#include "vfs://shaders/sadk/light_original_model.gdshaderinc"
#include "vfs://shaders/terrain/drawn.gdshaderinc"
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
// how far the mesh is drawn toward the eye, in world units (the remake's own)
uniform float depth_bias = 0.1;
varying vec3 v_world;
// written in fragment(), read in light() (gamma_blend)
varying vec3 v_tex;
varying float v_alpha;
varying vec4 v_fog;
// the selection markers' light at the pixel (overlay/markers.gdshaderinc)
varying vec3 v_marker;

void vertex() {
	// onto the drawn ground (the owner's matrix turns the mesh about the vertical only)
	vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	if (sadk_ground_shown()) {
		float ground = sadk_drawn_ground(w.xz, sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS));
		VERTEX.y += (ground - w.y) / max(length(MODEL_MATRIX[1].xyz), 1e-6);
	}
	vec3 nw = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	POSITION = sadk_pulled_position(MODELVIEW_MATRIX, PROJECTION_MATRIX, VERTEX, depth_bias);
}

void fragment() {
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && v_world.y < sadk_water_level) discard;
	vec4 t = texture(albedo_tex, UV);
	// darkened as the ground under it (the baked ambient occlusion; 1 with the setting Off)
	v_tex = sadk_lin(t.rgb) * sadk_ground_occlusion_factor(v_world);
	v_alpha = t.a;
	v_fog = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, v_world);
	v_marker = sadk_markers(v_world, CAMERA_VISIBLE_LAYERS);
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	// blended by the decal's alpha over the ground's own marker light: the whole marker shows
	EMISSION = v_marker;
#endif
	v_blend_dst = sadk_blend_dst(SCREEN_UV);
	ALBEDO = sadk_blend_albedo(v_tex);
	ALPHA = t.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = v_fog;
}

void light() {
	float sh = receive_shadow ? sadk_shadow_factor(ATTENUATION) : sadk_no_shadow();
	vec4 o = sadk_blend_light(sadk_lin(SADK_AMBIENT + original_pixel_direct(SADK_LIGHT_COLOR) * sh), v_tex, v_alpha, v_fog, v_blend_dst);
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	DIFFUSE_LIGHT = o.rgb;
#else
	// premultiplied (sadk/gamma_blend.gdshaderinc): the marker's light over the decal's cover, so that with the ground's marker
	// light below (weighted 1 - A) the whole marker shows
	DIFFUSE_LIGHT = o.rgb + o.a * v_marker;
#endif
	ALPHA = o.a;
}
