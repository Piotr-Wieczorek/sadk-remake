// border_shader.fx (sadk-resurrected docs/sim/rendering.md §3.8): the territory border posts, one instance per border cell
// without rotation or scale, lit as the other objects (the normal unturned), the post's colour lerp(playerColor * 1.8, tex,
// tex.a) times the light (CalcPlayerColor, shared.inc). The player's colour comes as INSTANCE_CUSTOM.rgb (the buoy model's
// vertex colours are not white, so COLOR cannot carry it). CalcPlayerColor sets alpha 1 and CalcFOWWithAlpha multiplies
// it by the explored alpha, so the alpha test (> 127) and the blending only hide the posts on unexplored ground (fog of war
// is not drawn yet): the posts are opaque. The wrapper includes first how a post moves, border_lift(origin in the original's
// axes): border_still (land) or border_bob (water, BorderMgr::RenderSet S 006b2ae0).
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"

varying vec3 v_player;

void vertex() {
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor);
	v_player = INSTANCE_CUSTOM.rgb;
	float lift = border_lift(object_origin_d3d(MODEL_MATRIX));
	VERTEX.y += lift;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return mix(v_player * 1.8, texel.rgb, texel.a); }
vec4 object_haze() { return vec4(0.0, 0.0, 0.0, 1.0); }
