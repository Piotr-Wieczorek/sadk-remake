shader_type spatial;
// Streets and their crossings: street_shader.fx, pass RenderStreet (sadk-resurrected docs/sim/world-objects-rendering.md
// §3.6, §3.8, §3.15): depth test without depth write, blended (srcAlpha, 1 - srcAlpha); the light vector into the strip's
// tangent space, N from the normal map (sampler 1), then the common pixel formula
//     rgb = (ambient + lightColor * saturate(N . -L) * shadow) * tex.rgb,   a = tex.a
// The original pulls streets toward the camera by shifting the near plane from 1.0 to 1.1 (depthBias 0.1, the CVar
// "Street/DepthBias"; S 006c3ab0, S 004d9e10: about 3.4 units at 40); here the vertex moves depth_bias units toward the eye,
// the remake's own 0.1: a full pull would cover what Godot draws before the transparent streets (the original draws the
// streets first, S 0067eb20, without z write, so nothing later is covered). The mesh is built in world space (StreetMesher.cs); TANGENT is the
// strip's side vector (u), the binormal runs along the street (v) [inferred: the normal map's channel convention].
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "vfs://shaders/sadk/ground_layer.gdshaderinc"
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
#include "vfs://shaders/sadk/shadow.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/normal_map.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_normal = true;
uniform float depth_bias = 0.1;
// STREET_COLOR_MODIFIER: the preview tints (RenderStreetUnderConstruction); white for built streets
uniform vec4 color_modifier = vec4(1.0);
varying vec3 v_world;
varying vec3 v_n;
varying vec3 v_t;
varying vec3 v_b;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_n = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	v_t = normalize((MODEL_MATRIX * vec4(TANGENT, 0.0)).xyz);
	v_b = normalize((MODEL_MATRIX * vec4(BINORMAL, 0.0)).xyz);
	vec4 view = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	float d = length(view.xyz);
	if (d > depth_bias) view.xyz *= (d - depth_bias) / d;
	POSITION = PROJECTION_MATRIX * view;
}

void fragment() {
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && v_world.y < sadk_water_level) discard;
	vec4 t = texture(albedo_tex, UV) * color_modifier;
	vec3 n = v_n;
	if (has_normal) {
		vec3 nt = sadk_unpack_normal(texture(normal_tex, UV));
		n = normalize(v_t * nt.x + v_b * nt.y + v_n * nt.z);
	}
	// the light() below reads the bumped normal through NORMAL (view space)
	NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
	ALBEDO = sadk_lin(t.rgb);
	ALPHA = t.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, v_world);
}

void light() {
	vec3 nw = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
	vec3 l = sadk_from_d3d(sadk_light_dir);
	vec3 direct = clamp(clamp(dot(nw, -l), 0.0, 1.0) * sadk_light_color, 0.0, 1.0);
	DIFFUSE_LIGHT = sadk_lin(sadk_ambient + direct * sadk_shadow_factor(ATTENUATION));
}
