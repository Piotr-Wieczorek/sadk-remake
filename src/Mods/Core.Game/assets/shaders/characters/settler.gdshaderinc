// skin_color_mesh.fx (sadk-resurrected docs/sim/animation-models.md §3.15): the mesh's texture is a colour-index map, not
// a colour map. Per pixel, in gamma space:
//     idx  = indexMap(uv), point sampled at the nearest mip level; idx.r = (file R - 1) / 255 (Texture_DecrementIndexChannel)
//     D    = saturate(N . -L) * lum(lightColor) * shadow + lum(ambient)        N interpolated, not normalised
//     pal  = palette(saturate(idx.g * D) * 15 / W + atlasX + 0.5 / W,  idx.r * 256 / H + atlasY + 0.5 / H)   bilinear
//     rgb  = lerp(playerColour * idx.g * D * 2, pal, idx.a)
//     rgb  = saturate(rgb + pow(saturate(dot(normalize(2 D normalize(N) + L), V)), 16) * idx.b)
// with lum = 0.299 r + 0.587 g + 0.114 b, L the direction the light travels (MAIN_LIGHT) and W × H the atlas (1024²). The
// light enters the palette lookup, so the colour is made in light(), where the shadow is known; ALBEDO is white. No alpha
// test, no blending (STATES_ZENABLE_ZWRITE_NOABLEND_NOATEST); then CalcFOW.
#include "vfs://shaders/characters/common.gdshaderinc"
#include "vfs://shaders/sadk/shadow.gdshaderinc"
// the colour-index map: point sampled; the level is picked in fragment() and read whole, so no two levels mix (their R
// values are slot numbers)
uniform sampler2D index_tex : filter_nearest_mipmap, repeat_enable;
// the palette atlas: bilinear, wrapped (shared.inc's sampler states)
uniform sampler2D palette_tex : filter_linear, repeat_enable;
uniform bool receive_shadow = true;
varying vec3 v_normal;          // world normal, unit length at the vertices, interpolated and not normalised
varying flat vec3 v_owner;      // the owner's colour
varying flat vec2 v_palette;    // the palette block's texel offset in the atlas
varying vec4 v_idx;             // the index texel (written in fragment())
varying vec3 v_view;            // toward the eye (written in fragment())

// COLOR_INDEX_SCALE's numerators (S 006910e0: 15.0 and 256.0, doubles S 007e2aa8, S 007e62d8) and a palette's side
const vec2 SETTLER_INDEX_SCALE = vec2(15.0, 256.0);
const float SETTLER_PALETTE_SIDE = 16.0;

void vertex() {
	SadkClip clip = sadk_clip(INSTANCE_CUSTOM, COLOR.a);
	SadkKeys keys = sadk_clip_keys(clip);
	vec3 v = VERTEX;
	vec3 n = NORMAL;
	sadk_skin(keys, CUSTOM0, CUSTOM1, v, n);
	VERTEX = v;
	NORMAL = n;
	float s = character_scale(MODEL_MATRIX);
	v_normal = (MODEL_MATRIX * vec4(n, 0.0)).xyz / max(s, 1e-6);
	// fog of war: not drawn on a cell not explored (CharacterMovement::Update S 006c57b0)
	v = fow_vertex(fow_cell_shown(MODEL_MATRIX[3].xyz), v);
	VERTEX = v;
	world_pos = (MODEL_MATRIX * vec4(v, 1.0)).xyz;
	v_owner = character_owner_colour(COLOR.r);
	v_palette = vec2(max(COLOR.g, 0.0), max(COLOR.b, 0.0)) * SETTLER_PALETTE_SIDE;
}

void fragment() {
	if (character_clipped(CAMERA_VISIBLE_LAYERS)) discard;
	// the nearest mip level as Direct3D picks it, read whole
	vec2 size = vec2(textureSize(index_tex, 0));
	vec2 dx = dFdx(UV * size);
	vec2 dy = dFdy(UV * size);
	float lod = max(0.0, 0.5 * log2(max(max(dot(dx, dx), dot(dy, dy)), 1e-8)));
	vec4 idx = textureLod(index_tex, UV, round(lod));
	idx.r = mod(round(idx.r * 255.0) - 1.0, 256.0) / 255.0;
	v_idx = idx;
	v_view = normalize(CAMERA_POSITION_WORLD - world_pos);
	ALBEDO = vec3(1.0);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, world_pos);
}

void light() {
	vec3 l = sadk_from_d3d(sadk_light_dir);
	const vec3 LUM = vec3(0.299, 0.587, 0.114);
	float sh = receive_shadow ? sadk_shadow_factor(ATTENUATION) : sadk_no_shadow();
	float D = clamp(dot(v_normal, -l), 0.0, 1.0) * dot(sadk_light_color, LUM) * sh + dot(sadk_ambient, LUM);
	vec2 atlas = vec2(textureSize(palette_tex, 0));
	vec2 tap = (vec2(clamp(v_idx.g * D, 0.0, 1.0), v_idx.r) * SETTLER_INDEX_SCALE + v_palette + 0.5) / atlas;
	vec3 pal = texture(palette_tex, tap).rgb;
	vec3 rgb = mix(v_owner * v_idx.g * D * 2.0, pal, v_idx.a);
	vec3 refl = normalize(2.0 * D * normalize(v_normal) + l);
	float S = pow(clamp(dot(refl, v_view), 0.0, 1.0), 16.0);
	rgb = clamp(rgb + S * v_idx.b, 0.0, 1.0);
	DIFFUSE_LIGHT = sadk_lin(rgb);
}
