// waterlily_shader.fx (sadk-resurrected docs/sim/rendering.md §3.11): in world space, only what is below 0.125 bobs;
// with the file's water haze.
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
#include "vfs://shaders/sadk/haze.gdshaderinc"
// g_waterHazeColorTop, g_waterHazeColorBottom, g_waterHazeMax of waterlily_shader.fx
const vec3 HAZE_TOP = vec3(0.0, 0.8, 0.3);
const vec3 HAZE_BOTTOM = vec3(0.0, 0.0, 0.05);
const float HAZE_MAX = 7.0;

void vertex() {
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	vec3 o = object_origin_d3d(MODEL_MATRIX);
	vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	if (w.y < 0.125) w.y += 0.11 * sin((o.x + o.z + w.x * 2.0) * 2.0 + sadk_time * 2.0);
	VERTEX = (inverse(MODEL_MATRIX) * vec4(w, 1.0)).xyz;
	VERTEX = fow_vertex(object_shown(MODEL_MATRIX, CAMERA_VISIBLE_LAYERS), VERTEX);   // fog of war: not drawn in a block not revealed; nor wholly far
	world_pos = w;
	haze_a = sadk_haze_amount(world_pos.y, HAZE_MAX);
	haze_col = sadk_haze_colour(HAZE_TOP, HAZE_BOTTOM, haze_a);
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return texel.rgb; }
vec4 object_haze() { return vec4(haze_col, haze_a); }
