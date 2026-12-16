// The cutout render state of a map object (docs/remake/renderer.md §7.1, §12): the original's alpha test in the
// opaque pass through Godot's alpha scissor (depth, shadows, no sorting), with alpha to coverage, which smooths the
// cut edge when MSAA is on. The original's blended foliage is drawn this way unless "Blended foliage" is on: its
// blending only softens the filtered edge pixels of textures with one-bit alpha.
#include "vfs://shaders/sadk/ground_cover.gdshaderinc"
#include "vfs://shaders/objects/impostor_bake.gdshaderinc"
void fragment() {
	if (object_clipped(CAMERA_VISIBLE_LAYERS) || object_faded(FRAGCOORD.xy, CAMERA_POSITION_WORLD)
		|| object_far_dropped(FRAGCOORD.xy, MODEL_MATRIX)) discard;
	vec4 t = object_texel(UV);
	vec4 haze = object_haze();
	ALBEDO = sadk_lin(object_colour(t, COLOR)) * haze.a;
	EMISSION = sadk_lin(haze.rgb) * (1.0 - haze.a);
	ALPHA = t.a;
	ALPHA_SCISSOR_THRESHOLD = SADK_ALPHA_REF;
	ALPHA_ANTIALIASING_EDGE = 0.3;                 // the remake's own: the coverage ramp's width
	ALPHA_TEXTURE_COORDINATE = UV * vec2(textureSize(albedo_tex, 0));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, world_pos);
	if (impostor_bake != 0) {
		EMISSION = object_bake_value(ALBEDO, MODEL_MATRIX);
		ALBEDO = vec3(0.0);
		FOG = vec4(0.0);
	}
}
