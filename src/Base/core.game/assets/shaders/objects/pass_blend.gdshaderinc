// The blended render state of a map object (docs/remake/renderer.md §7.1, §12): alpha test and blending, as the
// original draws blend mode 1 and the shaders whose passes blend. The renderer orders the instances of a blended
// batch back to front.
void fragment() {
	if (object_clipped(CAMERA_VISIBLE_LAYERS) || object_faded(FRAGCOORD.xy, CAMERA_POSITION_WORLD)) discard;
	vec4 t = object_texel(UV);
	if (t.a < SADK_ALPHA_REF) discard;
	vec4 haze = object_haze();
	ALBEDO = sadk_lin(object_colour(t, COLOR)) * haze.a;
	EMISSION = sadk_lin(haze.rgb) * (1.0 - haze.a);
	ALPHA = t.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, world_pos);
}
