// weed_shader.fx (sadk-resurrected docs/sim/rendering.md §3.11), the wheat field: the direct light is
// lightColor - ambient without N . L, and the colour is tinted by saturate(lerp((0.5, 8, 0.2), 1, scaleY)); its passes
// set Cullmode = None and blend (the wrappers draw both sides; the shader map's passBlend).
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/objects/ground_occlusion.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
varying vec3 weed_tint;

void vertex() {
	v_factor = vec3(1.0);
	v_normal = vec3(0.0, 1.0, 0.0);
	v_normal_len = 0.0;                        // no N . L, per pixel or not
	v_direct = SADK_LIGHT_COLOR - SADK_AMBIENT;
	weed_tint = clamp(mix(vec3(0.5, 8.0, 0.2), vec3(1.0), object_scale_y(MODEL_MATRIX)), 0.0, 1.0);
	VERTEX = fow_vertex(object_shown(MODEL_MATRIX, CAMERA_VISIBLE_LAYERS), VERTEX);   // fog of war: not drawn in a block not revealed; nor wholly far
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_ground_occlusion = sadk_object_ground_occlusion(world_pos, MODEL_MATRIX);
}

vec3 object_colour(vec4 texel, vec4 vertex_colour) { return (texel.rgb * weed_tint) * v_ground_occlusion; }
vec4 object_haze() { return vec4(0.0, 0.0, 0.0, 1.0); }
