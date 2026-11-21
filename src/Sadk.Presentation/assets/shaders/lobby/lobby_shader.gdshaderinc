// lobby/gfx/fx_20/lobby_shader.fx (and lobby_banner_shader.fx, which is its pixel shader under a waving vertex shader):
// the techniques Default*, Lightmap*, Hardalpha_anim, the opacity techniques and the shadow-map techniques
// (sadk-resurrected docs/sim/lobby-rendering.md §3.4). A technique's file under lobby_shader/ (or lobby_banner_shader/)
// defines what the original's technique passes as its uniform bools, then includes this file:
//   LOBBY_PLM        _bPlanarLightMap: the vertex light times the planar light map (stage 6)
//   LOBBY_RS         _bUseShadowMap: receives the shadow map (lobby_output.gdshaderinc)
//   LOBBY_ANIM       _bAnimate: the trees' wind (lobby_common.gdshaderinc)
//   LOBBY_OPACITY    _bUseOpacity: alpha times the object's fade
//   LOBBY_LIGHTMAP   PixelShader_Lightmap: the baked light map of stage 1 at UV2 instead of the vertex light
//   LOBBY_LIGHTMAP2  the same from stage 2 (Lightmap2)
//   LOBBY_BANNER     lobby_banner_shader.fx's calcBanner wave
//   LOBBY_VERTEX_COLOR  _bUseVertexColor: the light colour without N . L, times the vertex colour
//   LOBBY_SHADOW_CASTER   ShadowMap_VS / ShadowMap_PS: drawn only into the shadow map; with LOBBY_SHADOW_MASK the
//                         texture's alpha below 0.5 is cut (_bUseTextureMask). Neither effect's shadow vertex shader
//                         animates, so the banner's shadow stands still.
// and the render states (shared.inc):
//   (none)           STATES_ZENABLE_ZWRITE_NOABLEND_ATEST127
//   LOBBY_BLEND      STATES_ZENABLE_NOZWRITE_ABLEND_NOATEST
//   LOBBY_SOFT       STATES_ZENABLE_ZWRITE_ABLEND_NOATEST
//   LOBBY_DEPTH_ONLY a pass with ColorWriteEnable = 0 that writes depth (Default_Opacity's first pass)
//   LOBBY_EQUAL      a blended pass without depth writes on the depth the pass before wrote (ZFunc Equal)
//   LOBBY_CULL_FRONT CullMode = CCW (SoftAlpha's first pass: the back faces)
// Varyings: v_uv0, v_uv1, v_diffuse, v_opacity, v_color (5 slots; LOBBY_RS adds Godot's own for the shadow).
#include "lobby_common.gdshaderinc"
#include "lobby_output.gdshaderinc"

#if defined(LOBBY_BLEND) || defined(LOBBY_EQUAL)
render_mode blend_mix, depth_draw_never;
#elif defined(LOBBY_SOFT) || defined(LOBBY_DEPTH_ONLY)
render_mode blend_mix, depth_draw_always;
#endif
#ifdef LOBBY_CULL_FRONT
render_mode cull_front;
#endif

uniform sampler2D tex0 : filter_linear_mipmap, repeat_enable;
uniform sampler2D tex1 : filter_linear_mipmap, repeat_enable;
uniform sampler2D tex2 : filter_linear_mipmap, repeat_enable;

varying vec2 v_uv0;
varying vec2 v_uv1;
varying vec3 v_diffuse;
varying float v_opacity;
varying vec3 v_color;

// calcBanner (lobby_banner_shader.fx 79..98), in object space before W: f = pos.y > -1 ? pos.y 0.1 : 0.1,
// pos.z += f cos(3 y - 3 x + 1.6 t), pos.x += 0.5 f cos(2.5 y - 3.4 x + 1.5 t); the engine's z is Godot's -z
vec3 lobby_banner_wave(vec3 v) {
	float f = v.y > -1.0 ? v.y * 0.1 : 0.1;
	float c1 = cos(v.y * 3.0 - v.x * 3.0 + sadk_lobby_time * 1.6);
	float c2 = cos(v.y * 2.5 - v.x * 3.4 + sadk_lobby_time * 1.5);
	v.z -= f * c1;
	v.x += f * c2 * 0.5;
	return v;
}

void vertex() {
	v_opacity = lobby_opacity(MODEL_MATRIX[3].xyz);
	int pass = lobby_pass(PROJECTION_MATRIX, CAMERA_VISIBLE_LAYERS);
	if (!lobby_drawn(pass, v_opacity)) {
		VERTEX = vec3(0.0);
	} else {
#if defined(LOBBY_ANIM) && !defined(LOBBY_SHADOW_CASTER)
		VERTEX = lobby_wind_tree(VERTEX, MODEL_MATRIX);
#endif
#if defined(LOBBY_BANNER) && !defined(LOBBY_SHADOW_CASTER)
		VERTEX = lobby_banner_wave(VERTEX);
#endif
	}
	v_uv0 = UV;
	// N = normal * (float3x3)W, not normalised; the per-vertex light leaves the vertex shader through COLOR0 (0..1)
	vec3 n = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
#ifdef LOBBY_VERTEX_COLOR
	v_diffuse = clamp(sadk_lobby_light_color, 0.0, 1.0);
	v_color = COLOR.rgb;
#else
	v_diffuse = clamp(clamp(dot(n, -sadk_lobby_light_dir), 0.0, 1.0) * sadk_lobby_light_color, 0.0, 1.0);
	v_color = vec3(1.0);
#endif
#if defined(LOBBY_LIGHTMAP) || defined(LOBBY_LIGHTMAP2)
	v_uv1 = UV2;
#elif defined(LOBBY_PLM)
	v_uv1 = lobby_light_map_uv((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
#else
	v_uv1 = vec2(0.0);
#endif
}

void fragment() {
	int pass = lobby_pass(PROJECTION_MATRIX, CAMERA_VISIBLE_LAYERS);
	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	lobby_mirror_clip(pass, world);
	vec4 tex = texture(tex0, v_uv0);
#ifdef LOBBY_SHADOW_CASTER
	// ShadowMap_PS writes z / w; Godot's shadow map does the same for whatever is drawn
	ALBEDO = vec3(0.0);
#ifdef LOBBY_SHADOW_MASK
	ALPHA = tex.a;
	ALPHA_SCISSOR_THRESHOLD = 0.5;
#endif
#else
	vec3 rgb;
#if defined(LOBBY_LIGHTMAP) || defined(LOBBY_LIGHTMAP2)
	// PixelShader_Lightmap: the baked map holds all the light, no ambient
#ifdef LOBBY_LIGHTMAP2
	rgb = texture(tex2, v_uv1).rgb * tex.rgb;
#else
	rgb = texture(tex1, v_uv1).rgb * tex.rgb;
#endif
#else
	// Main_PixelShader_2_0: (diffuse + AMBIENT) [* planar light map] * tex0
	vec3 light = v_diffuse + sadk_lobby_ambient;
#ifdef LOBBY_PLM
	light *= texture(sadk_lobby_light_map, v_uv1).rgb;
#endif
	rgb = light * tex.rgb;
#endif
#ifdef LOBBY_VERTEX_COLOR
	rgb *= v_color;
#endif
	float a = tex.a;
#ifdef LOBBY_OPACITY
	a *= v_opacity;
#endif
	LOBBY_OUTPUT(rgb, lobby_fog(-VERTEX.z));
#if defined(LOBBY_DEPTH_ONLY)
	ALPHA = 0.0;
#elif defined(LOBBY_BLEND) || defined(LOBBY_SOFT) || defined(LOBBY_EQUAL)
	ALPHA = a;
#else
	// ATEST127: alpha > 127 / 255
	ALPHA = a;
	ALPHA_SCISSOR_THRESHOLD = 0.5;
#endif
#endif
}
