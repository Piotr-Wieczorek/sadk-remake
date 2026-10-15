// The water with the original's planar mirror (the default, water/common.gdshaderinc): the mirror camera's picture
// sampled at the projected position plus reflectionNoise * N.xz. The original adds the noise before the projective
// divide, so the shift grows as 1 / depth and warps the reflection strongly right in front of the camera; below
// sadk_mirror_min_depth it stops growing (0 = the original). Drawn after the blended objects (render priority), so
// what lies under the water is behind it.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "shaders/water/common.gdshaderinc"
#include "shaders/sadk/mirror.gdshaderinc"

void fragment() {
	WaterSample s = water_sample(wpos, CAMERA_POSITION_WORLD);
	vec4 clip;
	vec2 m = sadk_mirror_uv(wpos, clip) + reflection_noise * s.N.xz / max(clip.w, sadk_mirror_min_depth);
	vec3 M = texture(sadk_mirror_tex, m).rgb;       // the picture is sRGB, as the formula wants
	vec4 c = water_finish(s, M, true, water_shore(s.p));
	ALBEDO = c.rgb;
	ALPHA = c.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
