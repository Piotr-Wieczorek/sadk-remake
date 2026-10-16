shader_type spatial;
render_mode cull_back;
// ships.fx (animation-models.md §3.15): lit as animals.fx (no fog of war in its pixel shader), then
//     rgb = lerp(colour, colour * lerp(1, playerColour * 1.8, texture.a), playerColorWeight),  a = lerp(texture.a, 1, weight)
// alpha tested at 127. PLAYER_COLOR_WEIGHT is the index of the mesh subset drawn (S2CG::Ship::OnMaterialChange S 006a49b0;
// set per surface by core.game's character library): the hull (0) keeps its texture, the sail (1) takes the owner's colour
// where the texture's alpha says.
#include "vfs://shaders/characters/animal.gdshaderinc"
uniform float player_color_weight = 0.0;

void fragment() {
	if (character_clipped(CAMERA_VISIBLE_LAYERS)) discard;
	vec4 t = character_texel(UV);
	vec3 owned = t.rgb * mix(vec3(1.0), v_owner * 1.8, t.a);
	ALBEDO = sadk_lin(mix(t.rgb, owned, player_color_weight));
	ALPHA = mix(t.a, 1.0, player_color_weight);
	ALPHA_SCISSOR_THRESHOLD = CHARACTER_ALPHA_REF;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog(VERTEX, CAMERA_VISIBLE_LAYERS);
}
