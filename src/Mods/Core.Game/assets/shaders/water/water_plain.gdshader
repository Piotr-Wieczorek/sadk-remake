// The water without a mirror (water/common.gdshaderinc): the original's branch for hardware without a reflection
// target, M = 1.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "shaders/water/common.gdshaderinc"

void fragment() {
	WaterSample s = water_sample(wpos, CAMERA_POSITION_WORLD);
	vec4 c = water_finish(s, vec3(1.0), false, water_shore(s.p));
	ALBEDO = c.rgb;
	ALPHA = c.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
