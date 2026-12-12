// The original's light model for objects (sadk-resurrected docs/sim/rendering.md §3.4, §3.13; the vertex shaders of
// doodads_shader.fx, tree_shader*.fx, rock_shader*.fx, ...; shared.inc CalcLight):
//     vertex:  direct = saturate(N . -mainLight) * lightColor            (through COLOR0, which clamps it to 0..1)
//     pixel:   light  = ambient + direct * shadow                          (gamma space)
// N is the mesh normal through the instance matrix and not normalised. The original bakes a model's scale s into its
// vertices at load and transforms the normals with the inverse transpose, so they are 1 / s long; normal_scale
// restores that length (for a map object the model's unit scale, read from the model), and the instance matrix's own
// scale multiplies in as in the original, so an object's scale brightens or darkens it. With sadk_pixel_light (the
// remake's option) N . L is taken per pixel instead, from the interpolated normal's direction times the per-vertex
// length, so the scale and the tint still count as in the original. `shadow` is 1 where lit and sadk_shadow in shadow
// (shadow.gdshaderinc); elements with shadowReceive="false" set receive_shadow to false.
// This file is the model without a light() function: light_original.gdshaderinc adds the plain one; a shader with a
// light() of its own (the buildings' light map, shaders/buildings/house.gdshaderinc) includes this file instead.
// A kind's vertex() writes the four varyings (varyings cannot be written in a function):
//     vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
//     v_factor = vec3(1.0); v_normal = nw; v_normal_len = length(nw); v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
#include "vfs://shaders/sadk/shadow.gdshaderinc"
uniform float normal_scale = 1.0;
uniform bool receive_shadow = true;
varying vec3 v_direct;
varying vec3 v_normal;                   // the world normal of the vertex, for the per-pixel option
varying float v_normal_len;              // 0: no N . L (weed_shader.fx)
varying vec3 v_factor;                   // multiplied in before the clamp (tree_shader.fx: the vertex colour)

// the world normal with the original's length
vec3 sadk_object_normal(mat4 model, vec3 normal) { return (model * vec4(normal, 0.0)).xyz * normal_scale; }

// the direct term of a vertex: `n` the world normal (not normalised), `factor` multiplied in before the clamp,
// `light_color` the view's (SADK_LIGHT_COLOR; without it the frame's)
vec3 original_direct(vec3 n, vec3 factor, vec3 light_color) {
	vec3 l = sadk_from_d3d(sadk_light_dir);
	return clamp(clamp(dot(n, -l), 0.0, 1.0) * light_color * factor, 0.0, 1.0);
}
vec3 original_direct(vec3 n, vec3 factor) { return original_direct(n, factor, sadk_light_color); }

// the direct term at this pixel: the vertex value, or with sadk_pixel_light N . L of this pixel
vec3 original_pixel_direct(vec3 light_color) {
	if (!sadk_pixel_light || v_normal_len <= 0.0) return v_direct;
	vec3 l = sadk_from_d3d(sadk_light_dir);
	float ndl = clamp(dot(normalize(v_normal), -l) * v_normal_len, 0.0, 1.0);
	return clamp(ndl * light_color * v_factor, 0.0, 1.0);
}
vec3 original_pixel_direct() { return original_pixel_direct(sadk_light_color); }
