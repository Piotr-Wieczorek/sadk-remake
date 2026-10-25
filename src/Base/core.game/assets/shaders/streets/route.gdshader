shader_type spatial;
// Sea routes: street_shader.fx, pass RenderRoutes (Route_VertexShader_2_0 / Route_PixelShader_2_0; StreetRenderer::DrawRoutes
// S 006c29a0): depth test without depth write, blended (STATES_ZENABLE_NOZWRITE_ABLEND_NOATEST), drawn with the streets'
// near-plane shift (StreetRenderer::Render S 006c3ab0 sets it before its first pass; here depth_bias toward the eye as the
// streets do). The texture holds route_tex_count frames side by side; per frame f = int(route_tex_speed * time) mod count
// the texture transforms map u to (u + f) / count and to (u + f + 1) / count (the last frame's next is the first), both
// sampled and mixed by the fraction of route_tex_speed * time (ROUTE_TEX_MIXER), time the scene's game clock (the frame
// context's +4, CMapRenderer::Render S 006898f0; sadk_time). The light without a shadow (CalcLight with bUseShadowMap
// false, shared.inc): rgb = (ambient + lightColor * saturate(N . -L)) * tex.rgb, a = tex.a, then CalcFOW.
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "vfs://shaders/sadk/ground_layer.gdshaderinc"
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
// u is clamped to the frame and v wraps (ADDRESS_MODE_U0 Clamp, ADDRESS_MODE_V0 Wrap); one sampler repeats both here, which
// only differs at the ribbon's outer edge of the first and last frame
uniform sampler2D route_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float route_tex_count = 16.0;
uniform float route_tex_speed = 10.0;
uniform float depth_bias = 0.1;
varying vec3 v_world;
varying vec3 v_n;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_n = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	vec4 view = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	float d = length(view.xyz);
	if (d > depth_bias) view.xyz *= (d - depth_bias) / d;
	POSITION = PROJECTION_MATRIX * view;
}

void fragment() {
	// the route lies on the mirror plane: not drawn into the reflection [inferred]
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS)) discard;
	float s = route_tex_speed * sadk_time;
	float whole = floor(s);
	float frame = mod(whole, route_tex_count);
	float next = frame < route_tex_count - 1.0 ? frame + 1.0 : 0.0;
	vec4 t0 = texture(route_tex, vec2((UV.x + frame) / route_tex_count, UV.y));
	vec4 t1 = texture(route_tex, vec2((UV.x + next) / route_tex_count, UV.y));
	vec4 t = mix(t0, t1, s - whole);
	ALBEDO = sadk_lin(t.rgb);
	ALPHA = t.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, v_world);
}

void light() {
	vec3 l = sadk_from_d3d(sadk_light_dir);
	vec3 direct = clamp(clamp(dot(normalize(v_n), -l), 0.0, 1.0) * sadk_light_color, 0.0, 1.0);
	DIFFUSE_LIGHT = sadk_lin(sadk_ambient + direct);
}
