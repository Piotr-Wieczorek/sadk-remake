// lobby/gfx/fx_20/lobby_water.fx: Water (sadk-resurrected docs/sim/lobby-rendering.md §3.6).
// STATES_ZENABLE_ZWRITE_ABLEND_NOATEST with the depth written by the pixel shader; fogged; drawn after the opaque items and
// the cloud planes (rank 16777218: the world view's render priority) and not in the mirror view (materials.xml gives the
// water a std pass only). Everything in the engine's axes (Godot's z negated):
//   uv0 = xz 0.1 + t 0.1 (-0.19, 0.17), uv1 = xz 0.1 + t 0.1 (0.23, 0.19); N = 0.5 (N0.xzy + N1.xzy), Ni = 2 tex0(uvi) - 1,
//   not normalised
//   reflection r = worldPos * TEXTURE_TRANSFORM[4], r.xy += N.xz before the projective divide: with the mirror on the main
//   camera's view-projection times the bias (0.5, -0.5) + (0.5, 0.5) over the 256 x 256 reflection target, with it off
//   skyWaterReflection.dds at (0.005 x + 0.5, 0.005 z + 0.5) with w = 1 (a whole texture unit of smear)
//   rgb = lerp(refl, (0.25, 0.65, 0.9999), 0.15) (saturate(L . N) LIGHT_COLOR + AMBIENT)
//         + (L . N > 0 ? pow(saturate(R . -v), 16) : 0) (0.5, 0.6, 0.7), R = normalize(2 saturate(L . N) N - L)
//   a = 0.65 - 0.5 saturate((0, -1, 0) . v), v = normalize(worldPos - eye)
//   depth = (clip.z + (N.y - 0.75) 0.01) / clip.w
// The remake's mirror camera has the mirrored eye, view direction and up vector (LobbyMirror): its picture is the
// original's flipped left to right, so the lookup projects through that camera and the wave offset in x is negated.
// Varyings: v_world, v_uv0, v_uv1 (3 slots).
#include "lobby_common.gdshaderinc"
render_mode unshaded, fog_disabled, blend_mix, depth_draw_always;

global uniform sampler2D sadk_lobby_reflection : filter_linear, repeat_disable;
global uniform mat4 sadk_lobby_reflection_vp;
global uniform bool sadk_lobby_mirror;
global uniform sampler2D sadk_lobby_static_reflection : filter_linear_mipmap, repeat_disable;
// the near and far plane of the original's projection (the water's depth offset is in its depth units)
global uniform vec2 sadk_lobby_clip;

uniform sampler2D tex0 : filter_linear_mipmap, repeat_enable;

varying vec3 v_world;
varying vec2 v_uv0;
varying vec2 v_uv1;

void vertex() {
	int pass = lobby_pass(PROJECTION_MATRIX, CAMERA_VISIBLE_LAYERS);
	if (!lobby_drawn(pass, lobby_opacity(MODEL_MATRIX[3].xyz))) VERTEX = vec3(0.0);
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec2 xz = vec2(v_world.x, -v_world.z);
	v_uv0 = xz * 0.1 + sadk_lobby_time * 0.1 * vec2(-0.19, 0.17);
	v_uv1 = xz * 0.1 + sadk_lobby_time * 0.1 * vec2(0.23, 0.19);
}

void fragment() {
	vec3 n0 = 2.0 * texture(tex0, v_uv0).rgb - 1.0;
	vec3 n1 = 2.0 * texture(tex0, v_uv1).rgb - 1.0;
	vec3 n = 0.5 * (n0.xzy + n1.xzy);
	vec3 refl;
	if (sadk_lobby_mirror) {
		vec4 clip = sadk_lobby_reflection_vp * vec4(v_world, 1.0);
		vec2 r = vec2(0.5 * clip.x + 0.5 * clip.w - n.x, -0.5 * clip.y + 0.5 * clip.w + n.z);
		refl = texture(sadk_lobby_reflection, r / clip.w).rgb;
	} else {
		vec2 r = vec2(0.005 * v_world.x + 0.5, 0.005 * -v_world.z + 0.5) + n.xz;
		refl = texture(sadk_lobby_static_reflection, r).rgb;
	}
	vec3 vg = normalize(v_world - sadk_lobby_eye);
	vec3 v = vec3(vg.x, vg.y, -vg.z);
	float alpha = 0.65 - clamp(-v.y, 0.0, 1.0) * 0.5;
	vec3 rgb = mix(refl, vec3(0.25, 0.65, 0.9999), 0.15);
	vec3 ld = sadk_lobby_light_dir;
	vec3 l = -normalize(vec3(ld.x, ld.y, -ld.z));
	float f = clamp(dot(l, n), 0.0, 1.0);
	rgb *= f * sadk_lobby_light_color + sadk_lobby_ambient;
	vec3 rv = normalize(2.0 * f * n - l);
	float s = f > 0.0 ? pow(clamp(dot(rv, -v), 0.0, 1.0), 16.0) : 0.0;
	rgb += s * vec3(0.5, 0.6, 0.7);
	ALBEDO = lobby_unshaded(lobby_fogged(rgb, lobby_fog(-VERTEX.z)));
	ALPHA = alpha;
	// the depth offset: the original's depth z/w + (N.y - 0.75) 0.01 / w under its projection (near, far), turned into the
	// view depth it stands for and written as Godot's depth of that view depth
	float zn = sadk_lobby_clip.x, zf = sadk_lobby_clip.y;
	float w = -VERTEX.z;
	float d3d = zf / (zf - zn) - zn * zf / ((zf - zn) * w) + (n.y - 0.75) * 0.01 / w;
	float w2 = zn * zf / ((zf - zn) * (zf / (zf - zn) - d3d));
	vec4 c2 = PROJECTION_MATRIX * vec4(VERTEX.xy * (w2 / w), -w2, 1.0);
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	DEPTH = c2.z / c2.w * 0.5 + 0.5;
#else
	DEPTH = c2.z / c2.w;
#endif
}
