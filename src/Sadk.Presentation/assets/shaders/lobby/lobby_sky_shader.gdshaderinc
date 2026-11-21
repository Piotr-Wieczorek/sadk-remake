// lobby/gfx/fx_20/lobby_sky_shader.fx: SkyDome and SkyPlane (sadk-resurrected docs/sim/lobby-rendering.md §3.5), both
// STATES_ZENABLE_ZWRITE_ABLEND_NOATEST, unlit, and unfogged (CGfxObjSkydome::Render S 00518580 switches the fog off around
// the draw). A technique's file defines LOBBY_SKY_DOME or LOBBY_SKY_PLANE.
//   SkyDome:  rgb, a = tex0(uv0). The dome has no rank and no alpha sorting, so the original draws it among the opaque
//             items; nothing lies behind it but the cleared background (the fog colour), so the blend comes out as
//             mix(fog colour, tex0.rgb, tex0.a), which the remake draws opaque. [inferred]
//   SkyPlane: uv = uv0 3 + (frac(t / 100), frac(t / 200)); rgb = tex0(uv), a = tex0(uv).a tex1(uv0).r (the fade mask);
//             blended with depth writes, after the opaque items in rank order (the world view's render priority).
// Varyings: v_uv0, v_uv1 (2 slots).
#include "lobby_common.gdshaderinc"
render_mode unshaded, fog_disabled;
#ifdef LOBBY_SKY_PLANE
render_mode blend_mix, depth_draw_always;
#endif

uniform sampler2D tex0 : filter_linear_mipmap, repeat_enable;
uniform sampler2D tex1 : filter_linear_mipmap, repeat_enable;

varying vec2 v_uv0;
varying vec2 v_uv1;

void vertex() {
	int pass = lobby_pass(PROJECTION_MATRIX, CAMERA_VISIBLE_LAYERS);
	if (!lobby_drawn(pass, lobby_opacity(MODEL_MATRIX[3].xyz))) VERTEX = vec3(0.0);
	v_uv0 = UV;
	v_uv1 = UV;
#ifdef LOBBY_SKY_PLANE
	v_uv0 = UV * 3.0 + vec2(fract(sadk_lobby_time / 100.0), fract(sadk_lobby_time / 200.0));
#endif
}

void fragment() {
	int pass = lobby_pass(PROJECTION_MATRIX, CAMERA_VISIBLE_LAYERS);
	lobby_mirror_clip(pass, (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz);
	vec4 c = texture(tex0, v_uv0);
#ifdef LOBBY_SKY_PLANE
	ALBEDO = lobby_unshaded(c.rgb);
	ALPHA = c.a * texture(tex1, v_uv1).r;
#else
	ALBEDO = lobby_unshaded(mix(sadk_lobby_fog_color, c.rgb, c.a));
#endif
}
