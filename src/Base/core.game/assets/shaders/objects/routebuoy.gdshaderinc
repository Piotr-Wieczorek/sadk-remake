// The sea route buoy (sadk-resurrected docs/sim/rendering.md §3.11): drawn with doodads_shader.fx, moved by
// RouteBuoy::UpdateAnimation S 006dba70 on the CPU in the original and here in the vertex shader (renderer.md §1.5):
// in world space the buoy floats at the water level + 0.15 sin(t * 0.45 pi + x + z * 143.5).
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"

void vertex() {
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	vec3 o = object_origin_d3d(MODEL_MATRIX);
	vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	w.y += sadk_water_level - MODEL_MATRIX[3].y + 0.15 * sin(sadk_time * PI * 0.45 + o.x + o.z * 143.5);
	VERTEX = (inverse(MODEL_MATRIX) * vec4(w, 1.0)).xyz;
	VERTEX = fow_vertex(object_shown(MODEL_MATRIX, CAMERA_VISIBLE_LAYERS), VERTEX);   // fog of war: not drawn in a block not revealed; nor wholly far
	world_pos = w;
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return texel.rgb; }
vec4 object_haze() { return vec4(0.0, 0.0, 0.0, 1.0); }
