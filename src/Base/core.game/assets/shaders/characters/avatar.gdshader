shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_opaque, fog_disabled;
// both faces: the mesh is drawn mirrored (the original's axes), and its closed surface hides the back faces by depth
// ingame_avatar.fx, technique InGameDisplay (lobby/gfx/fx_20; S2CG::InGameAvatar, OnDrawPart S 0068b670): the avatar's part
// meshes, skinned by the skeleton (Godot's Skeleton3D here), unlit. Per pixel, in gamma space:
//     idx  = indexMap(uv), point sampled; idx.r = (file R - 1) / 255 (Texture_DecrementIndexChannel S 00692170 at load)
//     D    = 1                                            (Main_VertexShader_2_0 and the pixel shader with doLighting false)
//     pal  = palette(saturate(idx.g * D) * 15 / W + 0.5 / W,  idx.r * 256 / H + 0.5 / H)    (COLOR_INDEX_SCALE {15/W, 256/H})
//     rgb  = saturate(pal + pow(saturate(dot(normalize(2 D N + L), V)), 4) * idx.b)          (_bSpecular true)
// with L the direction the light travels (g_MainLight: the device's main light, the match's sun [inferred], none set by
// RenderAvatarAt S 0068c490), N the world normal (the avatar stands at the origin with the identity matrix) and W × H the
// part's 16 × 16 palette block (Palette256::CreateTexture S 0050e4a0: entry i at (i % 16, i / 16)). No player colour, no
// opacity, no alpha test (RENDERSTATES_P1: z test and write, no blending).
// A silent speaker (N = 0, RenderAvatar's bKeepRenderState false) is drawn in black fog from 0.25 to 1.5 times the camera
// distance (SetFogRange S 004d3ae0, background 0xff000000, EnableFog S 004d3a80), linear on the eye depth [inferred: D3D9
// applies its fixed-function fog after a ps_2_0 shader].
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"

uniform sampler2D index_tex : filter_nearest, repeat_enable;
uniform sampler2D palette_tex : filter_linear, repeat_enable;
// the black fog of a silent speaker: x = start, y = end (eye depth); end <= start for none
uniform vec2 fog_range = vec2(0.0, 0.0);

varying vec3 v_normal;
varying vec3 v_world;

void vertex() {
	v_normal = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec4 idx = texture(index_tex, UV);
	idx.r = mod(round(idx.r * 255.0) - 1.0, 256.0) / 255.0;
	vec2 size = vec2(textureSize(palette_tex, 0));
	vec2 tap = vec2(clamp(idx.g, 0.0, 1.0) * 15.0, idx.r * 256.0) / size + 0.5 / size;
	vec3 rgb = texture(palette_tex, tap).rgb;
	// the light and the normal in the original's axes: the avatar's node mirrors z, as the map does
	vec3 l = sadk_light_dir;
	vec3 n = normalize(sadk_from_d3d(v_normal));
	vec3 v = normalize(sadk_from_d3d(CAMERA_POSITION_WORLD - v_world));
	vec3 refl = normalize(2.0 * n + l);
	float s = pow(clamp(dot(refl, v), 0.0, 1.0), 4.0);
	rgb = clamp(rgb + s * idx.b, 0.0, 1.0);
	if (fog_range.y > fog_range.x) {
		float f = clamp((fog_range.y - (-VERTEX.z)) / (fog_range.y - fog_range.x), 0.0, 1.0);
		rgb *= f;
	}
	ALBEDO = sadk_lin(rgb);
}
