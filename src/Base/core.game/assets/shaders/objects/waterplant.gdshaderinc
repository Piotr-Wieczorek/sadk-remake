// waterplants_shader.fx (sadk-resurrected docs/sim/rendering.md §3.11): the plant sways in its model's x-y plane,
// with the file's water haze.
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
#include "vfs://shaders/sadk/haze.gdshaderinc"
// g_waterHazeColorTop, g_waterHazeColorBottom, g_waterHazeMax of waterplants_shader.fx (uniforms: a far picture applies them, ObjectImpostors)
uniform vec3 haze_top = vec3(0.0, 0.8, 0.3);
uniform vec3 haze_bottom = vec3(0.0, 0.0, 0.05);
uniform float haze_max = 7.0;

void vertex() {
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	vec3 p0 = sadk_to_d3d(VERTEX);
	vec3 p = p0;
	p.y += 0.12 * sin(sadk_time) * p0.x;
	p.x += 0.12 * sin(sadk_time) * p0.y;
	VERTEX = sadk_from_d3d(p);
	VERTEX = fow_vertex(object_shown(MODEL_MATRIX, CAMERA_VISIBLE_LAYERS), VERTEX);   // fog of war: not drawn in a block not revealed; nor wholly far
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	haze_a = sadk_haze_amount(world_pos.y, haze_max);
	haze_col = sadk_haze_colour(haze_top, haze_bottom, haze_a);
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return texel.rgb; }
vec4 object_haze() { return vec4(haze_col, haze_a); }
