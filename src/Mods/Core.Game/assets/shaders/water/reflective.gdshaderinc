// The map's water (water/common.gdshaderinc) with whatever the wrapper's reflection include finds
// (sadk/reflection.gdshaderinc): the mirror M at the point, shifted by reflectionNoise × the wave normal's x, z over the
// depth (the original's offset, added before the projective divide). Where nothing is found the water takes the
// original's branch for hardware without a reflection target (M = 1, unclamped light). The wrapper includes one
// sadk/reflection_*.gdshaderinc before this file.
#include "common.gdshaderinc"

void fragment() {
	sadk_v_view_pos = VERTEX;
	sadk_v_view = VIEW_MATRIX;
	sadk_v_inv_view = INV_VIEW_MATRIX;
	sadk_v_projection = PROJECTION_MATRIX;
	sadk_v_inv_projection = INV_PROJECTION_MATRIX;
	WaterSample s = water_sample(wpos, CAMERA_POSITION_WORLD);
	vec4 m = sadk_reflect(wpos, vec3(0.0, 1.0, 0.0), reflection_noise * s.N.xz);
	vec4 c = m.a > 0.0 ? water_finish(s, m.rgb, true, water_shore(s.p))
	                   : water_finish(s, vec3(1.0), false, water_shore(s.p));
	ALBEDO = c.rgb;
	ALPHA = c.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
