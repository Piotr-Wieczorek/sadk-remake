// The opaque render state of a map object (docs/remake/renderer.md §7.1): no alpha. The wrapper sets the render mode.
#include "vfs://shaders/sadk/ground_cover.gdshaderinc"
void fragment() {
	if (object_clipped(CAMERA_VISIBLE_LAYERS) || object_faded(FRAGCOORD.xy, CAMERA_POSITION_WORLD)) discard;
	vec4 t = object_texel(UV);
	vec4 haze = object_haze();
	// lerp(hazeColour, lit, hazeA): the lit part through ALBEDO, the haze as emission
	ALBEDO = sadk_lin(object_colour(t, COLOR)) * haze.a;
	EMISSION = sadk_lin(haze.rgb) * (1.0 - haze.a);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, world_pos);
}
