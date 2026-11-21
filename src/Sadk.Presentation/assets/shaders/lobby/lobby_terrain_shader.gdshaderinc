// lobby/gfx/fx_20/lobby_terrain_shader.fx: Default, Default_rs, Parallax, Parallax_rs (sadk-resurrected
// docs/sim/lobby-rendering.md §3.4). STATES_ZENABLE_ZWRITE_NOABLEND_NOATEST. A technique's file defines LOBBY_RS
// (bUseShadowMap) and LOBBY_PARALLAX (bUseParallax). Stages: 0 colour (UV), 1 detail RGBA (UV2), 2 splat weights (UV),
// 3 normal + height (UV2).
//   weights w = tex2(uv0) / (w.x + w.y + w.z + w.w) (no guard against a sum of 0, as in the original)
//   detail = d.g w.g + d.b w.b + d.a w.a + X w.r, d = tex1(uv1); X = d.r, or with LOBBY_PARALLAX the red detail channel
//   re-read at the parallax uv (h = -(tex3.a 0.04 - 0.02), uv1 -= h (T . v, B . v)) and lit:
//   X = AMBIENT r + r LIGHT_COLOR saturate(l . n), n from tex3 in the tangent frame
//   rgb = saturate(tex0 [* shadow] * detail * 2); a detail of 0.5 is neutral, and outside the parallax channel the colour
//   map carries the light.
// The tangent frame as in lobby_parallax_shader.gdshaderinc (Godot's world space, B = -(N x T), turned once more in the
// mirror view). Varyings: v_uv0, v_uv1, v_world, v_tangent, v_normal (5 slots).
#include "lobby_common.gdshaderinc"
#include "lobby_output.gdshaderinc"

uniform sampler2D tex0 : filter_linear_mipmap, repeat_enable;
uniform sampler2D tex1 : filter_linear_mipmap, repeat_enable;
uniform sampler2D tex2 : filter_linear_mipmap, repeat_enable;
uniform sampler2D tex3 : filter_linear_mipmap, repeat_enable;

varying vec2 v_uv0;
varying vec2 v_uv1;
#ifdef LOBBY_PARALLAX
varying vec3 v_world;
varying vec3 v_tangent;
varying vec3 v_normal;
#endif

void vertex() {
	int pass = lobby_pass(PROJECTION_MATRIX, CAMERA_VISIBLE_LAYERS);
	if (!lobby_drawn(pass, lobby_opacity(MODEL_MATRIX[3].xyz))) VERTEX = vec3(0.0);
	v_uv0 = UV;
	v_uv1 = UV2;
#ifdef LOBBY_PARALLAX
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_tangent = (MODEL_MATRIX * vec4(TANGENT, 0.0)).xyz;
	v_normal = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
#endif
}

void fragment() {
	int pass = lobby_pass(PROJECTION_MATRIX, CAMERA_VISIBLE_LAYERS);
	lobby_mirror_clip(pass, (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz);
	vec4 d = texture(tex1, v_uv1);
	vec4 w = texture(tex2, v_uv0);
	w = w * (1.0 / (w.x + w.y + w.z + w.w));
	vec3 detail = vec3(d.g * w.g + d.b * w.b + d.a * w.a);
#ifdef LOBBY_PARALLAX
	vec3 v = normalize(v_world - CAMERA_POSITION_WORLD);
	vec3 l = normalize(-sadk_lobby_light_dir);
	vec3 t = v_tangent;
	vec3 nn = v_normal;
	vec3 b = -cross(nn, t) * (pass == LOBBY_PASS_MIRROR ? -1.0 : 1.0);
	vec2 uv = v_uv1;
	float h = -(texture(tex3, uv).a * 0.04 - 0.02);
	uv -= h * vec2(dot(t, v), dot(b, v));
	vec3 nm = texture(tex3, uv).rgb - 0.5;
	vec3 normal = normalize(nm.x * t - nm.y * b + nm.z * nn);
	float r = texture(tex1, uv).r;
	float diff = clamp(dot(l, normal), 0.0, 1.0);
	detail += (sadk_lobby_ambient * r + r * sadk_lobby_light_color * diff) * w.r;
#else
	detail += d.r * w.r;
#endif
	vec3 rgb = texture(tex0, v_uv0).rgb * detail * 2.0;
	LOBBY_OUTPUT(rgb, lobby_fog(-VERTEX.z));
}
