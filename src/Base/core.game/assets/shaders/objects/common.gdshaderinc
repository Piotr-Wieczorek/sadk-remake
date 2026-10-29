// What every map object shader shares (docs/remake/renderer.md §7.1, §12): the diffuse texture, the world position,
// and the cut at the water. A kind's include (objects/<kind>.gdshaderinc) includes this file and defines
//     void vertex()                                        writes world_pos and the light varyings
//     vec3 object_colour(vec4 texel, vec4 vertex_colour)   the colour before the light, in gamma space
//     vec4 object_haze()                                   rgb the haze colour (gamma), a how much of the lit colour stays
// and a thin wrapper per render state includes the kind and one pass (objects/pass_<state>.gdshaderinc), which
// defines fragment().
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
// transparent="true" in map_objects.xml: only the part above the water is drawn (MapObjLayer::RenderClippedEntries
// S 0068d610 with a clip plane at the water height)
uniform bool clip_water = false;
varying vec3 world_pos;

// The alpha reference of the original's alpha test: 127 (the .fx pass states STATES_..._ATEST127 of tree_shader2.fx,
// tree_shader_winter.fx, tree_shader_willow.fx, weed_shader.fx); the element blend modes' alpha test
// (MapObjLayer::RenderEntries S 0068d360) is taken to use the same reference [inferred]. ATEST127 is AlphaFunc Greater
// with AlphaRef 127 (shared.inc), so alpha 127 of 255 is rejected: the passes keep alpha >= 128 / 255 (Godot's scissor
// and the passes' discard below the threshold).
const float SADK_ALPHA_REF = 128.0 / 255.0;

vec4 object_texel(vec2 uv) { return texture(albedo_tex, uv); }

// Whether this pixel is cut at the water: in the mirror pass everything below the water (the original's user clip
// plane 0 of the mirrored view), and always for clip_water elements.
bool object_clipped(uint camera_layers) {
	return world_pos.y < sadk_water_level && (clip_water || sadk_is_mirror_pass(camera_layers));
}

// The fade near the eye (the remake's own; ObjectLayer.NearFade, 0 = off, the match camera's view): a pixel closer to the
// camera than sadk_objects_near_fade is dropped in a 4 x 4 ordered dither, all of it inside a third of that distance, so
// a view inside a tree's crown or a bush sees through it instead of the near plane's cut.
global uniform float sadk_objects_near_fade;
const int OBJECT_BAYER[16] = int[16](0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5);
bool object_faded(vec2 frag, vec3 camera) {
	if (sadk_objects_near_fade <= 0.0) return false;
	float keep = smoothstep(sadk_objects_near_fade * 0.33, sadk_objects_near_fade, distance(world_pos, camera));
	ivec2 p = ivec2(frag) & ivec2(3);
	return (float(OBJECT_BAYER[p.y * 4 + p.x]) + 0.5) / 16.0 > keep;
}

// The instance's translation in the original's axes (mat._41, _42, _43) and its y scale (mat._22), which the
// original's vertex animations read.
vec3 object_origin_d3d(mat4 model) { return sadk_to_d3d(model[3].xyz); }
float object_scale_y(mat4 model) { return model[1].y; }
