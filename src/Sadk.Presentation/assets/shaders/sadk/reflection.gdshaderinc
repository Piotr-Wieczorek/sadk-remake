// What every reflective material shares (docs/remake/renderer.md §8.3): one function, three implementations, chosen
// by the include a shader wrapper names before its material's own parts:
//   sadk/reflection_planar.gdshaderinc   the planar mirror picture (the original's; RenderSettings.Reflections Planar)
//   sadk/reflection_ssr.gdshaderinc      the picture drawn so far, traced along the reflected ray (ScreenSpace)
//   sadk/reflection_none.gdshaderinc     nothing (Off)
// Each defines
//   vec4 sadk_reflect(SadkView view, vec3 world, vec3 normal, vec2 offset)
// view: the pixel's view (below); world: the reflecting point (Godot's world); normal: the mirror plane's normal there
// (Godot's world; up for water and ice); offset: the original's lookup offset, added before the projective divide so it
// shrinks as one over depth (the water's waves, the ice's bump) and capped at sadk_mirror_min_depth. Returns the
// reflected colour in gamma space (as the original's mirror picture holds it) in rgb, and in a whether a reflection was
// found: 0 means none (the mode is Off, or the planar picture is not drawn), and the material takes its own no-mirror
// path, as the original's shaders do on hardware without a reflection target.
//
// Godot's built-ins cannot be read in a function, so a shader that reflects makes the view of the pixel in its
// fragment() and hands it down:
//   SadkView view = sadk_view(VERTEX, VIEW_MATRIX, INV_VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX);
// A parameter, not varyings: four matrices as varyings take 16 of the 32 interpolator slots Forward+ and Mobile allow,
// and the shader no longer compiles there (the Compatibility renderer does not check the limit).
#include "globals.gdshaderinc"
#include "gamma.gdshaderinc"

struct SadkView {
	vec3 view_pos;          // VERTEX: the pixel in view space
	mat4 view;              // VIEW_MATRIX
	mat4 inv_view;          // INV_VIEW_MATRIX
	mat4 projection;        // PROJECTION_MATRIX
	mat4 inv_projection;    // INV_PROJECTION_MATRIX
};

SadkView sadk_view(vec3 view_pos, mat4 view, mat4 inv_view, mat4 projection, mat4 inv_projection) {
	return SadkView(view_pos, view, inv_view, projection, inv_projection);
}
