// The original's light model for objects (sadk-resurrected docs/sim/rendering.md §3.4, §3.13; the vertex shaders of
// doodads_shader.fx, tree_shader*.fx, rock_shader*.fx, animals.fx, ...; shared.inc CalcLight):
//     vertex:  direct = saturate(N . -mainLight) * lightColor            (through COLOR0, which clamps it to 0..1)
//     pixel:   light  = ambient + direct * shadow                          (gamma space)
// N is the mesh normal through the instance matrix and not normalised, so an object's scale brightens or darkens it.
// With the global sadk_pixel_light (the remake's option) N . L is taken per pixel instead, from the interpolated
// normal's direction times the per-vertex length, so the scale and the tint still count as in the original.
// `shadow` is 1 where lit and sadk_shadow in shadow; the one directional light's shadow map gives ATTENUATION, per
// pixel as the original's shadow lookup. The light is handed to Godot as its linear value, so that light times the
// linearised texture comes out as the original's gamma-space product. The globals are set by OriginalLight.cs.
global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
global uniform float sadk_shadow;
global uniform vec3 sadk_light_dir;      // the direction the light travels, in the original's world
global uniform bool sadk_pixel_light;
// The original bakes the model scale s into the mesh at load and transforms the normals with the inverse transpose,
// so a mesh's normals are 1 / s long (animals scaled 0.013: 77, which saturates N . L). KexScene sets this factor so
// that MODEL_MATRIX * NORMAL * normal_scale has that length: 1 / s^2 where s stays in the node transform, 1 / s where
// the vertices are baked.
uniform float normal_scale = 1.0;
varying vec3 v_direct;
varying vec3 v_normal;                   // the world normal of the vertex, for the per-pixel option
varying float v_normal_len;
varying vec3 v_factor;

// the direct term of a vertex: `n` the world normal (not normalised), `factor` multiplied in before the clamp
// (tree_shader.fx: the vertex colour). vertex() also stores n, its length and factor in v_normal, v_normal_len and
// v_factor for the per-pixel option (varyings cannot be written in a function).
vec3 original_direct(vec3 n, vec3 factor) {
	vec3 l = vec3(sadk_light_dir.x, sadk_light_dir.y, -sadk_light_dir.z);
	return clamp(clamp(dot(n, -l), 0.0, 1.0) * sadk_light_color * factor, 0.0, 1.0);
}

// the direct term at this pixel: the vertex value, or with sadk_pixel_light N . L of this pixel
vec3 original_pixel_direct() {
	if (!sadk_pixel_light || v_normal_len <= 0.0) return v_direct;
	vec3 l = vec3(sadk_light_dir.x, sadk_light_dir.y, -sadk_light_dir.z);
	float ndl = clamp(dot(normalize(v_normal), -l) * v_normal_len, 0.0, 1.0);
	return clamp(ndl * sadk_light_color * v_factor, 0.0, 1.0);
}

void light() {
#ifdef NO_SHADOW_RECEIVE
	float sh = 1.0;                  // shadowReceive="false" in map_objects.xml
#else
	float sh = mix(sadk_shadow, 1.0, ATTENUATION);
#endif
	DIFFUSE_LIGHT = pow(max(sadk_ambient + original_pixel_direct() * sh, vec3(0.0)), vec3(2.2));
}
