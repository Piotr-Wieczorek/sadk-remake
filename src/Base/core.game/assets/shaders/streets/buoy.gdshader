shader_type spatial;
// The buoys of a water street: street_shader.fx, pass RenderBuoys (sadk-resurrected docs/sim/world-objects-rendering.md
// §3.7, §3.8; Buoy_VertexShader_2_0 / Buoy_PixelShader_2_0): depth test and depth write, blended (srcAlpha,
// 1 - srcAlpha; RENDERSTATES_BUOYS = STATES_ZENABLE_ZWRITE_ABLEND_NOATEST), drawn after the near plane went back to 0
// (no depth offset). The pixel: N = normalize(vertex normal), rgb = (ambient + lightColor * saturate(N . -L)) * tex.rgb,
// a = tex.a (CalcLight without the shadow map, the pass's bUseShadowMap is false; CalcColor), then CalcFOW.
render_mode blend_mix, depth_draw_always, cull_back;
#include "vfs://shaders/sadk/ground_layer.gdshaderinc"
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/lit.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
// STREET_COLOR_MODIFIER: the preview tints (RenderBuoysUnderConstruction); white for built water streets
uniform vec4 color_modifier = vec4(1.0);
varying vec3 v_world;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && v_world.y < sadk_water_level) discard;
	vec4 t = texture(albedo_tex, UV) * color_modifier;
	ALBEDO = sadk_lin(t.rgb);
	ALPHA = t.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, v_world);
}

void light() {
	vec3 nw = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
	vec3 l = sadk_from_d3d(sadk_light_dir);
	vec3 direct = clamp(clamp(dot(nw, -l), 0.0, 1.0) * SADK_LIGHT_COLOR, 0.0, 1.0);
	DIFFUSE_LIGHT = sadk_lin(SADK_AMBIENT + direct);
}
