// The additive render state of a map object (docs/remake/renderer.md §7.1): blend mode 2, added to the picture, no
// distance fog (MapObjLayer::RenderEntries S 0068d360), darkened by the fog of war as every pass of doodads_shader.fx.
void fragment() {
	if (object_clipped(CAMERA_VISIBLE_LAYERS) || object_faded(FRAGCOORD.xy, CAMERA_POSITION_WORLD)) discard;
	vec4 t = object_texel(UV);
	if (t.a < SADK_ALPHA_REF) discard;
	vec4 haze = object_haze();
	// the fog of war (CalcFOW) on the added colour
	float fow = sadk_fow_linear(world_pos, CAMERA_VISIBLE_LAYERS);
	ALBEDO = sadk_lin(object_colour(t, COLOR)) * haze.a * fow;
	EMISSION = sadk_lin(haze.rgb) * (1.0 - haze.a) * fow;
	ALPHA = t.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
