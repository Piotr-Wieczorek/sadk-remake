// The additive render state of a map object (docs/remake/renderer.md §7.1): blend mode 2, added to the picture, no
// fog (MapObjLayer::RenderEntries S 0068d360).
void fragment() {
	if (object_clipped(CAMERA_VISIBLE_LAYERS)) discard;
	vec4 t = object_texel(UV);
	if (t.a < SADK_ALPHA_REF) discard;
	vec4 haze = object_haze();
	ALBEDO = sadk_lin(object_colour(t, COLOR)) * haze.a;
	EMISSION = sadk_lin(haze.rgb) * (1.0 - haze.a);
	ALPHA = t.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
