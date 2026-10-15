// The terrain's shared part, a port of terrain_shader.fx (sadk-resurrected docs/sim/rendering.md §3.3, §3.4; remake
// docs/remake/renderer.md §7.1, §10.1). A terrain shader is composed of this file, one type part (types/*: the
// pattern type's texture coordinate and surface), one light part (light/*) and one pass (passes/solid or
// passes/blend). Colours are computed in gamma space and handed to Godot as linear values (sadk/gamma).
//
// A type part defines:
//   vec2 terrain_uv(vec2 uv, vec3 p)
//       the diffuse texture coordinate; uv = the original's world x, z through the pattern's texScale, p = the point
//       in the original's axes
//   vec3 terrain_surface(SadkView view, vec3 rgb, float alpha, vec3 p, vec3 cam, vec2 uv, vec4 nm, vec4 color, out vec3 emission)
//       the lit part (returned, as Godot albedo) and the part that replaces the lit colour after lighting (emission);
//       rgb, alpha = the diffuse sample, cam = the eye in the original's axes, nm = the normal map's sample (its alpha
//       masks the specular light and the ice's bump), color = the vertex colour (the under-water tint)
// A type part that reflects calls sadk_reflect() (sadk/reflection.gdshaderinc); its wrappers include one of the
// sadk/reflection_*.gdshaderinc files first, which one per reflection mode being the table's (types.xml). The passes
// hand it the pixel's view.
#include "../sadk/globals.gdshaderinc"
#include "../sadk/gamma.gdshaderinc"
#include "../sadk/axes.gdshaderinc"
#include "../sadk/shadow.gdshaderinc"
#include "../sadk/mirror.gdshaderinc"
#include "../sadk/fog.gdshaderinc"
#include "../sadk/reflection.gdshaderinc"
uniform sampler2D diffuse_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_normal;
uniform vec2 tex_scale = vec2(1.0);
uniform vec2 nrm_scale = vec2(1.0);
varying vec3 wpos;
varying float spec_mask;

void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

// The normal map at a point in the original's axes: rgb the normal, a the mask of the specular light and the ice's
// bump; flat and unmasked without a map.
vec4 terrain_normal(vec3 p) { return has_normal ? texture(normal_tex, p.xz * nrm_scale) : vec4(0.5, 0.5, 1.0, 0.0); }
