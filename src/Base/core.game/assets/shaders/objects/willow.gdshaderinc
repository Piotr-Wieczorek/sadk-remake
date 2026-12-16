// tree_shader_willow.fx (sadk-resurrected docs/sim/rendering.md §3.11): a gentler tree wind, the hanging branches
// rippling; the direct light without the vertex colour; its passes blend (the shader map's passBlend).
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/objects/ground_occlusion.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
#include "vfs://shaders/sadk/wind.gdshaderinc"

void vertex() {
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	vec3 o = object_origin_d3d(MODEL_MATRIX);
	vec3 p = sadk_tree_wind(sadk_to_d3d(VERTEX), SADK_WILLOW_WAVE, o.x, o.z, object_scale_y(MODEL_MATRIX), sadk_time);
	p = sadk_willow_branches(p, UV, sadk_time);
	VERTEX = sadk_from_d3d(p);
	VERTEX = fow_vertex(object_shown(MODEL_MATRIX, CAMERA_VISIBLE_LAYERS), VERTEX);   // fog of war: not drawn in a block not revealed; nor wholly far
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_ground_occlusion = sadk_object_ground_occlusion(world_pos, MODEL_MATRIX);
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return texel.rgb * v_ground_occlusion; }
vec4 object_haze() { return vec4(0.0, 0.0, 0.0, 1.0); }
