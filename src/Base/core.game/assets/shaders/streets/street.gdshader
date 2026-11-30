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
// The strip is laid on the drawn surface, and every vertex moves onto the level of detail the terrain draws under it
// (terrain/lod.gdshaderinc, GroundLevels: CUSTOM0 to CUSTOM3), so a coarser level away from the eye does not cover it; the
// original's near-plane pull hides that instead.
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
#include "vfs://shaders/terrain/occlusion.gdshaderinc"
#include "vfs://shaders/overlay/markers.gdshaderinc"
#include "vfs://shaders/buildings/plot_cover.gdshaderinc"
#include "vfs://shaders/terrain/lod.gdshaderinc"
// street_shader.fx samples u clamped and v wrapped (ADDRESS_MODE_U0/U1 Clamp, V0/V1 Wrap): the strip's two edges must not
// blend with each other (their normals tilt opposite ways), so u is clamped by the sampler and v is wrapped by hand, with the
// unwrapped derivatives so the mip level and the anisotropy stay the ones the wrap would give. Godot has no address mode per
// axis, so the sampler clamps v too: at each whole-number v the filter's footprint is clamped instead of wrapped, a
// discontinuity of about one texel per tile at mip 0 (more at coarser mips), [inferred] invisible on the shipped tiles.
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D normal_tex : filter_linear_mipmap_anisotropic, repeat_disable;
uniform bool has_normal = true;
uniform float depth_bias = 0.1;
// STREET_COLOR_MODIFIER: the preview tints (RenderStreetUnderConstruction); white for built streets
uniform vec4 color_modifier = vec4(1.0);
varying vec3 v_world;
varying vec3 v_n;
varying vec3 v_t;
varying vec3 v_b;

void vertex() {
	// onto the terrain's drawn level (the mesh is in world space: the model matrix only moves it)
	VERTEX.y += sadk_ground_level_offset((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz, CUSTOM0, CUSTOM1, CUSTOM2, CUSTOM3);
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_n = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	v_t = normalize((MODEL_MATRIX * vec4(TANGENT, 0.0)).xyz);
	v_b = normalize((MODEL_MATRIX * vec4(BINORMAL, 0.0)).xyz);
	POSITION = sadk_pulled_position(MODELVIEW_MATRIX, PROJECTION_MATRIX, VERTEX, depth_bias);
}

void fragment() {
	// the derivatives before the discard: they need the whole pixel quad in uniform control flow
	vec2 uv = vec2(UV.x, fract(UV.y));
	vec2 dx = dFdx(UV), dy = dFdy(UV);
	// cut off under the building plots, which the original blends over it (buildings/plot_cover.gdshaderinc)
	float uncovered = sadk_plot_uncovered(v_world);
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && v_world.y < sadk_water_level) discard;
	vec4 t = textureGrad(albedo_tex, uv, dx, dy) * color_modifier;
	vec3 n = v_n;
	if (has_normal) {
		vec3 nt = sadk_unpack_normal(textureGrad(normal_tex, uv, dx, dy));
		n = normalize(v_t * nt.x + v_b * nt.y + v_n * nt.z);
	}
	// the light() below reads the bumped normal through NORMAL (view space)
	NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
	// darkened as the ground under it (the baked ambient occlusion; 1 with the setting Off)
	ALBEDO = sadk_lin(t.rgb) * sadk_ground_occlusion_factor(v_world);
	ALPHA = t.a * uncovered;
	// the selection markers' light (overlay/markers.gdshaderinc): with the ground's below, blended by the street's alpha, the
	// whole marker shows over the street as over the original's
	EMISSION = sadk_markers(v_world, CAMERA_VISIBLE_LAYERS);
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
