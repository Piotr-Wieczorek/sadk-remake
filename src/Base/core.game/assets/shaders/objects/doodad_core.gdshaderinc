// doodads_shader.fx (sadk-resurrected docs/sim/rendering.md §3.11): texture times the original's object light. The
// shader map also points signs_shader.fx and harborflag_shader.fx here: both draw the same (harborflag_shader.fx
// computes a wave strength and never applies it). This file is the kind without a light() function, for a pass that
// brings its own (objects/pass_add.gdshaderinc); objects/doodad.gdshaderinc adds the plain one.
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/objects/ground_occlusion.gdshaderinc"
#include "vfs://shaders/sadk/light_original_model.gdshaderinc"

void vertex() {
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	VERTEX = fow_vertex(object_shown(MODEL_MATRIX, CAMERA_VISIBLE_LAYERS), VERTEX);   // fog of war: not drawn in a block not revealed; nor wholly far
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_ground_occlusion = sadk_object_ground_occlusion(world_pos, MODEL_MATRIX);
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return texel.rgb * v_ground_occlusion; }
vec4 object_haze() { return vec4(0.0, 0.0, 0.0, 1.0); }
