// duck_shader.fx (sadk-resurrected docs/sim/rendering.md §3.11): the duck bobs and swims in circles; with the file's
// water haze.
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
#include "vfs://shaders/sadk/haze.gdshaderinc"
// g_waterHazeColorTop, g_waterHazeColorBottom, g_waterHazeMax of duck_shader.fx
const vec3 HAZE_TOP = vec3(0.0, 0.8, 0.3);
const vec3 HAZE_BOTTOM = vec3(0.0, 0.0, 0.05);
const float HAZE_MAX = 7.0;

void vertex() {
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	vec3 p = sadk_to_d3d(VERTEX);
	p.y += 0.07 * sin(p.z * 2.0 + sadk_time * 4.0);
	float r = 4.5, fac = 1.3, px = p.x, zr = p.z / r;
	float c = cos(3.142 - zr - sadk_time * 0.2), sn = sin(3.142 - zr - sadk_time * 0.2) * fac;
	p.x = r + (r - px) * c;
	p.z = (r * (1.0 / fac) - px) * sn;
	VERTEX = sadk_from_d3d(p);
	VERTEX = fow_vertex(object_shown(MODEL_MATRIX, CAMERA_VISIBLE_LAYERS), VERTEX);   // fog of war: not drawn in a block not revealed; nor wholly far
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	haze_a = sadk_haze_amount(world_pos.y, HAZE_MAX);
	haze_col = sadk_haze_colour(HAZE_TOP, HAZE_BOTTOM, haze_a);
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return texel.rgb; }
vec4 object_haze() { return vec4(haze_col, haze_a); }
