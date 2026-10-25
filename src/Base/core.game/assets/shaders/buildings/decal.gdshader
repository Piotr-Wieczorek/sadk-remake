shader_type spatial;
// A building's ground decal: house_decal.fx (sadk-resurrected docs/sim/rendering.md §3.9 "Ground decal"): positions
// already in world space (laid on the terrain by the renderer), z test without z write, blended
// (STATES_ZENABLE_NOZWRITE_ABLEND_NOATEST: srcAlpha, 1 - srcAlpha) on the framebuffer's display values
// (sadk/gamma_blend.gdshaderinc), drawn after the streets and before the buildings (CMapRenderer::Render S 006898f0), so a
// building covers it (sadk/ground_layer.gdshaderinc);
//     rgb = (ambient + saturate(N . -L) * lightColor * shadow) * tex.rgb,   a = tex.a
// The texture is the decal renderer's own house_decal.dds (HouseDecalRenderer::ctor S 006b44b0, full mip chain), sampled at
// the mesh's texture coordinates without the half-texel offset of the other passes.
// The original lays a decal on the terrain triangles it draws (lift 0.01, no depth bias: house_decal.fx), and its terrain has no
// level of detail. The remake's terrain morphs toward coarser levels away from the camera and may be smooth (TerrainLayer), so
// the surface drawn can lie above a decal laid once: depth_bias (0 = the original's) pulls the vertices toward the eye as the
// streets do (sadk_pulled_position, sadk/ground_layer.gdshaderinc), the remake's own for decals that no model stands on (the
// harbour places' plots).
render_mode depth_draw_never, cull_back;
#include "vfs://shaders/sadk/ground_layer.gdshaderinc"
#include "vfs://shaders/sadk/gamma_blend.gdshaderinc"
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
#include "vfs://shaders/terrain/occlusion.gdshaderinc"
#include "vfs://shaders/sadk/light_original_model.gdshaderinc"
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float depth_bias = 0.0;
varying vec3 v_world;
// written in fragment(), read in light() (gamma_blend)
varying vec3 v_tex;
varying float v_alpha;
varying vec4 v_fog;

void vertex() {
	// unit normals in world space: the decal's mesh is built in the world
	vec3 nw = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor);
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
	v_blend_dst = sadk_blend_dst(SCREEN_UV);
	ALBEDO = sadk_blend_albedo(v_tex);
	ALPHA = t.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = v_fog;
}

void light() {
	float sh = receive_shadow ? sadk_shadow_factor(ATTENUATION) : sadk_no_shadow();
	vec4 o = sadk_blend_light(sadk_lin(sadk_ambient + original_pixel_direct() * sh), v_tex, v_alpha, v_fog, v_blend_dst);
	DIFFUSE_LIGHT = o.rgb;
	ALPHA = o.a;
}
