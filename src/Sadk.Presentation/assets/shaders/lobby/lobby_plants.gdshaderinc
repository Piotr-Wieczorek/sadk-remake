// lobby/gfx/fx_20/lobby_plants.fx: Plants, Plants_Opacity, Plants_plm, Plants_plm_instanced, Plants_plm_Opacity (grass and
// reeds; sadk-resurrected docs/sim/lobby-rendering.md §3.4.1). Every technique: STATES_ZENABLE_NOZWRITE_ABLEND_NOATEST, the
// wind on, no light direction, no ambient, no shadow. A technique's file defines
//   LOBBY_PLM      bUsePlanarLightmap: rgb times the planar light map
//   LOBBY_OPACITY  _bUseOpacity: alpha times the object's fade
// Vertex (Main_VertexShader): wind s = saturate(pos.y 0.05) W._22 (0 at the ground), the same phase and sin / cos offsets as
// lobby_shader.fx's; the view fade t = saturate(dot(-normalize(worldPos - eye), N) 1.5) with the world normal not
// normalised. Pixel (PixelShader_Plants): rgb = tex0 [* light map], a = tex0.a [* opacity] * t.
// Varyings: v_uv0, v_uv1, v_fade, v_opacity (4 slots).
#include "lobby_common.gdshaderinc"
#include "lobby_output.gdshaderinc"
render_mode blend_mix, depth_draw_never;

uniform sampler2D tex0 : filter_linear_mipmap, repeat_enable;

varying vec2 v_uv0;
varying vec2 v_uv1;
varying float v_fade;
varying float v_opacity;

void vertex() {
	v_opacity = lobby_opacity(MODEL_MATRIX[3].xyz);
	int pass = lobby_pass(PROJECTION_MATRIX, CAMERA_VISIBLE_LAYERS);
	if (!lobby_drawn(pass, v_opacity)) {
		VERTEX = vec3(0.0);
	} else {
		float s = clamp(VERTEX.y * 0.05, 0.0, 1.0) * MODEL_MATRIX[1][1];
		float phi = fract(0.05 * LOBBY_PI * sadk_lobby_time) * 2.0 * LOBBY_PI;
		VERTEX.x += s * sin(MODEL_MATRIX[3].x + phi);
		VERTEX.z -= s * cos(-MODEL_MATRIX[3].z + phi);
	}
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 n = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	// g_CameraPosition: the main camera's eye in every pass [inferred]
	vec3 view_dir = normalize(world - sadk_lobby_eye);
	v_fade = clamp(dot(-view_dir, n) * 1.5, 0.0, 1.0);
	v_uv0 = UV;
#ifdef LOBBY_PLM
	v_uv1 = lobby_light_map_uv(world);
#else
	v_uv1 = vec2(0.0);
#endif
}

void fragment() {
	int pass = lobby_pass(PROJECTION_MATRIX, CAMERA_VISIBLE_LAYERS);
	lobby_mirror_clip(pass, (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz);
	vec4 c = texture(tex0, v_uv0);
#ifdef LOBBY_OPACITY
	c.a *= v_opacity;
#endif
#ifdef LOBBY_PLM
	c.rgb *= texture(sadk_lobby_light_map, v_uv1).rgb;
#endif
	c.a *= v_fade;
	LOBBY_OUTPUT(c.rgb, lobby_fog(-VERTEX.z));
	ALPHA = c.a;
}
