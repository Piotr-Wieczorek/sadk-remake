// What every reflective material shares (docs/remake/renderer.md §8.3): one function, three implementations, chosen
// by the include a shader wrapper names before its material's own parts:
//   sadk/reflection_planar.gdshaderinc   the planar mirror picture (the original's; RenderSettings.Reflections Planar)
//   sadk/reflection_ssr.gdshaderinc      the picture drawn so far, traced along the reflected ray (ScreenSpace)
//   sadk/reflection_none.gdshaderinc     nothing (Off)
// Each defines
//   vec4 sadk_reflect(vec3 world, vec3 normal, vec2 offset)
// world: the reflecting point (Godot's world); normal: the mirror plane's normal there (Godot's world; up for water
// and ice); offset: the original's lookup offset, added before the projective divide so it shrinks as one over depth
// (the water's waves, the ice's bump) and capped at sadk_mirror_min_depth. Returns the reflected colour in gamma space
// (as the original's mirror picture holds it) in rgb, and in a whether a reflection was found: 0 means none (the mode is
// Off, or the planar picture is not drawn), and the material takes its own no-mirror path, as the original's shaders do
// on hardware without a reflection target.
//
// Godot's built-ins cannot be read in a function, so a shader that reflects writes the view of the pixel into these
// before it calls sadk_reflect, in its fragment():
//   sadk_v_view_pos = VERTEX; sadk_v_view = VIEW_MATRIX; sadk_v_inv_view = INV_VIEW_MATRIX;
//   sadk_v_projection = PROJECTION_MATRIX; sadk_v_inv_projection = INV_PROJECTION_MATRIX;
#include "globals.gdshaderinc"
#include "gamma.gdshaderinc"
varying vec3 sadk_v_view_pos;
varying mat4 sadk_v_view;
varying mat4 sadk_v_inv_view;
varying mat4 sadk_v_projection;
varying mat4 sadk_v_inv_projection;
