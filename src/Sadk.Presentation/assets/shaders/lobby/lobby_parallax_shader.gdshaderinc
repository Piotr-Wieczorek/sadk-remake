// lobby/gfx/fx_20/lobby_parallax_shader.fx: NormalMapping*, ParallaxMapping*, the Lightmap and Shadowmap modes and
// NormalMapping_ShadowMap_only* (tree bark, the houses' parallax walls, the bridge; sadk-resurrected
// docs/sim/lobby-rendering.md §3.4). Every technique: STATES_ZENABLE_ZWRITE_NOABLEND_ATEST127. A technique's file defines
//   LOBBY_ANIM            _bAnimate: the trees' wind
//   LOBBY_RS              _bUseShadowMap
//   LOBBY_PARALLAX        _bParallaxMap: uv offset by the height in tex1.a
//   LOBBY_LIGHTING_1      _Lighting 1: the lit colour times tex2 at UV2 (a baked light map)
//   LOBBY_LIGHTING_2      _Lighting 2: the direct term times tex2 at UV2 (a baked shadow mask)
//   LOBBY_SHADOWMAP_ONLY  Main_VertexShader_ShadowMap_only / PixelShader_ShadowMap_only: per-vertex N . L, no normal map
// Main_PixelShader_2_0, in the view space of the pass: v = normalize(vPos), l = normalize(-MAIN_LIGHT), tangent frame
// (T, B = N x T, N) from the vertex's TANGENT and NORMAL through the modelview rotation; parallax h = tex1(uv).a 0.06 -
// 0.03, uv -= h (T . v, B . v); n = normalize(nx T - ny B + nz N) from tex1(uv).rgb - 0.5; diff = saturate(l . n); the
// specular term is multiplied by the constant specular = 0 and left out. Here in Godot's world space, where the dot
// products are the same: the engine's B = N x T is Godot's -(N x T) (the z flip turns cross products), and in the mirror
// view the original's view matrix holds the reflection, which turns B once more.
// The tangents are the original's (CMesh::ComputeTangents S 0076c320; OriginalLobbyMaterials.NeedsTangents).
// Varyings: v_uv0, v_uv1, v_world, v_tangent, v_normal (5 slots); LOBBY_SHADOWMAP_ONLY: v_uv0, v_uv1, v_diffuse (3).
#include "lobby_common.gdshaderinc"
#include "lobby_output.gdshaderinc"

uniform sampler2D tex0 : filter_linear_mipmap, repeat_enable;
uniform sampler2D tex1 : filter_linear_mipmap, repeat_enable;
uniform sampler2D tex2 : filter_linear_mipmap, repeat_enable;

varying vec2 v_uv0;
varying vec2 v_uv1;
#ifdef LOBBY_SHADOWMAP_ONLY
varying vec3 v_diffuse;
#else
varying vec3 v_world;
varying vec3 v_tangent;
varying vec3 v_normal;
#endif

void vertex() {
	int pass = lobby_pass(PROJECTION_MATRIX, CAMERA_VISIBLE_LAYERS);
	if (!lobby_drawn(pass, lobby_opacity(MODEL_MATRIX[3].xyz))) {
		VERTEX = vec3(0.0);
	}
#ifdef LOBBY_ANIM
	else {
		VERTEX = lobby_wind_tree(VERTEX, MODEL_MATRIX);
	}
#endif
	v_uv0 = UV;
	v_uv1 = UV2;
	vec3 n = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
#ifdef LOBBY_SHADOWMAP_ONLY
	v_diffuse = clamp(clamp(dot(n, -sadk_lobby_light_dir), 0.0, 1.0) * sadk_lobby_light_color, 0.0, 1.0);
#else
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_tangent = (MODEL_MATRIX * vec4(TANGENT, 0.0)).xyz;
	v_normal = n;
#endif
}

void fragment() {
	int pass = lobby_pass(PROJECTION_MATRIX, CAMERA_VISIBLE_LAYERS);
	lobby_mirror_clip(pass, (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz);
#ifdef LOBBY_SHADOWMAP_ONLY
	// the light colour enters twice: through the vertex term and in the pixel
	vec3 c = texture(tex0, v_uv0).rgb;
	vec3 mask = texture(tex2, v_uv1).rgb;
	vec3 rgb = sadk_lobby_ambient * c + c * sadk_lobby_light_color * v_diffuse * mask;
	float a = 1.0;
#else
	vec3 v = normalize(v_world - CAMERA_POSITION_WORLD);
	vec3 l = normalize(-sadk_lobby_light_dir);
	vec3 t = v_tangent;
	vec3 nn = v_normal;
	vec3 b = -cross(nn, t) * (pass == LOBBY_PASS_MIRROR ? -1.0 : 1.0);
	vec2 uv = v_uv0;
#ifdef LOBBY_PARALLAX
	float h = texture(tex1, uv).a * 0.06 - 0.03;
	uv -= h * vec2(dot(t, v), dot(b, v));
#endif
	vec3 nm = texture(tex1, uv).rgb - 0.5;
	vec3 normal = normalize(nm.x * t - nm.y * b + nm.z * nn);
	vec4 c = texture(tex0, uv);
	float diff = clamp(dot(l, normal), 0.0, 1.0);
#if defined(LOBBY_LIGHTING_1)
	vec3 rgb = (sadk_lobby_ambient * c.rgb + c.rgb * sadk_lobby_light_color * diff) * texture(tex2, v_uv1).rgb;
#elif defined(LOBBY_LIGHTING_2)
	vec3 rgb = sadk_lobby_ambient * c.rgb + c.rgb * sadk_lobby_light_color * diff * texture(tex2, v_uv1).rgb;
#else
	vec3 rgb = sadk_lobby_ambient * c.rgb + c.rgb * sadk_lobby_light_color * diff;
#endif
	float a = c.a;
#endif
	LOBBY_OUTPUT(rgb, lobby_fog(-VERTEX.z));
	ALPHA = a;
	ALPHA_SCISSOR_THRESHOLD = 0.5;
}
