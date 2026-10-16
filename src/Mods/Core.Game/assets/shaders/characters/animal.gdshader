shader_type spatial;
render_mode cull_back;
// animals and the ox keep still (animal.gdshaderinc's hook)
void character_sway(float value, float time, float scale, inout vec3 v, inout vec3 n) {}
#include "vfs://shaders/characters/animal.gdshaderinc"

void fragment() {
	if (character_clipped(CAMERA_VISIBLE_LAYERS)) discard;
	vec4 t = character_texel(UV);
	ALBEDO = sadk_lin(t.rgb);
	ALPHA = t.a;
	ALPHA_SCISSOR_THRESHOLD = CHARACTER_ALPHA_REF;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, world_pos);
}
