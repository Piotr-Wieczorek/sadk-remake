// The additive render state of a map object (docs/remake/renderer.md §7.1): blend mode 2, added to the picture by its alpha
// (SrcAlpha / One) without the alpha test, no distance fog (MapObjLayer::RenderEntries S 0068d360 and RenderClippedEntries
// S 0068d610: SetAlphaTest(false) for blend mode 2), darkened by the fog of war as every pass of doodads_shader.fx. The
// original's fog sheets (fogHighland_00/01, lavafog1..4) are soft: nearly all their texels lie below the alpha reference,
// so a test there would leave a few specks of them. A texel without alpha adds nothing and is skipped.
// The addition is the original's, on the display values (sadk/gamma_add.gdshaderinc); this pass therefore brings its own
// light() (the original's light model, ambient + direct x shadow, as sadk/light_original.gdshaderinc) and goes with a
// kind's include that has none (objects/doodad_core.gdshaderinc).
#include "vfs://shaders/sadk/gamma_add.gdshaderinc"
// written in fragment(), read in light()
varying vec3 v_add_tex;
varying vec3 v_add_unlit;
varying float v_add_alpha;

void fragment() {
	if (object_clipped(CAMERA_VISIBLE_LAYERS) || object_faded(FRAGCOORD.xy, CAMERA_POSITION_WORLD)) discard;
	vec4 t = object_texel(UV);
	if (t.a <= 0.0) discard;
	vec4 haze = object_haze();
	// the fog of war (CalcFOW) on the added colour
	float fow = sadk_fow_linear(world_pos, CAMERA_VISIBLE_LAYERS);
	v_add_tex = sadk_lin(object_colour(t, COLOR)) * haze.a * fow;
	v_add_unlit = sadk_lin(haze.rgb) * (1.0 - haze.a) * fow;
	v_add_alpha = t.a;
	v_add_dst = sadk_add_dst(SCREEN_UV);
	ALBEDO = sadk_add_albedo(v_add_tex);
	EMISSION = sadk_add_emission(v_add_unlit);
	ALPHA = t.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	float sh = receive_shadow ? sadk_shadow_factor(ATTENUATION) : sadk_no_shadow();
	vec4 o = sadk_add_light(sadk_lin(SADK_AMBIENT + original_pixel_direct(SADK_LIGHT_COLOR) * sh), v_add_tex, v_add_unlit,
		v_add_alpha, v_add_dst);
	DIFFUSE_LIGHT = o.rgb;
	ALPHA = o.a;
}
