shader_type spatial;
render_mode cull_back;
// animals and the ox keep still and whole (animal.gdshaderinc's hooks)
void character_sway(float value, float time, float start, float scale, inout vec3 v, inout vec3 n) {}
float character_cut(float value, float scale, vec3 v) { return 1.0; }
#include "vfs://shaders/characters/animal.gdshaderinc"

void fragment() {
	if (character_clipped(CAMERA_VISIBLE_LAYERS)) discard;
	vec4 t = character_texel(UV);
	ALBEDO = sadk_lin(t.rgb);
	ALPHA = t.a;
	ALPHA_SCISSOR_THRESHOLD = CHARACTER_ALPHA_REF;
	ALPHA_ANTIALIASING_EDGE = 0.3;                 // the remake's own: alpha to coverage, as the map objects' cutouts
	ALPHA_TEXTURE_COORDINATE = UV * vec2(textureSize(albedo_tex, 0));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, world_pos);
}
