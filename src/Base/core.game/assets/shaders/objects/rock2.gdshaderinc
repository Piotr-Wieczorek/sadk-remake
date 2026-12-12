// rock_shader2.fx (sadk-resurrected docs/sim/rendering.md §3.11): the whole light times the vertex colour, with the
// file's water haze.
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/objects/ground_occlusion.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
#include "vfs://shaders/sadk/haze.gdshaderinc"
// g_waterHazeColorTop, g_waterHazeColorBottom, g_waterHazeMax of rock_shader2.fx
const vec3 HAZE_TOP = vec3(0.3, 0.3, 0.8);
const vec3 HAZE_BOTTOM = vec3(0.0, 0.0, 0.05);
const float HAZE_MAX = 7.0;

void vertex() {
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	VERTEX = fow_vertex(fow_block_shown(MODEL_MATRIX[3].xyz, CAMERA_VISIBLE_LAYERS), VERTEX);   // fog of war: not drawn in a block not revealed
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_ground_occlusion = sadk_object_ground_occlusion(world_pos, MODEL_MATRIX);
	haze_a = sadk_haze_amount(world_pos.y, HAZE_MAX);
	haze_col = sadk_haze_colour(HAZE_TOP, HAZE_BOTTOM, haze_a);
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return (texel.rgb * vertex_colour.rgb) * v_ground_occlusion; }
vec4 object_haze() { return vec4(haze_col, haze_a); }
