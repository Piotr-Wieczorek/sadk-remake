// flag_shader.fx (sadk-resurrected docs/sim/rendering.md §3.11): the flag waves.
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
#include "vfs://shaders/sadk/flagwave.gdshaderinc"

void vertex() {
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor);
	vec3 o = object_origin_d3d(MODEL_MATRIX);
	VERTEX = sadk_from_d3d(sadk_flag_wave(sadk_to_d3d(VERTEX), o.x, o.z, sadk_time));
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return texel.rgb; }
vec4 object_haze() { return vec4(0.0, 0.0, 0.0, 1.0); }
