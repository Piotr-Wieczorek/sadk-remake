// flag_shader.fx (sadk-resurrected docs/sim/rendering.md §3.11): the flag waves, its cloth in the owner's colour where
// the texture's alpha is 0 (CalcFlagColor, shared.inc: lerp(flagColor * 1.8, tex, tex.a) times the light; FLAG_COLOR is
// the owner's Player::GetColorEntry, S 00682ca0). The owner's colour comes as the instance COLOR, which Godot multiplies
// with the vertex colour: the flag models' vertex colours are white (flag.KEX, harbor_flag.KEX).
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
#include "vfs://shaders/sadk/flagwave.gdshaderinc"

void vertex() {
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	vec3 o = object_origin_d3d(MODEL_MATRIX);
	VERTEX = sadk_from_d3d(sadk_flag_wave(sadk_to_d3d(VERTEX), o.x, o.z, sadk_time));
	VERTEX = fow_vertex(object_shown(MODEL_MATRIX, CAMERA_VISIBLE_LAYERS), VERTEX);   // fog of war: not drawn in a block not revealed; nor wholly far
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return mix(vertex_colour.rgb * 1.8, texel.rgb, texel.a); }
vec4 object_haze() { return vec4(0.0, 0.0, 0.0, 1.0); }
