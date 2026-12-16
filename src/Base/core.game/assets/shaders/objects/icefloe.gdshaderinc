// ice_shader.fx (sadk-resurrected docs/sim/rendering.md §3.11): the floe rocks about two axes, scaled by the vertex
// colour's red.
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"

void vertex() {
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	vec3 o = object_origin_d3d(MODEL_MATRIX);
	vec3 p = sadk_to_d3d(VERTEX);
	float m = 0.6 * COLOR.r;
	float a = sin(sadk_time * 1.2 + o.x + o.y), b = sin(sadk_time * 1.2 * 0.73 + o.x + o.y);
	p.y += m * a * p.z;
	p.z -= m * a * p.y;
	p.x += m * b * p.y;
	p.y -= m * b * p.x;
	VERTEX = sadk_from_d3d(p);
	VERTEX = fow_vertex(object_shown(MODEL_MATRIX, CAMERA_VISIBLE_LAYERS), VERTEX);   // fog of war: not drawn in a block not revealed; nor wholly far
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return texel.rgb; }
vec4 object_haze() { return vec4(0.0, 0.0, 0.0, 1.0); }
