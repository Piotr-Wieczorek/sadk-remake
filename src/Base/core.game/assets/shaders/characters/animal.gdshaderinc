// animals.fx and donkey.fx (the same formula; donkey.fx declares PLAYER_COLOR and leaves it unused, animation-models.md
// §3.15): the skinned normal's N . L times the light colour per vertex (COLOR0, clamped), ambient + that × shadow per pixel,
// times the texture; alpha tested at 127 (STATES_ZENABLE_ZWRITE_NOABLEND_ATEST127). The texture coordinates move by half a
// texel (TextureParameter[0].zw), as the original's; then CalcFOW (animal.gdshader; ships.fx has none). The including shader
// defines character_sway(value, time, start, scale, v, n) before this include: the model-space motion of the instance value
// (INSTANCE_CUSTOM.w) at presentation time from the instance time (character_instance_time), applied after the skinning
// (none for animals, the swell for ships), and
// character_cut(value, scale, v): how far the skinned model-space vertex lies below the instance's cut, interpolated to
// the pixel as v_cut (a plane's distance is affine, so exact across a triangle; the unfinished ship's clip plane, none for
// animals).
#include "vfs://shaders/characters/common.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
varying flat vec3 v_owner;      // the owner's colour (ships; white for the others)
varying float v_cut;            // above 0 below the instance's cut (character_cut); a fragment at or above it is cut away

// ATEST127 is AlphaFunc Greater with AlphaRef 127 (shared.inc): alpha 127 of 255 is rejected, so Godot's scissor keeps
// alpha >= 128 / 255
const float CHARACTER_ALPHA_REF = 128.0 / 255.0;

void vertex() {
	SadkClip clip = sadk_clip(INSTANCE_CUSTOM, COLOR.a);
	SadkKeys keys = sadk_clip_keys(clip);
	vec3 v = VERTEX;
	vec3 n = NORMAL;
	sadk_skin(keys, CUSTOM0, CUSTOM1, v, n);
	v_cut = character_cut(INSTANCE_CUSTOM.w, character_scale(MODEL_MATRIX), v);
	character_sway(INSTANCE_CUSTOM.w, sadk_time, character_instance_time(COLOR), character_scale(MODEL_MATRIX), v, n);
	VERTEX = v;
	NORMAL = n;
	vec3 nw = (MODEL_MATRIX * vec4(n, 0.0)).xyz / max(character_scale(MODEL_MATRIX), 1e-6);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	// fog of war: not drawn on a cell not explored (Animal::UpdateVisibility S 006cdfe3, Ship::UpdateEnabledFlag S 006a4e60)
	v = fow_vertex(fow_cell_shown(MODEL_MATRIX[3].xyz), v);
	VERTEX = v;
	world_pos = (MODEL_MATRIX * vec4(v, 1.0)).xyz;
	v_owner = character_owner_colour(COLOR.r);
	UV += 0.5 / vec2(textureSize(albedo_tex, 0));
}

vec4 character_texel(vec2 uv) { return texture(albedo_tex, uv); }
