shader_type spatial;
// A building's ground decal: house_decal.fx (sadk-resurrected docs/sim/rendering.md §3.9 "Ground decal"): positions
// already in world space (laid on the terrain by the renderer), z test without z write, blended
// (STATES_ZENABLE_NOZWRITE_ABLEND_NOATEST: srcAlpha, 1 - srcAlpha);
//     rgb = (ambient + saturate(N . -L) * lightColor * shadow) * tex.rgb,   a = tex.a
render_mode blend_mix, depth_draw_never, cull_back;
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
varying vec3 v_world;

void vertex() {
	// unit normals in world space: the decal's mesh is built in the world
	vec3 nw = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor);
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && v_world.y < sadk_water_level) discard;
	vec4 t = texture(albedo_tex, UV);
	ALBEDO = sadk_lin(t.rgb);
	ALPHA = t.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, v_world);
}
